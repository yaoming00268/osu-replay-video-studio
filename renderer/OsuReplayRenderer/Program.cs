using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text.Json;
using OsuReplayRenderer.DataSources;
using OsuReplayRenderer.Engine;
using OsuReplayRenderer.Models;

namespace OsuReplayRenderer;

public static class Program
{
    private static string? ResolvedOsuLazerBinDir;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetDllDirectory(string lpPathName);

    public static int Main(string[] args)
    {
        // Bootstrap osu!lazer managed + native DLL resolution BEFORE any osu.Framework / osu.Game type is JIT'd
        string? explicitBin = GetArgValue(args, "--osu-lazer-bin");
        ResolvedOsuLazerBinDir = OsuPathDetector.DetectOsuLazerBinDir(explicitBin);
        if (string.IsNullOrEmpty(ResolvedOsuLazerBinDir))
        {
            IpcReporter.Error("Could not locate osu!lazer installation directory (osu.Game.dll). Pass --osu-lazer-bin <path>.");
            return 2;
        }

        InstallAssemblyAndNativeResolvers(ResolvedOsuLazerBinDir);
        return RunCore(args);
    }

    private static void InstallAssemblyAndNativeResolvers(string osuDir)
    {
        // Make native Windows DLLs (SDL3, bass, bass_fx, realm-wrappers, avcodec, etc.) discoverable
        try { SetDllDirectory(osuDir); } catch { }
        string currentPath = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        Environment.SetEnvironmentVariable("PATH", osuDir + Path.PathSeparator + currentPath);

        AssemblyLoadContext.Default.Resolving += (_, name) =>
        {
            string candidate = Path.Combine(osuDir, name.Name + ".dll");
            return File.Exists(candidate) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(candidate) : null;
        };

        AssemblyLoadContext.Default.ResolvingUnmanagedDll += (_, unmanagedName) =>
        {
            string dll = unmanagedName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
                ? unmanagedName
                : unmanagedName + ".dll";
            string candidate = Path.Combine(osuDir, dll);
            return File.Exists(candidate) ? NativeLibrary.Load(candidate) : IntPtr.Zero;
        };
    }

