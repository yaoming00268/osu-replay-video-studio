using System.Text;
using osu.Game.Beatmaps;
using osu.Game.Rulesets;
using osu.Game.Rulesets.Catch;
using osu.Game.Rulesets.Mania;
using osu.Game.Rulesets.Osu;
using osu.Game.Rulesets.Scoring;
using osu.Game.Rulesets.Taiko;
using osu.Game.Scoring;
using osu.Game.Scoring.Legacy;
using OsuReplayRenderer.Models;

namespace OsuReplayRenderer.DataSources;

public sealed class BuiltinRulesetStore : RulesetStore
{
    private readonly List<RulesetInfo> rulesets = new()
    {
        new OsuRuleset().RulesetInfo,
        new TaikoRuleset().RulesetInfo,
        new CatchRuleset().RulesetInfo,
        new ManiaRuleset().RulesetInfo
    };

    public override IEnumerable<RulesetInfo> AvailableRulesets => rulesets;
}

public sealed class CustomLegacyScoreDecoder : LegacyScoreDecoder
{
    private readonly WorkingBeatmap workingBeatmap;

    public CustomLegacyScoreDecoder(WorkingBeatmap workingBeatmap)
    {
        this.workingBeatmap = workingBeatmap;
    }

    protected override Ruleset GetRuleset(int rulesetId) => CreateRuleset(rulesetId);

    protected override WorkingBeatmap GetBeatmap(string md5Hash) => workingBeatmap;

    public static Ruleset CreateRuleset(int rulesetId) => rulesetId switch
    {
        0 => new OsuRuleset(),
        1 => new TaikoRuleset(),
        2 => new CatchRuleset(),
        3 => new ManiaRuleset(),
        _ => throw new ArgumentOutOfRangeException(nameof(rulesetId), $"Unsupported ruleset id: {rulesetId}")
    };
}

public static class ReplayInspector
{
    public static ReplaySummary Inspect(
        string replayPath,
        string? explicitBeatmapPath = null,
        string? lazerDataDir = null,
        string? stableDir = null,
        string preferredSource = "auto")
    {
        if (!File.Exists(replayPath))
            throw new FileNotFoundException("Replay file not found", replayPath);

        // Read raw header first (fast and works even if beatmap is not found yet!)
        var header = ReadRawHeader(replayPath);

        using var resolved = BeatmapResolver.Resolve(explicitBeatmapPath, header.BeatmapMd5, lazerDataDir, stableDir, preferredSource);

        Score? decodedScore = null;
        if (resolved != null)
        {
            string? osuPath = resolved.ResolveDiskPath(resolved.OsuFilename);
            if (osuPath != null)
            {
                var flatWorking = new FlatWorkingBeatmap(osuPath);
                var decoder = new CustomLegacyScoreDecoder(flatWorking);
                using var fs = File.OpenRead(replayPath);
                decodedScore = decoder.Parse(fs);
            }
        }

        if (decodedScore != null)
        {
            var info = decodedScore.ScoreInfo;
            var stats = info.Statistics;
            double replayDur = decodedScore.Replay.Frames.Count > 0
                ? decodedScore.Replay.Frames[^1].Time
                : resolved?.Summary.LengthMs ?? 0;

            return new ReplaySummary
            {
                ReplayPath = replayPath,
                Mode = header.Mode,
                ModeName = OsuPathDetector.ModeName(header.Mode),
                Version = header.Version,
                IsLazerReplay = header.Version >= 30000000,
                BeatmapMd5 = header.BeatmapMd5,
                PlayerName = info.User?.Username ?? header.PlayerName,
                Mods = ModDisplayFormatter.FormatOsuMods(info.Mods),
                LegacyMods = header.LegacyMods,
                TotalScore = info.TotalScore > 0 ? info.TotalScore : header.TotalScore,
                MaxCombo = info.MaxCombo > 0 ? info.MaxCombo : header.MaxCombo,
                Accuracy = Math.Round(info.Accuracy * 100.0, 2),
                Grade = info.Rank.ToString(),
                CountGeki = stats.GetValueOrDefault(HitResult.Perfect, header.CountGeki),
                Count300 = stats.GetValueOrDefault(HitResult.Great, header.Count300),
                CountKatu = stats.GetValueOrDefault(HitResult.Good, header.CountKatu),
                Count100 = stats.GetValueOrDefault(HitResult.Ok, header.Count100),
                Count50 = stats.GetValueOrDefault(HitResult.Meh, header.Count50),
                CountMiss = stats.GetValueOrDefault(HitResult.Miss, header.CountMiss),
                ReplayFrameCount = decodedScore.Replay.Frames.Count,
                ReplayDurationMs = replayDur,
                TimestampUtc = info.Date.UtcDateTime.ToString("O"),
                Beatmap = resolved?.Summary
            };
        }

        return new ReplaySummary
        {
            ReplayPath = replayPath,
            Mode = header.Mode,
            ModeName = OsuPathDetector.ModeName(header.Mode),
            Version = header.Version,
            IsLazerReplay = header.Version >= 30000000,
            BeatmapMd5 = header.BeatmapMd5,
            PlayerName = header.PlayerName,
            Mods = DecodeLegacyModAcronyms(header.LegacyMods),
            LegacyMods = header.LegacyMods,
            TotalScore = header.TotalScore,
            MaxCombo = header.MaxCombo,
            Accuracy = ComputeApproximateAccuracy(header),
            Grade = "?",
            CountGeki = header.CountGeki,
            Count300 = header.Count300,
            CountKatu = header.CountKatu,
            Count100 = header.Count100,
            Count50 = header.Count50,
            CountMiss = header.CountMiss,
            ReplayFrameCount = 0,
            ReplayDurationMs = resolved?.Summary.LengthMs ?? 0,
            TimestampUtc = new DateTime(header.TimestampTicks, DateTimeKind.Utc).ToString("O"),
            Beatmap = resolved?.Summary
        };
    }

