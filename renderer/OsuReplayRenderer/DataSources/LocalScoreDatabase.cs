using System.Text;
using osu.Game.Scoring;
using Realms;

namespace OsuReplayRenderer.DataSources;

public sealed class LocalScoreRecord
{
    public string Username { get; init; } = string.Empty;
    public int OnlineUserId { get; set; } = 1;
    public int RulesetId { get; init; }
    public string BeatmapMd5 { get; init; } = string.Empty;
    public long TotalScore { get; init; }
    public long? LegacyTotalScore { get; init; }
    public int MaxCombo { get; init; }
    public double Accuracy { get; init; }
    public ScoreRank Rank { get; init; } = ScoreRank.D;
    public int CountGeki { get; init; }
    public int Count300 { get; init; }
    public int CountKatu { get; init; }
    public int Count100 { get; init; }
    public int Count50 { get; init; }
    public int CountMiss { get; init; }
    public string ModsJson { get; init; } = string.Empty;
    public int LegacyMods { get; init; }
    public DateTimeOffset DateUtc { get; init; } = DateTimeOffset.UtcNow;
    public string Source { get; init; } = "lazer";
}

/// <summary>
/// Reads local scores from both osu!lazer (client.realm read-only snapshot) and osu!stable (scores.db)
/// for populating the in-game leaderboard with authentic player names and OnlineIDs for avatar lookup.
/// </summary>
public static class LocalScoreDatabase
{
    public static List<LocalScoreRecord> LoadLocalScores(
        string beatmapMd5,
        int rulesetId,
        string? lazerDataDir,
        string? stableDir,
        out Dictionary<string, int> usernameToOnlineId,
        int maxResults = 50)
    {
        usernameToOnlineId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var results = new List<LocalScoreRecord>();
        string targetMd5 = (beatmapMd5 ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(targetMd5))
            return results;

        if (!string.IsNullOrEmpty(lazerDataDir))
        {
            try
            {
                LoadFromLazerRealm(lazerDataDir, targetMd5, rulesetId, results, usernameToOnlineId);
            }
            catch { }
        }

        if (!string.IsNullOrEmpty(stableDir))
        {
            try
            {
                LoadFromStableScoresDb(stableDir, targetMd5, rulesetId, results, usernameToOnlineId);
            }
            catch { }
        }

        // Deduplicate identical (Username, TotalScore, MaxCombo) entries and keep highest-scoring entries.
        var deduped = new List<LocalScoreRecord>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rec in results.OrderByDescending(r => r.TotalScore).ThenByDescending(r => r.MaxCombo))
        {
            string key = $"{rec.Username}|{rec.TotalScore}|{rec.MaxCombo}";
            if (seen.Add(key))
            {
                deduped.Add(rec);
                if (deduped.Count >= maxResults)
                    break;
            }
        }

