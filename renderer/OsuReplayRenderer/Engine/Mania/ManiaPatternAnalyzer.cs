// Ported from LeoBlackMT/osumania_map_analyser (MIT License)
// Source: js/patterns/* (config, chart, chartVibro, primitives, patternsDef, findPatterns, clustering, categorise, summary)

using System.Globalization;

namespace OsuReplayRenderer.Engine.Mania;

public enum ManiaNoteCell : byte
{
    Nothing = 0,
    Normal = 1,
    HoldHead = 2,
    HoldBody = 3,
    HoldTail = 4
}

public enum PatternDirection : byte
{
    None = 0,
    Left = 1,
    Right = 2,
    Outwards = 3,
    Inwards = 4
}

public readonly record struct PatternBpmPoint(double TimeMs, int Meter, double MsPerBeat);
public readonly record struct PatternSvPoint(double TimeMs, double Multiplier);

public sealed class ManiaPatternClusterInfo
{
    public string Pattern { get; init; } = string.Empty;
    public string SpecificType { get; init; } = string.Empty;
    public string DisplayName => !string.IsNullOrEmpty(SpecificType) ? SpecificType : Pattern;
    public int RawBpm { get; init; }
    public int EffectiveBpm { get; init; }
    public bool Mixed { get; init; }
    public double AmountMs { get; init; }
    public double Importance { get; init; }
    public double SharePercent { get; init; }
}

public sealed class ManiaPatternReport
{
    public string Category { get; init; } = "Uncategorised";
    public string ModeTag { get; init; } = "RC"; // "RC", "LN", "HB", "Mix"
    public double LnPercent { get; init; }
    public double HbRowRatio { get; init; }
    public double SvAmount { get; init; }
    public bool HasSv => SvAmount > ManiaPatternAnalyzer.SvAmountThreshold;
    public bool IsVibro { get; init; }
    public List<ManiaPatternClusterInfo> TopClusters { get; init; } = new();
}

public static class ManiaPatternAnalyzer
{
    public const double SvAmountThreshold = 2000.0;
    private const double SvSpeedEps = 0.05;
    private const double SvExtremeBpmMin = 20.0;
    private const double SvExtremeBpmMax = 450.0;
    private const double SvExtremeBpmRatio = 4.0;
    private const double LnModeLowThreshold = 0.15;
    private const double LnModeHighThreshold = 0.90;
    private const double HbRowRatioThreshold = 0.10;
    private const double BpmClusterThreshold = 5.0;
    private const double PatternStabilityThreshold = 5.0;
    private const double ImportantClusterRatio = 0.50;
    private const double CategoryJsHsSecondaryRatio = 0.40;
    private const double ReleaseWithDwMultiplier = 0.80;
    private const double RcCoreLnScale = 0.30;
    private const double RcLnCoreScale = 0.0;
    private const double LongjackVibroRatioThreshold = 0.60;
    private const double LongjackVibroMinBpm = 180.0;
    private const double JackyMinBpm = 90.0;
    private const double ShieldMaxBeatRatio = 0.25;
    private const double InverseGapToleranceMs = 5.0;
    private const int InverseMinFilledLanes = 3;
    private const int ReleaseScanRows = 4;
    private const int ReleaseMinTailRows = 4;
    private const int ReleaseRollPoints = 2;
    private const int ReleaseFullMatchRows = 5;
    private const int JackyContextWindow = 6;
    private const double JackyFallbackMaxMspb = 185.0;
    private const int MatcherWindow = 8;

    private const string CoreStream = "Stream";
    private const string CoreChordstream = "Chordstream";
    private const string CoreJacks = "Jacks";
    private const string CoreCoordination = "Coordination";
    private const string CoreDensity = "Density";
    private const string CoreWildcard = "Wildcard";

    private static readonly string[] CorePatternList =
    [
        CoreStream, CoreChordstream, CoreJacks, CoreCoordination, CoreDensity, CoreWildcard
    ];

    private static readonly Dictionary<string, double> CoreRatingMultiplier = new(StringComparer.Ordinal)
    {
        [CoreStream] = 1.0 / 3.0,
        [CoreChordstream] = 0.65,
        [CoreJacks] = 0.9,
        [CoreCoordination] = 0.75,
        [CoreDensity] = 0.9,
        [CoreWildcard] = 1.0
    };

    private static readonly Dictionary<string, double> RcSubtypeBase = new(StringComparer.Ordinal)
    {
        ["Rolls"] = 1.0 / 3.0,
        ["Trills"] = 1.0 / 3.0,
        ["Minitrills"] = 1.0 / 3.0,
        ["Handstream"] = 0.65,
        ["Split Trill"] = 0.65,
        ["Jumptrill"] = 0.65,
        ["Jumpstream"] = 0.65,
        ["Brackets"] = 0.65,
        ["Double Stream"] = 0.65,
        ["Dense Chordstream"] = 0.65,
        ["Light Chordstream"] = 0.65,
        ["Chord Rolls"] = 0.65,
        ["Longjacks"] = 0.9,
        ["Quadstream"] = 0.9,
        ["Gluts"] = 0.9,
        ["Chordjacks"] = 0.9,
        ["Minijacks"] = 0.9
    };

    private static readonly Dictionary<string, Dictionary<string, double>> SubtypeMultiplierByMode = BuildSubtypeMultiplierTable();

    private static Dictionary<string, Dictionary<string, double>> BuildSubtypeMultiplierTable()
    {
        static Dictionary<string, double> Make(Dictionary<string, double> lnOverrides)
        {
            var d = new Dictionary<string, double>(RcSubtypeBase, StringComparer.Ordinal);
            foreach (var kv in lnOverrides) d[kv.Key] = kv.Value;
            return d;
        }

        return new Dictionary<string, Dictionary<string, double>>(StringComparer.Ordinal)
        {
            ["RC"] = Make(new Dictionary<string, double>(StringComparer.Ordinal)
            {
                ["Column Lock"] = 1.5, ["Release"] = 0.73, ["Shield"] = 0.8,
                ["JS Density"] = 1.0, ["HS Density"] = 1.0, ["DS Density"] = 1.0,
                ["LCS Density"] = 1.0, ["DCS Density"] = 1.0, ["Inverse"] = 1.5,
                ["Jacky WC"] = 0.55, ["Speedy WC"] = 0.8
            }),
            ["LN"] = Make(new Dictionary<string, double>(StringComparer.Ordinal)
            {
                ["Column Lock"] = 1.5, ["Release"] = 1.0, ["Shield"] = 0.8,
                ["JS Density"] = 0.9, ["HS Density"] = 0.9, ["DS Density"] = 0.9,
                ["LCS Density"] = 0.9, ["DCS Density"] = 0.9, ["Inverse"] = 1.5,
                ["Jacky WC"] = 0.55, ["Speedy WC"] = 0.8
            }),
            ["HB"] = Make(new Dictionary<string, double>(StringComparer.Ordinal)
            {
                ["Column Lock"] = 1.5, ["Release"] = 0.3, ["Shield"] = 0.8,
                ["JS Density"] = 0.9, ["HS Density"] = 0.9, ["DS Density"] = 0.9,
                ["LCS Density"] = 0.9, ["DCS Density"] = 0.9, ["Inverse"] = 0.0,
                ["Jacky WC"] = 0.65, ["Speedy WC"] = 0.45
            }),
            ["Mix"] = Make(new Dictionary<string, double>(StringComparer.Ordinal)
            {
                ["Column Lock"] = 1.5, ["Release"] = 0.3, ["Shield"] = 0.8,
                ["JS Density"] = 0.9, ["HS Density"] = 0.9, ["DS Density"] = 0.9,
                ["LCS Density"] = 0.9, ["DCS Density"] = 0.9, ["Inverse"] = 0.0,
                ["Jacky WC"] = 0.45, ["Speedy WC"] = 0.45
            })
        };
    }

