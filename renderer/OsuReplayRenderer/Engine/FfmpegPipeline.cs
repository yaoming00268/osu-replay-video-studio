using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using OsuReplayRenderer.Models;

namespace OsuReplayRenderer.Engine;

public sealed class FfmpegPipeline : IDisposable
{
    private readonly RenderConfig config;
    private readonly string tempVideoPath;
    private readonly string tempAudioPath;
    private readonly string speedMode;
    private readonly string turboBackend;
    private readonly StringBuilder stderrLog = new();
    private Process? videoProcess;
    private Stream? videoStdin;
    private bool finishedVideo;

    // Async frame pipe for Turbo mode so OpenGL capture & FFmpeg pipe writes overlap
    private BlockingCollection<(byte[] Buffer, int Count)>? frameQueue;
    private ConcurrentBag<byte[]>? bufferPool;
    private Task? writerTask;
    private volatile Exception? writerException;

    public string TempAudioPath => tempAudioPath;

    public FfmpegPipeline(RenderConfig config)
    {
        this.config = config;
        speedMode = (config.RenderSpeedMode ?? "balanced").Trim().ToLowerInvariant();
        if (speedMode is not ("turbo" or "balanced" or "low"))
            speedMode = "balanced";
        turboBackend = (config.TurboBackend ?? "cpu_multi").Trim().ToLowerInvariant();
        if (turboBackend is not ("gpu" or "cpu_multi"))
            turboBackend = "cpu_multi";

        string? outDir = Path.GetDirectoryName(config.OutputPath);
        if (!string.IsNullOrEmpty(outDir))
            Directory.CreateDirectory(outDir);

        string tempDir = Path.Combine(
            Path.GetTempPath(),
            "OsuReplayRenderer",
            $"mux_p{Environment.ProcessId}_{Guid.NewGuid().ToString("N")[..8]}");
        Directory.CreateDirectory(tempDir);

        string ext = Path.GetExtension(config.OutputPath).ToLowerInvariant();
        string tempVidExt = ext switch
        {
            ".webm" => ".webm",
            ".mp4" => ".mp4",
            _ => ".mkv"
        };
        tempVideoPath = Path.Combine(tempDir, "video_only" + tempVidExt);
        tempAudioPath = Path.Combine(tempDir, "audio_mix.wav");
    }

    private static bool ProbeEncoderAvailable(string ffmpegPath, string encoder)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = ffmpegPath,
                Arguments = $"-hide_banner -loglevel error -f lavfi -i color=c=black:s=256x256:d=0.1 -frames:v 2 -c:v {encoder} -f null -",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            if (p == null)
                return false;
            if (!p.WaitForExit(4000))
            {
                try { p.Kill(true); } catch { }
                return false;
            }
            return p.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static bool IsHardwareEncoder(string codec) =>
        codec.EndsWith("_nvenc", StringComparison.OrdinalIgnoreCase) ||
        codec.EndsWith("_qsv", StringComparison.OrdinalIgnoreCase) ||
        codec.EndsWith("_amf", StringComparison.OrdinalIgnoreCase);