        return deduped;
    }

    private static void LoadFromLazerRealm(
        string lazerDataDir,
        string targetMd5,
        int rulesetId,
        List<LocalScoreRecord> results,
        Dictionary<string, int> usernameToOnlineId)
    {
        string sourceRealm = Path.Combine(lazerDataDir, "client.realm");
        if (!File.Exists(sourceRealm))
            return;

        string tempDir = Path.Combine(
            Path.GetTempPath(),
            "OsuReplayRenderer",
            $"realm_scores_p{Environment.ProcessId}_{Guid.NewGuid().ToString("N")[..8]}");
        Directory.CreateDirectory(tempDir);
        string copiedRealm = Path.Combine(tempDir, "client.realm");

        try
        {
            using (var src = new FileStream(sourceRealm, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var dst = new FileStream(copiedRealm, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                src.CopyTo(dst);
            }

            var config = new RealmConfiguration(copiedRealm)
            {
                IsReadOnly = true,
                IsDynamic = true
            };

            using var realm = Realm.GetInstance(config);
            foreach (dynamic score in realm.DynamicApi.All("Score"))
            {
                try
                {
                    dynamic? user = score.User;
                    string username = (string?)user?.Username ?? "Guest";
                    int onlineId = 1;
                    try
                    {
                        if (user != null)
                            onlineId = Convert.ToInt32(user.OnlineID);
                    }
                    catch { }

                    if (onlineId > 1 && !string.IsNullOrWhiteSpace(username))
                    {
                        usernameToOnlineId[username] = onlineId;
                    }

                    bool deletePending = false;
                    try { deletePending = (bool)score.DeletePending; } catch { }
                    if (deletePending)
                        continue;

                    dynamic? bmInfo = score.BeatmapInfo;
                    string? bmMd5 = (string?)bmInfo?.MD5Hash;
                    if (string.IsNullOrEmpty(bmMd5) || !bmMd5.Equals(targetMd5, StringComparison.OrdinalIgnoreCase))
                        continue;

                    dynamic? ruleset = score.Ruleset;
                    int scoreRulesetId = -1;
                    try { if (ruleset != null) scoreRulesetId = Convert.ToInt32(ruleset.OnlineID); } catch { }
                    if (scoreRulesetId != rulesetId)
                        continue;

                    long totalScore = Convert.ToInt64(score.TotalScore);
                    long? legacyScore = null;
                    try
                    {
                        object? rawLeg = score.LegacyTotalScore;
                        if (rawLeg != null)
                            legacyScore = Convert.ToInt64(rawLeg);
                    }
                    catch { }

                    int maxCombo = Convert.ToInt32(score.MaxCombo);
                    double acc = Convert.ToDouble(score.Accuracy);
                    int rankInt = 0;
                    try { rankInt = Convert.ToInt32(score.Rank); } catch { }
                    var rank = Enum.IsDefined(typeof(ScoreRank), rankInt) ? (ScoreRank)rankInt : ScoreRank.D;

                    DateTimeOffset date = DateTimeOffset.UtcNow;
                    try
                    {
                        object? rawDate = score.Date;
                        if (rawDate is DateTimeOffset dto)
                            date = dto;
                        else if (rawDate is DateTime dt)
                            date = new DateTimeOffset(dt, TimeSpan.Zero);
                    }
                    catch { }

                    string modsJson = (string?)score.Mods ?? string.Empty;

                    results.Add(new LocalScoreRecord
                    {
                        Username = string.IsNullOrWhiteSpace(username) ? "Guest" : username,
                        OnlineUserId = onlineId > 0 ? onlineId : 1,
                        RulesetId = scoreRulesetId,
                        BeatmapMd5 = targetMd5,
                        TotalScore = totalScore,
                        LegacyTotalScore = legacyScore,
                        MaxCombo = maxCombo,
                        Accuracy = Math.Clamp(acc, 0.0, 1.0),
                        Rank = rank,
                        ModsJson = modsJson,
                        DateUtc = date,
                        Source = "lazer"
                    });
                }
                catch { }
            }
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

    private static void LoadFromStableScoresDb(
        string stableDir,
        string targetMd5,
        int rulesetId,
        List<LocalScoreRecord> results,
        Dictionary<string, int> usernameToOnlineId)
    {
        string dbPath = Path.Combine(stableDir, "scores.db");
        if (!File.Exists(dbPath))
            return;

        using var fs = new FileStream(dbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var br = new BinaryReader(fs, Encoding.UTF8);

        if (fs.Length < 8)
            return;

        _ = br.ReadInt32(); // version
        int beatmapCount = br.ReadInt32();

        for (int b = 0; b < beatmapCount && fs.Position < fs.Length; b++)
        {
            string md5 = ReadOsuString(br).ToLowerInvariant();
            int scoreCount = br.ReadInt32();
            bool matchBeatmap = md5 == targetMd5;

            for (int i = 0; i < scoreCount && fs.Position < fs.Length; i++)
            {
                byte mode = br.ReadByte();
                _ = br.ReadInt32(); // score version
                string sMd5 = ReadOsuString(br);
                string player = ReadOsuString(br);
                _ = ReadOsuString(br); // replay md5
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
                _ = ReadOsuString(br); // empty
                long ticks = br.ReadInt64();
                _ = br.ReadInt32(); // -1
                _ = br.ReadInt64(); // online id
                if ((mods & (1 << 23)) != 0 && fs.Position + 8 <= fs.Length)
                    _ = br.ReadDouble(); // target practice total accuracy

                if (!matchBeatmap || mode != rulesetId)
                    continue;

                double acc = ComputeAccuracy(mode, cGeki, c300, cKatu, c100, c50, cMiss);
                var rank = ComputeRank(mode, acc, c300, c50, cMiss, mods);
                int onlineId = usernameToOnlineId.TryGetValue(player, out int uid) ? uid : 1;
                DateTimeOffset dateUtc;
                try
                {
                    dateUtc = new DateTimeOffset(new DateTime(Math.Clamp(ticks, DateTime.MinValue.Ticks, DateTime.MaxValue.Ticks), DateTimeKind.Utc));
                }
                catch
                {
                    dateUtc = DateTimeOffset.UtcNow;
                }

                results.Add(new LocalScoreRecord
                {
                    Username = string.IsNullOrWhiteSpace(player) ? "Guest" : player,
                    OnlineUserId = onlineId,
                    RulesetId = mode,
                    BeatmapMd5 = string.IsNullOrEmpty(sMd5) ? md5 : sMd5.ToLowerInvariant(),
                    TotalScore = totalScore,
                    LegacyTotalScore = totalScore,
                    MaxCombo = maxCombo,
                    Accuracy = acc,
                    Rank = rank,
                    CountGeki = cGeki,
                    Count300 = c300,
                    CountKatu = cKatu,
                    Count100 = c100,
                    Count50 = c50,
                    CountMiss = cMiss,
                    LegacyMods = mods,
                    DateUtc = dateUtc,
                    Source = "stable"
                });
            }
        }
    }

    private static string ReadOsuString(BinaryReader br)
    {
        byte marker = br.ReadByte();
        if (marker == 0x00)
            return string.Empty;
        if (marker != 0x0b)
            return string.Empty;
        return br.ReadString();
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

    private static ScoreRank ComputeRank(int mode, double acc, int c300, int c50, int miss, int mods)
    {
        bool silver = (mods & (1 << 3)) != 0 || (mods & (1 << 10)) != 0; // HD or FL
        if (acc >= 0.9999 && miss == 0)
            return silver ? ScoreRank.XH : ScoreRank.X;

        if (mode == 3)
        {
            if (acc >= 0.95) return silver ? ScoreRank.SH : ScoreRank.S;
            if (acc >= 0.90) return ScoreRank.A;
            if (acc >= 0.80) return ScoreRank.B;
            if (acc >= 0.70) return ScoreRank.C;
            return ScoreRank.D;
        }

        double total = Math.Max(1, c300 + c50 + miss);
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
}
