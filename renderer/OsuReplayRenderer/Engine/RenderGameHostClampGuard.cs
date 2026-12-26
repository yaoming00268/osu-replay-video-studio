using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using OsuReplayRenderer.Models;

namespace OsuReplayRenderer.Engine;

/// <summary>
/// Result returned after verifying and (if needed) un-clamping the off-screen render window.
/// </summary>
public sealed record WindowClampGuardResult(
    int TargetWidth,
    int TargetHeight,
    int ActualClientWidth,
    int ActualClientHeight,
    int EffectiveRenderWidth,
    int EffectiveRenderHeight,
    bool WasClamped,
    bool AppliedAspectFitFallback);

/// <summary>
/// Win32 WM_GETMINMAXINFO clamp protection and aspect-preserving fallback helper for RenderGameHost.cs.
/// Guarantees portrait (9:16), square (1:1), ultrawide (21:9), and arbitrary aspect ratios never stretch.
/// </summary>
public static class RenderGameHostClampGuard
{
    private const int OffscreenX = -32000;
    private const int OffscreenY = -32000;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_NOSENDCHANGING = 0x0400;
    private const uint ClampBypassFlags = SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOSENDCHANGING;
    private const int SW_HIDE = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
        public readonly int Width => Math.Max(0, Right - Left);
        public readonly int Height => Math.Max(0, Bottom - Top);
    }

    [DllImport("user32.dll", SetLastError = true)]
    [SupportedOSPlatform("windows")]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int X,
        int Y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    [SupportedOSPlatform("windows")]
    private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    [SupportedOSPlatform("windows")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    [SupportedOSPlatform("windows")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    public static void EnforceHiddenWindow(IntPtr hwnd)
    {
        if (!OperatingSystem.IsWindows() || hwnd == IntPtr.Zero)
            return;
        ShowWindow(hwnd, SW_HIDE);
    }

    public static WindowClampGuardResult EnsureSizeAndAspect(
        IntPtr hwnd,
        int targetWidth,
        int targetHeight,
        Size reportedClientSize,
        Action<string>? log = null)
    {
        var (normW, normH) = ResolutionBounds.NormalizeOutputSize(targetWidth, targetHeight);
        double targetAspect = (double)normW / normH;
        int actualW = reportedClientSize.Width;
        int actualH = reportedClientSize.Height;
        bool wasClamped = actualW != normW || actualH != normH;

        if (OperatingSystem.IsWindows() && hwnd != IntPtr.Zero)
        {
            if (GetClientRect(hwnd, out RECT initialClient) && initialClient.Width > 0 && initialClient.Height > 0)
            {
                actualW = initialClient.Width;
                actualH = initialClient.Height;
                wasClamped = actualW != normW || actualH != normH;
            }

            if (wasClamped)
            {
                int borderW = 0;
                int borderH = 0;
                if (GetWindowRect(hwnd, out RECT winRect) &&
                    GetClientRect(hwnd, out RECT cliRect) &&
                    winRect.Width >= cliRect.Width &&
                    winRect.Height >= cliRect.Height)
                {
                    borderW = winRect.Width - cliRect.Width;
                    borderH = winRect.Height - cliRect.Height;
                }

                int outerW = normW + borderW;
                int outerH = normH + borderH;
                bool ok = SetWindowPos(
                    hwnd,
                    IntPtr.Zero,
                    OffscreenX,
                    OffscreenY,
                    outerW,
                    outerH,
                    ClampBypassFlags);

                ShowWindow(hwnd, SW_HIDE);

                if (GetClientRect(hwnd, out RECT postClient) && postClient.Width > 0 && postClient.Height > 0)
                {
                    actualW = postClient.Width;
                    actualH = postClient.Height;
                }

                log?.Invoke(
                    $"[ClampGuard] SetWindowPos({outerW}x{outerH}) ok={ok}, client={actualW}x{actualH}, target={normW}x{normH}");
            }
            else
            {
                ShowWindow(hwnd, SW_HIDE);
            }
        }

        if (actualW <= 0 || actualH <= 0)
            return new WindowClampGuardResult(normW, normH, normW, normH, normW, normH, wasClamped, false);

        double actualAspect = (double)actualW / actualH;
        bool aspectDrifted = Math.Abs(actualAspect - targetAspect) > ResolutionBounds.AspectMismatchTolerance;
        if (aspectDrifted)
        {
            var (fitW, fitH) = ResolutionBounds.ComputeAspectFitEven(
                actualW,
                actualH,
                targetAspect,
                minDim: Math.Min(ResolutionBounds.MinCellDimension, Math.Min(actualW, actualH)));

            log?.Invoke(
                $"[ClampGuard] Aspect drift ({actualAspect:F4} vs {targetAspect:F4}); using exact-aspect viewport {fitW}x{fitH} inside {actualW}x{actualH}.");

            return new WindowClampGuardResult(normW, normH, actualW, actualH, fitW, fitH, true, true);
        }

        int finalW = Math.Max(2, actualW & ~1);
        int finalH = Math.Max(2, actualH & ~1);
        return new WindowClampGuardResult(normW, normH, actualW, actualH, finalW, finalH, wasClamped, false);
    }
}
