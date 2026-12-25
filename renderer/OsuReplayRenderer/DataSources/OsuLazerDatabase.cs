using osu.Game.Beatmaps;
using osu.Game.Database;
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
}