    public static ManiaPatternReport Analyze(
        IReadOnlyList<SunnyNote> unscaledNotes,
        int keyCount,
        double clockRate = 1.0,
        IReadOnlyList<PatternBpmPoint>? bpmPoints = null,
        IReadOnlyList<PatternSvPoint>? svPoints = null)
    {
        if (unscaledNotes == null || unscaledNotes.Count < 2 || keyCount < 1 || keyCount > 18)
            return new ManiaPatternReport();

        double safeRate = double.IsFinite(clockRate) && clockRate > 0.05 ? clockRate : 1.0;

        var rows = ConvertNotesToRows(unscaledNotes, keyCount);
        if (rows.Count < 2)
            return new ManiaPatternReport();

        var bpm = (bpmPoints != null && bpmPoints.Count > 0)
            ? bpmPoints.ToList()
            : [new PatternBpmPoint(0, 4, 500.0)];

        var sv = (svPoints != null && svPoints.Count > 0)
            ? CleanSv(svPoints)
            : [new PatternSvPoint(0, 1.0)];

        double lnRatio = ComputeLnPercent(rows);
        double hbRatio = ComputeHbRowRatio(rows);
        string modeTag = ResolveModeTag(lnRatio, hbRatio);

        var primitives = CalculatePrimitives(rows, keyCount, bpm);
        double duration = rows[^1].Time - rows[0].Time;
        var found = FindPatterns(keyCount, duration, primitives);

        if (modeTag == "RC")
        {
            found.RemoveAll(p => p.Pattern is CoreCoordination or CoreDensity or CoreWildcard);
        }

        var clusters = CalculateClusteredPatterns(found, modeTag)
            .Where(c => c.Bpm > 25 || c.Bpm == 0)
            .OrderByDescending(c => c.Amount)
            .ToList();

        bool CanBePruned(InternalCluster cluster)
        {
            foreach (var other in clusters)
            {
                if (other.Pattern == cluster.Pattern && other.Amount * 0.5 > cluster.Amount && other.Bpm > cluster.Bpm)
                    return true;
            }
            return false;
        }

        var filtered = clusters.Where(c => !CanBePruned(c)).ToList();

        var pruned = new List<InternalCluster>();
        foreach (string core in CorePatternList)
        {
            pruned.AddRange(filtered.Where(c => c.Pattern == core).Take(3));
        }
        pruned.Sort((a, b) => b.Importance.CompareTo(a.Importance));

        double svAmt = ComputeSvTime(rows[0].Time, rows[^1].Time, bpm, sv);
        string category = CategoriseChart(pruned);
        bool isVibro = DetectVibroFromLongjack(pruned, safeRate);

        var top5 = pruned.Take(5).ToList();
        double totalImp = top5.Sum(c => Math.Max(0.0, c.Importance));
        var topInfos = new List<ManiaPatternClusterInfo>(top5.Count);

        foreach (var c in top5)
        {
            string spec = c.SpecificTypes.Count > 0 ? c.SpecificTypes[0].Name : string.Empty;
            int effBpm = c.Bpm > 0 ? (int)Math.Round(c.Bpm * safeRate, MidpointRounding.AwayFromZero) : 0;
            double share = totalImp > 1e-6 ? Math.Round(Math.Max(0.0, c.Importance) / totalImp * 100.0, 1) : 0.0;

            topInfos.Add(new ManiaPatternClusterInfo
            {
                Pattern = c.Pattern,
                SpecificType = spec,
                RawBpm = c.Bpm,
                EffectiveBpm = effBpm,
                Mixed = c.Mixed,
                AmountMs = Math.Round(c.Amount, 1),
                Importance = Math.Round(c.Importance, 1),
                SharePercent = share
            });
        }

        return new ManiaPatternReport
        {
            Category = category,
            ModeTag = modeTag,
            LnPercent = Math.Round(lnRatio, 4),
            HbRowRatio = Math.Round(hbRatio, 4),
            SvAmount = Math.Round(svAmt, 1),
            IsVibro = isVibro,
            TopClusters = topInfos
        };
    }

    public static (List<PatternBpmPoint> Bpm, List<PatternSvPoint> Sv) ParseTimingPointsFromOsuText(string osuText, double endTimeMs)
    {
        var raw = new List<(bool Uninherited, double Time, double BeatLen, int Meter, double Mult)>();
        bool inTiming = false;

        using var reader = new StringReader(osuText ?? string.Empty);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            string t = line.Trim();
            if (t == "[TimingPoints]") { inTiming = true; continue; }
            if (inTiming && t.StartsWith('[')) break;
            if (!inTiming || t.Length == 0 || t.StartsWith("//", StringComparison.Ordinal)) continue;

            var parts = t.Split(',');
            if (parts.Length < 2) continue;
            if (!double.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double time)) continue;
            if (!double.TryParse(parts[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double beatLen)) continue;

            int meter = parts.Length > 2 && int.TryParse(parts[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int m) && m > 0 ? m : 4;
            int uninherited = parts.Length > 6 && int.TryParse(parts[6].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int u) ? u : (beatLen > 0 ? 1 : 0);

            if (uninherited == 1 && beatLen > 0)
                raw.Add((true, time, beatLen, meter, 1.0));
            else if (beatLen < 0)
                raw.Add((false, time, beatLen, meter, -100.0 / beatLen));
        }

        return ConvertTimingPoints(raw, endTimeMs);
    }

    public static (List<PatternBpmPoint> Bpm, List<PatternSvPoint> Sv) ConvertTimingPoints(
        IReadOnlyList<(bool Uninherited, double Time, double BeatLen, int Meter, double Mult)> points,
        double endTimeMs)
    {
        var uninherited = points.Where(p => p.Uninherited && p.BeatLen > 0).ToList();
        if (uninherited.Count == 0)
            return ([new PatternBpmPoint(0, 4, 500.0)], [new PatternSvPoint(0, 1.0)]);

        var durations = new Dictionary<double, double>();
        double curMspb = uninherited[0].BeatLen;
        double curTime = uninherited[0].Time;

        for (int i = 1; i < uninherited.Count; i++)
        {
            durations[curMspb] = durations.GetValueOrDefault(curMspb, 0.0) + (uninherited[i].Time - curTime);
            curTime = uninherited[i].Time;
            curMspb = uninherited[i].BeatLen;
        }
        durations[curMspb] = durations.GetValueOrDefault(curMspb, 0.0) + Math.Max(endTimeMs - curTime, 0.0);

        double mostCommonMspb = durations.OrderByDescending(kv => kv.Value).First().Key;

        var bpm = new List<PatternBpmPoint>();
        var sv = new List<PatternSvPoint>();
        double currentBpmMult = 1.0;

        foreach (var p in points)
        {
            if (p.Uninherited)
            {
                bpm.Add(new PatternBpmPoint(p.Time, p.Meter, p.BeatLen));
                currentBpmMult = p.BeatLen > 0 ? mostCommonMspb / p.BeatLen : 1.0;
                sv.Add(new PatternSvPoint(p.Time, currentBpmMult));
            }
            else
            {
                sv.Add(new PatternSvPoint(p.Time, currentBpmMult * p.Mult));
            }
        }

        return (bpm, CleanSv(sv));
    }

    private static List<PatternSvPoint> CleanSv(IReadOnlyList<PatternSvPoint> sv)
    {
        if (sv.Count == 0) return new List<PatternSvPoint>();
        var seen = new HashSet<double>();
        var dedupRev = new List<PatternSvPoint>(sv.Count);
        for (int i = sv.Count - 1; i >= 0; i--)
        {
            if (seen.Add(sv[i].TimeMs))
                dedupRev.Add(sv[i]);
        }
        dedupRev.Reverse();

        var outList = new List<PatternSvPoint>();
        double prev = 1.0;
        foreach (var s in dedupRev)
        {
            if (Math.Abs(s.Multiplier - prev) > 0.005)
            {
                outList.Add(s);
                prev = s.Multiplier;
            }
        }
        return outList;
    }