    public sealed class RawOsrHeader
    {
        public byte Mode { get; init; }
        public int Version { get; init; }
        public string BeatmapMd5 { get; init; } = string.Empty;
        public string PlayerName { get; init; } = string.Empty;
        public string ReplayHash { get; init; } = string.Empty;
        public ushort Count300 { get; init; }
        public ushort Count100 { get; init; }
        public ushort Count50 { get; init; }
        public ushort CountGeki { get; init; }
        public ushort CountKatu { get; init; }
        public ushort CountMiss { get; init; }
        public int TotalScore { get; init; }
        public ushort MaxCombo { get; init; }
        public byte Perfect { get; init; }
        public int LegacyMods { get; init; }
        public long TimestampTicks { get; init; }
    }

    public static RawOsrHeader ReadRawHeader(string replayPath)
    {
        using var fs = File.OpenRead(replayPath);
        using var br = new BinaryReader(fs, Encoding.UTF8);

        byte mode = br.ReadByte();
        int version = br.ReadInt32();
        string beatmapMd5 = ReadOsuString(br);
        string playerName = ReadOsuString(br);
        string replayHash = ReadOsuString(br);
        ushort c300 = br.ReadUInt16();
        ushort c100 = br.ReadUInt16();
        ushort c50 = br.ReadUInt16();
        ushort cGeki = br.ReadUInt16();
        ushort cKatu = br.ReadUInt16();
        ushort cMiss = br.ReadUInt16();
        int totalScore = br.ReadInt32();
        ushort maxCombo = br.ReadUInt16();
        byte perfect = br.ReadByte();
        int mods = br.ReadInt32();
        _ = ReadOsuString(br); // life bar graph
        long timestampTicks = br.ReadInt64();

        return new RawOsrHeader
        {
            Mode = mode,
            Version = version,
            BeatmapMd5 = beatmapMd5,
            PlayerName = playerName,
            ReplayHash = replayHash,
            Count300 = c300,
            Count100 = c100,
            Count50 = c50,
            CountGeki = cGeki,
            CountKatu = cKatu,
            CountMiss = cMiss,
            TotalScore = totalScore,
            MaxCombo = maxCombo,
            Perfect = perfect,
            LegacyMods = mods,
            TimestampTicks = timestampTicks
        };
    }

