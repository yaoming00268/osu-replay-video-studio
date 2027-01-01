using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using OsuReplayRenderer.Models;

namespace OsuReplayRenderer.Engine;

/// <summary>
/// Orchestrates deterministic N-slot (2..8) Multi-Screen Comparison rendering with completely independent
/// skins, client sources, mania scroll speeds, background dims, audio settings, and tosu overlays per slot,
/// adaptive parallel execution, exact gameplay-start sync, and dynamic FFmpeg -filter_complex_script compositing.
/// </summary>
public static class CompareRenderOrchestrator
{
    private const int MinSlots = 2;
    private const int MaxSlots = 8;

    private sealed class SlotRenderResult
    {
        public int SlotIndex { get; set; }
        public bool Success { get; set; }
        public string OutputPath { get; set; } = string.Empty;
        public int TotalFrames { get; set; }
        public double DurationSeconds { get; set; }
        public double GameplayStartVideoMs { get; set; }
        public string? ErrorMessage { get; set; }
    }

    public static int Execute(CompareRenderConfig cfg, string? osuLazerBinDir)
    {
        var rawSlots = cfg.ResolveEffectiveSlots();
        if (rawSlots.Count < MinSlots || rawSlots.Count > MaxSlots)
        {
            IpcReporter.Error($"Compare mode requires {MinSlots}..{MaxSlots} slots (received {rawSlots.Count}).");
            return 2;
        }

        for (int i = 0; i < rawSlots.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(rawSlots[i].ReplayPath) || !File.Exists(rawSlots[i].ReplayPath))
            {
                IpcReporter.Error($"对比槽位 #{i + 1} 回放文件不存在: {rawSlots[i].ReplayPath}");
                return 2;
            }
        }

        if (string.IsNullOrWhiteSpace(cfg.OutputPath))
        {
            IpcReporter.Error("Compare output path must be specified.");
            return 2;
        }

        var (outW, outH) = ResolutionBounds.NormalizeOutputSize(cfg.Width, cfg.Height);
        int fps = Math.Clamp(cfg.Fps, 24, 240);
        string layout = (cfg.Layout ?? "auto_grid").Trim().ToLowerInvariant();
        string cellFitMode = (cfg.CellFitMode ?? "fill").Trim().ToLowerInvariant();
        string audioSource = (cfg.AudioSource ?? "slot_0").Trim().ToLowerInvariant();
        int slotCount = rawSlots.Count;

        var rects = ComputeLayoutRects(layout, cellFitMode, slotCount, outW, outH);

        int maxParallel = cfg.MaxParallel > 0
            ? cfg.MaxParallel
            : (cfg.RenderParallel ? 2 : 0);
        int effectiveParallel = ResolveEffectiveParallelism(maxParallel, slotCount);

        string tempDir = Path.Combine(
            Path.GetTempPath(),
            "OsuReplayRenderer",
            $"compare_p{Environment.ProcessId}_{Guid.NewGuid().ToString("N")[..8]}");
        Directory.CreateDirectory(tempDir);

        string filterScriptPath = Path.Combine(tempDir, "filter_complex.txt");

