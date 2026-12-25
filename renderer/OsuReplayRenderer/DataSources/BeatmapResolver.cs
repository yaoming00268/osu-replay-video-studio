using System.IO.Compression;
using System.Security.Cryptography;
using OsuReplayRenderer.Models;

namespace OsuReplayRenderer.DataSources;

public sealed class ResolvedBeatmap : IDisposable
{
    public BeatmapSummary Summary { get; init; } = new();
    public string OsuFilename { get; init; } = string.Empty;
    public Dictionary<string, string> FileMap { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public string? TempExtractDir { get; init; }

    public string? ResolveDiskPath(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            return null;

        string norm = relativePath.Replace('\\', '/').TrimStart('/');
        if (FileMap.TryGetValue(norm, out string? exact) && File.Exists(exact))
            return exact;

        // Fallback case-insensitive filename-only match
        string fileNameOnly = Path.GetFileName(norm);
        foreach (var kv in FileMap)
        {
            if (kv.Key.Equals(norm, StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(kv.Key).Equals(fileNameOnly, StringComparison.OrdinalIgnoreCase))
            {
                if (File.Exists(kv.Value))
                    return kv.Value;
            }
        }

        return null;
    }

    public Stream? OpenStream(string? relativePath)
    {
        string? disk = ResolveDiskPath(relativePath);
        if (disk == null)
            return null;
        return new FileStream(disk, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
    }

    public byte[]? ReadAllBytes(string? relativePath)
    {
        string? disk = ResolveDiskPath(relativePath);
        if (disk == null)
            return null;
        return File.ReadAllBytes(disk);
    }

    public void Dispose()
    {
        if (!string.IsNullOrEmpty(TempExtractDir))
        {
            try { Directory.Delete(TempExtractDir, recursive: true); } catch { }
        }
    }
}

public static class BeatmapResolver
{
    public static ResolvedBeatmap? Resolve(
        string? explicitBeatmapPath,
        string? beatmapMd5,
        string? lazerDataDir,
        string? stableDir,
        string preferredSource = "auto")
    {
        // 1. Explicit .osu or .osz file provided by user
        if (!string.IsNullOrWhiteSpace(explicitBeatmapPath) && File.Exists(explicitBeatmapPath))
        {
            if (explicitBeatmapPath.EndsWith(".osz", StringComparison.OrdinalIgnoreCase))
                return ResolveFromOsz(explicitBeatmapPath, beatmapMd5);

            return ResolveFromOsuFile(explicitBeatmapPath, "file");
        }

        if (string.IsNullOrWhiteSpace(beatmapMd5))
            return null;

        string pref = (preferredSource ?? "auto").Trim().ToLowerInvariant();
        string? resolvedLazerDir = OsuPathDetector.DetectOsuLazerDataDir(lazerDataDir);
        string? resolvedStableDir = OsuPathDetector.DetectOsuStableDir(stableDir, resolvedLazerDir);

        ResolvedBeatmap? TryLazer()
        {
            if (string.IsNullOrEmpty(resolvedLazerDir))
                return null;
            var lazerRec = OsuLazerDatabase.FindBeatmapByMd5(resolvedLazerDir, beatmapMd5);
            if (lazerRec == null)
                return null;
            var resolved = new ResolvedBeatmap
            {
                Summary = lazerRec.Summary,
                OsuFilename = lazerRec.OsuFilenameInSet,
                FileMap = lazerRec.FileMap
            };
            EnrichFromOsuText(resolved);
            return resolved;
        }

        ResolvedBeatmap? TryStable()
        {
            if (string.IsNullOrEmpty(resolvedStableDir))
                return null;
            var stableEntry = OsuStableDatabase.FindByMd5(resolvedStableDir, beatmapMd5);
            if (stableEntry == null)
                return null;

            string songsDir = OsuPathDetector.GetStableSongsDir(resolvedStableDir);
            string folderPath = Path.Combine(songsDir, stableEntry.FolderName);
            string osuFullPath = Path.Combine(folderPath, stableEntry.OsuFileName);

            if (!File.Exists(osuFullPath))
                return null;

            var fileMap = ScanDirectoryFiles(folderPath);
            var summary = new BeatmapSummary
            {
                Source = "stable",
                Md5 = stableEntry.Md5Hash,
                Title = stableEntry.Title,
                TitleUnicode = stableEntry.TitleUnicode,
                Artist = stableEntry.Artist,
                ArtistUnicode = stableEntry.ArtistUnicode,
                Creator = stableEntry.Creator,
                Version = stableEntry.Difficulty,
                Mode = stableEntry.Mode,
                ModeName = OsuPathDetector.ModeName(stableEntry.Mode),
                LengthMs = stableEntry.TotalTimeMs,
                Bpm = stableEntry.Bpm,
                Ar = stableEntry.Ar,
                Cs = stableEntry.Cs,
                Od = stableEntry.Od,
                Hp = stableEntry.Hp,
                StarRating = stableEntry.StarRating,
                AudioFilename = stableEntry.AudioFile,
                OsuFilePath = osuFullPath,
                BeatmapId = stableEntry.BeatmapId,
                BeatmapSetId = stableEntry.BeatmapSetId
            };

            var resolved = new ResolvedBeatmap
            {
                Summary = summary,
                OsuFilename = stableEntry.OsuFileName.Replace('\\', '/'),
                FileMap = fileMap
            };
            EnrichFromOsuText(resolved);
            return resolved;
        }

        if (pref == "stable")
            return TryStable() ?? TryLazer();
        if (pref == "lazer")
            return TryLazer() ?? TryStable();

        return TryLazer() ?? TryStable();
    }

    public static ResolvedBeatmap ResolveFromOsuFile(string osuPath, string source)
    {
        string folder = Path.GetDirectoryName(osuPath) ?? ".";
        var fileMap = ScanDirectoryFiles(folder);
        string osuFileName = Path.GetFileName(osuPath);
        string md5 = ComputeMd5Hex(osuPath);

        var summary = new BeatmapSummary
        {
            Source = source,
            Md5 = md5,
            OsuFilePath = osuPath
        };

        var resolved = new ResolvedBeatmap
        {
            Summary = summary,
            OsuFilename = osuFileName,
            FileMap = fileMap
        };
        EnrichFromOsuText(resolved);
        return resolved;
    }

    private static ResolvedBeatmap? ResolveFromOsz(string oszPath, string? targetMd5)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "OsuReplayRenderer", "osz_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempDir);
        ZipFile.ExtractToDirectory(oszPath, tempDir, overwriteFiles: true);

        string[] osuFiles = Directory.GetFiles(tempDir, "*.osu", SearchOption.AllDirectories);
        if (osuFiles.Length == 0)
        {
            try { Directory.Delete(tempDir, true); } catch { }
            return null;
        }

        string chosen = osuFiles[0];
        if (!string.IsNullOrWhiteSpace(targetMd5))
        {
            foreach (string f in osuFiles)
            {
                if (ComputeMd5Hex(f).Equals(targetMd5, StringComparison.OrdinalIgnoreCase))
                {
                    chosen = f;
                    break;
                }
            }
        }

        var fileMap = ScanDirectoryFiles(tempDir);
        string relOsu = Path.GetRelativePath(tempDir, chosen).Replace('\\', '/');
        var resolved = new ResolvedBeatmap
        {
            Summary = new BeatmapSummary
            {
                Source = "file",
                Md5 = ComputeMd5Hex(chosen),
                OsuFilePath = chosen
            },
            OsuFilename = relOsu,
            FileMap = fileMap,
            TempExtractDir = tempDir
        };
        EnrichFromOsuText(resolved);
        return resolved;
    }

    private static Dictionary<string, string> ScanDirectoryFiles(string folderPath)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(folderPath))
            return map;

        foreach (string f in Directory.GetFiles(folderPath, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(folderPath, f).Replace('\\', '/');
            map[rel] = f;
        }

        return map;
    }

    private static void EnrichFromOsuText(ResolvedBeatmap resolved)
    {
        string? osuPath = resolved.ResolveDiskPath(resolved.OsuFilename);
        if (osuPath == null || !File.Exists(osuPath))
            return;

        string section = string.Empty;
        double lastObjTime = 0;
        double firstBeatLen = 0;
        bool hasStoryboard = resolved.FileMap.Keys.Any(k => k.EndsWith(".osb", StringComparison.OrdinalIgnoreCase));
        bool hasVideo = false;
        string bgFile = resolved.Summary.BackgroundFilename;

        foreach (string rawLine in File.ReadLines(osuPath))
        {
            string line = rawLine.Trim();
            if (string.IsNullOrEmpty(line) || line.StartsWith("//"))
                continue;

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line[1..^1];
                continue;
            }

            switch (section)
            {
                case "General":
                    ParseKv(line, (k, v) =>
                    {
                        if (k == "AudioFilename" && string.IsNullOrEmpty(resolved.Summary.AudioFilename))
                            resolved.Summary.AudioFilename = v;
                        else if (k == "Mode" && int.TryParse(v, out int m) && resolved.Summary.Mode == 0)
                        {
                            resolved.Summary.Mode = m;
                            resolved.Summary.ModeName = OsuPathDetector.ModeName(m);
                        }
                    });
                    break;

                case "Metadata":
                    ParseKv(line, (k, v) =>
                    {
                        if (k == "Title" && string.IsNullOrEmpty(resolved.Summary.Title)) resolved.Summary.Title = v;
                        else if (k == "TitleUnicode" && string.IsNullOrEmpty(resolved.Summary.TitleUnicode)) resolved.Summary.TitleUnicode = v;
                        else if (k == "Artist" && string.IsNullOrEmpty(resolved.Summary.Artist)) resolved.Summary.Artist = v;
                        else if (k == "ArtistUnicode" && string.IsNullOrEmpty(resolved.Summary.ArtistUnicode)) resolved.Summary.ArtistUnicode = v;
                        else if (k == "Creator" && string.IsNullOrEmpty(resolved.Summary.Creator)) resolved.Summary.Creator = v;
                        else if (k == "Version" && string.IsNullOrEmpty(resolved.Summary.Version)) resolved.Summary.Version = v;
                        else if (k == "BeatmapID" && int.TryParse(v, out int bid) && resolved.Summary.BeatmapId == 0) resolved.Summary.BeatmapId = bid;
                        else if (k == "BeatmapSetID" && int.TryParse(v, out int sid) && resolved.Summary.BeatmapSetId == 0) resolved.Summary.BeatmapSetId = sid;
                    });
                    break;

                case "Difficulty":
                    ParseKv(line, (k, v) =>
                    {
                        if (float.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float fv))
                        {
                            if (k == "HPDrainRate" && resolved.Summary.Hp == 0) resolved.Summary.Hp = fv;
                            else if (k == "CircleSize" && resolved.Summary.Cs == 0) resolved.Summary.Cs = fv;
                            else if (k == "OverallDifficulty" && resolved.Summary.Od == 0) resolved.Summary.Od = fv;
                            else if (k == "ApproachRate" && resolved.Summary.Ar == 0) resolved.Summary.Ar = fv;
                        }
                    });
                    break;

                case "Events":
                    if (line.StartsWith("0,0,", StringComparison.Ordinal))
                    {
                        string[] parts = line.Split(',');
                        if (parts.Length >= 3)
                            bgFile = parts[2].Trim().Trim('"');
                    }
                    else if (line.StartsWith("Video,", StringComparison.OrdinalIgnoreCase) ||
                             line.StartsWith("1,", StringComparison.Ordinal))
                    {
                        hasVideo = true;
                    }
                    else if (line.StartsWith("Sprite,", StringComparison.OrdinalIgnoreCase) ||
                             line.StartsWith("Animation,", StringComparison.OrdinalIgnoreCase) ||
                             line.StartsWith("4,", StringComparison.Ordinal) ||
                             line.StartsWith("6,", StringComparison.Ordinal))
                    {
                        hasStoryboard = true;
                    }
                    break;

                case "TimingPoints":
                    if (firstBeatLen == 0)
                    {
                        string[] parts = line.Split(',');
                        if (parts.Length >= 2 &&
                            double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double bl) &&
                            bl > 0)
                        {
                            firstBeatLen = bl;
                        }
                    }
                    break;

                case "HitObjects":
                    {
                        string[] parts = line.Split(',');
                        if (parts.Length >= 3 &&
                            double.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double t))
                        {
                            if (t > lastObjTime) lastObjTime = t;
                        }
                    }
                    break;
            }
        }

        if (string.IsNullOrEmpty(resolved.Summary.TitleUnicode))
            resolved.Summary.TitleUnicode = resolved.Summary.Title;
        if (string.IsNullOrEmpty(resolved.Summary.ArtistUnicode))
            resolved.Summary.ArtistUnicode = resolved.Summary.Artist;
        if (resolved.Summary.Bpm == 0 && firstBeatLen > 0)
            resolved.Summary.Bpm = Math.Round(60000.0 / firstBeatLen, 2);
        if (resolved.Summary.LengthMs == 0 && lastObjTime > 0)
            resolved.Summary.LengthMs = lastObjTime;

        resolved.Summary.BackgroundFilename = bgFile;
        resolved.Summary.HasVideo = hasVideo;
        resolved.Summary.HasStoryboard = hasStoryboard;
    }

    private static void ParseKv(string line, Action<string, string> handler)
    {
        int idx = line.IndexOf(':');
        if (idx <= 0) return;
        handler(line[..idx].Trim(), line[(idx + 1)..].Trim());
    }

    public static string ComputeMd5Hex(string filePath)
    {
        using var md5 = MD5.Create();
        using var stream = File.OpenRead(filePath);
        byte[] hash = md5.ComputeHash(stream);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
