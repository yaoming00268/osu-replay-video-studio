using System;

namespace OsuReplayRenderer.Models;

/// <summary>
/// Shared resolution and aspect-ratio helpers for arbitrary video dimensions (360..=3840, even).
/// </summary>
public static class ResolutionBounds
{
    public const int MinDimension = 360;
    public const int MaxDimension = 3840;
    public const int MinCellDimension = 160;
    public const double AspectMismatchTolerance = 0.008;

    /// <summary>
    /// Clamps a dimension into [min..max] and rounds down to an even integer.
    /// </summary>
    public static int ClampEven(int value, int min = MinDimension, int max = MaxDimension)
    {
        int clamped = Math.Clamp(value, min, max);
        int even = clamped & ~1;
        if (even < min)
            even = (min & 1) == 0 ? min : min + 1;
        if (even > max)
            even = max & ~1;
        return Math.Max(2, even);
    }

    /// <summary>
    /// Normalizes arbitrary width/height to even integers within [360..=3840].
    /// </summary>
    public static (int Width, int Height) NormalizeOutputSize(int width, int height) =>
        (ClampEven(width, MinDimension, MaxDimension), ClampEven(height, MinDimension, MaxDimension));

    /// <summary>
    /// Computes the largest even (fitW, fitH) strictly within (maxW, maxH) that preserves targetAspect.
    /// </summary>
    public static (int FitW, int FitH) ComputeAspectFitEven(
        int maxW,
        int maxH,
        double targetAspect,
        int minDim = MinCellDimension)
    {
        if (maxW <= 0 || maxH <= 0 || targetAspect <= 0.0 || double.IsNaN(targetAspect) || double.IsInfinity(targetAspect))
            return (Math.Max(2, maxW & ~1), Math.Max(2, maxH & ~1));

        int evenMaxW = Math.Max(2, maxW & ~1);
        int evenMaxH = Math.Max(2, maxH & ~1);
        int fitW = evenMaxW;
        int fitH = (int)Math.Round(fitW / targetAspect) & ~1;
        if (fitH > evenMaxH || fitH <= 0)
        {
            fitH = evenMaxH;
            fitW = (int)Math.Round(fitH * targetAspect) & ~1;
        }

        int floorW = Math.Min(evenMaxW, Math.Max(2, minDim & ~1));
        int floorH = Math.Min(evenMaxH, Math.Max(2, minDim & ~1));
        fitW = Math.Clamp(fitW, floorW, evenMaxW) & ~1;
        fitH = Math.Clamp(fitH, floorH, evenMaxH) & ~1;
        if (fitW > evenMaxW) fitW = evenMaxW;
        if (fitH > evenMaxH) fitH = evenMaxH;
        return (Math.Max(2, fitW), Math.Max(2, fitH));
    }
}

/// <summary>
/// Computed layout rectangle for one comparison slot on the composite canvas.
/// </summary>
public sealed record SlotLayoutRect(
    int SlotIndex,
    int X,
    int Y,
    int W,
    int H,
    int RenderW,
    int RenderH)
{
    public int OverlayX => X + (((W - RenderW) / 2) & ~1);
    public int OverlayY => Y + (((H - RenderH) / 2) & ~1);
}