    private static double ComputeApproximateAccuracy(RawOsrHeader h)
    {
        double total = h.Mode switch
        {
            0 => h.Count300 + h.Count100 + h.Count50 + h.CountMiss,
            1 => h.Count300 + h.Count100 + h.CountMiss,
            2 => h.Count300 + h.Count100 + h.Count50 + h.CountKatu + h.CountMiss,
            3 => h.CountGeki + h.Count300 + h.CountKatu + h.Count100 + h.Count50 + h.CountMiss,
            _ => 0
        };
        if (total <= 0) return 0;

        double acc = h.Mode switch
        {
            0 => (h.Count300 * 300.0 + h.Count100 * 100.0 + h.Count50 * 50.0) / (total * 300.0),
            1 => (h.Count300 + h.Count100 * 0.5) / total,
            2 => (h.Count300 + h.Count100 + h.Count50) / total,
            3 => ((h.CountGeki + h.Count300) * 300.0 + h.CountKatu * 200.0 + h.Count100 * 100.0 + h.Count50 * 50.0) / (total * 300.0),
            _ => 0
        };

        return Math.Round(acc * 100.0, 2);
    }

    public static string[] DecodeLegacyModAcronyms(int m)
    {
        var list = new List<string>();
        if ((m & (1 << 0)) != 0) list.Add("NF");
        if ((m & (1 << 1)) != 0) list.Add("EZ");
        if ((m & (1 << 2)) != 0) list.Add("TD");
        if ((m & (1 << 3)) != 0) list.Add("HD");
        if ((m & (1 << 4)) != 0) list.Add("HR");
        if ((m & (1 << 5)) != 0) list.Add("SD");
        if ((m & (1 << 9)) != 0) list.Add("NC");
        else if ((m & (1 << 6)) != 0) list.Add("DT");
        if ((m & (1 << 7)) != 0) list.Add("RX");
        if ((m & (1 << 8)) != 0) list.Add("HT");
        if ((m & (1 << 10)) != 0) list.Add("FL");
        if ((m & (1 << 11)) != 0) list.Add("AT");
        if ((m & (1 << 12)) != 0) list.Add("SO");
        if ((m & (1 << 13)) != 0) list.Add("AP");
        if ((m & (1 << 14)) != 0) list.Add("PF");
        if ((m & (1 << 15)) != 0) list.Add("4K");
        if ((m & (1 << 16)) != 0) list.Add("5K");
        if ((m & (1 << 17)) != 0) list.Add("6K");
        if ((m & (1 << 18)) != 0) list.Add("7K");
        if ((m & (1 << 19)) != 0) list.Add("8K");
        if ((m & (1 << 20)) != 0) list.Add("FI");
        if ((m & (1 << 21)) != 0) list.Add("RD");
        if ((m & (1 << 24)) != 0) list.Add("9K");
        if ((m & (1 << 25)) != 0) list.Add("CO");
        if ((m & (1 << 26)) != 0) list.Add("1K");
        if ((m & (1 << 27)) != 0) list.Add("3K");
        if ((m & (1 << 28)) != 0) list.Add("2K");
        if ((m & (1 << 29)) != 0) list.Add("V2");
        if ((m & (1 << 30)) != 0) list.Add("MR");
        return list.ToArray();
    }

    private static string ReadOsuString(BinaryReader br)
    {
        byte b = br.ReadByte();
        if (b == 0x00) return string.Empty;
        if (b != 0x0b) throw new InvalidDataException($"Invalid OSR string marker: 0x{b:X2}");

        int len = 0, shift = 0;
        while (true)
        {
            byte x = br.ReadByte();
            len |= (x & 0x7f) << shift;
            if ((x & 0x80) == 0) break;
            shift += 7;
        }
        return Encoding.UTF8.GetString(br.ReadBytes(len));
    }
}