    #region Row Conversion & Primitives

    private readonly record struct ChartRow(double Time, ManiaNoteCell[] Data);

    private static List<ChartRow> ConvertNotesToRows(IReadOnlyList<SunnyNote> notes, int keys)
    {
        var sorted = notes
            .Where(n => n.Key >= 0 && n.Key < keys)
            .OrderBy(n => n.Head)
            .ThenBy(n => n.Key)
            .ToArray();

        var output = new List<ChartRow>(sorted.Length);
        double?[] holdingUntil = new double?[keys];
        ChartRow lastRow = new(double.NegativeInfinity, Array.Empty<ManiaNoteCell>());

        double FindEarliestRelease()
        {
            double earliest = double.PositiveInfinity;
            for (int k = 0; k < keys; k++)
            {
                if (holdingUntil[k].HasValue && holdingUntil[k]!.Value < earliest)
                    earliest = holdingUntil[k]!.Value;
            }
            return earliest;
        }

        ChartRow EnsureRow(double time)
        {
            if (time > lastRow.Time)
            {
                var arr = new ManiaNoteCell[keys];
                for (int k = 0; k < keys; k++)
                {
                    if (holdingUntil[k].HasValue)
                        arr[k] = ManiaNoteCell.HoldBody;
                }
                lastRow = new ChartRow(time, arr);
                output.Add(lastRow);
            }
            return lastRow;
        }

        void FinishHolds(double untilTime)
        {
            double earliest = FindEarliestRelease();
            while (earliest < untilTime)
            {
                for (int k = 0; k < keys; k++)
                {
                    if (holdingUntil[k].HasValue && holdingUntil[k]!.Value == earliest)
                    {
                        var row = EnsureRow(earliest);
                        if (row.Data[k] is ManiaNoteCell.Nothing or ManiaNoteCell.HoldBody)
                            row.Data[k] = ManiaNoteCell.HoldTail;
                        holdingUntil[k] = null;
                    }
                }
                earliest = FindEarliestRelease();
            }
        }

        foreach (var n in sorted)
        {
            double t = n.Head;
            FinishHolds(t);
            var row = EnsureRow(t);

            if (n.IsLong)
            {
                if (row.Data[n.Key] is ManiaNoteCell.Nothing or ManiaNoteCell.Normal)
                {
                    row.Data[n.Key] = ManiaNoteCell.HoldHead;
                    holdingUntil[n.Key] = n.Tail;
                }
                else if (row.Data[n.Key] == ManiaNoteCell.HoldBody)
                {
                    // Graceful handling of overlapped LN in malformed community maps
                    holdingUntil[n.Key] = Math.Max(holdingUntil[n.Key] ?? n.Tail, n.Tail);
                }
            }
            else
            {
                if (row.Data[n.Key] == ManiaNoteCell.Nothing)
                    row.Data[n.Key] = ManiaNoteCell.Normal;
            }
        }

        FinishHolds(double.PositiveInfinity);
        return output;
    }

    private sealed class PrimitiveRow
    {
        public int Index { get; init; }
        public double Time { get; init; }
        public double MsPerBeat { get; init; }
        public double BeatLength { get; init; }
        public int Notes { get; init; }
        public int Jacks { get; init; }
        public PatternDirection Direction { get; init; }
        public bool Roll { get; init; }
        public int Keys { get; init; }
        public int LeftHandKeys { get; init; }
        public int[] LnHeads { get; init; } = Array.Empty<int>();
        public int[] LnBodies { get; init; } = Array.Empty<int>();
        public int[] LnTails { get; init; } = Array.Empty<int>();
        public int[] NormalNotes { get; init; } = Array.Empty<int>();
        public int[] RawNotes { get; init; } = Array.Empty<int>();
    }

    private static int KeysOnLeftHand(int keymode) => keymode switch
    {
        3 => 2,
        4 => 2,
        5 => 3,
        6 => 3,
        7 => 4,
        8 => 4,
        9 => 5,
        10 => 5,
        _ => Math.Max(1, keymode / 2)
    };

    private static double BeatLengthAt(List<PatternBpmPoint> bpm, double time)
    {
        if (bpm.Count == 0) return 500.0;
        double current = bpm[0].MsPerBeat;
        for (int i = 0; i < bpm.Count; i++)
        {
            if (bpm[i].TimeMs > time) break;
            current = bpm[i].MsPerBeat;
        }
        return current > 0 ? current : 500.0;
    }

    private static (PatternDirection Dir, bool IsRoll) DetectDirection(int[] prevRow, int[] curRow)
    {
        int pLeft = prevRow[0];
        int pRight = prevRow[^1];
        int cLeft = curRow[0];
        int cRight = curRow[^1];

        int leftCh = cLeft - pLeft;
        int rightCh = cRight - pRight;

        PatternDirection dir = PatternDirection.None;
        if (leftCh > 0)
            dir = rightCh > 0 ? PatternDirection.Right : PatternDirection.Inwards;
        else if (leftCh < 0)
            dir = rightCh < 0 ? PatternDirection.Left : PatternDirection.Outwards;
        else if (rightCh < 0)
            dir = PatternDirection.Inwards;
        else if (rightCh > 0)
            dir = PatternDirection.Outwards;

        bool isRoll = pLeft > cRight || pRight < cLeft;
        return (dir, isRoll);
    }

    private static List<PrimitiveRow> CalculatePrimitives(List<ChartRow> rows, int keys, List<PatternBpmPoint> bpm)
    {
        double firstNote = rows[0].Time;
        var prevList = new List<int>(keys);
        for (int k = 0; k < keys; k++)
        {
            if (rows[0].Data[k] is ManiaNoteCell.Normal or ManiaNoteCell.HoldHead)
                prevList.Add(k);
        }
        if (prevList.Count == 0)
            return new List<PrimitiveRow>();

        int[] prevRow = prevList.ToArray();
        double prevTime = firstNote;
        int leftHandKeys = KeysOnLeftHand(keys);
        var outList = new List<PrimitiveRow>(rows.Count);

        for (int rIdx = 1; rIdx < rows.Count; rIdx++)
        {
            double t = rows[rIdx].Time;
            var data = rows[rIdx].Data;

            var curNotes = new List<int>(keys);
            var normalNotes = new List<int>(keys);
            var lnHeads = new List<int>(keys);
            var lnBodies = new List<int>(keys);
            var lnTails = new List<int>(keys);

            for (int k = 0; k < keys; k++)
            {
                var n = data[k];
                if (n is ManiaNoteCell.Normal or ManiaNoteCell.HoldHead) curNotes.Add(k);
                if (n == ManiaNoteCell.Normal) normalNotes.Add(k);
                else if (n == ManiaNoteCell.HoldHead) lnHeads.Add(k);
                else if (n == ManiaNoteCell.HoldBody) lnBodies.Add(k);
                else if (n == ManiaNoteCell.HoldTail) lnTails.Add(k);
            }

            if (curNotes.Count == 0 && lnHeads.Count == 0 && lnBodies.Count == 0 && lnTails.Count == 0)
                continue;

            int[] curArr = curNotes.ToArray();
            PatternDirection dir = PatternDirection.None;
            bool isRoll = false;
            int jacks = 0;

            if (curArr.Length > 0)
            {
                (dir, isRoll) = DetectDirection(prevRow, curArr);
                for (int i = 0; i < curArr.Length; i++)
                {
                    if (ContainsInt(prevRow, curArr[i]))
                        jacks++;
                }
            }

            outList.Add(new PrimitiveRow
            {
                Index = rIdx,
                Time = t - firstNote,
                MsPerBeat = (t - prevTime) * 4.0,
                BeatLength = BeatLengthAt(bpm, t),
                Notes = curArr.Length,
                Jacks = jacks,
                Direction = dir,
                Roll = isRoll,
                Keys = keys,
                LeftHandKeys = leftHandKeys,
                LnHeads = lnHeads.ToArray(),
                LnBodies = lnBodies.ToArray(),
                LnTails = lnTails.ToArray(),
                NormalNotes = normalNotes.ToArray(),
                RawNotes = curArr
            });

            if (curArr.Length > 0) prevRow = curArr;
            prevTime = t;
        }

        return outList;
    }

