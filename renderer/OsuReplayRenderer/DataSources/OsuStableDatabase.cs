using System.Text;
using osu.Game.Scoring;
using OsuReplayRenderer.Models;

namespace OsuReplayRenderer.DataSources;

public sealed class StableBeatmapEntry
{
    public string Artist { get; init; } = string.Empty;
    public string ArtistUnicode { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string TitleUnicode { get; init; } = string.Empty;
    public string Creator { get; init; } = string.Empty;
    public string Difficulty { get; init; } = string.Empty;
    public string AudioFile { get; init; } = string.Empty;
    public string Md5Hash { get; init; } = string.Empty;
    public string OsuFileName { get; init; } = string.Empty;
    public string FolderName { get; init; } = string.Empty;
    public string SourceTag { get; init; } = string.Empty;
    public string Tags { get; init; } = string.Empty;
    public byte RankedStatus { get; init; }
    public int ObjectCount { get; init; }
    public int DrainTimeSec { get; init; }
    public long LastModTicks { get; init; }
    public long LastPlayedTicks { get; init; }
    public bool Unplayed { get; init; }
    public byte BestGradeByte { get; init; } = 9;
    public float Ar { get; init; }
    public float Cs { get; init; }
    public float Hp { get; init; }
    public float Od { get; init; }
    public double StarRating { get; init; }
    public int TotalTimeMs { get; init; }
    public byte Mode { get; init; }
    public int BeatmapId { get; init; }
    public int BeatmapSetId { get; init; }
    public double Bpm { get; init; }
}

public static class OsuStableDatabase
{
    public static StableBeatmapEntry? FindByMd5(string stableDir, string md5Hash)
    {
        string dbPath = Path.Combine(stableDir, "osu!.db");
        if (!File.Exists(dbPath))
            return null;

        string target = md5Hash.Trim().ToLowerInvariant();
        foreach (var entry in EnumerateBeatmaps(dbPath))
        {
            if (entry.Md5Hash.Equals(target, StringComparison.OrdinalIgnoreCase))
                return entry;
        }

        return null;
    }

    public static List<StableBeatmapEntry> Search(string stableDir, string? query, int limit = 50)
    {
        string dbPath = Path.Combine(stableDir, "osu!.db");
        var results = new List<StableBeatmapEntry>();
        if (!File.Exists(dbPath))
            return results;

        string q = (query ?? string.Empty).Trim();
        foreach (var entry in EnumerateBeatmaps(dbPath))
        {
            if (string.IsNullOrEmpty(q) ||
                entry.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                entry.TitleUnicode.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                entry.Artist.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                entry.Creator.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                entry.Difficulty.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                entry.Tags.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                entry.SourceTag.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                entry.Md5Hash.Equals(q, StringComparison.OrdinalIgnoreCase))
            {
                results.Add(entry);
                if (results.Count >= limit)
                    break;
            }
        }

        return results;
    }

    public static List<SkinSummary> ListSkins(string stableDir)
    {
        var list = new List<SkinSummary>();
        string skinsDir = Path.Combine(stableDir, "Skins");
        if (!Directory.Exists(skinsDir))
            return list;

        foreach (string dir in Directory.GetDirectories(skinsDir))
        {
            string name = Path.GetFileName(dir);
            list.Add(new SkinSummary
            {
                Name = name,
                Source = "stable",
                PathOrId = dir
            });
        }

        return list;
    }

    public static List<LibraryCollectionItem> ReadCollections(string stableDir)
    {
        var list = new List<LibraryCollectionItem>();
        string colPath = Path.Combine(stableDir, "collection.db");
        if (!File.Exists(colPath))
            return list;

        try
        {
            using var fs = new FileStream(colPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length < 8)
                return list;
            using var br = new BinaryReader(fs, Encoding.UTF8);
            _ = br.ReadInt32(); // version
            int count = br.ReadInt32();
            if (count <= 0 || count > 100_000)
                return list;

            for (int i = 0; i < count && fs.Position < fs.Length; i++)
            {
                string name = ReadOsuString(br);
                int md5Count = br.ReadInt32();
                if (md5Count < 0 || md5Count > 1_000_000)
                    break;
                var md5s = new List<string>(Math.Min(md5Count, 4096));
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int j = 0; j < md5Count && fs.Position < fs.Length; j++)
                {
                    string h = ReadOsuString(br).Trim().ToLowerInvariant();
                    if (!string.IsNullOrEmpty(h) && seen.Add(h))
                        md5s.Add(h);
                }

                list.Add(new LibraryCollectionItem
                {
                    Name = string.IsNullOrWhiteSpace(name) ? $"Collection #{i + 1}" : name,
                    BeatmapMd5s = md5s,
                    Count = md5s.Count
                });
            }
        }
        catch
        {
            // Return whatever valid collections were read
        }