    private string ResolveCodecForSpeedMode(string ext, string requestedCodec, out string note)
    {
        note = string.Empty;
        string codec = string.IsNullOrWhiteSpace(requestedCodec) ? "libx264" : requestedCodec.Trim();

        if (ext == ".webm" && !IsWebmCompatibleCodec(codec))
        {
            IpcReporter.Status("encoder", $"WebM container does not support '{codec}'; automatically switching video codec to libvpx-vp9.");
            return "libvpx-vp9";
        }

        if (ext != ".webm" && turboBackend == "cpu_multi")
        {
            if (IsHardwareEncoder(codec))
            {
                string cpuCodec = codec.StartsWith("hevc_", StringComparison.OrdinalIgnoreCase) ? "libx265" : "libx264";
                note = $"已选择 CPU 编码后端，自动切换 {codec} -> {cpuCodec}";
                return cpuCodec;
            }
            return codec;
        }

        if (ext != ".webm" && turboBackend == "gpu")
        {
            if (IsHardwareEncoder(codec))
            {
                if (ProbeEncoderAvailable(config.FfmpegPath, codec))
                    return codec;
                string fallbackCpu = codec.StartsWith("hevc_", StringComparison.OrdinalIgnoreCase) ? "libx265" : "libx264";
                note = $"硬件编码器 {codec} 不可用，已自动回退到 CPU 多核 {fallbackCpu}";
                return fallbackCpu;
            }

            string[] candidates = codec.Equals("libx265", StringComparison.OrdinalIgnoreCase)
                ? new[] { "hevc_nvenc", "hevc_qsv", "hevc_amf" }
                : new[] { "h264_nvenc", "h264_qsv", "h264_amf" };

            foreach (string cand in candidates)
            {
                if (ProbeEncoderAvailable(config.FfmpegPath, cand))
                {
                    if (!cand.Equals(codec, StringComparison.OrdinalIgnoreCase))
                        note = $"GPU 编码后端自动启用 {cand}";
                    return cand;
                }
            }

            string cpuFallback = codec.Equals("libx265", StringComparison.OrdinalIgnoreCase) ? "libx265" : "libx264";
            note = $"未检测到可用 GPU 编码器，已自动回退到 CPU 多核 {cpuFallback}";
            return cpuFallback;
        }

        return codec;
    }