    private static double ComputeLnPercent(List<ChartRow> rows)
    {
        int notes = 0, lnotes = 0;
        foreach (var row in rows)
        {
            foreach (var n in row.Data)
            {
                if (n == ManiaNoteCell.Normal) notes++;
                else if (n == ManiaNoteCell.HoldHead) { notes++; lnotes++; }
            }
        }
        return notes > 0 ? (double)lnotes / notes : 0.0;
    }

    private static double ComputeHbRowRatio(List<ChartRow> rows)
    {
        if (rows.Count == 0) return 0.0;
        int hb = 0;
        foreach (var row in rows)
        {
            bool hasHead = false, hasNorm = false;
            foreach (var n in row.Data)
            {
                if (n == ManiaNoteCell.HoldHead) hasHead = true;
                else if (n == ManiaNoteCell.Normal) hasNorm = true;
            }
            if (hasHead && hasNorm) hb++;
        }
        return (double)hb / rows.Count;
    }

    private static string ResolveModeTag(double lnRatio, double hbRatio)
    {
        if (!double.IsFinite(lnRatio)) return "Mix";
        if (lnRatio <= LnModeLowThreshold) return "RC";
        if (lnRatio >= LnModeHighThreshold) return "LN";
        return hbRatio >= HbRowRatioThreshold ? "HB" : "Mix";
    }

    private static double ComputeSvTime(double firstNote, double lastNote, List<PatternBpmPoint> bpm, List<PatternSvPoint> sv)
    {
        if (sv.Count == 0) return 0.0;
        double total = 0.0;
        double time = firstNote;
        double vel = 1.0;
        int nonOneIntervals = 0;
        bool inNonOne = false;

        foreach (var pt in sv)
        {
            double curVel = pt.Multiplier;
            bool curNonOne = !double.IsFinite(curVel) || Math.Abs(curVel - 1.0) > SvSpeedEps;

            if (!double.IsFinite(vel) || Math.Abs(vel - 1.0) > SvSpeedEps)
                total += pt.TimeMs - time;

            if (curNonOne && !inNonOne)
            {
                nonOneIntervals++;
                inNonOne = true;
            }
            else if (!curNonOne)
            {
                inNonOne = false;
            }

            vel = curVel;
            time = pt.TimeMs;
        }

        if (!double.IsFinite(vel) || Math.Abs(vel - 1.0) > SvSpeedEps)
            total += lastNote - time;

        if (nonOneIntervals <= 1)
            return 0.0;

        bool extreme = false;
        double? prevMspb = null;
        foreach (var b in bpm)
        {
            double mspb = b.MsPerBeat;
            if (!double.IsFinite(mspb) || mspb <= 0) { extreme = true; break; }
            double bpmVal = 60000.0 / mspb;
            if (bpmVal <= SvExtremeBpmMin || bpmVal >= SvExtremeBpmMax) { extreme = true; break; }
            if (prevMspb.HasValue && prevMspb.Value > 0)
            {
                double ratio = Math.Max(prevMspb.Value / mspb, mspb / prevMspb.Value);
                if (ratio >= SvExtremeBpmRatio) { extreme = true; break; }
            }
            prevMspb = mspb;
        }

        return extreme ? Math.Max(total, SvAmountThreshold + 1.0) : total;
    }

    #endregion

    #region Pattern Matchers (patternsDef.js & findPatterns.js)

    private delegate int PatternMatcher(List<PrimitiveRow> xs);

    private readonly record struct FoundPattern(
        string Pattern,
        string? SpecificType,
        bool Mixed,
        double Start,
        double End,
        double MsPerBeat);

    private static bool ContainsInt(int[] arr, int val)
    {
        for (int i = 0; i < arr.Length; i++)
            if (arr[i] == val) return true;
        return false;
    }

    private static bool SeqEqual(int[] a, int[] b)
    {
        if (a.Length != b.Length) return false;
        for (int i = 0; i < a.Length; i++)
            if (a[i] != b[i]) return false;
        return true;
    }

    private static double JackBpm(double deltaMs) => deltaMs <= 0 ? 230.0 : Math.Min(15000.0 / deltaMs, 230.0);

    private static bool IsSameHandAdjacent(int colA, int colB, int split)
        => Math.Abs(colA - colB) == 1 && (colA < split) == (colB < split);

    private static bool IsLnHeadContext(List<PrimitiveRow> xs)
        => xs.Count > 0 && xs[0].LnHeads.Length > 0;

    private static bool HasLnContext(List<PrimitiveRow> xs, int window)
    {
        int lim = Math.Min(window, xs.Count);
        for (int i = 0; i < lim; i++)
        {
            if (xs[i].LnHeads.Length > 0 || xs[i].LnBodies.Length > 0 || xs[i].LnTails.Length > 0)
                return true;
        }
        return false;
    }

    private static List<PrimitiveRow> HeadRows(List<PrimitiveRow> xs, int n)
    {
        int lim = Math.Min(n, xs.Count);
        var rows = new List<PrimitiveRow>(lim);
        int[] prev = Array.Empty<int>();
        for (int i = 0; i < lim; i++)
        {
            var r = xs[i];
            int[] heads = r.LnHeads;
            int jacks = 0;
            for (int j = 0; j < heads.Length; j++)
                if (ContainsInt(prev, heads[j])) jacks++;

            PatternDirection dir = PatternDirection.None;
            bool roll = false;
            if (prev.Length > 0 && heads.Length > 0)
                (dir, roll) = DetectDirection(prev, heads);

            var hr = new PrimitiveRow
            {
                Index = r.Index,
                Time = r.Time,
                MsPerBeat = r.MsPerBeat,
                BeatLength = r.BeatLength,
                Notes = heads.Length,
                Jacks = jacks,
                Direction = dir,
                Roll = roll,
                Keys = r.Keys,
                LeftHandKeys = r.LeftHandKeys,
                LnHeads = r.LnHeads,
                LnBodies = r.LnBodies,
                LnTails = r.LnTails,
                NormalNotes = Array.Empty<int>(),
                RawNotes = heads
            };
            rows.Add(hr);
            if (heads.Length > 0) prev = heads;
        }
        return rows;
    }

    private static bool InverseReady(List<PrimitiveRow> xs)
    {
        if (xs.Count < 5) return false;
        int maxBodies = 0;
        for (int i = 0; i < 5; i++)
        {
            if (xs[i].NormalNotes.Length > 0) return false;
            if (xs[i].LnBodies.Length > maxBodies) maxBodies = xs[i].LnBodies.Length;
        }
        if (maxBodies < InverseMinFilledLanes) return false;

        double minGap = double.PositiveInfinity;
        double maxGap = double.NegativeInfinity;
        int gapCount = 0;
        for (int i = 0; i < 4; i++)
        {
            if (xs[i].LnTails.Length > 0 && xs[i + 1].LnHeads.Length > 0)
            {
                double g = xs[i + 1].Time - xs[i].Time;
                if (g < minGap) minGap = g;
                if (g > maxGap) maxGap = g;
                gapCount++;
            }
        }
        return gapCount >= 2 && (maxGap - minGap) <= InverseGapToleranceMs;
    }