        try
        {
            string selfExe = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot locate OsuReplayRenderer executable.");
            var slotConfigs = new List<RenderConfig>(slotCount);
            var slotCfgPaths = new List<string>(slotCount);
            var slotOutputs = new List<string>(slotCount);

            for (int i = 0; i < slotCount; i++)
            {
                var r = rects[i];
                var sc = CloneConfig(rawSlots[i]);
                sc.Width = r.RenderW;
                sc.Height = r.RenderH;
                sc.Fps = fps;
                string outFile = Path.Combine(tempDir, $"slot_{i}.mkv");
                string cfgFile = Path.Combine(tempDir, $"slot_{i}_cfg.json");
                sc.OutputPath = outFile;
                sc.FfmpegPath = cfg.FfmpegPath;
                sc.VideoCodec = "libx264";
                sc.Crf = Math.Min(cfg.Crf, 16);
                sc.EncoderPreset = "veryfast";
                sc.AudioBitrate = "flac";
                sc.OsuLazerBinDir ??= osuLazerBinDir;
                if (i == 0 && string.IsNullOrWhiteSpace(sc.ComparisonLabel) && !string.IsNullOrWhiteSpace(cfg.LeftLabel))
                    sc.ComparisonLabel = cfg.LeftLabel;
                if (i == 1 && slotCount == 2 && string.IsNullOrWhiteSpace(sc.ComparisonLabel) && !string.IsNullOrWhiteSpace(cfg.RightLabel))
                    sc.ComparisonLabel = cfg.RightLabel;

                // Keep concurrent children lightweight when running in parallel
                if (effectiveParallel > 1 && sc.EncoderThreads <= 0)
                    sc.EncoderThreads = Math.Max(1, Environment.ProcessorCount / Math.Max(2, effectiveParallel * 2));

                sc.PreviewOutputPath = i == 0 ? cfg.PreviewOutputPath : null;
                sc.PreviewEveryNFrames = 30;

                File.WriteAllText(cfgFile, JsonSerializer.Serialize(sc, new JsonSerializerOptions { WriteIndented = true }));
                slotConfigs.Add(sc);
                slotCfgPaths.Add(cfgFile);
                slotOutputs.Add(outFile);
            }

            IpcReporter.Status(
                "compare",
                $"准备渲染 {slotCount} 路同屏对比 ({layout}, {outW}x{outH}@{fps}fps, 并发上限={effectiveParallel})...");

            var slotFractions = new double[slotCount];
            object progLock = new();

            void ReportSlotProgress(int idx, int frame, int est, double videoMs, double rfps, string? prev)
            {
                lock (progLock)
                {
                    slotFractions[idx] = Math.Clamp(frame / (double)Math.Max(1, est), 0.0, 1.0);
                    double sum = 0;
                    for (int k = 0; k < slotCount; k++) sum += slotFractions[k];
                    double combined = (sum / slotCount) * 0.88;
                    IpcReporter.Progress("playing", (int)(combined * 1000), 1000, videoMs, rfps, 0, prev);
                }
            }

            var results = new SlotRenderResult[slotCount];
            using var sem = new SemaphoreSlim(effectiveParallel, effectiveParallel);
            var tasks = new List<Task>(slotCount);

            for (int i = 0; i < slotCount; i++)
            {
                int slotIdx = i;
                string cfgPath = slotCfgPaths[slotIdx];
                string tag = $"#{slotIdx + 1}";
                tasks.Add(Task.Run(async () =>
                {
                    await sem.WaitAsync();
                    try
                    {
                        IpcReporter.Status("compare", $"正在渲染槽位 {tag} ({rects[slotIdx].RenderW}x{rects[slotIdx].RenderH})...");
                        results[slotIdx] = RunChildRender(
                            selfExe,
                            cfgPath,
                            osuLazerBinDir,
                            slotIdx,
                            tag,
                            (fr, est, vms, rfps, prev) => ReportSlotProgress(slotIdx, fr, est, vms, rfps, prev));
                    }
                    finally
                    {
                        sem.Release();
                    }
                }));
            }

            Task.WaitAll(tasks.ToArray());

            for (int i = 0; i < slotCount; i++)
            {
                if (!results[i].Success)
                {
                    IpcReporter.Error($"对比槽位 #{i + 1} 渲染失败: {results[i].ErrorMessage}");
                    return 1;
                }
            }

            IpcReporter.Status("muxing", $"正在合成 {slotCount} 路同屏对比视频 ({layout}, {outW}x{outH} @ {fps}fps)...");
            IpcReporter.Progress("muxing", 920, 1000, 0, 0, 2.0, null);

            CompositeMultiSlot(cfg, results, rects, outW, outH, fps, layout, audioSource, filterScriptPath);

            int maxFrames = results.Max(r => r.TotalFrames);
            double durationSec = maxFrames / (double)Math.Max(1, fps);
            IpcReporter.Completed(cfg.OutputPath, maxFrames, durationSec, 0);
            return 0;
        }
        catch (Exception ex)
        {
            IpcReporter.Error($"同屏对比渲染失败: {ex.Message}", ex.ToString());
            return 1;
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
            catch { }
        }
    }

    public static int ResolveEffectiveParallelism(int maxParallel, int slotCount)
    {
        if (maxParallel == 1)
            return 1;
        if (maxParallel >= 2)
            return Math.Clamp(Math.Min(maxParallel, slotCount), 1, 4);

        // Adaptive hardware sizing: ~6 GB RAM and ~4 logical cores per concurrent osu!lazer renderer
        double totalRamGb = 8.0;
        try
        {
            long bytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
            if (bytes > 0)
                totalRamGb = bytes / (1024.0 * 1024.0 * 1024.0);
        }
        catch { }

        int cpuBudget = Math.Max(1, Environment.ProcessorCount / 4);
        int ramBudget = totalRamGb >= 24.0 ? 3 : (totalRamGb >= 11.0 ? 2 : 1);
        return Math.Clamp(Math.Min(slotCount, Math.Min(cpuBudget, ramBudget)), 1, 3);
    }

    public static List<SlotLayoutRect> ComputeLayoutRects(
        string layout,
        string cellFitMode,
        int count,
        int outW,
        int outH)
    {
        count = Math.Clamp(count, MinSlots, MaxSlots);
        layout = (layout ?? "auto_grid").Trim().ToLowerInvariant();
        bool keep169 = string.Equals(cellFitMode, "keep_16_9", StringComparison.OrdinalIgnoreCase)
            || layout == "side_by_side_16_9";

        var rawCells = layout switch
        {
            "horizontal_strip" or "side_by_side_fill" or "side_by_side_16_9" => BuildGridCells(1, count, count, outW, outH),
            "vertical_strip" or "top_bottom" => BuildGridCells(count, 1, count, outW, outH),
            "grid_2x2" => BuildGridCells(2, 2, count, outW, outH),
            "grid_3x2" => BuildGridCells(2, 3, count, outW, outH),
            "grid_4x2" => BuildGridCells(2, 4, count, outW, outH),
            "grid_2x4" => BuildGridCells(4, 2, count, outW, outH),
            "featured_left" => BuildFeaturedLeftCells(count, outW, outH),
            "featured_top" => BuildFeaturedTopCells(count, outW, outH),
            "pip_bottom_right" => BuildPipBottomRightCells(count, outW, outH),
            _ => BuildAutoGridCells(count, outW, outH)
        };

        var rects = new List<SlotLayoutRect>(count);
        for (int i = 0; i < count; i++)
        {
            var (x, y, w, h) = ClampCellToCanvas(rawCells[i], outW, outH);
            int rw = w;
            int rh = h;
            if (keep169)
            {
                (rw, rh) = ResolutionBounds.ComputeAspectFitEven(w, h, 16.0 / 9.0, Math.Min(ResolutionBounds.MinCellDimension, Math.Min(w, h)));
            }
            rects.Add(new SlotLayoutRect(i, x, y, w, h, Math.Max(2, rw & ~1), Math.Max(2, rh & ~1)));
        }
        return rects;
    }

    private static List<(int X, int Y, int W, int H)> BuildAutoGridCells(int count, int outW, int outH)
    {
        bool portrait = outH > outW;
        var (rows, cols) = count switch
        {
            2 => portrait ? (2, 1) : (1, 2),
            3 => portrait ? (3, 1) : (1, 3),
            4 => (2, 2),
            5 or 6 => portrait ? (3, 2) : (2, 3),
            _ => portrait ? (4, 2) : (2, 4)
        };
        return BuildGridCells(rows, cols, count, outW, outH);
    }

    private static List<(int X, int Y, int W, int H)> BuildGridCells(int rows, int cols, int count, int outW, int outH)
    {
        // If count exceeds rows*cols, expand columns cleanly
        while (rows * cols < count)
        {
            if (outW >= outH) cols++; else rows++;
        }

        var cells = new List<(int X, int Y, int W, int H)>(count);
        int[] rowHeights = DistributeEven(outH, rows);
        int[] rowYs = PrefixSums(rowHeights);

        int idx = 0;
        for (int r = 0; r < rows && idx < count; r++)
        {
            int remaining = count - idx;
            int itemsInRow = Math.Min(cols, remaining);
            int[] colWidths = DistributeEven(outW, itemsInRow);
            int[] colXs = PrefixSums(colWidths);
            for (int c = 0; c < itemsInRow; c++)
            {
                cells.Add((colXs[c], rowYs[r], colWidths[c], rowHeights[r]));
                idx++;
            }
        }
        return cells;
    }

    private static List<(int X, int Y, int W, int H)> BuildFeaturedLeftCells(int count, int outW, int outH)
    {
        var cells = new List<(int X, int Y, int W, int H)>(count);
        int mainW = Math.Max(ResolutionBounds.MinCellDimension, ((int)(outW * 0.65)) & ~1);
        int sideW = Math.Max(ResolutionBounds.MinCellDimension, (outW - mainW) & ~1);
        cells.Add((0, 0, mainW, outH));

        int sideCount = count - 1;
        int[] hs = DistributeEven(outH, sideCount);
        int[] ys = PrefixSums(hs);
        for (int i = 0; i < sideCount; i++)
            cells.Add((mainW, ys[i], sideW, hs[i]));
        return cells;
    }

    private static List<(int X, int Y, int W, int H)> BuildFeaturedTopCells(int count, int outW, int outH)
    {
        var cells = new List<(int X, int Y, int W, int H)>(count);
        int mainH = Math.Max(ResolutionBounds.MinCellDimension, ((int)(outH * 0.64)) & ~1);
        int bottomH = Math.Max(ResolutionBounds.MinCellDimension, (outH - mainH) & ~1);
        cells.Add((0, 0, outW, mainH));

        int bottomCount = count - 1;
        int[] ws = DistributeEven(outW, bottomCount);
        int[] xs = PrefixSums(ws);
        for (int i = 0; i < bottomCount; i++)
            cells.Add((xs[i], mainH, ws[i], bottomH));
        return cells;
    }

    private static List<(int X, int Y, int W, int H)> BuildPipBottomRightCells(int count, int outW, int outH)
    {
        var cells = new List<(int X, int Y, int W, int H)>(count);
        cells.Add((0, 0, outW, outH));

        int pipCount = count - 1;
        int margin = Math.Max(12, Math.Min(outW, outH) / 48) & ~1;
        int pipW = Math.Max(ResolutionBounds.MinCellDimension, ((int)(outW * (pipCount == 1 ? 0.36 : 0.28))) & ~1);
        int pipH = Math.Max(ResolutionBounds.MinCellDimension, ((int)(outH * (pipCount == 1 ? 0.36 : 0.26))) & ~1);

        int maxStackH = Math.Max(pipH, outH - margin * 2);
        if (pipCount > 1 && pipH * pipCount + margin * (pipCount - 1) > maxStackH)
        {
            pipH = Math.Max(ResolutionBounds.MinCellDimension, ((maxStackH - margin * (pipCount - 1)) / pipCount) & ~1);
        }

        int x = Math.Max(0, (outW - pipW - margin) & ~1);
        for (int i = 0; i < pipCount; i++)
        {
            int y = Math.Max(0, (outH - margin - pipH - i * (pipH + margin)) & ~1);
            cells.Add((x, y, pipW, pipH));
        }
        return cells;
    }

    private static (int X, int Y, int W, int H) ClampCellToCanvas((int X, int Y, int W, int H) cell, int outW, int outH)
    {
        int x = Math.Clamp(cell.X & ~1, 0, Math.Max(0, outW - 2));
        int y = Math.Clamp(cell.Y & ~1, 0, Math.Max(0, outH - 2));
        int w = Math.Clamp(cell.W & ~1, 2, outW - x);
        int h = Math.Clamp(cell.H & ~1, 2, outH - y);
        return (x, y, w, h);
    }

    private static int[] DistributeEven(int total, int parts)
    {
        var arr = new int[parts];
        int evenTotal = total & ~1;
        int baseVal = (evenTotal / parts) & ~1;
        int remainder = evenTotal - baseVal * parts;
        for (int i = 0; i < parts; i++)
        {
            int add = remainder >= 2 ? 2 : 0;
            arr[i] = Math.Max(2, baseVal + add);
            remainder -= add;
        }
        return arr;
    }

    private static int[] PrefixSums(int[] sizes)
    {
        var pos = new int[sizes.Length];
        int acc = 0;
        for (int i = 0; i < sizes.Length; i++)
        {
            pos[i] = acc;
            acc += sizes[i];
        }
        return pos;
    }

    private static SlotRenderResult RunChildRender(
        string exePath,
        string configPath,
        string? osuLazerBinDir,
        int slotIndex,
        string label,
        Action<int, int, double, double, string?> onProgress)
    {
        var res = new SlotRenderResult { SlotIndex = slotIndex };
        var args = new StringBuilder($"render --config \"{configPath}\"");
        if (!string.IsNullOrWhiteSpace(osuLazerBinDir))
            args.Append($" --osu-lazer-bin \"{osuLazerBinDir}\"");

        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            Arguments = args.ToString(),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start child render {label}");
        var stderrBuf = new StringBuilder();
        proc.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (stderrBuf) stderrBuf.AppendLine(e.Data); };
        proc.BeginErrorReadLine();

        while (proc.StandardOutput.ReadLine() is string line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                string? type = root.TryGetProperty("type", out var tp) ? tp.GetString() : null;
                switch (type)
                {
                    case "progress":
                        int frame = root.TryGetProperty("frame", out var f) ? f.GetInt32() : 0;
                        int est = root.TryGetProperty("estimated_total_frames", out var e) ? e.GetInt32() : 1;
                        double vms = root.TryGetProperty("video_time_ms", out var v) ? v.GetDouble() : 0;
                        double rfps = root.TryGetProperty("render_fps", out var rf) ? rf.GetDouble() : 0;
                        string? prev = root.TryGetProperty("preview_path", out var pv) && pv.ValueKind == JsonValueKind.String ? pv.GetString() : null;
                        onProgress(frame, est, vms, rfps, prev);
                        break;

                    case "completed":
                        res.Success = true;
                        res.OutputPath = root.TryGetProperty("output_path", out var op) ? op.GetString() ?? string.Empty : string.Empty;
                        res.TotalFrames = root.TryGetProperty("total_frames", out var tf) ? tf.GetInt32() : 0;
                        res.DurationSeconds = root.TryGetProperty("duration_seconds", out var ds) ? ds.GetDouble() : 0;
                        res.GameplayStartVideoMs = root.TryGetProperty("gameplay_start_video_ms", out var gs) ? gs.GetDouble() : 0;
                        break;

                    case "error":
                        res.ErrorMessage = root.TryGetProperty("message", out var msg) ? msg.GetString() : "Unknown child render error";
                        break;
                }
            }
            catch { }
        }

        proc.WaitForExit();
        if (!res.Success && string.IsNullOrEmpty(res.ErrorMessage))
        {
            string err;
            lock (stderrBuf) err = stderrBuf.ToString().Trim();
            res.ErrorMessage = $"Child render {label} exited with code {proc.ExitCode}: {err}";
        }
        return res;
    }

    private static void CompositeMultiSlot(
        CompareRenderConfig cfg,
        SlotRenderResult[] results,
        List<SlotLayoutRect> rects,
        int outW,
        int outH,
        int fps,
        string layout,
        string audioSource,
        string filterScriptPath)
    {
        string? outDir = Path.GetDirectoryName(cfg.OutputPath);
        if (!string.IsNullOrEmpty(outDir))
            Directory.CreateDirectory(outDir);

        int n = results.Length;
        double minStartMs = results.Min(r => r.GameplayStartVideoMs);
        // Snap per-slot trim offsets to exact integer frame boundaries so overlay never duplicates/drops frames.
        int[] trimFrames = results
            .Select(r => Math.Max(0, (int)Math.Round(((r.GameplayStartVideoMs - minStartMs) / 1000.0) * fps)))
            .ToArray();
        double[] trimSecs = trimFrames.Select(f => f / (double)fps).ToArray();
        double maxDurationSec = results
            .Select((r, i) => Math.Max(0.5, r.DurationSeconds - trimSecs[i]))
            .Max();
        string durStr = maxDurationSec.ToString("F4", CultureInfo.InvariantCulture);

        var fc = new StringBuilder();
        fc.Append($"color=c=#0d101a:s={outW}x{outH}:r={fps}:d={durStr}[base0];\n");

        for (int i = 0; i < n; i++)
        {
            var r = rects[i];
            fc.Append($"[{i}:v]trim=start_frame={trimFrames[i]},setpts=PTS-STARTPTS,fps={fps},scale={r.RenderW}:{r.RenderH}[v{i}];\n");
        }

        string currentLabel = "base0";
        for (int i = 0; i < n; i++)
        {
            var r = rects[i];
            string nextLabel = $"ov{i}";
            fc.Append($"[{currentLabel}][v{i}]overlay=x={r.OverlayX}:y={r.OverlayY}:eof_action=repeat[{nextLabel}];\n");
            currentLabel = nextLabel;
        }

        if (cfg.ShowDivider)
        {
            var divFilters = new List<string>();
            if (layout == "pip_bottom_right")
            {
                for (int i = 1; i < n; i++)
                {
                    var r = rects[i];
                    divFilters.Add($"drawbox=x={r.OverlayX}:y={r.OverlayY}:w={r.RenderW}:h={r.RenderH}:color=white@0.65:t=2");
                }
            }
            else
            {
                for (int i = 0; i < n; i++)
                {
                    var r = rects[i];
                    if (r.X > 0)
                        divFilters.Add($"drawbox=x={r.X - 1}:y={r.Y}:w=2:h={r.H}:color=white@0.42:t=fill");
                    if (r.Y > 0)
                        divFilters.Add($"drawbox=x={r.X}:y={r.Y - 1}:w={r.W}:h=2:color=white@0.42:t=fill");
                }
            }

            if (divFilters.Count > 0)
            {
                fc.Append($"[{currentLabel}]{string.Join(",", divFilters)}[vout];\n");
            }
            else
            {
                fc.Append($"[{currentLabel}]null[vout];\n");
            }
        }
        else
        {
            fc.Append($"[{currentLabel}]null[vout];\n");
        }

        // Dynamic N-slot audio filter graph
        AppendAudioFilter(fc, audioSource, trimSecs, n);

        string compactFilter = fc.ToString().Replace("\r", "").Replace("\n", "").Trim();
        File.WriteAllText(filterScriptPath, compactFilter, new UTF8Encoding(false));

        string ext = Path.GetExtension(cfg.OutputPath).ToLowerInvariant();
        string codec = string.IsNullOrWhiteSpace(cfg.VideoCodec) ? "libx264" : cfg.VideoCodec.Trim();
        if (ext == ".webm" && !codec.Contains("vpx") && !codec.Contains("av1"))
            codec = "libvpx-vp9";

        int crf = Math.Clamp(cfg.Crf, 0, 51);
        string preset = string.IsNullOrWhiteSpace(cfg.EncoderPreset) ? "medium" : cfg.EncoderPreset.Trim();
        string vQuality = codec.ToLowerInvariant() switch
        {
            "h264_nvenc" or "hevc_nvenc" => $"-preset p5 -cq {crf} -b:v 0",
            "h264_qsv" or "hevc_qsv" => $"-preset {preset} -global_quality {crf}",
            "h264_amf" or "hevc_amf" => $"-quality balanced -qp_i {crf} -qp_p {crf}",
            "libvpx-vp9" => $"-crf {crf} -b:v 0 -deadline good -cpu-used 4",
            _ => $"-preset {preset} -crf {crf}"
        };

        string audioQuality = (cfg.AudioBitrate ?? "320k").Trim().ToLowerInvariant();
        string aCodec = ext == ".webm"
            ? "-c:a libopus -b:a 256k"
            : audioQuality is "original" or "flac"
                ? "-c:a flac -compression_level 5"
                : audioQuality == "pcm"
                    ? (ext == ".mkv" ? "-c:a pcm_s24le" : "-c:a alac")
                    : $"-c:a aac -b:a {(string.IsNullOrWhiteSpace(audioQuality) ? "320k" : audioQuality)}";

        string extra = ext is ".mp4" or ".mov" ? "-movflags +faststart" : string.Empty;

        string stabilityArgs = FfmpegPipeline.BuildVideoStabilityArgs(codec, outW, outH, fps, null, ext, crf);
        string threadArgs = codec.Equals("libx264", StringComparison.OrdinalIgnoreCase)
            ? $"-threads {Math.Clamp(Environment.ProcessorCount, 4, 16)} -filter_threads 4 "
            : string.Empty;
        var args = new StringBuilder("-y -hide_banner -loglevel warning ");
        args.Append(threadArgs);
        for (int i = 0; i < n; i++)
            args.Append($"-i \"{results[i].OutputPath}\" ");
        args.Append($"-/filter_complex \"{filterScriptPath}\" ");
        args.Append($"-map \"[vout]\" -map \"[aout]\" -t {durStr} -r {fps} -c:v {codec} {vQuality} {stabilityArgs} -pix_fmt yuv420p {aCodec} -max_interleave_delta 0 {extra} \"{cfg.OutputPath}\"");

        var errBuf = new StringBuilder();
        var psi = new ProcessStartInfo
        {
            FileName = cfg.FfmpegPath,
            Arguments = args.ToString(),
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };

        using var p = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start FFmpeg comparison composite.");
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (errBuf) errBuf.AppendLine(e.Data); };
        p.BeginErrorReadLine();
        p.WaitForExit();
        if (p.ExitCode != 0)
            throw new InvalidOperationException($"FFmpeg comparison composite failed (code {p.ExitCode}):\n{errBuf}");
    }

    private static void AppendAudioFilter(StringBuilder fc, string audioSource, double[] trimSecs, int n)
    {
        if (audioSource is "mix_all" or "mix_mono")
        {
            var inputs = new StringBuilder();
            for (int i = 0; i < n; i++)
            {
                string t = trimSecs[i].ToString("F4", CultureInfo.InvariantCulture);
                fc.Append($"[{i}:a]atrim=start={t},asetpts=PTS-STARTPTS[a{i}];\n");
                inputs.Append($"[a{i}]");
            }
            fc.Append($"{inputs}amix=inputs={n}:duration=longest:normalize=1[aout]\n");
            return;
        }

        if (audioSource == "mix_stereo")
        {
            var leftInputs = new List<string>();
            var rightInputs = new List<string>();
            for (int i = 0; i < n; i++)
            {
                string t = trimSecs[i].ToString("F4", CultureInfo.InvariantCulture);
                fc.Append($"[{i}:a]atrim=start={t},asetpts=PTS-STARTPTS[a{i}];\n");
                if (i % 2 == 0) leftInputs.Add($"[a{i}]");
                else rightInputs.Add($"[a{i}]");
            }
            if (rightInputs.Count == 0)
            {
                fc.Append("[a0]anull[aout]\n");
                return;
            }
            fc.Append($"{string.Concat(leftInputs)}amix=inputs={leftInputs.Count}:duration=longest:normalize=1,pan=stereo|c0=0.5*c0+0.5*c1|c1=0*c0[al];\n");
            fc.Append($"{string.Concat(rightInputs)}amix=inputs={rightInputs.Count}:duration=longest:normalize=1,pan=stereo|c0=0*c0|c1=0.5*c0+0.5*c1[ar];\n");
            fc.Append("[al][ar]amix=inputs=2:duration=longest:normalize=0[aout]\n");
            return;
        }

        int slotIdx = 0;
        if (audioSource == "right" && n >= 2)
            slotIdx = 1;
        else if (audioSource.StartsWith("slot_", StringComparison.OrdinalIgnoreCase) &&
                 int.TryParse(audioSource[5..], out int parsed))
            slotIdx = Math.Clamp(parsed, 0, n - 1);

        string st = trimSecs[slotIdx].ToString("F4", CultureInfo.InvariantCulture);
        fc.Append($"[{slotIdx}:a]atrim=start={st},asetpts=PTS-STARTPTS[aout]\n");
    }

    private static RenderConfig CloneConfig(RenderConfig src)
    {
        string json = JsonSerializer.Serialize(src);
        return JsonSerializer.Deserialize<RenderConfig>(json) ?? new RenderConfig();
    }
}
