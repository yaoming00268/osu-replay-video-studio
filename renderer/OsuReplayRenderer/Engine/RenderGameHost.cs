using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using osu.Framework;
using osu.Framework.Configuration;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Platform;
using osu.Framework.Timing;
using OsuReplayRenderer.Models;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace OsuReplayRenderer.Engine;

/// <summary>
/// Deterministic osu!framework WindowsGameHost that runs osu!lazer in SingleThread lockstep mode
/// with a ManualClock stepping exactly 1000/fps ms per rendered GPU frame and streaming RGBA directly to FFmpeg.
/// </summary>
public sealed class RenderGameHost : DesktopGameHost
{
    private static readonly MethodInfo? RendererTakeScreenshotMethod =
        typeof(Renderer).GetMethod("TakeScreenshot", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    private static readonly FieldInfo? Sdl3WindowFirstDrawField =
        typeof(GameHost).Assembly.GetType("osu.Framework.Platform.SDL3.SDL3Window")
            ?.GetField("firstDraw", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? Sdl2WindowFirstDrawField =
        typeof(GameHost).Assembly.GetType("osu.Framework.Platform.SDL2.SDL2Window")
            ?.GetField("firstDraw", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly PropertyInfo? SdlWindowHandleProp =
        typeof(GameHost).Assembly.GetType("osu.Framework.Platform.SDL3.SDL3Window")
            ?.GetProperty("WindowHandle", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    private const int SW_HIDE = 0;

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private void SuppressWindowShow(IWindow? window)
    {
        if (window == null)
            return;

        try
        {
            if (Sdl3WindowFirstDrawField != null && Sdl3WindowFirstDrawField.DeclaringType?.IsInstanceOfType(window) == true)
                Sdl3WindowFirstDrawField.SetValue(window, false);
            else if (Sdl2WindowFirstDrawField != null && Sdl2WindowFirstDrawField.DeclaringType?.IsInstanceOfType(window) == true)
                Sdl2WindowFirstDrawField.SetValue(window, false);
        }
        catch { }

        try
        {
            object? rawHandle = SdlWindowHandleProp?.GetValue(window)
                ?? window.GetType().GetProperty("WindowHandle", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(window);
            if (rawHandle is IntPtr hwnd && hwnd != IntPtr.Zero && IsWindowVisible(hwnd))
            {
                ShowWindow(hwnd, SW_HIDE);
            }
        }
        catch { }
    }

    private readonly RenderConfig config;
    private readonly FfmpegPipeline ffmpeg;
    private readonly OfflineAudioEngine audioEngine;
    // Capture caller's working directory BEFORE switching CWD into isolatedStoragePath so that
    // osu!lazer/osu.Framework relative temporary files (e.g. online.db .bz2 downloads) never leak into CWD.
    private readonly string originalWorkingDirectory = Environment.CurrentDirectory;
    private readonly string isolatedStoragePath = CreateIsolatedStoragePathAndSetWorkingDirectory();

    private readonly ManualClock manualClock = new();
    private readonly FramedClock framedClock;
    private readonly double frameDurationMs;
    private readonly int gameplaySubSteps;
    private readonly Stopwatch renderWallWatch = new();
    private readonly Stopwatch loadingWallWatch = new();

    private readonly bool isTurboMode;
    private readonly bool isLowMode;
    private readonly int lowModeFrameDelayMs;
    private int previewSaving;
    private ReplayRenderGame? renderGame;
    private byte[]? framePixelBuffer;
    private int renderedFrames;
    private double videoTimeMs;
    private double currentAudioTimeMs;
    private bool ffmpegStarted;
    private bool exitRequested;
    private bool clampGuardChecked;
    private double? prevGameplayClockTimeMs;
    private double maxGameplayDeltaErrorMs;
    private int measuredGameplayFrames;
    private int jitterSpikeFrames;

    public int RenderedFrames => renderedFrames;
    public double VideoTimeMs => videoTimeMs;
    public double CurrentAudioTimeMs => currentAudioTimeMs;
    public ManualClock DeterministicClock => manualClock;
    public double MaxGameplayFrameJitterMs => maxGameplayDeltaErrorMs;
    public int MeasuredGameplayFrames => measuredGameplayFrames;
    public int JitterSpikeFrames => jitterSpikeFrames;

    public RenderGameHost(
        RenderConfig config,
        FfmpegPipeline ffmpeg,
        OfflineAudioEngine audioEngine)
        : base("OsuReplayRenderer", new HostOptions { PortableInstallation = false })
    {
        this.config = config;
        this.ffmpeg = ffmpeg;
        this.audioEngine = audioEngine;
        var (normW, normH) = ResolutionBounds.NormalizeOutputSize(config.Width, config.Height);
        config.Width = normW;
        config.Height = normH;
        frameDurationMs = 1000.0 / Math.Max(1, config.Fps);
        // Sub-step gameplay simulation at <= 2.0ms (>= 500Hz) per tick so replay keypresses & hitsounds
        // never quantize to 16.7ms/33.3ms video frames (critical for mania DT/OD accuracy & 30fps renders).
        gameplaySubSteps = Math.Clamp((int)Math.Ceiling(frameDurationMs / 2.0), 1, 32);
        string mode = (config.RenderSpeedMode ?? "balanced").Trim().ToLowerInvariant();
        isTurboMode = mode == "turbo";
        isLowMode = mode == "low";
        lowModeFrameDelayMs = Math.Clamp(config.LowModeFrameDelayMs, 0, 100);
        framedClock = new FramedClock(manualClock);
    }

    private static string CreateIsolatedStoragePathAndSetWorkingDirectory()
    {
        string path = Path.Combine(
            Path.GetTempPath(),
            "OsuReplayRenderer",
            $"host_p{Environment.ProcessId}_{Guid.NewGuid().ToString("N")[..8]}");
        Directory.CreateDirectory(path);
        try
        {
            Environment.CurrentDirectory = path;
        }
        catch { }
        return path;
    }

    public override IEnumerable<string> UserStoragePaths => new[] { isolatedStoragePath };

    protected override IFrameBasedClock SceneGraphClock => framedClock;

    protected override IWindow CreateWindow(GraphicsSurfaceType preferredSurface)
    {
        var fwAsm = typeof(GameHost).Assembly;
        string[] candidateTypes =
        {
            "osu.Framework.Platform.Windows.SDL3WindowsWindow",
            "osu.Framework.Platform.Windows.SDL2WindowsWindow",
            "osu.Framework.Platform.SDL3DesktopWindow",
            "osu.Framework.Platform.SDL2DesktopWindow"
        };

        foreach (string typeName in candidateTypes)
        {
            var t = fwAsm.GetType(typeName);
            if (t == null) continue;

            IWindow? created = null;
            var ctor = t.GetConstructor(
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                null,
                new[] { typeof(GraphicsSurfaceType), typeof(string) },
                null);
            if (ctor != null)
                created = (IWindow)ctor.Invoke(new object[] { preferredSurface, Name });
            else
            {
                var ctor1 = t.GetConstructor(
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                    null,
                    new[] { typeof(GraphicsSurfaceType) },
                    null);
                if (ctor1 != null)
                    created = (IWindow)ctor1.Invoke(new object[] { preferredSurface });
            }

            if (created != null)
            {
                SuppressWindowShow(created);
                return created;
            }
        }

        throw new PlatformNotSupportedException("Could not create SDL desktop window from osu.Framework.");
    }

    protected override void SetupConfig(IDictionary<FrameworkSetting, object> defaultOverrides)
    {
        defaultOverrides[FrameworkSetting.ExecutionMode] = ExecutionMode.SingleThread;
        defaultOverrides[FrameworkSetting.WindowMode] = WindowMode.Windowed;
        defaultOverrides[FrameworkSetting.WindowedSize] = new System.Drawing.Size(config.Width, config.Height);
        defaultOverrides[FrameworkSetting.FrameSync] = FrameSync.Unlimited;
        defaultOverrides[FrameworkSetting.Renderer] = RendererType.OpenGL;
        defaultOverrides[FrameworkSetting.ShowLogOverlay] = false;
        defaultOverrides[FrameworkSetting.AudioDevice] = string.Empty;
        defaultOverrides[FrameworkSetting.VolumeUniversal] = 0.0;
        base.SetupConfig(defaultOverrides);
    }

    protected override void SetupForRun()
    {
        base.SetupForRun();
        SuppressWindowShow(Window);
        RunClampGuardIfNeeded();
        if (isLowMode)
        {
            try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
        }
        else
        {
            // Unlock osu!framework's hidden/unfocused 60Hz cap so offline rendering runs as fast as hardware allows.
            MaximumInactiveHz = 10000.0;
            MaximumUpdateHz = 10000.0;
            MaximumDrawHz = 10000.0;
        }
    }

    public void AttachGame(ReplayRenderGame game)
    {
        renderGame = game;
    }

    protected override void UpdateFrame()
    {
        SuppressWindowShow(Window);

        if (renderGame == null)
        {
            base.UpdateFrame();
            return;
        }

        if (renderGame.FatalError != null)
        {
            RequestCleanExit();
            return;
        }

        if (renderGame.Phase == RenderLifecyclePhase.Loading)
        {
            if (!loadingWallWatch.IsRunning)
                loadingWallWatch.Start();

            // Step clock gently during async beatmap/skin loading without starving background load threads
            manualClock.CurrentTime += 16.6667;
            framedClock.ProcessFrame();
            base.UpdateFrame();
            renderGame.TickRecordingState(0);
            Thread.Sleep(5);

            if (loadingWallWatch.Elapsed.TotalSeconds > 30.0)
            {
                throw new TimeoutException($"Timed out waiting for osu!lazer ReplayPlayer to finish loading ({renderGame.GetLoadingDiagnostic()}).");
            }
            return;
        }

        if (renderGame.Phase == RenderLifecyclePhase.Finished)
        {
            RequestCleanExit();
            return;
        }

        if (!ffmpegStarted)
        {
            if (!isLowMode)
            {
                MaximumInactiveHz = 10000.0;
                MaximumUpdateHz = 10000.0;
                MaximumDrawHz = 10000.0;
            }
            ffmpeg.StartVideoPass();
            ffmpegStarted = true;
            clampGuardChecked = false;
            RunClampGuardIfNeeded();
            renderWallWatch.Start();
            framePixelBuffer = new byte[config.Width * config.Height * 4];
        }

        // Advance deterministic video clock & beatmap track by EXACTLY 1 video frame.
        // During gameplay, sub-step at <= 2.0ms so osu!lazer's ReplayInputHandler & judgements
        // evaluate at high temporal resolution (>= 500Hz) regardless of output video FPS.
        int steps = renderGame.Phase == RenderLifecyclePhase.Playing ? gameplaySubSteps : 1;
        double subStepMs = frameDurationMs / steps;
        double frameStartClockMs = manualClock.CurrentTime;

        for (int s = 0; s < steps; s++)
        {
            bool isFinalSubStep = s == steps - 1;
            double subVideoTimeMs = videoTimeMs + s * subStepMs;
            currentAudioTimeMs = subVideoTimeMs;

            // Compute sub-step clock from frameStartClockMs to eliminate cumulative floating-point drift on long maps.
            manualClock.CurrentTime = isFinalSubStep
                ? frameStartClockMs + frameDurationMs
                : frameStartClockMs + (s + 1) * subStepMs;
            framedClock.ProcessFrame();

            renderGame.EnsureDeterministicGameplayClock(manualClock);
            renderGame.ActiveTrack?.AdvanceVideoFrame(subVideoTimeMs / 1000.0, subStepMs);
            // Throttle Tosu overlay visual/text updates to the final sub-step right before DrawFrame().
            renderGame.SetTosuVisualUpdateEnabled(isFinalSubStep);

            // Sync asynchronous background video decoders right BEFORE Video.Update() on the final sub-step
            // so the freshly decoded video frame uploads cleanly prior to DrawFrame().
            if (isFinalSubStep && renderGame.Phase == RenderLifecyclePhase.Playing)
            {
                renderGame.SyncBackgroundVideos(500, frameDurationMs);
            }

            base.UpdateFrame();
            renderGame.TickRecordingState(subVideoTimeMs);

            if (renderGame.Phase == RenderLifecyclePhase.Finished || renderGame.FatalError != null)
                break;
        }
        renderGame.SetTosuVisualUpdateEnabled(true);
    }

    protected override void DrawFrame()
    {
        base.DrawFrame();

        if (renderGame == null || !ffmpegStarted || exitRequested)
            return;

        if (renderGame.Phase == RenderLifecyclePhase.Finished)
        {
            RequestCleanExit();
            return;
        }

        bool previewSaved = CaptureAndStreamFrame();
        renderedFrames++;
        videoTimeMs = renderedFrames * frameDurationMs;

        if (renderGame.Phase == RenderLifecyclePhase.Playing &&
            renderGame.ActiveTrack is { IsRunning: true } track &&
            renderGame.CurrentGameplayClockTimeMs is double gpTimeMs)
        {
            if (prevGameplayClockTimeMs is double prevMs)
            {
                double delta = gpTimeMs - prevMs;
                double rate = track.AggregateTempo.Value * track.AggregateFrequency.Value;
                double expected = frameDurationMs * rate;
                if (delta >= 0 && delta <= 250.0)
                {
                    double err = Math.Abs(delta - expected);
                    if (err > maxGameplayDeltaErrorMs)
                        maxGameplayDeltaErrorMs = err;
                    if (err > 1.0)
                        jitterSpikeFrames++;
                    measuredGameplayFrames++;
                }
            }
            prevGameplayClockTimeMs = gpTimeMs;
        }

        if (isLowMode && lowModeFrameDelayMs > 0)
        {
            Thread.Sleep(lowModeFrameDelayMs);
        }

        if (renderedFrames == 1 || previewSaved || renderedFrames % Math.Max(1, config.Fps / 2) == 0)
        {
            double elapsedWall = Math.Max(0.001, renderWallWatch.Elapsed.TotalSeconds);
            double renderFps = renderedFrames / elapsedWall;
            int estTotal = Math.Max(renderedFrames + 1, (int)Math.Ceiling(renderGame.EstimatedTotalDurationMs / frameDurationMs));
            double eta = Math.Max(0, (estTotal - renderedFrames) / Math.Max(0.1, renderFps));

            string? previewOut = previewSaved ? config.PreviewOutputPath : null;

            IpcReporter.Progress(
                renderGame.Phase.ToString().ToLowerInvariant(),
                renderedFrames,
                estTotal,
                videoTimeMs,
                renderFps,
                eta,
                previewOut);
        }
    }

    private bool CaptureAndStreamFrame()
    {
        if (RendererTakeScreenshotMethod == null || framePixelBuffer == null)
            return false;

        using var img = (Image<Rgba32>?)RendererTakeScreenshotMethod.Invoke(Renderer, null);
        if (img == null)
            return false;

        if (img.Width != config.Width || img.Height != config.Height)
        {
            double targetAspect = (double)config.Width / config.Height;
            double actualAspect = (double)img.Width / Math.Max(1, img.Height);
            if (Math.Abs(actualAspect - targetAspect) > ResolutionBounds.AspectMismatchTolerance)
            {
                // Center-crop to exact target aspect ratio before scaling so output never stretches
                int cropW = img.Width;
                int cropH = (int)Math.Round(cropW / targetAspect);
                if (cropH > img.Height)
                {
                    cropH = img.Height;
                    cropW = (int)Math.Round(cropH * targetAspect);
                }
                int cropX = Math.Max(0, (img.Width - cropW) / 2);
                int cropY = Math.Max(0, (img.Height - cropH) / 2);
                img.Mutate(x => x
                    .Crop(new SixLabors.ImageSharp.Rectangle(cropX, cropY, Math.Max(2, cropW), Math.Max(2, cropH)))
                    .Resize(config.Width, config.Height));
            }
            else
            {
                img.Mutate(x => x.Resize(config.Width, config.Height));
            }
        }

        img.CopyPixelDataTo(framePixelBuffer);
        ffmpeg.WriteFrameRgba(framePixelBuffer, framePixelBuffer.Length);

        int frameNumber = renderedFrames + 1;
        int effectivePreviewInterval = isLowMode
            ? Math.Max(config.PreviewEveryNFrames, 60)
            : config.PreviewEveryNFrames;

        if (!string.IsNullOrWhiteSpace(config.PreviewOutputPath) &&
            effectivePreviewInterval > 0 &&
            (frameNumber == 1 || frameNumber % effectivePreviewInterval == 0))
        {
            // Always save preview thumbnails asynchronously across all speed modes to prevent
            // periodic synchronous JPEG encode / disk I/O stalls on the render thread.
            if (Interlocked.CompareExchange(ref previewSaving, 1, 0) == 0)
            {
                string previewPath = config.PreviewOutputPath;
                var cloneImg = img.Clone();
                Task.Run(() =>
                {
                    try
                    {
                        string? previewDir = Path.GetDirectoryName(previewPath);
                        if (!string.IsNullOrEmpty(previewDir))
                            Directory.CreateDirectory(previewDir);

                        string tmpPreview = previewPath + ".tmp.jpg";
                        cloneImg.Mutate(x => x.Resize(Math.Min(640, cloneImg.Width), 0));
                        cloneImg.SaveAsJpeg(tmpPreview);
                        File.Move(tmpPreview, previewPath, overwrite: true);
                    }
                    catch { }
                    finally
                    {
                        cloneImg.Dispose();
                        Interlocked.Exchange(ref previewSaving, 0);
                    }
                });
                return true;
            }
            return false;
        }

        return false;
    }

    private void RunClampGuardIfNeeded()
    {
        if (clampGuardChecked || Window == null)
            return;

        clampGuardChecked = true;
        IntPtr hwnd = IntPtr.Zero;
        try
        {
            object? rawHandle = SdlWindowHandleProp?.GetValue(Window)
                ?? Window.GetType().GetProperty("WindowHandle", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(Window);
            if (rawHandle is IntPtr ptr)
                hwnd = ptr;
        }
        catch { }

        var guard = RenderGameHostClampGuard.EnsureSizeAndAspect(
            hwnd,
            config.Width,
            config.Height,
            Window.ClientSize,
            msg => IpcReporter.Status("window", msg));

        if (guard.AppliedAspectFitFallback)
        {
            try
            {
                var prop = Window.GetType().GetProperty("ClientSize", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (prop?.CanWrite == true)
                    prop.SetValue(Window, new System.Drawing.Size(guard.EffectiveRenderWidth, guard.EffectiveRenderHeight));
                else
                {
                    var resizeMethod = Window.GetType().GetMethod("Resize", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { typeof(System.Drawing.Size) }, null);
                    resizeMethod?.Invoke(Window, new object[] { new System.Drawing.Size(guard.EffectiveRenderWidth, guard.EffectiveRenderHeight) });
                }
            }
            catch { }
        }
        RenderGameHostClampGuard.EnforceHiddenWindow(hwnd);
    }

    private void RequestCleanExit()
    {
        if (exitRequested)
            return;
        exitRequested = true;
        Exit();
    }

    protected override void Dispose(bool isDisposing)
    {
        base.Dispose(isDisposing);
        if (isDisposing)
        {
            try
            {
                if (Directory.Exists(originalWorkingDirectory))
                    Environment.CurrentDirectory = originalWorkingDirectory;
            }
            catch { }

            for (int attempt = 0; attempt < 5; attempt++)
            {
                try
                {
                    if (!Directory.Exists(isolatedStoragePath))
                        break;
                    Directory.Delete(isolatedStoragePath, recursive: true);
                    break;
                }
                catch
                {
                    if (attempt < 4)
                        Thread.Sleep(100);
                }
            }
        }
    }
}