    // Core matchers
    private static int MatchCoreStream(List<PrimitiveRow> xs)
    {
        if (xs.Count < 5) return 0;
        for (int i = 0; i < 5; i++)
            if (xs[i].Notes != 1 || xs[i].Jacks != 0) return 0;
        return xs[0].RawNotes[0] != xs[4].RawNotes[0] ? 5 : 0;
    }

    private static int MatchCoreJacks(List<PrimitiveRow> xs)
        => xs.Count > 0 && xs[0].Jacks > 1 && xs[0].MsPerBeat < 2000.0 ? 1 : 0;

    private static int MatchCoreChordstream(List<PrimitiveRow> xs)
    {
        if (xs.Count < 4) return 0;
        if (xs[0].Notes > 1 && xs[0].Jacks == 0 && xs[1].Jacks == 0 && xs[2].Jacks == 0 && xs[3].Jacks == 0)
            if (xs[1].Notes > 1 || xs[2].Notes > 1 || xs[3].Notes > 1) return 4;
        return 0;
    }

    private static int MatchCoreCoordination(List<PrimitiveRow> xs)
        => xs.Count > 0 && (xs[0].LnHeads.Length > 0 || xs[0].LnBodies.Length > 0 || xs[0].LnTails.Length > 0) ? 1 : 0;

    private static int MatchCoreDensity(List<PrimitiveRow> xs) => IsLnHeadContext(xs) ? 1 : 0;
    private static int MatchCoreWildcard(List<PrimitiveRow> xs) => IsLnHeadContext(xs) ? 1 : 0;

    // RC specific matchers
    private static int MatchJacksChordjacks(List<PrimitiveRow> xs)
    {
        if (xs.Count < 2) return 0;
        var a = xs[0]; var b = xs[1];
        return a.Notes > 2 && b.Notes > 1 && b.Jacks >= 1 && (b.Notes < a.Notes || b.Jacks < b.Notes) ? 2 : 0;
    }

    private static int MatchJacksMinijacks(List<PrimitiveRow> xs)
        => xs.Count >= 2 && xs[0].Jacks > 0 && xs[1].Jacks == 0 ? 2 : 0;

    private static int MatchJacksLongjacks(List<PrimitiveRow> xs)
    {
        if (xs.Count < 5) return 0;
        if (xs[0].Jacks > 0 && xs[1].Jacks > 0 && xs[2].Jacks > 0 && xs[3].Jacks > 0 && xs[4].Jacks > 0)
        {
            foreach (int x in xs[0].RawNotes)
            {
                if (ContainsInt(xs[1].RawNotes, x) && ContainsInt(xs[2].RawNotes, x) &&
                    ContainsInt(xs[3].RawNotes, x) && ContainsInt(xs[4].RawNotes, x))
                    return 5;
            }
        }
        return 0;
    }

    private static int MatchJacks4kQuadstream(List<PrimitiveRow> xs)
        => xs.Count >= 4 && xs[0].Notes == 4 && xs[2].Jacks == 0 && xs[3].Jacks == 0 ? 4 : 0;

    private static int MatchJacks4kGluts(List<PrimitiveRow> xs)
    {
        if (xs.Count < 3) return 0;
        if (xs[1].Jacks == 1 && xs[2].Jacks == 1)
        {
            foreach (int x in xs[0].RawNotes)
                if (ContainsInt(xs[1].RawNotes, x) && ContainsInt(xs[2].RawNotes, x))
                    return 0;
            return 3;
        }
        return 0;
    }

    private static int MatchChordstream4kHandstream(List<PrimitiveRow> xs)
        => xs.Count >= 4 && xs[0].Notes == 3 && xs[0].Jacks == 0 && xs[1].Jacks == 0 && xs[2].Jacks == 0 && xs[3].Jacks == 0 ? 4 : 0;

    private static int MatchChordstream4kJumpstream(List<PrimitiveRow> xs)
        => xs.Count >= 4 && xs[0].Notes == 2 && xs[0].Jacks == 0 && xs[1].Notes == 1 &&
           xs[1].Jacks == 0 && xs[2].Jacks == 0 && xs[3].Jacks == 0 && xs[2].Notes < 3 && xs[3].Notes < 3 ? 4 : 0;

    private static int MatchChordstream4kJumptrill(List<PrimitiveRow> xs)
        => xs.Count >= 4 && xs[0].Notes == 2 && xs[1].Notes == 2 && xs[2].Notes == 2 && xs[3].Notes == 2 &&
           xs[1].Roll && xs[2].Roll && xs[3].Roll ? 4 : 0;

    private static int MatchChordstream4kSplittrill(List<PrimitiveRow> xs)
        => xs.Count >= 3 && xs[0].Notes == 2 && xs[1].Notes == 2 && xs[2].Notes == 2 &&
           xs[1].Jacks == 0 && xs[2].Jacks == 0 && !xs[1].Roll && !xs[2].Roll ? 3 : 0;

    private static int MatchStream4kRoll(List<PrimitiveRow> xs)
    {
        if (xs.Count < 3) return 0;
        if (xs[0].Notes == 1 && xs[1].Notes == 1 && xs[2].Notes == 1)
        {
            bool left = xs[0].Direction == PatternDirection.Left && xs[1].Direction == PatternDirection.Left && xs[2].Direction == PatternDirection.Left;
            bool right = xs[0].Direction == PatternDirection.Right && xs[1].Direction == PatternDirection.Right && xs[2].Direction == PatternDirection.Right;
            if (left || right) return 3;
        }
        return 0;
    }

    private static int MatchStream4kTrill(List<PrimitiveRow> xs)
        => xs.Count >= 4 && xs[1].Jacks == 0 && xs[2].Jacks == 0 && xs[3].Jacks == 0 &&
           SeqEqual(xs[0].RawNotes, xs[2].RawNotes) && SeqEqual(xs[1].RawNotes, xs[3].RawNotes) ? 4 : 0;

    private static int MatchStream4kMinitrill(List<PrimitiveRow> xs)
        => xs.Count >= 4 && xs[1].Jacks == 0 && xs[2].Jacks == 0 &&
           SeqEqual(xs[0].RawNotes, xs[2].RawNotes) && !SeqEqual(xs[1].RawNotes, xs[3].RawNotes) ? 4 : 0;

    private static int MatchChordstream7kDoubleStreams(List<PrimitiveRow> xs)
        => xs.Count >= 2 && xs[0].Notes == 2 && xs[1].Notes == 2 && xs[1].Jacks == 0 && !xs[1].Roll ? 2 : 0;

    private static int MatchChordstream7kDense(List<PrimitiveRow> xs)
        => xs.Count >= 2 && xs[0].Notes > 1 && xs[1].Notes > 1 && xs[1].Jacks == 0 ? 2 : 0;

    private static int MatchChordstream7kLight(List<PrimitiveRow> xs)
        => xs.Count >= 2 && xs[0].Notes > 1 && xs[1].Notes == 1 && xs[1].Jacks == 0 ? 2 : 0;

    private static int MatchChordstream7kChordRoll(List<PrimitiveRow> xs)
    {
        if (xs.Count < 3) return 0;
        if (xs[0].Notes > 1 && xs[1].Notes > 1 && xs[2].Notes > 1 && xs[1].Roll && xs[2].Roll)
        {
            if ((xs[1].Direction == PatternDirection.Left && xs[2].Direction == PatternDirection.Left) ||
                (xs[1].Direction == PatternDirection.Right && xs[2].Direction == PatternDirection.Right))
                return 3;
        }
        return 0;
    }