    public void StartVideoPass()
    {
        string ext = Path.GetExtension(config.OutputPath).ToLowerInvariant();
        string codec = ResolveCodecForSpeedMode(ext, config.VideoCodec, out string codecNote);
        if (!string.IsNullOrEmpty(codecNote))
            IpcReporter.Status("encoder", codecNote);

        string preset = string.IsNullOrWhiteSpace(config.EncoderPreset) ? "medium" : config.EncoderPreset.Trim();
        int crf = Math.Clamp(config.Crf, 0, 51);
        int lowThreads = Math.Clamp(Environment.ProcessorCount / 4, 1, 2);

        int explicitThreads = Math.Max(0, config.EncoderThreads);
        bool isX264 = codec.Equals("libx264", StringComparison.OrdinalIgnoreCase);
        // Cap automatic libx264 frame-threads at 16: x264 warns >16 frame-threads degrades VBV rate-control
        // stability and causes frame-size oscillations / micro-stutter on high-FPS (120fps) hardware decoders.
        int autoX264Threads = Math.Clamp(Environment.ProcessorCount, 4, 16);
        int? effectiveCodecThreads = speedMode switch
        {
            "low" => lowThreads,
            _ when explicitThreads > 0 => explicitThreads,
            _ when isX264 => autoX264Threads,
            _ => null
        };

        string threadArgs = speedMode switch
        {
            "low" => $"-threads {lowThreads} -filter_threads 1",
            _ when explicitThreads > 0 => $"-threads {explicitThreads} -filter_threads {Math.Clamp(explicitThreads, 1, 4)}",
            _ when isX264 => $"-threads {autoX264Threads} -filter_threads 4",
            "turbo" => "-threads 0 -filter_threads 4",
            _ => string.Empty
        };

        if (speedMode == "turbo" &&
            (isX264 || codec.Equals("libx265", StringComparison.OrdinalIgnoreCase)) &&
            preset.ToLowerInvariant() is "medium" or "slow" or "slower" or "veryslow")
        {
            preset = "fast";
        }

        string qualityArgs = codec.ToLowerInvariant() switch
        {
            "h264_nvenc" or "hevc_nvenc" when speedMode == "turbo" => $"-preset p4 -tune hq -rc vbr -cq {crf} -b:v 0 -forced-idr 1",
            "h264_nvenc" or "hevc_nvenc" => $"-preset p5 -cq {crf} -b:v 0 -forced-idr 1",
            "h264_qsv" or "hevc_qsv" => $"-preset {(speedMode == "turbo" ? "veryfast" : preset)} -global_quality {crf}",
            "h264_amf" or "hevc_amf" => $"-quality {(speedMode == "turbo" ? "speed" : "balanced")} -qp_i {crf} -qp_p {crf}",
            "libvpx-vp9" when speedMode == "turbo" => $"-crf {crf} -b:v 0 -deadline good -row-mt 1 -cpu-used 5",
            "libvpx-vp9" when speedMode == "low" => $"-crf {crf} -b:v 0 -deadline good -row-mt 0 -cpu-used 2",
            "libvpx-vp9" => $"-crf {crf} -b:v 0 -deadline good -cpu-used 4",
            _ => $"-preset {preset} -crf {crf}"
        };

        string tempExt = Path.GetExtension(tempVideoPath).ToLowerInvariant();
        string stabilityArgs = BuildVideoStabilityArgs(codec, config.Width, config.Height, config.Fps, effectiveCodecThreads, tempExt, crf);

        string args =
            $"-y -hide_banner -loglevel warning " +
            $"{threadArgs} " +
            $"-f rawvideo -pix_fmt rgba -s {config.Width}x{config.Height} -r {config.Fps} -i pipe:0 " +
            $"-an -vf \"scale=out_color_matrix=bt709:out_range=tv,format=yuv420p\" " +
            $"-c:v {codec} {qualityArgs} {stabilityArgs} -pix_fmt yuv420p \"{tempVideoPath}\"";

        var psi = new ProcessStartInfo
        {
            FileName = config.FfmpegPath,
            Arguments = args,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };

        videoProcess = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start ffmpeg video encoding process.");
        if (speedMode == "low")
        {
            try { videoProcess.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
        }

        videoProcess.ErrorDataReceived += (_, e) =>
        {
            if (e.Data != null)
            {
                lock (stderrLog) stderrLog.AppendLine(e.Data);
            }
        };
        videoProcess.BeginErrorReadLine();
        videoStdin = videoProcess.StandardInput.BaseStream;

        if (speedMode is "turbo" or "balanced")
        {
            // 16-frame queue smooths out OpenGL readback <-> NVENC/x264 pipe bursts at 120fps.
            frameQueue = new BlockingCollection<(byte[] Buffer, int Count)>(boundedCapacity: 16);
            bufferPool = new ConcurrentBag<byte[]>();
            var stdinRef = videoStdin;
            var queueRef = frameQueue;
            var poolRef = bufferPool;
            writerTask = Task.Run(() =>
            {
                try
                {
                    foreach (var item in queueRef.GetConsumingEnumerable())
                    {
                        stdinRef.Write(item.Buffer, 0, item.Count);
                        poolRef.Add(item.Buffer);
                    }
                }
                catch (Exception ex)
                {
                    writerException = ex;
                }
            });
        }

        string threadInfo = speedMode switch
        {
            "turbo" => turboBackend == "gpu"
                ? "GPU硬件加速+异步管道"
                : (explicitThreads > 0
                    ? $"CPU多线程(限{explicitThreads}线程)+异步管道"
                    : $"CPU多线程({(isX264 ? $"自动限{autoX264Threads}线程" : "全核")})+异步管道"),
            "low" => $"低占用(BelowNormal, 限{lowThreads}线程, 帧间隔{Math.Clamp(config.LowModeFrameDelayMs, 0, 100)}ms)",
            _ => isX264 ? $"均衡默认(限{effectiveCodecThreads ?? autoX264Threads}线程+异步管道)" : "均衡默认+异步管道"
        };
        IpcReporter.Status("encoder", $"Speed mode: {speedMode} | encoder={codec} | {threadInfo}");
    }

    public void WriteFrameRgba(byte[] rgbaBytes, int count)
    {
        if (videoStdin == null)
            throw new InvalidOperationException("FFmpeg video pass was not started.");

        if (writerException != null)
            ThrowWithFfmpegStderr(writerException);

        if (frameQueue != null && bufferPool != null)
        {
            if (!bufferPool.TryTake(out var buf) || buf.Length < count)
                buf = new byte[count];
            Buffer.BlockCopy(rgbaBytes, 0, buf, 0, count);
            try
            {
                frameQueue.Add((buf, count));
            }
            catch (Exception ex)
            {
                ThrowWithFfmpegStderr(writerException ?? ex);
            }
            if (writerException != null)
                ThrowWithFfmpegStderr(writerException);
            return;
        }

        try
        {
            videoStdin.Write(rgbaBytes, 0, count);
        }
        catch (IOException ex)
        {
            ThrowWithFfmpegStderr(ex);
        }
    }

    private void ThrowWithFfmpegStderr(Exception ex)
    {
        try { videoProcess?.WaitForExit(1000); } catch { }
        string errDetails;
        lock (stderrLog) errDetails = stderrLog.ToString().Trim();
        if (!string.IsNullOrEmpty(errDetails))
            throw new InvalidOperationException($"FFmpeg video encoder terminated unexpectedly:\n{errDetails}", ex);
        throw new InvalidOperationException($"FFmpeg video encoder write failed: {ex.Message}", ex);
    }

    internal static string BuildVideoStabilityArgs(
        string codec,
        int width,
        int height,
        int fps,
        int? encoderThreads = null,
        string outputExt = ".mp4",
        int? crf = null)
    {
        int safeFps = Math.Clamp(fps, 1, 240);
        // Use a 1-second closed GOP at >= 90fps (e.g. 120 frames @ 120fps) for fast seek/recovery and
        // lower keyframe decode bursts; keep 2-second GOP at <= 60fps.
        int gop = safeFps >= 90 ? Math.Clamp(safeFps, 60, 120) : Math.Clamp(safeFps * 2, 60, 240);
        string colorArgs = "-colorspace bt709 -color_primaries bt709 -color_trc bt709 -color_range tv";
        string timescaleArgs = outputExt is ".mp4" or ".mov" ? $" -video_track_timescale {safeFps * 1000}" : string.Empty;
        string cfrArgs = $"-fps_mode cfr -g {gop} {colorArgs}{timescaleArgs}";

        // 1.5-second VBV window (e.g. 50M maxrate / 75M bufsize at 1080p120): generous enough to prevent
        // sudden VBV bitrate/quality drops on dense Kiai + Tosu bursts, yet tight enough to prevent
        // multi-second decoder-choking spikes inside the 8.33ms @ 120fps decode budget.
        double pixelRateScale = (Math.Max(360, width) * (double)Math.Max(360, height) * safeFps) / (1920.0 * 1080.0 * 60.0);
        int maxRateMbps = Math.Clamp((int)Math.Ceiling(18.0 + pixelRateScale * 16.0), 25, 100);
        int bufSizeMbps = (int)Math.Ceiling(maxRateMbps * 1.5);

        // At high frame rates (>= 90fps, e.g. 120fps), disable B-frame reordering (-bf 0) so every frame
        // decodes strictly in monotonic display order (PTS == DTS), preventing hardware DPB micro-stutter.
        string bFrameArgs = safeFps >= 90 ? " -bf 0" : string.Empty;

        string lower = codec.ToLowerInvariant();
        if (lower == "libx264")
        {
            int x264Threads = encoderThreads is > 0
                ? encoderThreads.Value
                : Math.Clamp(Environment.ProcessorCount, 4, 16);
            int lookaheadThreads = Math.Clamp(x264Threads / 4, 1, 4);
            int refFrames = safeFps >= 90 ? 2 : 3;
            int minKeyInt = Math.Max(1, gop / 2);
            // Scale rc-lookahead with FPS (60 frames = 0.5s @ 120fps instead of default 30 = 0.25s) so VBV
            // anticipates dense bursts early without sudden bitrate/QP cliff-drops.
            int rcLookahead = Math.Clamp(safeFps / 2, 40, 60);
            int vbvMaxKbps = maxRateMbps * 1000;
            int vbvBufKbps = bufSizeMbps * 1000;
            string crfMaxPart = crf is > 0 ? $":crf-max={Math.Min(crf.Value + 6, 30)}" : string.Empty;
            // force-cfr=1 sets VUI fixed_frame_rate_flag=1; nal-hrd=vbr embeds HRD timing; open-gop=0 enforces closed GOPs;
            // qcomp=0.65 & ipratio=1.30 smooth complexity transitions & reduce 1s keyframe bitrate pulses.
            string x264Params =
                $"threads={x264Threads}:lookahead_threads={lookaheadThreads}:rc-lookahead={rcLookahead}:" +
                $"force-cfr=1:nal-hrd=vbr:open-gop=0:keyint={gop}:min-keyint={minKeyInt}:ref={refFrames}:" +
                $"qcomp=0.65:ipratio=1.30:vbv-maxrate={vbvMaxKbps}:vbv-bufsize={vbvBufKbps}{crfMaxPart}:" +
                "colorprim=bt709:transfer=bt709:colormatrix=bt709";
            return $"{cfrArgs}{bFrameArgs} -maxrate {maxRateMbps}M -bufsize {bufSizeMbps}M -x264-params {x264Params}";
        }

        if (lower == "libx265")
        {
            int vbvMaxKbps = maxRateMbps * 1000;
            int vbvBufKbps = bufSizeMbps * 1000;
            string x265Params =
                $"open-gop=0:repeat-headers=1:keyint={gop}:min-keyint={Math.Max(1, gop / 2)}:" +
                $"vbv-maxrate={vbvMaxKbps}:vbv-bufsize={vbvBufKbps}:colorprim=bt709:transfer=bt709:colormatrix=bt709";
            return $"{cfrArgs}{bFrameArgs} -maxrate {maxRateMbps}M -bufsize {bufSizeMbps}M -x265-params {x265Params}";
        }

        if (lower is "h264_nvenc" or "hevc_nvenc" or "h264_qsv" or "hevc_qsv" or "h264_amf" or "hevc_amf")
        {
            return $"{cfrArgs}{bFrameArgs} -maxrate {maxRateMbps}M -bufsize {bufSizeMbps}M";
        }

        return cfrArgs;
    }

    private static bool IsWebmCompatibleCodec(string codec) =>
        codec.Equals("libvpx", StringComparison.OrdinalIgnoreCase) ||
        codec.Equals("libvpx-vp9", StringComparison.OrdinalIgnoreCase) ||
        codec.Equals("libaom-av1", StringComparison.OrdinalIgnoreCase) ||
        codec.Equals("libsvtav1", StringComparison.OrdinalIgnoreCase);

    public void FinishVideoAndMux(OfflineAudioEngine audioEngine, int totalFrames)
    {
        if (finishedVideo)
            return;
        finishedVideo = true;

        if (frameQueue != null)
        {
            try { frameQueue.CompleteAdding(); } catch { }
            try { writerTask?.Wait(); } catch { }
            if (writerException != null)
                ThrowWithFfmpegStderr(writerException);
        }

        try
        {
            videoStdin?.Flush();
            videoStdin?.Close();
        }
        catch { }

        if (videoProcess != null)
        {
            videoProcess.WaitForExit();
            if (videoProcess.ExitCode != 0)
            {
                throw new InvalidOperationException($"FFmpeg video pass exited with code {videoProcess.ExitCode}:\n{stderrLog}");
            }
        }

        string ext = Path.GetExtension(config.OutputPath).ToLowerInvariant();
        string audioQuality = (config.AudioBitrate ?? "320k").Trim().ToLowerInvariant();
        string extraArgs = ext == ".mp4" || ext == ".mov" ? "-movflags +faststart" : string.Empty;
        string tempDir = Path.GetDirectoryName(tempAudioPath) ?? Path.GetTempPath();

        string audioInputArgs;
        string audioCodecArgs;
        string audioSummary;
        string streamCopyReason = string.Empty;

        if (audioQuality == "original" &&
            audioEngine.TryPrepareOriginalAudioStreamCopy(tempDir, ext, out string? rawAudioPath, out double startOffsetSec, out streamCopyReason) &&
            !string.IsNullOrEmpty(rawAudioPath))
        {
            string offsetStr = startOffsetSec.ToString("F6", CultureInfo.InvariantCulture);
            audioInputArgs = $"-itsoffset {offsetStr} -i \"{rawAudioPath}\"";
            audioCodecArgs = "-c:a copy";
            audioSummary = streamCopyReason;
        }
        else
        {
            if (audioQuality == "original")
                IpcReporter.Status("audio", streamCopyReason);

            IpcReporter.Status("audio_mix", "Mixing deterministic 24-bit beatmap music & keysounds...");
            double durationSec = totalFrames / (double)Math.Max(1, config.Fps);
            audioEngine.MixToWav(tempAudioPath, durationSec);

            audioInputArgs = $"-i \"{tempAudioPath}\"";
            if (ext == ".webm")
            {
                string opusRate = audioQuality is "192k" or "256k" ? audioQuality : "256k";
                if (audioQuality is "original" or "flac" or "pcm" or "512k" or "320k")
                    IpcReporter.Status("audio", $"WebM 容器最高支持 libopus 256k，已自动调整为 Opus {opusRate}");
                audioCodecArgs = $"-c:a libopus -b:a {opusRate}";
                audioSummary = $"Opus {opusRate}";
            }
            else if (audioQuality is "original" or "flac")
            {
                audioCodecArgs = "-c:a flac -compression_level 5";
                audioSummary = "24-bit 无损 FLAC";
            }
            else if (audioQuality == "pcm")
            {
                if (ext == ".mkv")
                {
                    audioCodecArgs = "-c:a pcm_s24le";
                    audioSummary = "24-bit 无损 PCM";
                }
                else
                {
                    audioCodecArgs = "-c:a alac";
                    audioSummary = "24-bit 无损 ALAC";
                }
            }
            else
            {
                string aacRate = string.IsNullOrWhiteSpace(audioQuality) ? "320k" : audioQuality;
                audioCodecArgs = $"-c:a aac -b:a {aacRate}";
                audioSummary = $"AAC {aacRate}";
            }
        }

        IpcReporter.Status("muxing", $"Muxing video and audio ({audioSummary}) into final output...");

        int safeMuxFps = Math.Clamp(config.Fps, 1, 240);
        string muxTimescale = ext is ".mp4" or ".mov" ? $"-video_track_timescale {safeMuxFps * 1000} " : string.Empty;
        string muxArgs =
            $"-y -hide_banner -loglevel warning " +
            $"-i \"{tempVideoPath}\" {audioInputArgs} " +
            $"-map 0:v:0 -map 1:a:0 -c:v copy {muxTimescale}{audioCodecArgs} -max_interleave_delta 0 -shortest {extraArgs} \"{config.OutputPath}\"";

        var muxErr = new StringBuilder();
        var psi = new ProcessStartInfo
        {
            FileName = config.FfmpegPath,
            Arguments = muxArgs,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };

        using var muxProc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start ffmpeg mux process.");
        if (speedMode == "low")
        {
            try { muxProc.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
        }
        muxProc.ErrorDataReceived += (_, e) =>
        {
            if (e.Data != null)
            {
                lock (muxErr) muxErr.AppendLine(e.Data);
            }
        };
        muxProc.BeginErrorReadLine();
        muxProc.WaitForExit();

        if (muxProc.ExitCode != 0)
            throw new InvalidOperationException($"FFmpeg mux failed with code {muxProc.ExitCode}:\n{muxErr}");
    }

    public void Dispose()
    {
        try
        {
            if (frameQueue != null)
            {
                try { frameQueue.CompleteAdding(); } catch { }
                while (frameQueue.TryTake(out _)) { }
                try { writerTask?.Wait(1000); } catch { }
                frameQueue.Dispose();
            }
        }
        catch { }

        try
        {
            if (!finishedVideo)
            {
                try { videoStdin?.Close(); } catch { }
                try { if (videoProcess != null && !videoProcess.HasExited) videoProcess.Kill(true); } catch { }
            }
            videoProcess?.Dispose();
        }
        catch { }

        try
        {
            string? tempDir = Path.GetDirectoryName(tempVideoPath);
            if (!string.IsNullOrEmpty(tempDir) && Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
        catch { }
    }
}
