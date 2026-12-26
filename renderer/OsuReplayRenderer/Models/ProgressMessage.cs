using System.Text.Json;
using System.Text.Json.Serialization;

namespace OsuReplayRenderer.Models;

public static class IpcReporter
{
    private static readonly object WriteLock = new();
    private static TextWriter OutputWriter = Console.Out;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false
    };

    public static void SetDedicatedOutput(TextWriter writer)
    {
        lock (WriteLock)
        {
            OutputWriter = writer;
        }
    }

    public static void Emit(object payload)
    {
        string line = JsonSerializer.Serialize(payload, JsonOptions);
        lock (WriteLock)
        {
            OutputWriter.WriteLine(line);
            OutputWriter.Flush();
        }
    }

    public static void Status(string phase, string message) =>
        Emit(new { type = "status", phase, message });

    public static void Progress(
        string phase,
        int frame,
        int estimatedTotalFrames,
        double videoTimeMs,
        double renderFps,
        double etaSeconds,
        string? previewPath = null) =>
        Emit(new
        {
            type = "progress",
            phase,
            frame,
            estimated_total_frames = estimatedTotalFrames,
            video_time_ms = Math.Round(videoTimeMs, 1),
            render_fps = Math.Round(renderFps, 2),
            eta_seconds = Math.Round(etaSeconds, 1),
            preview_path = previewPath
        });

    public static void Completed(
        string outputPath,
        int totalFrames,
        double durationSeconds,
        int capturedSamples,
        double gameplayStartVideoMs = 0.0) =>
        Emit(new
        {
            type = "completed",
            output_path = outputPath,
            total_frames = totalFrames,
            duration_seconds = Math.Round(durationSeconds, 2),
            captured_samples = capturedSamples,
            gameplay_start_video_ms = Math.Round(gameplayStartVideoMs, 2)
        });

    public static void Error(string message, string? details = null) =>
        Emit(new { type = "error", message, details });
}