    private static int MatchChordstream7kBrackets(List<PrimitiveRow> xs)
        => xs.Count >= 3 && xs[0].Notes > 2 && xs[1].Notes > 2 && xs[2].Notes > 2 &&
           !xs[1].Roll && !xs[2].Roll && xs[1].Jacks == 0 && xs[2].Jacks == 0 &&
           (xs[0].Notes + xs[1].Notes + xs[2].Notes) > 9 ? 3 : 0;

    // LN specific matchers
    private static int MatchCoordColumnLock(List<PrimitiveRow> xs)
    {
        if (xs.Count < 3 || xs[0].LnHeads.Length == 0) return 0;
        int split = xs[0].LeftHandKeys;
        int lnCol = xs[0].LnHeads[0];
        int lim = Math.Min(8, xs.Count);

        foreach (int adj in new[] { lnCol - 1, lnCol + 1 })
        {
            if (adj < 0 || adj >= xs[0].Keys || !IsSameHandAdjacent(lnCol, adj, split))
                continue;

            var hits = new List<double>(8);
            for (int i = 0; i < lim; i++)
            {
                if (ContainsInt(xs[i].LnBodies, lnCol) && ContainsInt(xs[i].NormalNotes, adj))
                    hits.Add(xs[i].Time);
            }
            if (hits.Count < 3) continue;

            double maxBpm = 0.0;
            for (int i = 0; i < hits.Count - 1; i++)
            {
                double b = JackBpm(hits[i + 1] - hits[i]);
                if (b > maxBpm) maxBpm = b;
            }
            if (maxBpm >= JackyMinBpm) return 3;
        }
        return 0;
    }

    private static int MatchCoordShield(List<PrimitiveRow> xs)
    {
        if (xs.Count < 2) return 0;
        double dt = xs[1].Time - xs[0].Time;
        double beatLimit = xs[1].BeatLength * ShieldMaxBeatRatio;
        if (dt < 0 || dt > beatLimit) return 0;

        foreach (int col in xs[0].NormalNotes)
            if (ContainsInt(xs[1].LnHeads, col)) return 2;
        foreach (int col in xs[0].LnTails)
            if (ContainsInt(xs[1].NormalNotes, col)) return 2;
        return 0;
    }

    private static int MatchWildcardJack(List<PrimitiveRow> xs)
    {
        if (xs.Count < 2 || !HasLnContext(xs, JackyContextWindow)) return 0;

        int scanLim = Math.Min(Math.Max(4, JackyContextWindow), xs.Count);
        var rows = new List<PrimitiveRow>(scanLim);
        for (int i = 0; i < scanLim; i++)
            if (xs[i].Notes > 0) rows.Add(xs[i]);
        if (rows.Count < 2) return 0;

        if (MatchJacksChordjacks(rows) != 0 || MatchJacksMinijacks(rows) != 0)
            return 4;

        int checkLim = Math.Min(4, rows.Count);
        int jackRows = 0;
        bool hasChord = false;
        double fastestMspb = double.PositiveInfinity;
        for (int i = 0; i < checkLim; i++)
        {
            if (rows[i].Jacks > 0) jackRows++;
            if (rows[i].Notes >= 2) hasChord = true;
            if (rows[i].MsPerBeat < fastestMspb) fastestMspb = rows[i].MsPerBeat;
        }
        if (jackRows >= 2 && hasChord) return 3;
        if (jackRows >= 2 && fastestMspb <= JackyFallbackMaxMspb) return 3;
        return 0;
    }

    private static int MatchCoordRelease(List<PrimitiveRow> xs)
    {
        if (xs.Count < ReleaseMinTailRows) return 0;
        if (MatchCoordShield(xs) != 0) return 0;
        if (InverseReady(xs)) return 0;
        if (MatchWildcardJack(xs) != 0) return 0;

        int lim = Math.Min(ReleaseScanRows, xs.Count);
        var picked = new List<PrimitiveRow>(lim);
        for (int i = 0; i < lim; i++)
            if (xs[i].LnTails.Length == 1) picked.Add(xs[i]);
        if (picked.Count < ReleaseMinTailRows) return 0;

        int useRows = Math.Min(ReleaseFullMatchRows, picked.Count);
        var rows = new List<PrimitiveRow>(useRows);
        int[] prev = [picked[0].LnTails[0]];
        for (int i = 0; i < useRows; i++)
        {
            var row = picked[i];
            int[] cur = [row.LnTails[0]];
            var (dir, roll) = DetectDirection(prev, cur);
            rows.Add(new PrimitiveRow
            {
                Index = row.Index,
                Time = row.Time,
                MsPerBeat = row.MsPerBeat,
                BeatLength = row.BeatLength,
                Notes = 1,
                Jacks = cur[0] == prev[0] ? 1 : 0,
                Direction = dir,
                Roll = roll,
                Keys = row.Keys,
                LeftHandKeys = row.LeftHandKeys,
                LnHeads = row.LnHeads,
                LnBodies = row.LnBodies,
                LnTails = row.LnTails,
                NormalNotes = Array.Empty<int>(),
                RawNotes = cur
            });
            prev = cur;
        }

        if (rows.Count <= 1) return 0;
        var effective = rows.GetRange(1, rows.Count - 1);
        if (effective.Count < ReleaseRollPoints) return 0;

        bool matched = effective.Count >= 2
            && effective[0].RawNotes[0] != effective[1].RawNotes[0]
            && (effective[1].Time - effective[0].Time) > 0;

        return matched ? (useRows >= ReleaseFullMatchRows ? 5 : 4) : 0;
    }

    private static int MatchDensity4kJs(List<PrimitiveRow> xs)
        => xs.Count >= 4 && IsLnHeadContext(xs) && MatchChordstream4kJumpstream(HeadRows(xs, 4)) != 0 ? 4 : 0;

    private static int MatchDensity4kHs(List<PrimitiveRow> xs)
        => xs.Count >= 4 && IsLnHeadContext(xs) && MatchChordstream4kHandstream(HeadRows(xs, 4)) != 0 ? 4 : 0;

    private static int MatchDensityInverse(List<PrimitiveRow> xs) => InverseReady(xs) ? 5 : 0;

    private static int MatchDensity7kDs(List<PrimitiveRow> xs)
        => xs.Count >= 2 && IsLnHeadContext(xs) && MatchChordstream7kDoubleStreams(HeadRows(xs, 2)) != 0 ? 2 : 0;

    private static int MatchDensity7kDcs(List<PrimitiveRow> xs)
        => xs.Count >= 2 && IsLnHeadContext(xs) && MatchChordstream7kDense(HeadRows(xs, 2)) != 0 ? 2 : 0;

    private static int MatchDensity7kLcs(List<PrimitiveRow> xs)
        => xs.Count >= 2 && IsLnHeadContext(xs) && MatchChordstream7kLight(HeadRows(xs, 2)) != 0 ? 2 : 0;

    private static int MatchWildcardSpeed(List<PrimitiveRow> xs)
    {
        if (xs.Count < 2 || !HasLnContext(xs, 4)) return 0;
        var rows = HeadRows(xs, Math.Min(4, xs.Count));
        if (xs[0].Keys == 4)
        {
            if (rows.Count >= 3 && MatchStream4kRoll(rows.GetRange(0, 3)) != 0) return 3;
            if (rows.Count >= 2)
            {
                bool sameDir = (rows[0].Direction is PatternDirection.Left or PatternDirection.Right)
                    && rows[0].Direction == rows[1].Direction;
                if (sameDir || rows[0].MsPerBeat <= 180.0) return 3;
            }
        }
        else
        {
            if (rows.Count >= 3 && MatchChordstream7kChordRoll(rows.GetRange(0, 3)) != 0) return 3;
            if (rows.Count >= 2)
            {
                bool cond = rows[0].Notes >= 2 && rows[1].Notes >= 2
                    && rows[0].Direction == rows[1].Direction
                    && (rows[0].Direction is PatternDirection.Left or PatternDirection.Right);
                if (cond || rows[0].MsPerBeat <= 170.0) return 3;
            }
        }
        return 0;
    }