        return list;
    }

    public static LibrarySnapshot LoadFullLibrary(string stableDir)
    {
        var snapshot = new LibrarySnapshot
        {
            Source = "stable",
            DataDir = stableDir
        };

        string dbPath = Path.Combine(stableDir, "osu!.db");
        if (!File.Exists(dbPath))
            return snapshot;

        // 1. Collections
        var collections = ReadCollections(stableDir);
        snapshot.Collections = collections;
        var md5ToCollections = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var col in collections)
        {
            foreach (string md5 in col.BeatmapMd5s)
            {
                if (!md5ToCollections.TryGetValue(md5, out var cList))
                {
                    cList = new List<string>();
                    md5ToCollections[md5] = cList;
                }
                cList.Add(col.Name);
            }
        }

        // 2. Beatmaps from osu!.db
        string songsDir = OsuPathDetector.GetStableSongsDir(stableDir);
        var beatmapMap = new Dictionary<string, LibraryBeatmapItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in EnumerateBeatmaps(dbPath))
        {
            string md5 = (entry.Md5Hash ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(md5))
                continue;

            string osuFullPath = string.IsNullOrEmpty(entry.FolderName) || string.IsNullOrEmpty(entry.OsuFileName)
                ? string.Empty
                : Path.Combine(songsDir, entry.FolderName, entry.OsuFileName);

            string setKey = !string.IsNullOrEmpty(entry.FolderName)
                ? $"stb:{entry.FolderName.ToLowerInvariant()}"
                : (entry.BeatmapSetId > 0 ? $"id:{entry.BeatmapSetId}" : $"meta:{entry.Artist}|{entry.Title}|{entry.Creator}".ToLowerInvariant());

            var item = new LibraryBeatmapItem
            {
                Source = "stable",
                SetKey = setKey,
                Md5 = md5,
                Title = entry.Title,
                TitleUnicode = entry.TitleUnicode,
                Artist = entry.Artist,
                ArtistUnicode = entry.ArtistUnicode,
                Creator = entry.Creator,
                Version = entry.Difficulty,
                SourceTag = entry.SourceTag,
                Tags = entry.Tags,
                Mode = entry.Mode,
                ModeName = OsuPathDetector.ModeName(entry.Mode),
                StarRating = entry.StarRating,
                Bpm = entry.Bpm,
                Ar = entry.Ar,
                Cs = entry.Cs,
                Od = entry.Od,
                Hp = entry.Hp,
                LengthMs = entry.TotalTimeMs,
                DrainTimeSec = entry.DrainTimeSec,
                ObjectCount = entry.ObjectCount,
                RankedStatus = entry.RankedStatus,
                RankedStatusName = MapStableRankedStatus(entry.RankedStatus),
                BeatmapId = entry.BeatmapId,
                BeatmapSetId = entry.BeatmapSetId,
                LastPlayedUtc = FormatTicksUtc(entry.LastPlayedTicks),
                DateAddedUtc = FormatTicksUtc(entry.LastModTicks),
                BestGrade = MapStableGradeByte(entry.BestGradeByte),
                Collections = md5ToCollections.TryGetValue(md5, out var cols) ? cols : new List<string>(),
                OsuFilePath = osuFullPath
            };

            snapshot.Beatmaps.Add(item);
            beatmapMap.TryAdd(md5, item);
        }

        // 3. Index local .osr files in Data\r and Replays\
        var dataRIndex = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // "{md5}-{ticks}" -> path
        var dataRByMd5 = new Dictionary<string, List<(long Ticks, string Path)>>(StringComparer.OrdinalIgnoreCase);
        var allDataRPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        string dataRDir = Path.Combine(stableDir, "Data", "r");
        if (Directory.Exists(dataRDir))
        {
            foreach (string osr in Directory.EnumerateFiles(dataRDir, "*.osr"))
            {
                allDataRPaths.Add(osr);
                string stem = Path.GetFileNameWithoutExtension(osr);
                int dash = stem.IndexOf('-');
                if (dash == 32 && long.TryParse(stem[(dash + 1)..], out long ticks))
                {
                    string md5 = stem[..32].ToLowerInvariant();
                    dataRIndex[$"{md5}-{ticks}"] = osr;
                    if (!dataRByMd5.TryGetValue(md5, out var list))
                    {
                        list = new List<(long, string)>();
                        dataRByMd5[md5] = list;
                    }
                    list.Add((ticks, osr));
                }
            }
        }

        var standaloneOsrFiles = new List<(string Path, ReplayInspector.RawOsrHeader Header)>();
        var replayHashToPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string sub in new[] { "Replays", "Exports" })
        {
            string dir = Path.Combine(stableDir, sub);
            if (!Directory.Exists(dir)) continue;
            foreach (string osr in Directory.EnumerateFiles(dir, "*.osr"))
            {
                try
                {
                    var hdr = ReplayInspector.ReadRawHeader(osr);
                    standaloneOsrFiles.Add((osr, hdr));
                    if (!string.IsNullOrEmpty(hdr.ReplayHash))
                        replayHashToPath.TryAdd(hdr.ReplayHash.ToLowerInvariant(), osr);
                }
                catch { }
            }
        }

        // 4. Scores from scores.db
        var usedReplayPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenScoreKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string scoresDbPath = Path.Combine(stableDir, "scores.db");
        if (File.Exists(scoresDbPath))
        {
            try
            {
                using var fs = new FileStream(scoresDbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var br = new BinaryReader(fs, Encoding.UTF8);
                if (fs.Length >= 8)
                {
                    _ = br.ReadInt32(); // version
                    int bmCount = br.ReadInt32();
                    for (int b = 0; b < bmCount && fs.Position < fs.Length; b++)
                    {
                        string bmMd5 = ReadOsuString(br).Trim().ToLowerInvariant();
                        int sCount = br.ReadInt32();
                        for (int i = 0; i < sCount && fs.Position < fs.Length; i++)
                        {
                            byte mode = br.ReadByte();
                            _ = br.ReadInt32(); // version
                            string sMd5 = ReadOsuString(br).Trim().ToLowerInvariant();
                            string player = ReadOsuString(br);
                            string replayMd5 = ReadOsuString(br).Trim().ToLowerInvariant();
                            ushort c300 = br.ReadUInt16();
                            ushort c100 = br.ReadUInt16();
                            ushort c50 = br.ReadUInt16();
                            ushort cGeki = br.ReadUInt16();
                            ushort cKatu = br.ReadUInt16();
                            ushort cMiss = br.ReadUInt16();
                            int totalScore = br.ReadInt32();
                            ushort maxCombo = br.ReadUInt16();
                            _ = br.ReadBoolean(); // perfect
                            int mods = br.ReadInt32();
                            _ = ReadOsuString(br); // hp graph
                            long ticks = br.ReadInt64();
                            _ = br.ReadInt32(); // -1
                            _ = br.ReadInt64(); // online id
                            if ((mods & (1 << 23)) != 0 && fs.Position + 8 <= fs.Length)
                                _ = br.ReadDouble();

                            string md5 = string.IsNullOrEmpty(sMd5) ? bmMd5 : sMd5;
                            string replayPath = string.Empty;

                            // osu!stable names Data\r files as "{md5}-{DateTime.ToFileTimeUtc()}.osr"
                            // where FileTimeUtc = DateTime.Ticks - 504_911_232_000_000_000L (epoch 1601-01-01).
                            const long FileTimeOffsetTicks = 504_911_232_000_000_000L;
                            long fileTimeTicks = ticks > FileTimeOffsetTicks ? ticks - FileTimeOffsetTicks : ticks;

                            if (dataRIndex.TryGetValue($"{md5}-{fileTimeTicks}", out string? exactFileTimePath))
                            {
                                replayPath = exactFileTimePath;
                            }
                            else if (dataRIndex.TryGetValue($"{md5}-{ticks}", out string? exactPath))
                            {
                                replayPath = exactPath;
                            }
                            else if (!string.IsNullOrEmpty(replayMd5) && replayHashToPath.TryGetValue(replayMd5, out string? repHashPath))
                            {
                                replayPath = repHashPath;
                            }
                            else if (dataRByMd5.TryGetValue(md5, out var candidates))
                            {
                                // Match closest timestamp within 2 seconds (20_000_000 ticks) against FileTimeUtc or raw Ticks
                                var nearest = candidates
                                    .OrderBy(c => Math.Min(Math.Abs(c.Ticks - fileTimeTicks), Math.Abs(c.Ticks - ticks)))
                                    .FirstOrDefault(c => Math.Min(Math.Abs(c.Ticks - fileTimeTicks), Math.Abs(c.Ticks - ticks)) <= 20_000_000L);
                                if (!string.IsNullOrEmpty(nearest.Path))
                                    replayPath = nearest.Path;
                            }

                            bool hasReplay = !string.IsNullOrEmpty(replayPath) && File.Exists(replayPath);
                            if (hasReplay)
                                usedReplayPaths.Add(replayPath);

                            double acc01 = ComputeAccuracy(mode, cGeki, c300, cKatu, c100, c50, cMiss);
                            var rank = ComputeRank(mode, acc01, c300, c100, c50, cMiss, mods);

                            beatmapMap.TryGetValue(md5, out var bm);
                            var scoreItem = new LibraryScoreItem
                            {
                                ScoreId = $"stb:{md5}:{ticks}:{totalScore}",
                                Source = "stable",
                                BeatmapMd5 = md5,
                                Mode = mode,
                                ModeName = OsuPathDetector.ModeName(mode),
                                PlayerName = string.IsNullOrWhiteSpace(player) ? "Guest" : player,
                                TotalScore = totalScore,
                                LegacyTotalScore = totalScore,
                                MaxCombo = maxCombo,
                                Accuracy = Math.Round(acc01 * 100.0, 2),
                                Grade = rank.ToString(),
                                Mods = ReplayInspector.DecodeLegacyModAcronyms(mods),
                                LegacyMods = mods,
                                CountGeki = cGeki,
                                Count300 = c300,
                                CountKatu = cKatu,
                                Count100 = c100,
                                Count50 = c50,
                                CountMiss = cMiss,
                                DateUtc = FormatTicksUtc(ticks),
                                HasReplay = hasReplay,
                                ReplayPath = hasReplay ? replayPath : string.Empty,
                                BeatmapTitle = bm?.Title ?? md5,
                                BeatmapArtist = bm?.Artist ?? string.Empty,
                                BeatmapVersion = bm?.Version ?? string.Empty,
                                BeatmapCreator = bm?.Creator ?? string.Empty,
                                BeatmapStarRating = bm?.StarRating ?? 0
                            };

                            seenScoreKeys.Add($"{md5}|{ticks}|{totalScore}");
                            snapshot.Scores.Add(scoreItem);
                            if (bm != null)
                            {
                                bm.ScoreCount++;
                                if (hasReplay) bm.ReplayCount++;
                                bm.BestGrade = PickBetterGrade(bm.BestGrade, scoreItem.Grade);
                            }
                        }
                    }
                }
            }
            catch { }
        }

        // 5. Add any remaining standalone .osr files in Replays/ or Data/r/ that weren't in scores.db
        void AddUnmatchedOsr(string osrPath, ReplayInspector.RawOsrHeader hdr)
        {
            if (usedReplayPaths.Contains(osrPath))
                return;
            string md5 = (hdr.BeatmapMd5 ?? string.Empty).Trim().ToLowerInvariant();
            string key = $"{md5}|{hdr.TimestampTicks}|{hdr.TotalScore}";
            if (seenScoreKeys.Contains(key))
                return;

            usedReplayPaths.Add(osrPath);
            seenScoreKeys.Add(key);

            double acc01 = ComputeAccuracy(hdr.Mode, hdr.CountGeki, hdr.Count300, hdr.CountKatu, hdr.Count100, hdr.Count50, hdr.CountMiss);
            var rank = ComputeRank(hdr.Mode, acc01, hdr.Count300, hdr.Count100, hdr.Count50, hdr.CountMiss, hdr.LegacyMods);
            beatmapMap.TryGetValue(md5, out var bm);

            var scoreItem = new LibraryScoreItem
            {
                ScoreId = $"stb-osr:{Path.GetFileName(osrPath)}",
                Source = "stable",
                BeatmapMd5 = md5,
                Mode = hdr.Mode,
                ModeName = OsuPathDetector.ModeName(hdr.Mode),
                PlayerName = string.IsNullOrWhiteSpace(hdr.PlayerName) ? "Guest" : hdr.PlayerName,
                TotalScore = hdr.TotalScore,
                LegacyTotalScore = hdr.TotalScore,
                MaxCombo = hdr.MaxCombo,
                Accuracy = Math.Round(acc01 * 100.0, 2),
                Grade = rank.ToString(),
                Mods = ReplayInspector.DecodeLegacyModAcronyms(hdr.LegacyMods),
                LegacyMods = hdr.LegacyMods,
                CountGeki = hdr.CountGeki,
                Count300 = hdr.Count300,
                CountKatu = hdr.CountKatu,
                Count100 = hdr.Count100,
                Count50 = hdr.Count50,
                CountMiss = hdr.CountMiss,
                DateUtc = FormatTicksUtc(hdr.TimestampTicks),
                HasReplay = true,
                ReplayPath = osrPath,
                BeatmapTitle = bm?.Title ?? md5,
                BeatmapArtist = bm?.Artist ?? string.Empty,
                BeatmapVersion = bm?.Version ?? string.Empty,
                BeatmapCreator = bm?.Creator ?? string.Empty,
                BeatmapStarRating = bm?.StarRating ?? 0
            };

            snapshot.Scores.Add(scoreItem);
            if (bm != null)
            {
                bm.ScoreCount++;
                bm.ReplayCount++;
                bm.BestGrade = PickBetterGrade(bm.BestGrade, scoreItem.Grade);
            }
        }

        foreach (var (path, hdr) in standaloneOsrFiles)
            AddUnmatchedOsr(path, hdr);

        foreach (string osr in allDataRPaths)
        {
            if (usedReplayPaths.Contains(osr))
                continue;
            try
            {
                var hdr = ReplayInspector.ReadRawHeader(osr);
                AddUnmatchedOsr(osr, hdr);
            }
            catch { }
        }

        snapshot.Scores.Sort((a, b) => string.CompareOrdinal(b.DateUtc, a.DateUtc));
        return snapshot;
    }

    public static IEnumerable<StableBeatmapEntry> EnumerateBeatmaps(string dbPath)
    {
        using var fs = new FileStream(dbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var br = new BinaryReader(fs, Encoding.UTF8);

        int version = br.ReadInt32();
        _ = br.ReadInt32(); // folder count
        _ = br.ReadBoolean(); // account unlocked
        _ = br.ReadInt64(); // unlock date
        _ = ReadOsuString(br); // player name
        int count = br.ReadInt32();

        for (int i = 0; i < count; i++)
        {
            if (version < 20191106)
                _ = br.ReadInt32(); // entry size

            string artist = ReadOsuString(br);
            string artistU = ReadOsuString(br);
            string title = ReadOsuString(br);
            string titleU = ReadOsuString(br);
            string creator = ReadOsuString(br);
            string difficulty = ReadOsuString(br);
            string audio = ReadOsuString(br);
            string md5 = ReadOsuString(br);
            string osuFile = ReadOsuString(br);
            byte rankedStatus = br.ReadByte();
            ushort hitCircles = br.ReadUInt16();
            ushort sliders = br.ReadUInt16();
            ushort spinners = br.ReadUInt16();
            long lastModTicks = br.ReadInt64();

            float ar = version < 20140609 ? br.ReadByte() : br.ReadSingle();
            float cs = version < 20140609 ? br.ReadByte() : br.ReadSingle();
            float hp = version < 20140609 ? br.ReadByte() : br.ReadSingle();
            float od = version < 20140609 ? br.ReadByte() : br.ReadSingle();
            _ = br.ReadDouble(); // slider velocity

            double nomodStar = 0;
            double[] modeStars = new double[4];
            if (version >= 20140609)
            {
                for (int m = 0; m < 4; m++)
                {
                    int pairCount = br.ReadInt32();
                    for (int j = 0; j < pairCount; j++)
                    {
                        byte keyType = br.ReadByte(); // 0x08
                        int modBits = br.ReadInt32();
                        byte valType = br.ReadByte(); // 0x0c (float, >=20250107) or 0x0d (double)
                        double val = valType == 0x0c ? br.ReadSingle() : br.ReadDouble();
                        if (modBits == 0)
                            modeStars[m] = val;
                    }
                }
            }

            int drainTimeSec = br.ReadInt32();
            int totalTime = br.ReadInt32();
            _ = br.ReadInt32(); // preview point

            int tpCount = br.ReadInt32();
            double firstBpm = 0;
            for (int t = 0; t < tpCount; t++)
            {
                double beatLen = br.ReadDouble();
                _ = br.ReadDouble(); // offset
                bool inherited = br.ReadBoolean();
                if (inherited && beatLen > 0 && firstBpm == 0)
                    firstBpm = Math.Round(60000.0 / beatLen, 2);
            }

            int beatmapId = br.ReadInt32();
            int beatmapSetId = br.ReadInt32();
            _ = br.ReadInt32(); // thread id
            byte[] grades = br.ReadBytes(4); // std, taiko, catch, mania grades
            _ = br.ReadInt16(); // local offset
            _ = br.ReadSingle(); // stack leniency
            byte mode = br.ReadByte();
            string sourceTag = ReadOsuString(br);
            string tags = ReadOsuString(br);
            _ = br.ReadInt16(); // online offset
            _ = ReadOsuString(br); // title font
            bool unplayed = br.ReadBoolean();
            long lastPlayedTicks = br.ReadInt64();
            _ = br.ReadBoolean(); // isOsz2
            string folderName = ReadOsuString(br);
            _ = br.ReadInt64(); // last checked
            _ = br.ReadBytes(5); // ignore sound/skin/storyboard/video/visual override
            if (version < 20140609)
                _ = br.ReadInt16();
            _ = br.ReadInt32(); // last mod time
            _ = br.ReadByte(); // mania scroll speed

            if (mode < 4)
                nomodStar = modeStars[mode];
            byte gradeByte = mode < 4 ? grades[mode] : (byte)9;

            yield return new StableBeatmapEntry
            {
                Artist = artist,
                ArtistUnicode = string.IsNullOrEmpty(artistU) ? artist : artistU,
                Title = title,
                TitleUnicode = string.IsNullOrEmpty(titleU) ? title : titleU,
                Creator = creator,
                Difficulty = difficulty,
                AudioFile = audio,
                Md5Hash = md5,
                OsuFileName = osuFile,
                FolderName = folderName,
                SourceTag = sourceTag,
                Tags = tags,
                RankedStatus = rankedStatus,
                ObjectCount = hitCircles + sliders + spinners,
                DrainTimeSec = drainTimeSec,
                LastModTicks = lastModTicks,
                LastPlayedTicks = lastPlayedTicks,
                Unplayed = unplayed,
                BestGradeByte = gradeByte,
                Ar = ar,
                Cs = cs,
                Hp = hp,
                Od = od,
                StarRating = Math.Round(nomodStar, 2),
                TotalTimeMs = totalTime,
                Mode = mode,
                BeatmapId = beatmapId,
                BeatmapSetId = beatmapSetId,
                Bpm = firstBpm
            };
        }
    }

    private static string MapStableRankedStatus(byte status) => status switch
    {
        1 => "Unsubmitted",
        2 => "Pending",
        4 => "Ranked",
        5 => "Approved",
        6 => "Qualified",
        7 => "Loved",
        _ => "Unknown"
    };

    private static string MapStableGradeByte(byte g) => g switch
    {
        0 => "XH",
        1 => "SH",
        2 => "X",
        3 => "S",
        4 => "A",
        5 => "B",
        6 => "C",
        7 => "D",
        _ => string.Empty
    };

    private static string FormatTicksUtc(long ticks)
    {
        if (ticks <= 0)
            return string.Empty;
        try
        {
            return new DateTime(Math.Clamp(ticks, DateTime.MinValue.Ticks, DateTime.MaxValue.Ticks), DateTimeKind.Utc)
                .ToString("O");
        }
        catch
        {
            return string.Empty;
        }
    }

    internal static string PickBetterGrade(string current, string candidate)
    {
        static int RankPriority(string g) => g.ToUpperInvariant() switch
        {
            "XH" => 8,
            "X" => 7,
            "SH" => 6,
            "S" => 5,
            "A" => 4,
            "B" => 3,
            "C" => 2,
            "D" => 1,
            _ => 0
        };
        return RankPriority(candidate) > RankPriority(current) ? candidate : current;
    }

    private static double ComputeAccuracy(int mode, int geki, int c300, int katu, int c100, int c50, int miss)
    {
        double total = mode switch
        {
            1 => c300 + c100 + miss,
            2 => c300 + c100 + c50 + katu + miss,
            3 => geki + c300 + katu + c100 + c50 + miss,
            _ => c300 + c100 + c50 + miss
        };
        if (total <= 0)
            return 1.0;

        double num = mode switch
        {
            1 => c300 + c100 * 0.5,
            2 => c300 + c100 + c50,
            3 => (geki + c300) * 300.0 + katu * 200.0 + c100 * 100.0 + c50 * 50.0,
            _ => c300 * 300.0 + c100 * 100.0 + c50 * 50.0
        };
        double denom = mode is 1 or 2 ? total : total * 300.0;
        return Math.Clamp(num / denom, 0.0, 1.0);
    }

    internal static ScoreRank ComputeRank(int mode, double acc, int c300, int c100, int c50, int miss, int mods)
    {
        bool silver = (mods & (1 << 3)) != 0 || (mods & (1 << 10)) != 0; // HD or FL
        if (acc >= 0.9999 && miss == 0)
            return silver ? ScoreRank.XH : ScoreRank.X;

        // osu!mania (mode 3)
        if (mode == 3)
        {
            if (acc >= 0.95) return silver ? ScoreRank.SH : ScoreRank.S;
            if (acc >= 0.90) return ScoreRank.A;
            if (acc >= 0.80) return ScoreRank.B;
            if (acc >= 0.70) return ScoreRank.C;
            return ScoreRank.D;
        }

        // osu!catch (mode 2)
        if (mode == 2)
        {
            if (acc > 0.98) return silver ? ScoreRank.SH : ScoreRank.S;
            if (acc > 0.94) return ScoreRank.A;
            if (acc > 0.90) return ScoreRank.B;
            if (acc > 0.85) return ScoreRank.C;
            return ScoreRank.D;
        }

        // osu!taiko (mode 1)
        if (mode == 1)
        {
            double totalTaiko = Math.Max(1, c300 + c100 + miss);
            double rGreat = c300 / totalTaiko;
            if (rGreat > 0.9 && miss == 0)
                return silver ? ScoreRank.SH : ScoreRank.S;
            if ((rGreat > 0.8 && miss == 0) || rGreat > 0.9)
                return ScoreRank.A;
            if ((rGreat > 0.7 && miss == 0) || rGreat > 0.8)
                return ScoreRank.B;
            if (rGreat > 0.6)
                return ScoreRank.C;
            return ScoreRank.D;
        }

        // osu!standard (mode 0)
        double total = Math.Max(1, c300 + c100 + c50 + miss);
        double r300 = c300 / total;
        double r50 = c50 / total;
        if (r300 > 0.9 && r50 <= 0.01 && miss == 0)
            return silver ? ScoreRank.SH : ScoreRank.S;
        if ((r300 > 0.8 && miss == 0) || r300 > 0.9)
            return ScoreRank.A;
        if ((r300 > 0.7 && miss == 0) || r300 > 0.8)
            return ScoreRank.B;
        if (r300 > 0.6)
            return ScoreRank.C;
        return ScoreRank.D;
    }

    private static string ReadOsuString(BinaryReader br)
    {
        byte indicator = br.ReadByte();
        if (indicator == 0x00)
            return string.Empty;
        if (indicator != 0x0b)
            throw new InvalidDataException($"Invalid osu! string prefix byte: 0x{indicator:X2}");

        int length = ReadUleb128(br);
        byte[] bytes = br.ReadBytes(length);
        return Encoding.UTF8.GetString(bytes);
    }

    private static int ReadUleb128(BinaryReader br)
    {
        int result = 0;
        int shift = 0;
        while (true)
        {
            byte b = br.ReadByte();
            result |= (b & 0x7f) << shift;
            if ((b & 0x80) == 0)
                break;
            shift += 7;
        }
        return result;
    }
}