    // Separate method so JIT loads osu!lazer assemblies only after resolvers are installed
    private static int RunCore(string[] args)
    {
        // Keep stdout 100% clean JSON-lines for IPC; route framework console logs to stderr
        IpcReporter.SetDedicatedOutput(Console.Out);
        Console.SetOut(Console.Error);
        osu.Framework.Logging.Logger.Enabled = false;
        osu.Game.Beatmaps.Formats.Decoder.RegisterDependencies(new BuiltinRulesetStore());

        try
        {
            if (args.Length == 0 || args[0] is "-h" or "--help")
            {
                PrintHelp();
                return 0;
            }

            string cmd = args[0].ToLowerInvariant();
            string? lazerData = OsuPathDetector.DetectOsuLazerDataDir(GetArgValue(args, "--lazer-data"));
            string? stableDir = OsuPathDetector.DetectOsuStableDir(GetArgValue(args, "--stable-dir"), lazerData);

            switch (cmd)
            {
                case "detect-paths":
                    IpcReporter.Emit(new
                    {
                        type = "paths",
                        osu_lazer_bin_dir = ResolvedOsuLazerBinDir,
                        osu_lazer_data_dir = lazerData,
                        osu_stable_dir = stableDir
                    });
                    return 0;

                case "inspect-replay":
                    {
                        string replayPath = GetArgValue(args, "--replay") ?? (args.Length > 1 ? args[1] : string.Empty);
                        string? beatmapPath = GetArgValue(args, "--beatmap");
                        string source = GetArgValue(args, "--source") ?? "auto";
                        var summary = ReplayInspector.Inspect(replayPath, beatmapPath, lazerData, stableDir, source);
                        IpcReporter.Emit(new { type = "replay_info", data = summary });
                        return 0;
                    }

                case "analyze-mania":
                    {
                        string beatmapPath = GetArgValue(args, "--beatmap") ?? (args.Length > 1 ? args[1] : string.Empty);
                        if (string.IsNullOrWhiteSpace(beatmapPath) || !File.Exists(beatmapPath))
                        {
                            IpcReporter.Error("Usage: analyze-mania --beatmap <file.osu> [--rate 1.0] [--hr] [--ez] [--extended] [--always-ln]");
                            return 2;
                        }
                        double rate = double.TryParse(GetArgValue(args, "--rate"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double r) ? r : 1.0;
                        bool hr = args.Any(a => string.Equals(a, "--hr", StringComparison.OrdinalIgnoreCase));
                        bool ez = args.Any(a => string.Equals(a, "--ez", StringComparison.OrdinalIgnoreCase));
                        bool ext = args.Any(a => string.Equals(a, "--extended", StringComparison.OrdinalIgnoreCase));
                        bool alwaysLn = args.Any(a => string.Equals(a, "--always-ln", StringComparison.OrdinalIgnoreCase));

                        string osuText = File.ReadAllText(beatmapPath);
                        var info = DanAndDifficultyAnalyzer.AnalyzeManiaOsuText(osuText, rate, hr, ez, ext, alwaysLn);
                        IpcReporter.Emit(new
                        {
                            type = "mania_analysis",
                            data = new
                            {
                                key_count = info.KeyCount,
                                clock_rate = info.ClockRate,
                                sunny_sr = info.SunnyStarRating,
                                sunny_ln_sr = info.SunnyLnStarRating,
                                ln_ratio = info.LnRatio,
                                rc_dan_label = info.RcDanLabel,
                                rc_dan_base = info.RcDanBase,
                                rc_dan_degree = info.RcDanDegree,
                                rc_dan_numeric = info.RcDanNumeric,
                                rc_dan_progress = Math.Round(info.RcDanProgress, 3),
                                show_ln_dan = info.ShowLnDan,
                                ln_dan_label = info.LnDanLabel,
                                ln_dan_base = info.LnDanBase,
                                ln_dan_degree = info.LnDanDegree,
                                dan_label = info.DanLabel,
                                mode_tag = info.ModeTag,
                                has_sv = info.HasSv,
                                sv_amount = info.SvAmount,
                                is_vibro = info.IsVibro,
                                pattern_category = info.PatternCategory,
                                pattern_tag = info.PatternTag,
                                top_patterns = info.TopPatterns
                            }
                        });
                        return 0;
                    }

                case "lookup-beatmap":
                    {
                        string md5 = GetArgValue(args, "--md5") ?? (args.Length > 1 ? args[1] : string.Empty);
                        string source = GetArgValue(args, "--source") ?? "auto";
                        using var resolved = BeatmapResolver.Resolve(null, md5, lazerData, stableDir, source);
                        IpcReporter.Emit(new { type = "beatmap_info", found = resolved != null, data = resolved?.Summary });
                        return resolved != null ? 0 : 1;
                    }

                case "export-skin":
                    {
                        string skinGuid = GetArgValue(args, "--id") ?? string.Empty;
                        string outOsk = GetArgValue(args, "--out") ?? string.Empty;
                        if (string.IsNullOrEmpty(lazerData) || string.IsNullOrEmpty(skinGuid) || string.IsNullOrEmpty(outOsk))
                        {
                            IpcReporter.Error("Usage: export-skin --lazer-data <dir> --id <guid> --out <path.osk>");
                            return 2;
                        }
                        var rec = OsuLazerDatabase.FindSkinById(lazerData, skinGuid);
                        if (rec == null)
                        {
                            IpcReporter.Error($"Skin {skinGuid} not found in {lazerData}");
                            return 1;
                        }
                        string? outOskDir = Path.GetDirectoryName(outOsk);
                        if (!string.IsNullOrEmpty(outOskDir))
                            Directory.CreateDirectory(outOskDir);
                        using (var zip = System.IO.Compression.ZipFile.Open(outOsk, System.IO.Compression.ZipArchiveMode.Create))
                        {
                            foreach (var kv in rec.FileMap)
                            {
                                if (File.Exists(kv.Value))
                                    zip.CreateEntryFromFile(kv.Value, kv.Key, System.IO.Compression.CompressionLevel.Optimal);
                            }
                        }
                        IpcReporter.Emit(new { type = "exported_skin", name = rec.Summary.Name, files = rec.FileMap.Count, path = outOsk });
                        return 0;
                    }

                case "list-skins":
                    {
                        var skins = new List<SkinSummary>();
                        if (!string.IsNullOrEmpty(lazerData))
                        {
                            skins.AddRange(OsuLazerDatabase.ListSkins(lazerData));
                            string exportsDir = Path.Combine(lazerData, "exports");
                            if (Directory.Exists(exportsDir))
                            {
                                foreach (string osk in Directory.GetFiles(exportsDir, "*.osk"))
                                {
                                    skins.Add(new SkinSummary
                                    {
                                        Name = Path.GetFileNameWithoutExtension(osk) + " (.osk)",
                                        Source = "export",
                                        PathOrId = osk
                                    });
                                }
                            }
                        }
                        if (!string.IsNullOrEmpty(stableDir))
                            skins.AddRange(OsuStableDatabase.ListSkins(stableDir));

                        IpcReporter.Emit(new { type = "skins", data = skins });
                        return 0;
                    }

                case "search-beatmaps":
                    {
                        string? query = GetArgValue(args, "--query");
                        int limit = int.TryParse(GetArgValue(args, "--limit"), out int l) ? l : 30;
                        var list = new List<BeatmapSummary>();
                        if (!string.IsNullOrEmpty(lazerData))
                            list.AddRange(OsuLazerDatabase.SearchBeatmaps(lazerData, query, limit));
                        if (!string.IsNullOrEmpty(stableDir) && list.Count < limit)
                        {
                            var seen = new HashSet<string>(list.Select(b => b.Md5), StringComparer.OrdinalIgnoreCase);
                            foreach (var st in OsuStableDatabase.Search(stableDir, query, limit))
                            {
                                if (seen.Add(st.Md5Hash))
                                {
                                    list.Add(new BeatmapSummary
                                    {
                                        Source = "stable",
                                        Md5 = st.Md5Hash,
                                        Title = st.Title,
                                        TitleUnicode = st.TitleUnicode,
                                        Artist = st.Artist,
                                        ArtistUnicode = st.ArtistUnicode,
                                        Creator = st.Creator,
                                        Version = st.Difficulty,
                                        Mode = st.Mode,
                                        ModeName = OsuPathDetector.ModeName(st.Mode),
                                        LengthMs = st.TotalTimeMs,
                                        Bpm = st.Bpm,
                                        Ar = st.Ar,
                                        Cs = st.Cs,
                                        Od = st.Od,
                                        Hp = st.Hp,
                                        StarRating = st.StarRating,
                                        AudioFilename = st.AudioFile,
                                        BeatmapId = st.BeatmapId,
                                        BeatmapSetId = st.BeatmapSetId
                                    });
                                    if (list.Count >= limit) break;
                                }
                            }
                        }
                        IpcReporter.Emit(new { type = "beatmaps", data = list });
                        return 0;
                    }

                case "load-library":
                    {
                        string source = (GetArgValue(args, "--source") ?? "lazer").Trim().ToLowerInvariant();
                        string? outPath = GetArgValue(args, "--out");
                        string? explicitStable = GetArgValue(args, "--stable-dir");
                        string? explicitLazer = GetArgValue(args, "--lazer-data");
                        string? effectiveStable = !string.IsNullOrWhiteSpace(explicitStable) ? explicitStable : stableDir;
                        string? effectiveLazer = !string.IsNullOrWhiteSpace(explicitLazer) ? explicitLazer : lazerData;

                        LibrarySnapshot snap = source == "stable"
                            ? (string.IsNullOrEmpty(effectiveStable)
                                ? new LibrarySnapshot { Source = "stable" }
                                : OsuStableDatabase.LoadFullLibrary(effectiveStable))
                            : (string.IsNullOrEmpty(effectiveLazer)
                                ? new LibrarySnapshot { Source = "lazer" }
                                : OsuLazerDatabase.LoadFullLibrary(effectiveLazer));

                        if (!string.IsNullOrWhiteSpace(outPath))
                        {
                            string fullOut = Path.GetFullPath(outPath);
                            string? dir = Path.GetDirectoryName(fullOut);
                            if (!string.IsNullOrEmpty(dir))
                                Directory.CreateDirectory(dir);
                            File.WriteAllText(fullOut, JsonSerializer.Serialize(snap));
                            IpcReporter.Emit(new
                            {
                                type = "library_loaded",
                                source = snap.Source,
                                out_path = fullOut,
                                beatmaps = snap.Beatmaps.Count,
                                scores = snap.Scores.Count,
                                collections = snap.Collections.Count
                            });
                        }
                        else
                        {
                            IpcReporter.Emit(new { type = "library", data = snap });
                        }
                        return 0;
                    }

                case "render-compare":
                    {
                        string configPath = GetArgValue(args, "--config") ?? (args.Length > 1 ? args[1] : string.Empty);
                        if (!File.Exists(configPath))
                        {
                            IpcReporter.Error($"Compare config JSON not found: {configPath}");
                            return 2;
                        }
                        string json = File.ReadAllText(configPath);
                        var cmpCfg = JsonSerializer.Deserialize<CompareRenderConfig>(json)
                            ?? throw new InvalidDataException("Invalid CompareRenderConfig JSON.");
                        return CompareRenderOrchestrator.Execute(cmpCfg, ResolvedOsuLazerBinDir);
                    }

                case "render":
                    {
                        string configPath = GetArgValue(args, "--config") ?? (args.Length > 1 ? args[1] : string.Empty);
                        if (!File.Exists(configPath))
                        {
                            IpcReporter.Error($"Render config JSON not found: {configPath}");
                            return 2;
                        }
                        string json = File.ReadAllText(configPath);
                        var cfg = JsonSerializer.Deserialize<RenderConfig>(json)
                            ?? throw new InvalidDataException("Invalid RenderConfig JSON.");
                        return ExecuteRender(cfg);
                    }

                default:
                    IpcReporter.Error($"Unknown command: {cmd}");
                    PrintHelp();
                    return 2;
            }
        }
        catch (Exception ex)
        {
            IpcReporter.Error(ex.Message, ex.ToString());
            return 1;
        }
    }

    private static int ExecuteRender(RenderConfig config)
    {
        CleanupStaleTempArtifacts();
        NormalizeConfigPaths(config);

        if (string.IsNullOrWhiteSpace(config.ReplayPath) || !File.Exists(config.ReplayPath))
        {
            IpcReporter.Error($"Replay file not found: {config.ReplayPath}");
            return 2;
        }
        if (string.IsNullOrWhiteSpace(config.OutputPath))
        {
            IpcReporter.Error("OutputPath must be specified.");
            return 2;
        }

        string? lazerData = OsuPathDetector.DetectOsuLazerDataDir(config.OsuLazerDataDir);
        string? stableDir = OsuPathDetector.DetectOsuStableDir(config.OsuStableDir, lazerData);

        IpcReporter.Status("init", "Reading replay & resolving beatmap from osu!lazer / osu!stable...");
        var rawHeader = ReplayInspector.ReadRawHeader(config.ReplayPath);

        string preferredSrc = !string.IsNullOrWhiteSpace(config.PreferredBeatmapSource) &&
                              !config.PreferredBeatmapSource.Equals("auto", StringComparison.OrdinalIgnoreCase)
            ? config.PreferredBeatmapSource
            : (!string.IsNullOrWhiteSpace(config.ClientMode) &&
               !config.ClientMode.Equals("auto", StringComparison.OrdinalIgnoreCase)
                ? config.ClientMode
                : "auto");

        using var resolvedBeatmap = BeatmapResolver.Resolve(
            config.BeatmapPath,
            rawHeader.BeatmapMd5,
            lazerData,
            stableDir,
            preferredSrc);
        if (resolvedBeatmap == null)
        {
            IpcReporter.Error($"Beatmap with MD5 {rawHeader.BeatmapMd5} not found in osu!lazer, osu!stable, or explicit beatmap path.");
            return 3;
        }

        IpcReporter.Status("beatmap",
            $"Resolved [{resolvedBeatmap.Summary.Source}]: {resolvedBeatmap.Summary.Artist} - {resolvedBeatmap.Summary.Title} [{resolvedBeatmap.Summary.Version}] ({resolvedBeatmap.Summary.ModeName})");

        RenderGameHost? hostRef = null;
        using var audioEngine = new OfflineAudioEngine(
            config.MasterVolume,
            config.MusicVolume,
            config.KeysoundVolume,
            config.AudioOffsetMs,
            () => hostRef?.CurrentAudioTimeMs ?? 0);

        using var ffmpeg = new FfmpegPipeline(config);
        using var host = new RenderGameHost(config, ffmpeg, audioEngine);
        hostRef = host;

        using var game = new ReplayRenderGame(config, resolvedBeatmap, audioEngine, lazerData, host.DeterministicClock, stableDir);
        host.AttachGame(game);

        host.Run(game);

        if (host.MeasuredGameplayFrames > 0)
        {
            IpcReporter.Status("clock",
                $"Clock stability: maxFrameJitter={host.MaxGameplayFrameJitterMs:F3}ms, jitterSpikes={host.JitterSpikeFrames} across {host.MeasuredGameplayFrames} gameplay frames");
        }

        if (game.FatalError != null)
        {
            IpcReporter.Error(game.FatalError.Message, game.FatalError.ToString());
            return 1;
        }

        if (host.RenderedFrames <= 0)
        {
            IpcReporter.Error("No video frames were rendered.");
            return 1;
        }

        ffmpeg.FinishVideoAndMux(audioEngine, host.RenderedFrames);

        double finalDuration = host.RenderedFrames / (double)Math.Max(1, config.Fps);
        IpcReporter.Completed(config.OutputPath, host.RenderedFrames, finalDuration, audioEngine.CapturedSampleCount, game.GameplayStartVideoMs);
        return 0;
    }

    private static void CleanupStaleTempArtifacts()
    {
        try
        {
            string tempRoot = Path.Combine(Path.GetTempPath(), "OsuReplayRenderer");
            if (!Directory.Exists(tempRoot))
                return;

            int myPid = Environment.ProcessId;
            bool otherRendererRunning = System.Diagnostics.Process.GetProcessesByName("OsuReplayRenderer")
                .Any(p =>
                {
                    try { return p.Id != myPid && !p.HasExited; }
                    catch { return false; }
                    finally { p.Dispose(); }
                });

            foreach (string entry in Directory.GetFileSystemEntries(tempRoot))
            {
                string name = Path.GetFileName(entry);
                if (!name.StartsWith("host_", StringComparison.OrdinalIgnoreCase) &&
                    !name.StartsWith("mux_", StringComparison.OrdinalIgnoreCase) &&
                    !name.StartsWith("skin_", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                bool canDelete = false;
                if (TryExtractPid(name, out int ownerPid))
                {
                    if (ownerPid != myPid && !IsProcessAlive(ownerPid))
                        canDelete = true;
                }
                else if (!otherRendererRunning)
                {
                    canDelete = true;
                }

                if (!canDelete)
                    continue;

                try
                {
                    if (Directory.Exists(entry))
                        Directory.Delete(entry, recursive: true);
                    else if (File.Exists(entry))
                        File.Delete(entry);
                }
                catch { }
            }
        }
        catch { }
    }

    private static bool TryExtractPid(string name, out int pid)
    {
        pid = 0;
        int idx = name.IndexOf("_p", StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
            return false;
        int start = idx + 2;
        int end = name.IndexOf('_', start);
        if (end <= start)
            return false;
        return int.TryParse(name[start..end], out pid) && pid > 0;
    }

    private static bool IsProcessAlive(int pid)
    {
        try
        {
            using var proc = System.Diagnostics.Process.GetProcessById(pid);
            return !proc.HasExited;
        }
        catch
        {
            return false;
        }
    }

    private static void NormalizeConfigPaths(RenderConfig config)
    {
        if (!string.IsNullOrWhiteSpace(config.ReplayPath))
            config.ReplayPath = Path.GetFullPath(config.ReplayPath.Trim());

        if (!string.IsNullOrWhiteSpace(config.OutputPath))
            config.OutputPath = Path.GetFullPath(config.OutputPath.Trim());

        if (!string.IsNullOrWhiteSpace(config.BeatmapPath))
            config.BeatmapPath = Path.GetFullPath(config.BeatmapPath.Trim());

        if (!string.IsNullOrWhiteSpace(config.PreviewOutputPath))
            config.PreviewOutputPath = Path.GetFullPath(config.PreviewOutputPath.Trim());

        if (!string.IsNullOrWhiteSpace(config.OsuLazerBinDir))
            config.OsuLazerBinDir = Path.GetFullPath(config.OsuLazerBinDir.Trim());

        if (!string.IsNullOrWhiteSpace(config.OsuLazerDataDir))
            config.OsuLazerDataDir = Path.GetFullPath(config.OsuLazerDataDir.Trim());

        if (!string.IsNullOrWhiteSpace(config.OsuStableDir))
            config.OsuStableDir = Path.GetFullPath(config.OsuStableDir.Trim());

        if (!string.IsNullOrWhiteSpace(config.SkinPath))
        {
            string trimmedSkin = config.SkinPath.Trim();
            if (!trimmedSkin.Equals("default", StringComparison.OrdinalIgnoreCase) &&
                !trimmedSkin.StartsWith("lazer:", StringComparison.OrdinalIgnoreCase))
            {
                config.SkinPath = Path.GetFullPath(trimmedSkin);
            }
            else
            {
                config.SkinPath = trimmedSkin;
            }
        }

        if (!string.IsNullOrWhiteSpace(config.FfmpegPath))
        {
            string trimmedFfmpeg = config.FfmpegPath.Trim();
            config.FfmpegPath =
                trimmedFfmpeg.Contains(Path.DirectorySeparatorChar) ||
                trimmedFfmpeg.Contains(Path.AltDirectorySeparatorChar)
                    ? Path.GetFullPath(trimmedFfmpeg)
                    : trimmedFfmpeg;
        }
    }

    private static string? GetArgValue(string[] args, string flag)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals(flag, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }
        return null;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("OsuReplayRenderer - Direct osu!lazer Replay-to-Video Engine");
        Console.WriteLine("Commands:");
        Console.WriteLine("  detect-paths");
        Console.WriteLine("  inspect-replay --replay <path.osr> [--beatmap <path.osu|.osz>]");
        Console.WriteLine("  lookup-beatmap --md5 <hash>");
        Console.WriteLine("  list-skins");
        Console.WriteLine("  search-beatmaps [--query <text>] [--limit 30]");
        Console.WriteLine("  render --config <render_config.json>");
    }
}