    private sealed class SpecificPatternSet
    {
        public (string Name, PatternMatcher Fn)[] Stream { get; init; } = Array.Empty<(string, PatternMatcher)>();
        public (string Name, PatternMatcher Fn)[] Chordstream { get; init; } = Array.Empty<(string, PatternMatcher)>();
        public (string Name, PatternMatcher Fn)[] Jack { get; init; } = Array.Empty<(string, PatternMatcher)>();
        public (string Name, PatternMatcher Fn)[] Coordination { get; init; } = Array.Empty<(string, PatternMatcher)>();
        public (string Name, PatternMatcher Fn)[] Density { get; init; } = Array.Empty<(string, PatternMatcher)>();
        public (string Name, PatternMatcher Fn)[] Wildcard { get; init; } = Array.Empty<(string, PatternMatcher)>();
    }

    private static readonly (string Name, PatternMatcher Fn)[] SharedCoordination =
    [
        ("Column Lock", MatchCoordColumnLock),
        ("Shield", MatchCoordShield),
        ("Release", MatchCoordRelease)
    ];

    private static readonly (string Name, PatternMatcher Fn)[] SharedWildcard =
    [
        ("Speedy WC", MatchWildcardSpeed),
        ("Jacky WC", MatchWildcardJack)
    ];

    private static readonly SpecificPatternSet Specific4K = new()
    {
        Stream = [("Rolls", MatchStream4kRoll), ("Trills", MatchStream4kTrill), ("Minitrills", MatchStream4kMinitrill)],
        Chordstream = [("Handstream", MatchChordstream4kHandstream), ("Split Trill", MatchChordstream4kSplittrill), ("Jumptrill", MatchChordstream4kJumptrill), ("Jumpstream", MatchChordstream4kJumpstream)],
        Jack = [("Longjacks", MatchJacksLongjacks), ("Quadstream", MatchJacks4kQuadstream), ("Gluts", MatchJacks4kGluts), ("Chordjacks", MatchJacksChordjacks), ("Minijacks", MatchJacksMinijacks)],
        Coordination = SharedCoordination,
        Density = [("Inverse", MatchDensityInverse), ("JS Density", MatchDensity4kJs), ("HS Density", MatchDensity4kHs)],
        Wildcard = SharedWildcard
    };

    private static readonly SpecificPatternSet Specific7K = new()
    {
        Stream = Array.Empty<(string, PatternMatcher)>(),
        Chordstream = [("Brackets", MatchChordstream7kBrackets), ("Double Stream", MatchChordstream7kDoubleStreams), ("Dense Chordstream", MatchChordstream7kDense), ("Light Chordstream", MatchChordstream7kLight)],
        Jack = [("Longjacks", MatchJacksLongjacks), ("Chordjacks", MatchJacksChordjacks), ("Minijacks", MatchJacksMinijacks)],
        Coordination = SharedCoordination,
        Density = [("Inverse", MatchDensityInverse), ("DS Density", MatchDensity7kDs), ("DCS Density", MatchDensity7kDcs), ("LCS Density", MatchDensity7kLcs)],
        Wildcard = SharedWildcard
    };

    private static readonly SpecificPatternSet SpecificOther = new()
    {
        Stream = Array.Empty<(string, PatternMatcher)>(),
        Chordstream = [("Chord Rolls", MatchChordstream7kChordRoll), ("Double Stream", MatchChordstream7kDoubleStreams), ("Dense Chordstream", MatchChordstream7kDense), ("Light Chordstream", MatchChordstream7kLight)],
        Jack = [("Longjacks", MatchJacksLongjacks), ("Chordjacks", MatchJacksChordjacks), ("Minijacks", MatchJacksMinijacks)],
        Coordination = SharedCoordination,
        Density = [("Inverse", MatchDensityInverse), ("DS Density", MatchDensity7kDs), ("DCS Density", MatchDensity7kDcs), ("LCS Density", MatchDensity7kLcs)],
        Wildcard = SharedWildcard
    };

    private static List<FoundPattern> FindPatterns(int keys, double duration, List<PrimitiveRow> primitives)
    {
        var spec = keys == 4 ? Specific4K : (keys == 7 ? Specific7K : SpecificOther);
        var results = new List<FoundPattern>();
        var window = new List<PrimitiveRow>(MatcherWindow);

        for (int start = 0; start < primitives.Count; start++)
        {
            window.Clear();
            int lim = Math.Min(start + MatcherWindow, primitives.Count);
            for (int i = start; i < lim; i++)
                window.Add(primitives[i]);

            AppendCoreMatches(results, CoreStream, MatchCoreStream(window), spec.Stream, window, duration);
            AppendCoreMatches(results, CoreChordstream, MatchCoreChordstream(window), spec.Chordstream, window, duration);
            AppendCoreMatches(results, CoreJacks, MatchCoreJacks(window), spec.Jack, window, duration);
            AppendCoreMatches(results, CoreCoordination, MatchCoreCoordination(window), spec.Coordination, window, duration);
            AppendCoreMatches(results, CoreDensity, MatchCoreDensity(window), spec.Density, window, duration);
            AppendCoreMatches(results, CoreWildcard, MatchCoreWildcard(window), spec.Wildcard, window, duration);
        }

        return results;
    }

    private static void AppendCoreMatches(
        List<FoundPattern> results,
        string pattern,
        int coreN,
        (string Name, PatternMatcher Fn)[] specificList,
        List<PrimitiveRow> remaining,
        double lastNote)
    {
        if (coreN == 0) return;

        bool anyMatched = false;
        for (int i = 0; i < specificList.Length; i++)
        {
            int m = specificList[i].Fn(remaining);
            if (m != 0)
            {
                anyMatched = true;
                AppendFound(results, pattern, specificList[i].Name, Math.Max(coreN, m), remaining, lastNote);
            }
        }

        if (!anyMatched)
            AppendFound(results, pattern, null, coreN, remaining, lastNote);
    }

    private static void AppendFound(
        List<FoundPattern> results,
        string pattern,
        string? specificType,
        int n2,
        List<PrimitiveRow> remaining,
        double lastNote)
    {
        int take = Math.Min(n2, remaining.Count);
        double sumMspb = 0.0;
        for (int i = 0; i < take; i++)
            sumMspb += remaining[i].MsPerBeat;
        double meanMspb = take > 0 ? sumMspb / take : 0.0;

        bool mixed = false;
        for (int i = 0; i < take; i++)
        {
            if (Math.Abs(remaining[i].MsPerBeat - meanMspb) >= PatternStabilityThreshold)
            {
                mixed = true;
                break;
            }
        }

        double start = remaining[0].Time;
        double endCandidate = n2 < remaining.Count ? remaining[n2].Time : lastNote;
        double end = pattern == CoreJacks
            ? Math.Max(remaining[0].Time + remaining[0].MsPerBeat * 0.5, endCandidate)
            : endCandidate;

        double resolvedMspb = (pattern == CoreDensity && specificType == "Inverse") ? 0.0 : meanMspb;
        results.Add(new FoundPattern(pattern, specificType, mixed, start, end, resolvedMspb));
    }

    #endregion

    #region Clustering & Categorisation (clustering.js & categorise.js)

    private sealed class ClusterBuilder
    {
        public double SumMs;
        public readonly double OriginalMsPerBeat;
        public int Count = 1;
        public int Bpm;

        public ClusterBuilder(double val)
        {
            SumMs = val;
            OriginalMsPerBeat = val;
        }

