using System.Text.Json;
using osu.Game.Beatmaps;
using osu.Game.Database;
using osu.Game.Scoring;
using osu.Game.Skinning;
using OsuReplayRenderer.Models;
using Realms;

namespace OsuReplayRenderer.DataSources;

public sealed class LazerBeatmapRecord
{
    public BeatmapSummary Summary { get; init; } = new();
    public string OsuFilenameInSet { get; init; } = string.Empty;
    public Dictionary<string, string> FileMap { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class LazerSkinRecord
{
    public SkinSummary Summary { get; init; } = new();
    public Dictionary<string, string> FileMap { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// Safely reads osu!lazer's client.realm using a temporary read-only snapshot so it never locks or mutates
/// the user's live osu!lazer database.
/// </summary>
public static class OsuLazerDatabase
{
    private static Realm OpenReadOnlySnapshot(string lazerDataDir, out string tempRealmDir)
    {
        string sourceRealm = Path.Combine(lazerDataDir, "client.realm");
        if (!File.Exists(sourceRealm))
            throw new FileNotFoundException("osu!lazer client.realm not found", sourceRealm);

        tempRealmDir = Path.Combine(Path.GetTempPath(), "OsuReplayRenderer", "realm_ro_" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tempRealmDir);
        string copiedRealm = Path.Combine(tempRealmDir, "client.realm");

        using (var src = new FileStream(sourceRealm, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var dst = new FileStream(copiedRealm, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            src.CopyTo(dst);
        }

        // Open dynamically (schema-agnostic!) so we never fail on schema version mismatches across osu!lazer versions.
        var config = new RealmConfiguration(copiedRealm)
        {
            IsReadOnly = true,
            IsDynamic = true
        };

        return Realm.GetInstance(config);
    }

    private static void CleanupSnapshot(string tempRealmDir)
    {
        try
        {
            if (Directory.Exists(tempRealmDir))
                Directory.Delete(tempRealmDir, recursive: true);
        }
        catch
        {
            // Ignore cleanup errors on temp snapshot
        }
    }

    private static string ResolveHashedFilePath(string lazerDataDir, string sha256Hash)
    {
        if (string.IsNullOrEmpty(sha256Hash) || sha256Hash.Length < 2)
            return string.Empty;
        return Path.Combine(lazerDataDir, "files", sha256Hash[..1], sha256Hash[..2], sha256Hash);
    }

    public static LazerBeatmapRecord? FindBeatmapByMd5(string lazerDataDir, string md5Hash)
    {
        string sourceRealm = Path.Combine(lazerDataDir, "client.realm");
        if (!File.Exists(sourceRealm))
            return null;

        string target = md5Hash.Trim().ToLowerInvariant();
        string tempDir = string.Empty;
        try
        {
            using var realm = OpenReadOnlySnapshot(lazerDataDir, out tempDir);
            var beatmaps = realm.DynamicApi.All("Beatmap");
            foreach (dynamic bm in beatmaps)
            {
                string? bmMd5 = (string?)bm.MD5Hash;
                if (bmMd5 == null || !bmMd5.Equals(target, StringComparison.OrdinalIgnoreCase))
                    continue;

                return BuildBeatmapRecord(lazerDataDir, bm);
            }
        }
        finally
        {
            CleanupSnapshot(tempDir);
        }

        return null;
    }

    public static List<BeatmapSummary> SearchBeatmaps(string lazerDataDir, string? query, int limit = 50)
    {
        var results = new List<BeatmapSummary>();
        string sourceRealm = Path.Combine(lazerDataDir, "client.realm");
        if (!File.Exists(sourceRealm))
            return results;

        string q = (query ?? string.Empty).Trim();
        string tempDir = string.Empty;
        try
        {
            using var realm = OpenReadOnlySnapshot(lazerDataDir, out tempDir);
            var beatmaps = realm.DynamicApi.All("Beatmap");
            foreach (dynamic bm in beatmaps)
            {
                string title = (string?)bm.Metadata?.Title ?? string.Empty;
                string titleU = (string?)bm.Metadata?.TitleUnicode ?? title;
                string artist = (string?)bm.Metadata?.Artist ?? string.Empty;
                string creator = (string?)bm.Metadata?.Author?.Username ?? string.Empty;
                string diff = (string?)bm.DifficultyName ?? string.Empty;
                string md5 = (string?)bm.MD5Hash ?? string.Empty;

                if (string.IsNullOrEmpty(q) ||
                    title.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    titleU.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    artist.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    creator.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    diff.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    md5.Equals(q, StringComparison.OrdinalIgnoreCase))
                {
                    var rec = BuildBeatmapRecord(lazerDataDir, bm);
                    if (rec != null)
                        results.Add(rec.Summary);
                    if (results.Count >= limit)
                        break;
                }
            }
        }
        finally
        {
            CleanupSnapshot(tempDir);
        }

        return results;
    }

    public static List<SkinSummary> ListSkins(string lazerDataDir)
    {
        var list = new List<SkinSummary>();
        string sourceRealm = Path.Combine(lazerDataDir, "client.realm");
        if (!File.Exists(sourceRealm))
            return list;

        string tempDir = string.Empty;
        try
        {
            using var realm = OpenReadOnlySnapshot(lazerDataDir, out tempDir);
            var skins = realm.DynamicApi.All("Skin");
            foreach (dynamic s in skins)
            {
                bool protectedSkin = (bool)s.Protected;
                if (protectedSkin)
                    continue;
                string name = (string?)s.Name ?? "Unnamed Skin";
                Guid id = (Guid)s.ID;
                list.Add(new SkinSummary
                {
                    Name = name,
                    Source = "lazer",
                    PathOrId = $"lazer:{id}"
                });
            }
        }
        finally
        {
            CleanupSnapshot(tempDir);
        }

        return list;
    }

    public static LazerSkinRecord? FindSkinById(string lazerDataDir, string guidStr)
    {
        if (!Guid.TryParse(guidStr, out Guid targetId))
            return null;

        string sourceRealm = Path.Combine(lazerDataDir, "client.realm");
        if (!File.Exists(sourceRealm))
            return null;

        string tempDir = string.Empty;
        try
        {
            using var realm = OpenReadOnlySnapshot(lazerDataDir, out tempDir);
            var skins = realm.DynamicApi.All("Skin");
            foreach (dynamic s in skins)
            {
                Guid id = (Guid)s.ID;
                if (id != targetId)
                    continue;

                var fileMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (dynamic f in s.Files)
                {
                    string fname = (string?)f.Filename ?? string.Empty;
                    string hash = (string?)f.File?.Hash ?? string.Empty;
                    if (!string.IsNullOrEmpty(fname) && !string.IsNullOrEmpty(hash))
                    {
                        string path = ResolveHashedFilePath(lazerDataDir, hash);
                        if (File.Exists(path))
                            fileMap[fname.Replace('\\', '/')] = path;
                    }
                }

                return new LazerSkinRecord
                {
                    Summary = new SkinSummary
                    {
                        Name = (string?)s.Name ?? id.ToString(),
                        Source = "lazer",
                        PathOrId = $"lazer:{id}"
                    },
                    FileMap = fileMap
                };
            }
        }
        finally
        {
            CleanupSnapshot(tempDir);
        }

        return null;
    }

    private static LazerBeatmapRecord? BuildBeatmapRecord(string lazerDataDir, dynamic bm)
    {
        var fileMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string bmHash = (string?)bm.Hash ?? string.Empty;
        string osuFilename = string.Empty;

        dynamic? set = bm.BeatmapSet;
        if (set != null)
        {
            foreach (dynamic f in set.Files)
            {
                string fname = (string?)f.Filename ?? string.Empty;
                string fhash = (string?)f.File?.Hash ?? string.Empty;
                if (string.IsNullOrEmpty(fname) || string.IsNullOrEmpty(fhash))
                    continue;

                string norm = fname.Replace('\\', '/');
                string diskPath = ResolveHashedFilePath(lazerDataDir, fhash);
                if (File.Exists(diskPath))
                {
                    fileMap[norm] = diskPath;
                    if (fhash.Equals(bmHash, StringComparison.OrdinalIgnoreCase))
                        osuFilename = norm;
                }
            }
        }

        if (string.IsNullOrEmpty(osuFilename))
        {
            // Fallback: look up hashed file directly if hash present
            string directPath = ResolveHashedFilePath(lazerDataDir, bmHash);
            if (!File.Exists(directPath))
                return null;
            osuFilename = "beatmap.osu";
            fileMap[osuFilename] = directPath;
        }

        int mode = 0;
        try { mode = (int)bm.Ruleset.OnlineID; } catch { }

        string title = (string?)bm.Metadata?.Title ?? string.Empty;
        string titleU = (string?)bm.Metadata?.TitleUnicode ?? title;
        string artist = (string?)bm.Metadata?.Artist ?? string.Empty;
        string artistU = (string?)bm.Metadata?.ArtistUnicode ?? artist;
        string creator = (string?)bm.Metadata?.Author?.Username ?? string.Empty;
        string audio = (string?)bm.Metadata?.AudioFile ?? string.Empty;
        string bg = (string?)bm.Metadata?.BackgroundFile ?? string.Empty;

        float ar = 0, cs = 0, od = 0, hp = 0;
        try
        {
            ar = (float)bm.Difficulty.ApproachRate;
            cs = (float)bm.Difficulty.CircleSize;
            od = (float)bm.Difficulty.OverallDifficulty;
            hp = (float)bm.Difficulty.DrainRate;
        }
        catch { }

        double lengthMs = 0, bpm = 0, starRating = 0;
        int bmId = 0, setId = 0;
        try { lengthMs = (double)bm.Length; } catch { }
        try { bpm = Math.Round((double)bm.BPM, 2); } catch { }
        try { starRating = Math.Round((double)bm.StarRating, 2); } catch { }
        try { bmId = (int)bm.OnlineID; } catch { }
        try { setId = set != null ? (int)set.OnlineID : 0; } catch { }

        return new LazerBeatmapRecord
        {
            OsuFilenameInSet = osuFilename,
            FileMap = fileMap,
            Summary = new BeatmapSummary
            {
                Source = "lazer",
                Md5 = (string?)bm.MD5Hash ?? string.Empty,
                Title = title,
                TitleUnicode = string.IsNullOrEmpty(titleU) ? title : titleU,
                Artist = artist,
                ArtistUnicode = string.IsNullOrEmpty(artistU) ? artist : artistU,
                Creator = creator,
                Version = (string?)bm.DifficultyName ?? string.Empty,
                Mode = mode,
                ModeName = OsuPathDetector.ModeName(mode),
                LengthMs = lengthMs,
                Bpm = bpm,
                Ar = ar,
                Cs = cs,
                Od = od,
                Hp = hp,
                StarRating = starRating,
                AudioFilename = audio,
                BackgroundFilename = bg,
                OsuFilePath = fileMap.TryGetValue(osuFilename, out string? p) ? p : string.Empty,
                BeatmapId = bmId,
                BeatmapSetId = setId
            }
        };
    }

    public static LibrarySnapshot LoadFullLibrary(string lazerDataDir)
    {
        var snapshot = new LibrarySnapshot
        {
            Source = "lazer",
            DataDir = lazerDataDir
        };

        string sourceRealm = Path.Combine(lazerDataDir, "client.realm");
        if (!File.Exists(sourceRealm))
            return snapshot;

        string tempDir = string.Empty;
        try
        {
            using var realm = OpenReadOnlySnapshot(lazerDataDir, out tempDir);

            // 1. Collections (BeatmapCollection)
            var md5ToCollections = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (dynamic col in realm.DynamicApi.All("BeatmapCollection"))
                {
                    try
                    {
                        string name = (string?)col.Name ?? "Unnamed Collection";
                        var md5s = new List<string>();
                        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (object? rawHash in col.BeatmapMD5Hashes)
                        {
                            string h = (rawHash?.ToString() ?? string.Empty).Trim().ToLowerInvariant();
                            if (!string.IsNullOrEmpty(h) && seen.Add(h))
                            {
                                md5s.Add(h);
                                if (!md5ToCollections.TryGetValue(h, out var cList))
                                {
                                    cList = new List<string>();
                                    md5ToCollections[h] = cList;
                                }
                                cList.Add(name);
                            }
                        }
                        snapshot.Collections.Add(new LibraryCollectionItem
                        {
                            Name = name,
                            BeatmapMd5s = md5s,
                            Count = md5s.Count
                        });
                    }
                    catch { }
                }
            }
            catch { }

            // 2. Beatmaps
            var beatmapMap = new Dictionary<string, LibraryBeatmapItem>(StringComparer.OrdinalIgnoreCase);
            foreach (dynamic bm in realm.DynamicApi.All("Beatmap"))
            {
                try
                {
                    dynamic? set = bm.BeatmapSet;
                    bool deletePending = false;
                    try { if (set != null) deletePending = (bool)set.DeletePending; } catch { }
                    if (deletePending)
                        continue;

                    string md5 = ((string?)bm.MD5Hash ?? string.Empty).Trim().ToLowerInvariant();
                    if (string.IsNullOrEmpty(md5))
                        continue;

                    int mode = 0;
                    try { mode = Convert.ToInt32(bm.Ruleset.OnlineID); } catch { }

                    dynamic? meta = bm.Metadata;
                    string title = (string?)meta?.Title ?? string.Empty;
                    string titleU = (string?)meta?.TitleUnicode ?? title;
                    string artist = (string?)meta?.Artist ?? string.Empty;
                    string artistU = (string?)meta?.ArtistUnicode ?? artist;
                    string creator = (string?)meta?.Author?.Username ?? string.Empty;
                    string sourceTag = (string?)meta?.Source ?? string.Empty;
                    string tags = (string?)meta?.Tags ?? string.Empty;
                    string bgFile = (string?)meta?.BackgroundFile ?? string.Empty;

                    float ar = 0, cs = 0, od = 0, hp = 0;
                    try
                    {
                        ar = (float)bm.Difficulty.ApproachRate;
                        cs = (float)bm.Difficulty.CircleSize;
                        od = (float)bm.Difficulty.OverallDifficulty;
                        hp = (float)bm.Difficulty.DrainRate;
                    }
                    catch { }

                    double lengthMs = 0, bpm = 0, starRating = 0;
                    int bmId = 0, setId = 0, statusInt = 0, totalObjects = 0;
                    try { lengthMs = (double)bm.Length; } catch { }
                    try { bpm = Math.Round((double)bm.BPM, 2); } catch { }
                    try { starRating = Math.Round((double)bm.StarRating, 2); } catch { }
                    try { bmId = Convert.ToInt32(bm.OnlineID); } catch { }
                    try { if (set != null) setId = Convert.ToInt32(set.OnlineID); } catch { }
                    try { statusInt = Convert.ToInt32(bm.Status); } catch { }
                    try { totalObjects = Convert.ToInt32(bm.TotalObjectCount); } catch { }

                    string lastPlayedUtc = ExtractDateUtc(bm, "LastPlayed");
                    string dateAddedUtc = set != null ? ExtractDateUtc(set, "DateAdded") : string.Empty;

                    string bmHash = (string?)bm.Hash ?? string.Empty;
                    string osuPath = ResolveHashedFilePath(lazerDataDir, bmHash);
                    string bgPath = string.Empty;
                    if (!string.IsNullOrEmpty(bgFile) && set != null)
                    {
                        try
                        {
                            foreach (dynamic f in set!.Files)
                            {
                                string fname = (string?)f.Filename ?? string.Empty;
                                if (fname.Equals(bgFile, StringComparison.OrdinalIgnoreCase) ||
                                    Path.GetFileName(fname).Equals(Path.GetFileName(bgFile), StringComparison.OrdinalIgnoreCase))
                                {
                                    var fFile = f.File;
                                    string fhash = (string?)fFile?.Hash ?? string.Empty;
                                    string candidate = ResolveHashedFilePath(lazerDataDir, fhash);
                                    if (File.Exists(candidate))
                                    {
                                        bgPath = candidate;
                                        break;
                                    }
                                }
                            }
                        }
                        catch { }
                    }

                    string setKey = set != null
                        ? $"lazer:{set.ID}"
                        : (setId > 0 ? $"id:{setId}" : $"meta:{artist}|{title}|{creator}".ToLowerInvariant());

                    var item = new LibraryBeatmapItem
                    {
                        Source = "lazer",
                        SetKey = setKey,
                        Md5 = md5,
                        Title = title,
                        TitleUnicode = string.IsNullOrEmpty(titleU) ? title : titleU,
                        Artist = artist,
                        ArtistUnicode = string.IsNullOrEmpty(artistU) ? artist : artistU,
                        Creator = creator,
                        Version = (string?)bm.DifficultyName ?? string.Empty,
                        SourceTag = sourceTag,
                        Tags = tags,
                        Mode = mode,
                        ModeName = OsuPathDetector.ModeName(mode),
                        StarRating = starRating,
                        Bpm = bpm,
                        Ar = ar,
                        Cs = cs,
                        Od = od,
                        Hp = hp,
                        LengthMs = lengthMs,
                        DrainTimeSec = (int)Math.Round(lengthMs / 1000.0),
                        ObjectCount = totalObjects,
                        RankedStatus = statusInt,
                        RankedStatusName = MapLazerRankedStatus(statusInt),
                        BeatmapId = bmId,
                        BeatmapSetId = setId,
                        LastPlayedUtc = lastPlayedUtc,
                        DateAddedUtc = dateAddedUtc,
                        Collections = md5ToCollections.TryGetValue(md5, out var cols) ? cols : new List<string>(),
                        OsuFilePath = File.Exists(osuPath) ? osuPath : string.Empty,
                        BackgroundPath = bgPath
                    };

                    snapshot.Beatmaps.Add(item);
                    beatmapMap.TryAdd(md5, item);
                }
                catch { }
            }

            // 3. Scores
            foreach (dynamic score in realm.DynamicApi.All("Score"))
            {
                try
                {
                    bool deletePending = false;
                    try { deletePending = (bool)score.DeletePending; } catch { }
                    if (deletePending)
                        continue;

                    string md5 = ((string?)score.BeatmapInfo?.MD5Hash ?? string.Empty).Trim().ToLowerInvariant();
                    if (string.IsNullOrEmpty(md5))
                    {
                        try { md5 = ((string?)score.BeatmapHash ?? string.Empty).Trim().ToLowerInvariant(); } catch { }
                    }

                    int rulesetId = 0;
                    try { rulesetId = Convert.ToInt32(score.Ruleset.OnlineID); } catch { }

                    dynamic? user = score.User;
                    string username = (string?)user?.Username ?? "Guest";
                    int onlineUserId = 1;
                    try { if (user != null) onlineUserId = Convert.ToInt32(user.OnlineID); } catch { }

                    long totalScore = 0;
                    long? legacyScore = null;
                    int maxCombo = 0;
                    double acc01 = 0;
                    double? pp = null;
                    int rankInt = 0;
                    try { totalScore = Convert.ToInt64(score.TotalScore); } catch { }
                    try { object? rl = score.LegacyTotalScore; if (rl != null) legacyScore = Convert.ToInt64(rl); } catch { }
                    try { maxCombo = Convert.ToInt32(score.MaxCombo); } catch { }
                    try { acc01 = Convert.ToDouble(score.Accuracy); } catch { }
                    try { object? rp = score.PP; if (rp != null) pp = Math.Round(Convert.ToDouble(rp), 2); } catch { }
                    try { rankInt = Convert.ToInt32(score.Rank); } catch { }

                    var rank = Enum.IsDefined(typeof(ScoreRank), rankInt) ? (ScoreRank)rankInt : ScoreRank.D;
                    string dateUtc = ExtractDateUtc(score, "Date");
                    string modsJson = string.Empty;
                    string statsJson = string.Empty;
                    try { modsJson = (string?)score.Mods ?? string.Empty; } catch { }
                    try { statsJson = (string?)score.Statistics ?? string.Empty; } catch { }

                    string[] mods = ParseLazerModsAcronyms(modsJson);
                    ParseLazerStatistics(statsJson, out int geki, out int c300, out int katu, out int c100, out int c50, out int miss);

                    // Resolve stored replay file from Score.Files
                    string replayPath = string.Empty;
                    try
                    {
                        foreach (dynamic f in score.Files)
                        {
                            string fname = (string?)f.Filename ?? string.Empty;
                            var fFile = f.File;
                        string fhash = (string?)fFile?.Hash ?? string.Empty;
                            if (string.IsNullOrEmpty(fhash))
                                continue;
                            string candidate = ResolveHashedFilePath(lazerDataDir, fhash);
                            if (File.Exists(candidate))
                            {
                                replayPath = candidate;
                                if (fname.EndsWith(".osr", StringComparison.OrdinalIgnoreCase))
                                    break;
                            }
                        }
                    }
                    catch { }

                    bool hasReplay = !string.IsNullOrEmpty(replayPath) && File.Exists(replayPath);
                    string scoreId = string.Empty;
                    try { scoreId = $"lazer:{score.ID}"; } catch { scoreId = $"lazer:{md5}:{totalScore}"; }

                    beatmapMap.TryGetValue(md5, out var bm);
                    var scoreItem = new LibraryScoreItem
                    {
                        ScoreId = scoreId,
                        Source = "lazer",
                        BeatmapMd5 = md5,
                        Mode = rulesetId,
                        ModeName = OsuPathDetector.ModeName(rulesetId),
                        PlayerName = string.IsNullOrWhiteSpace(username) ? "Guest" : username,
                        OnlineUserId = onlineUserId > 0 ? onlineUserId : 1,
                        TotalScore = totalScore,
                        LegacyTotalScore = legacyScore,
                        MaxCombo = maxCombo,
                        Accuracy = Math.Round(Math.Clamp(acc01, 0.0, 1.0) * 100.0, 2),
                        Grade = rank.ToString(),
                        Pp = pp,
                        Mods = mods,
                        CountGeki = geki,
                        Count300 = c300,
                        CountKatu = katu,
                        Count100 = c100,
                        Count50 = c50,
                        CountMiss = miss,
                        DateUtc = dateUtc,
                        HasReplay = hasReplay,
                        ReplayPath = hasReplay ? replayPath : string.Empty,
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
                        if (hasReplay) bm.ReplayCount++;
                        bm.BestGrade = OsuStableDatabase.PickBetterGrade(bm.BestGrade, scoreItem.Grade);
                    }
                }
                catch { }
            }
        }
        finally
        {
            CleanupSnapshot(tempDir);
        }

        snapshot.Scores.Sort((a, b) => string.CompareOrdinal(b.DateUtc, a.DateUtc));
        return snapshot;
    }

    private static string MapLazerRankedStatus(int status) => status switch
    {
        -3 => "LocallyModified",
        -2 => "Graveyard",
        -1 => "WIP",
        0 => "Pending",
        1 => "Ranked",
        2 => "Approved",
        3 => "Qualified",
        4 => "Loved",
        _ => "Unknown"
    };

    private static string ExtractDateUtc(dynamic obj, string propName)
    {
        try
        {
            object? val = propName switch
            {
                "LastPlayed" => obj.LastPlayed,
                "DateAdded" => obj.DateAdded,
                "Date" => obj.Date,
                _ => null
            };
            if (val is DateTimeOffset dto && dto.Year > 1970)
                return dto.UtcDateTime.ToString("O");
            if (val is DateTime dt && dt.Year > 1970)
                return dt.ToUniversalTime().ToString("O");
        }
        catch { }
        return string.Empty;
    }

    private static string[] ParseLazerModsAcronyms(string modsJson)
    {
        if (string.IsNullOrWhiteSpace(modsJson))
            return Array.Empty<string>();
        try
        {
            using var doc = JsonDocument.Parse(modsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return Array.Empty<string>();
            var list = new List<string>();
            foreach (var elem in doc.RootElement.EnumerateArray())
            {
                if (elem.ValueKind == JsonValueKind.Object &&
                    elem.TryGetProperty("acronym", out var acr) &&
                    acr.ValueKind == JsonValueKind.String)
                {
                    string s = acr.GetString() ?? string.Empty;
                    if (!string.IsNullOrWhiteSpace(s))
                        list.Add(s);
                }
            }
            return list.ToArray();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private static void ParseLazerStatistics(
        string statsJson,
        out int geki,
        out int c300,
        out int katu,
        out int c100,
        out int c50,
        out int miss)
    {
        geki = c300 = katu = c100 = c50 = miss = 0;
        if (string.IsNullOrWhiteSpace(statsJson))
            return;
        try
        {
            using var doc = JsonDocument.Parse(statsJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return;
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Number)
                    continue;
                int v = prop.Value.GetInt32();
                switch (prop.Name.ToLowerInvariant())
                {
                    case "perfect": geki += v; break;
                    case "great": c300 += v; break;
                    case "good": katu += v; break;
                    case "ok": c100 += v; break;
                    case "meh": c50 += v; break;
                    case "miss": miss += v; break;
                }
            }
        }
        catch { }
    }
}