        public void Add(double v)
        {
            Count++;
            SumMs += v;
        }

        public void Calculate()
        {
            double avg = SumMs / Count;
            Bpm = avg <= 0 ? 0 : (int)Math.Round(60000.0 / avg, MidpointRounding.AwayFromZero);
        }
    }

    private sealed class InternalCluster
    {
        public string Pattern { get; init; } = string.Empty;
        public List<(string Name, double Ratio)> SpecificTypes { get; init; } = new();
        public double RatingMultiplier { get; set; }
        public int Bpm { get; init; }
        public bool Mixed { get; init; }
        public double Amount { get; init; }
        public double Importance => Amount * RatingMultiplier * Bpm;
    }

    private static double ResolveRatingMultiplier(string pattern, string? specificType, string modeTag)
    {
        bool isLnCore = pattern is CoreCoordination or CoreDensity or CoreWildcard;
        bool isRcCore = pattern is CoreStream or CoreChordstream or CoreJacks;

        double defaultMult = CoreRatingMultiplier.GetValueOrDefault(pattern, 1.0);
        var subtypeMap = SubtypeMultiplierByMode.GetValueOrDefault(modeTag) ?? SubtypeMultiplierByMode["Mix"];

        double value = specificType == null
            ? defaultMult
            : subtypeMap.GetValueOrDefault(specificType, defaultMult);

        if (modeTag == "RC" && isLnCore)
        {
            var mixMap = SubtypeMultiplierByMode["Mix"];
            double b = specificType == null ? defaultMult : mixMap.GetValueOrDefault(specificType, defaultMult);
            value = b * RcLnCoreScale;
        }

        if (modeTag == "LN" && isRcCore)
            value *= RcCoreLnScale;

        return value;
    }

    private static double ComputePatternAmount(List<(double Start, double End)> sortedStartsEnds)
    {
        if (sortedStartsEnds.Count == 0) return 0.0;
        double total = 0.0;
        double curStart = sortedStartsEnds[0].Start;
        double curEnd = sortedStartsEnds[0].End;

        foreach (var (s, e) in sortedStartsEnds)
        {
            if (curEnd < e)
            {
                total += curEnd - curStart;
                curStart = s;
                curEnd = e;
            }
            else
            {
                curEnd = Math.Max(curEnd, e);
            }
        }
        total += curEnd - curStart;
        return Math.Max(0.0, total);
    }

    private static List<InternalCluster> CalculateClusteredPatterns(List<FoundPattern> patterns, string modeTag)
    {
        var bpmsNonMixed = new List<ClusterBuilder>();
        var bpmsMixed = new Dictionary<string, ClusterBuilder>(StringComparer.Ordinal);
        var pwc = new List<(FoundPattern Pattern, ClusterBuilder Cluster)>(patterns.Count);

        foreach (var p in patterns)
        {
            ClusterBuilder cb;
            if (p.Mixed)
            {
                if (!bpmsMixed.TryGetValue(p.Pattern, out cb!))
                {
                    cb = new ClusterBuilder(p.MsPerBeat);
                    bpmsMixed[p.Pattern] = cb;
                }
                else
                {
                    cb.Add(p.MsPerBeat);
                }
            }
            else
            {
                cb = null!;
                foreach (var c in bpmsNonMixed)
                {
                    if (Math.Abs(c.OriginalMsPerBeat - p.MsPerBeat) < BpmClusterThreshold)
                    {
                        c.Add(p.MsPerBeat);
                        cb = c;
                        break;
                    }
                }
                if (cb == null)
                {
                    cb = new ClusterBuilder(p.MsPerBeat);
                    bpmsNonMixed.Add(cb);
                }
            }
            pwc.Add((p, cb));
        }

        foreach (var c in bpmsNonMixed) c.Calculate();
        foreach (var c in bpmsMixed.Values) c.Calculate();

        var groups = new Dictionary<string, (string Pattern, bool Mixed, int Bpm, List<FoundPattern> Items)>(StringComparer.Ordinal);
        foreach (var (p, c) in pwc)
        {
            string key = $"{p.Pattern}@@{(p.Mixed ? 1 : 0)}@@{c.Bpm}";
            if (!groups.TryGetValue(key, out var g))
            {
                g = (p.Pattern, p.Mixed, c.Bpm, new List<FoundPattern>());
                groups[key] = g;
            }
            g.Items.Add(p);
        }

        var outList = new List<InternalCluster>(groups.Count);
        foreach (var g in groups.Values)
        {
            var startsEnds = g.Items.Select(m => (m.Start, m.End)).OrderBy(se => se.Start).ToList();
            var counter = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var m in g.Items)
            {
                if (m.SpecificType != null)
                    counter[m.SpecificType] = counter.GetValueOrDefault(m.SpecificType, 0) + 1;
            }

            int dataCount = g.Items.Count;
            var specTypes = counter
                .Select(kv => (Name: kv.Key, Ratio: (double)kv.Value / dataCount))
                .OrderByDescending(x => x.Ratio)
                .ToList();

            string? domSpec = specTypes.Count > 0 ? specTypes[0].Name : null;
            double amt = ComputePatternAmount(startsEnds);

            outList.Add(new InternalCluster
            {
                Pattern = g.Pattern,
                SpecificTypes = specTypes,
                RatingMultiplier = ResolveRatingMultiplier(g.Pattern, domSpec, modeTag),
                Bpm = g.Bpm,
                Mixed = g.Mixed,
                Amount = amt
            });
        }

        bool hasDw = outList.Any(c => c.Pattern is CoreDensity or CoreWildcard);
        if (hasDw && Math.Abs(ReleaseWithDwMultiplier - 1.0) > 1e-9)
        {
            foreach (var c in outList)
            {
                if (c.SpecificTypes.Any(st => st.Name == "Release" && st.Ratio > 0))
                    c.RatingMultiplier *= ReleaseWithDwMultiplier;
            }
        }

        return outList;
    }

    private static string CategoriseChart(List<InternalCluster> orderedClusters)
    {
        if (orderedClusters.Count == 0)
            return "Uncategorised";

        double firstImp = orderedClusters[0].Importance;
        if (firstImp <= 0)
            return orderedClusters[0].SpecificTypes.Count > 0
                ? orderedClusters[0].SpecificTypes[0].Name
                : orderedClusters[0].Pattern;

        var cluster1 = orderedClusters[0];
        bool tech = cluster1.Mixed;

        string name;
        if (cluster1.SpecificTypes.Count > 0 && cluster1.SpecificTypes[0].Ratio > 0.05)
        {
            name = cluster1.SpecificTypes[0].Name;
        }
        else if (cluster1.SpecificTypes.Count >= 2 &&
                 cluster1.SpecificTypes[0].Name == "Jumpstream" &&
                 cluster1.SpecificTypes[1].Name == "Handstream")
        {
            double a1 = cluster1.SpecificTypes[0].Ratio;
            double a2 = cluster1.SpecificTypes[1].Ratio;
            name = (a2 / Math.Max(1e-9, a1)) > CategoryJsHsSecondaryRatio
                ? "Jumpstream/Handstream"
                : cluster1.Pattern;
        }
        else
        {
            name = cluster1.Pattern;
        }

        return tech ? $"{name} Tech" : name;
    }

    private static bool DetectVibroFromLongjack(List<InternalCluster> clusters, double rate)
    {
        foreach (var c in clusters)
        {
            double effBpm = c.Bpm * rate;
            if (effBpm < LongjackVibroMinBpm) continue;
            foreach (var (name, ratio) in c.SpecificTypes)
            {
                if (name == "Longjacks" && ratio >= LongjackVibroRatioThreshold)
                    return true;
            }
        }
        return false;
    }

    #endregion
}
