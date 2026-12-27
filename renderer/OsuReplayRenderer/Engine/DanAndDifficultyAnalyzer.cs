using System.Globalization;
using osu.Game.Beatmaps;
using osu.Game.Rulesets;
using osu.Game.Rulesets.Difficulty;
using osu.Game.Rulesets.Mania.Objects;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Objects.Types;
using OsuReplayRenderer.Engine.Mania;
using OsuReplayRenderer.Models;

namespace OsuReplayRenderer.Engine;

public sealed class BeatmapAnalysisInfo
{
    public double ModdedStarRating { get; init; }
    public double ModdedBpm { get; init; }
    public double ClockRate { get; init; } = 1.0;
    public float Ar { get; init; }
    public float Cs { get; init; }
    public float Od { get; init; }
    public float Hp { get; init; }
    public double AverageNps { get; init; }
    public double PeakNps { get; init; }
    public double LnRatio { get; init; }
    public string DanLabel { get; init; } = string.Empty;
    public string PatternTag { get; init; } = string.Empty;
    public double BeatmapLengthMs { get; init; }
    public int TotalHitObjects { get; init; }
    public float[] DensityBins { get; init; } = Array.Empty<float>();
    public DifficultyAttributes? DifficultyAttributes { get; init; }
    public List<TimedDifficultyAttributes> TimedDifficultyAttributes { get; init; } = new();
    public double MaxSsPp { get; init; }

    // Community-standard Mania analysis (SunnyXxy Star-Rating-Rebirth + osumania_map_analyser)
    public bool IsMania { get; init; }
    public int KeyCount { get; init; }
    public double SunnyStarRating { get; init; }
    public double SunnyLnStarRating { get; init; }
    public string RcDanLabel { get; init; } = string.Empty;
    public string RcDanBase { get; init; } = string.Empty;
    public string RcDanDegree { get; init; } = string.Empty;
    public double? RcDanNumeric { get; init; }
    public double RcDanProgress { get; init; }
    public bool ShowLnDan { get; init; }
    public string LnDanLabel { get; init; } = string.Empty;
    public string LnDanBase { get; init; } = string.Empty;
    public string LnDanDegree { get; init; } = string.Empty;
    public double LnDanProgress { get; init; }
    public string ModeTag { get; init; } = string.Empty; // "RC", "LN", "HB", "Mix"
    public bool HasSv { get; init; }
    public double SvAmount { get; init; }
    public bool IsVibro { get; init; }
    public string PatternCategory { get; init; } = string.Empty;
    public List<ManiaPatternClusterInfo> TopPatterns { get; init; } = new();
    public LiveDanTimelineResult? LiveDanTimeline { get; init; }
}

public static class DanAndDifficultyAnalyzer
{
    public static BeatmapAnalysisInfo Analyze(
        WorkingBeatmap workingBeatmap,
        Ruleset ruleset,
        IReadOnlyList<Mod> mods,
        BeatmapSummary summary,
        string? customDanOverride = null,
        TosuOverlayConfig? overlayConfig = null)
    {
        double rate = 1.0;
        bool isHr = false;
        bool isEz = false;
        foreach (var m in mods)
        {
            if (m is IApplicableToRate r)
                rate = r.ApplyToRate(0, rate);
            string acr = m.Acronym?.ToUpperInvariant() ?? string.Empty;
            if (acr == "HR") isHr = true;
            else if (acr == "EZ") isEz = true;
        }
        rate = Math.Clamp(rate, 0.25, 4.0);

        var clonedMods = mods.Select(m => m.DeepClone()).ToArray();
        DifficultyAttributes? diffAttrs = null;
        var timedAttrs = new List<TimedDifficultyAttributes>();
        double moddedSr = summary.StarRating;
        try
        {
            var calc = ruleset.CreateDifficultyCalculator(workingBeatmap);
            diffAttrs = calc.Calculate(clonedMods);
            if (diffAttrs != null && diffAttrs.StarRating > 0)
                moddedSr = Math.Round(diffAttrs.StarRating, 2);
            try
            {
                timedAttrs = calc.CalculateTimed(clonedMods);
                timedAttrs.Sort((a, b) => a.Time.CompareTo(b.Time));
            }
            catch { }
        }
        catch { }

        IBeatmap? playable = null;
        try
        {
            playable = workingBeatmap.GetPlayableBeatmap(ruleset.RulesetInfo, clonedMods);
        }
        catch { }

        double lengthMs = summary.LengthMs > 0 ? summary.LengthMs : 60_000;
        double avgNps = 0;
        double peakNps = 0;
        double lnRatio = 0;
        float[] bins = new float[60];

        if (playable != null && playable.HitObjects.Count > 0)
        {
            double firstTime = playable.HitObjects[0].StartTime;
            double lastTime = playable.HitObjects[^1].StartTime;
            foreach (var ho in playable.HitObjects)
            {
                if (ho is IHasDuration dur && dur.EndTime > lastTime)
                    lastTime = dur.EndTime;
            }
            lengthMs = Math.Max(1000.0, lastTime);
            double spanSec = Math.Max(1.0, (lastTime - firstTime) / 1000.0 / rate);
            avgNps = playable.HitObjects.Count / spanSec;

            int lnCount = 0;
            foreach (var ho in playable.HitObjects)
            {
                if (ho is IHasDuration d && d.Duration > 1.0)
                    lnCount++;
                int bin = (int)Math.Clamp((ho.StartTime / lengthMs) * bins.Length, 0, bins.Length - 1);
                bins[bin] += 1f;
            }
            lnRatio = (double)lnCount / playable.HitObjects.Count;

            double binSec = Math.Max(0.25, (lengthMs / bins.Length) / 1000.0 / rate);
            float maxBin = 0f;
            for (int i = 0; i < bins.Length; i++)
            {
                double nps = bins[i] / binSec;
                if (nps > peakNps) peakNps = nps;
                if (bins[i] > maxBin) maxBin = bins[i];
            }
            if (maxBin > 0.001f)
            {
                for (int i = 0; i < bins.Length; i++)
                    bins[i] /= maxBin;
            }
        }

        float ar = playable?.Difficulty.ApproachRate ?? summary.Ar;
        float cs = playable?.Difficulty.CircleSize ?? summary.Cs;
        float od = playable?.Difficulty.OverallDifficulty ?? summary.Od;
        float hp = playable?.Difficulty.DrainRate ?? summary.Hp;
        double bpm = Math.Round((summary.Bpm > 0 ? summary.Bpm : 120.0) * rate, 1);

        int modeId = ruleset.RulesetInfo.OnlineID;
        bool isMania = modeId == 3;
        int keyCount = isMania ? Math.Clamp((int)Math.Round(cs), 1, 18) : 0;

        // Mania community engine (SunnyXxy Star-Rating-Rebirth + osumania_map_analyser RC/LN Dan & Pattern Engine)
        double sunnySr = 0.0;
        double sunnyLnSr = 0.0;
        string rcDanLabel = string.Empty;
        string rcDanBase = string.Empty;
        string rcDanDegree = string.Empty;
        double? rcDanNumeric = null;
        double rcDanProgress = 0.0;
        bool showLnDan = false;
        string lnDanLabel = string.Empty;
        string lnDanBase = string.Empty;
        string lnDanDegree = string.Empty;
        double lnDanProgress = 0.0;
        string modeTag = string.Empty;
        bool hasSv = false;
        double svAmount = 0.0;
        bool isVibro = false;
        string patternCategory = string.Empty;
        var topPatterns = new List<ManiaPatternClusterInfo>();
        LiveDanTimelineResult? liveDanTimeline = null;

        if (isMania && playable != null && playable.HitObjects.Count > 0)
        {
            var (notes, timingSegments, isSvTiming, patternBpm, patternSv) = ExtractManiaChartData(
                playable, keyCount, lengthMs, summary.OsuFilePath);

            double baseOd = workingBeatmap.BeatmapInfo?.Difficulty != null
                ? workingBeatmap.BeatmapInfo.Difficulty.OverallDifficulty
                : (summary.Od > 0 ? summary.Od : od);
            bool extendedRange = overlayConfig?.ExtendedDanRange ?? false;
            bool alwaysShowLn = overlayConfig?.AlwaysShowLnDan ?? false;

            var sunny = SunnyStarRatingCalculator.Analyze(
                notes, keyCount, baseOd, rate, isHr, isEz, timingSegments, isSvTiming, bins.Length);

            var patterns = ManiaPatternAnalyzer.Analyze(notes, keyCount, rate, patternBpm, patternSv);

            var danEst = ManiaDanIntervals.Estimate(
                keyCount,
                sunny.StarRating,
                sunny.LnStarRating,
                sunny.LnRatio,
                sunny.LnPartsRatio,
                extendedRange,
                alwaysShowLn);

            sunnySr = Math.Round(sunny.StarRating, 2);
            sunnyLnSr = Math.Round(danEst.LnEffectiveSr > 0 ? danEst.LnEffectiveSr : sunny.LnStarRating, 2);
            rcDanLabel = danEst.RcLabel;
            rcDanBase = danEst.RcBase;
            rcDanDegree = danEst.RcDegree;
            rcDanNumeric = danEst.RcNumeric;
            rcDanProgress = danEst.RcTierProgress;
            showLnDan = danEst.ShowLnDan && (overlayConfig?.ShowLnDan ?? true);
            lnDanLabel = danEst.LnLabel;
            lnDanBase = danEst.LnBase;
            lnDanDegree = danEst.LnDegree;
            lnDanProgress = danEst.LnTierProgress;
            modeTag = patterns.ModeTag;
            svAmount = patterns.SvAmount;
            hasSv = patterns.HasSv || sunny.IsSv;
            isVibro = patterns.IsVibro;
            patternCategory = patterns.Category;
            topPatterns = patterns.TopClusters;

            if (sunny.StrainBins.Length == bins.Length && sunny.StrainBins.Any(v => v > 0.01f))
                bins = sunny.StrainBins;

            // Build real-time windowed Live Dan timeline when requested
            if (sunny.RawCornersMs.Length > 0 && sunny.RawDAll.Length > 0)
            {
                var (rcTable, lnTable) = ManiaDanIntervals.ResolveTables(keyCount, extendedRange);
                Func<double, (string Label, string Base, string Degree, double Progress)>? evalRc = rcTable != null
                    ? sr =>
                    {
                        var (lbl, prog) = ManiaDanIntervals.LookupInterval(sr, rcTable, "Unranked RC");
                        ManiaDanIntervals.SplitBaseAndDegree(lbl, out string b, out string d);
                        return (lbl, b, d, prog);
                    }
                    : sr => ($"{keyCount}K ★{sr:0.00}", $"{keyCount}K", string.Empty, 0.0);

                Func<double, (string Label, string Base, string Degree, double Progress)>? evalLn = lnTable != null
                    ? sr =>
                    {
                        var (lbl, prog) = ManiaDanIntervals.LookupInterval(sr, lnTable, "Unranked LN");
                        ManiaDanIntervals.SplitBaseAndDegree(lbl, out string b, out string d);
                        return (lbl, b, d, prog);
                    }
                    : null;

                double windowSec = overlayConfig?.LiveDanWindowSeconds ?? 5.0;
                liveDanTimeline = LiveDanTimelineBuilder.Build(
                    sunny.RawCornersMs,
                    sunny.RawDAll,
                    sunny.RawLnCornersMs,
                    sunny.RawLnDAll,
                    rate,
                    sunnySr,
                    sunnyLnSr,
                    windowSec,
                    isMania: true,
                    keyCount,
                    extendedRange,
                    alwaysShowLn,
                    notes,
                    evalRc,
                    evalLn);
            }
        }

        string patternTag = isMania
            ? BuildManiaPatternTag(keyCount, modeTag, patternCategory)
            : ComputeNonManiaPatternTag(modeId, bpm);

        string danLabel = !string.IsNullOrWhiteSpace(customDanOverride)
            ? customDanOverride.Trim()
            : (isMania && !string.IsNullOrEmpty(rcDanLabel)
                ? (showLnDan && !string.IsNullOrEmpty(lnDanLabel) ? $"{rcDanLabel} || {lnDanLabel}" : rcDanLabel)
                : DetermineNonManiaTier(moddedSr));

        double maxSsPp = 0;
        if (diffAttrs != null && playable != null)
        {
            try
            {
                var perfCalc = ruleset.CreatePerformanceCalculator();
                if (perfCalc != null)
                {
                    var sp = ruleset.CreateScoreProcessor();
                    foreach (var m in clonedMods)
                    {
                        if (m is IApplicableToScoreProcessor ap)
                            ap.ApplyToScoreProcessor(sp);
                    }
                    sp.ApplyBeatmap(playable);

                    var ssScore = new osu.Game.Scoring.ScoreInfo(workingBeatmap.BeatmapInfo, ruleset.RulesetInfo)
                    {
                        Mods = clonedMods
                    };

                    try
                    {
                        var simMethod = typeof(osu.Game.Rulesets.Scoring.JudgementProcessor)
                            .GetMethod("SimulateAutoplay", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                        if (simMethod != null)
                        {
                            simMethod.Invoke(sp, new object[] { playable });
                            sp.PopulateScore(ssScore);
                        }
                        else
                        {
                            throw new MissingMethodException("SimulateAutoplay");
                        }
                    }
                    catch
                    {
                        ssScore.Accuracy = 1.0;
                        ssScore.MaxCombo = sp.MaximumCombo > 0 ? sp.MaximumCombo : diffAttrs.MaxCombo;
                        ssScore.Statistics.Clear();
                        ssScore.MaximumStatistics.Clear();
                        foreach (var kv in sp.MaximumStatistics)
                        {
                            ssScore.Statistics[kv.Key] = kv.Value;
                            ssScore.MaximumStatistics[kv.Key] = kv.Value;
                        }
                    }

                    ssScore.Mods = clonedMods;
                    var perf = perfCalc.Calculate(ssScore, diffAttrs);
                    if (perf != null && double.IsFinite(perf.Total))
                        maxSsPp = Math.Round(perf.Total, 1);
                }
            }
            catch { }
        }

        return new BeatmapAnalysisInfo
        {
            ModdedStarRating = moddedSr,
            ModdedBpm = bpm,
            ClockRate = rate,
            Ar = ar,
            Cs = cs,
            Od = od,
            Hp = hp,
            AverageNps = Math.Round(avgNps, 1),
            PeakNps = Math.Round(peakNps, 1),
            LnRatio = Math.Round(lnRatio, 2),
            DanLabel = danLabel,
            PatternTag = patternTag,
            BeatmapLengthMs = lengthMs,
            TotalHitObjects = playable?.HitObjects.Count ?? 0,
            DensityBins = bins,
            DifficultyAttributes = diffAttrs,
            TimedDifficultyAttributes = timedAttrs,
            MaxSsPp = maxSsPp,

            IsMania = isMania,
            KeyCount = keyCount,
            SunnyStarRating = sunnySr,
            SunnyLnStarRating = sunnyLnSr,
            RcDanLabel = rcDanLabel,
            RcDanBase = rcDanBase,
            RcDanDegree = rcDanDegree,
            RcDanNumeric = rcDanNumeric,
            RcDanProgress = rcDanProgress,
            ShowLnDan = showLnDan,
            LnDanLabel = lnDanLabel,
            LnDanBase = lnDanBase,
            LnDanDegree = lnDanDegree,
            LnDanProgress = lnDanProgress,
            ModeTag = modeTag,
            HasSv = hasSv,
            SvAmount = svAmount,
            IsVibro = isVibro,
            PatternCategory = patternCategory,
            TopPatterns = topPatterns,
            LiveDanTimeline = liveDanTimeline
        };
    }

    /// <summary>
    /// Standalone analyzer directly from raw .osu file text (used by CLI diagnostics & parity verification tests).
    /// </summary>
    public static BeatmapAnalysisInfo AnalyzeManiaOsuText(
        string osuText,
        double clockRate = 1.0,
        bool isHardRock = false,
        bool isEasy = false,
        bool extendedDanRange = false,
        bool alwaysShowLn = false)
    {
        var (notes, keyCount, od, bpm) = ParseManiaNotesFromOsuText(osuText);
        double endTimeMs = notes.Count > 0
            ? notes.Max(n => n.IsLong ? n.Tail : n.Head)
            : 60_000.0;

        var (timings, isSvTiming) = SunnyStarRatingCalculator.ParseTimingsAndDetectSv(osuText);
        var (patternBpm, patternSv) = ManiaPatternAnalyzer.ParseTimingPointsFromOsuText(osuText, endTimeMs);

        var sunny = SunnyStarRatingCalculator.Analyze(
            notes, keyCount, od, clockRate, isHardRock, isEasy, timings, isSvTiming);

        var patterns = ManiaPatternAnalyzer.Analyze(notes, keyCount, clockRate, patternBpm, patternSv);

        var danEst = ManiaDanIntervals.Estimate(
            keyCount,
            sunny.StarRating,
            sunny.LnStarRating,
            sunny.LnRatio,
            sunny.LnPartsRatio,
            extendedDanRange,
            alwaysShowLn);

        return new BeatmapAnalysisInfo
        {
            IsMania = true,
            KeyCount = keyCount,
            Cs = keyCount,
            Od = (float)od,
            ClockRate = clockRate,
            ModdedBpm = Math.Round(bpm * clockRate, 1),
            LnRatio = Math.Round(sunny.LnRatio, 4),
            TotalHitObjects = notes.Count,
            BeatmapLengthMs = endTimeMs,
            DensityBins = sunny.StrainBins,
            SunnyStarRating = Math.Round(sunny.StarRating, 4),
            SunnyLnStarRating = Math.Round(danEst.LnEffectiveSr > 0 ? danEst.LnEffectiveSr : sunny.LnStarRating, 4),
            RcDanLabel = danEst.RcLabel,
            RcDanBase = danEst.RcBase,
            RcDanDegree = danEst.RcDegree,
            RcDanNumeric = danEst.RcNumeric,
            RcDanProgress = danEst.RcTierProgress,
            ShowLnDan = danEst.ShowLnDan,
            LnDanLabel = danEst.LnLabel,
            LnDanBase = danEst.LnBase,
            LnDanDegree = danEst.LnDegree,
            LnDanProgress = danEst.LnTierProgress,
            DanLabel = danEst.CombinedLabel,
            ModeTag = patterns.ModeTag,
            HasSv = patterns.HasSv || sunny.IsSv,
            SvAmount = patterns.SvAmount,
            IsVibro = patterns.IsVibro,
            PatternCategory = patterns.Category,
            PatternTag = BuildManiaPatternTag(keyCount, patterns.ModeTag, patterns.Category),
            TopPatterns = patterns.TopClusters
        };
    }

    private static (
        List<SunnyNote> Notes,
        List<TimingSegment> TimingSegments,
        bool IsSvTiming,
        List<PatternBpmPoint> PatternBpm,
        List<PatternSvPoint> PatternSv) ExtractManiaChartData(
        IBeatmap playable,
        int keyCount,
        double endTimeMs,
        string? osuFilePath)
    {
        var notes = new List<SunnyNote>(playable.HitObjects.Count);
        foreach (var ho in playable.HitObjects)
        {
            int col = ho is ManiaHitObject mho
                ? Math.Clamp(mho.Column, 0, Math.Max(0, keyCount - 1))
                : 0;
            int head = (int)Math.Truncate(ho.StartTime);
            int tail = (ho is IHasDuration dur && dur.Duration > 1.0)
                ? (int)Math.Truncate(dur.EndTime)
                : -1;
            notes.Add(new SunnyNote(col, head, tail));
        }

        // Prefer exact .osu timing points if the file exists on disk; otherwise build directly from playable.ControlPointInfo
        if (!string.IsNullOrWhiteSpace(osuFilePath) && File.Exists(osuFilePath))
        {
            try
            {
                string osuText = File.ReadAllText(osuFilePath);
                var (timings, isSv) = SunnyStarRatingCalculator.ParseTimingsAndDetectSv(osuText);
                var (pBpm, pSv) = ManiaPatternAnalyzer.ParseTimingPointsFromOsuText(osuText, endTimeMs);
                return (notes, timings, isSv, pBpm, pSv);
            }
            catch
            {
                // Fall back to ControlPointInfo below
            }
        }

        var rawTimingList = new List<(bool Uninherited, double Time, double BeatLen, int Meter, double Mult)>();
        var timingSegments = new List<TimingSegment>();
        var cpi = playable.ControlPointInfo;

        foreach (var tp in cpi.TimingPoints)
        {
            double beatLen = tp.BeatLength > 0 ? tp.BeatLength : 500.0;
            int sig = tp.TimeSignature.Numerator > 0 ? tp.TimeSignature.Numerator : 4;
            timingSegments.Add(new TimingSegment(tp.Time, beatLen, sig));
            rawTimingList.Add((true, tp.Time, beatLen, sig, 1.0));
        }

        // Extract inherited SV changes from EffectPoints / ScrollSpeed (and LegacyControlPointInfo.DifficultyPoints fallback)
        double svTotalMs = 0;
        int svIntervals = 0;
        bool inSv = false;
        double svStart = 0;
        bool foundNonOneScroll = false;

        foreach (var ep in cpi.EffectPoints)
        {
            double mult = ep.ScrollSpeed;
            if (!double.IsFinite(mult) || mult <= 0) continue;
            rawTimingList.Add((false, ep.Time, -100.0 / mult, 4, mult));

            bool isNonOne = Math.Abs(mult - 1.0) > 0.05;
            if (isNonOne) foundNonOneScroll = true;
            if (isNonOne && !inSv)
            {
                svIntervals++;
                inSv = true;
                svStart = ep.Time;
            }
            else if (!isNonOne && inSv)
            {
                svTotalMs += ep.Time - svStart;
                inSv = false;
            }
        }

        // Some osu!lazer versions / legacy beatmaps store inherited green-line SV in LegacyControlPointInfo.DifficultyPoints
        if (!foundNonOneScroll)
        {
            var diffPointsProp = cpi.GetType().GetProperty("DifficultyPoints");
            if (diffPointsProp?.GetValue(cpi) is System.Collections.IEnumerable diffPoints)
            {
                var diffEntries = new List<(double Time, double Mult)>();
                foreach (var dp in diffPoints)
                {
                    if (dp == null) continue;
                    var dpType = dp.GetType();
                    var timeVal = dpType.GetProperty("Time")?.GetValue(dp);
                    var velVal = dpType.GetProperty("SliderVelocity")?.GetValue(dp);
                    if (timeVal is double t && velVal is double mult && double.IsFinite(mult) && mult > 0)
                        diffEntries.Add((t, mult));
                }

                if (diffEntries.Count > 0)
                {
                    svTotalMs = 0;
                    svIntervals = 0;
                    inSv = false;
                    svStart = 0;
                    rawTimingList.RemoveAll(p => !p.Uninherited);

                    foreach (var (t, mult) in diffEntries)
                    {
                        rawTimingList.Add((false, t, -100.0 / mult, 4, mult));
                        bool isNonOne = Math.Abs(mult - 1.0) > 0.05;
                        if (isNonOne && !inSv)
                        {
                            svIntervals++;
                            inSv = true;
                            svStart = t;
                        }
                        else if (!isNonOne && inSv)
                        {
                            svTotalMs += t - svStart;
                            inSv = false;
                        }
                    }
                }
            }
        }

        if (inSv && timingSegments.Count > 0)
            svTotalMs += Math.Max(0, endTimeMs - svStart);

        if (timingSegments.Count == 0)
            timingSegments.Add(new TimingSegment(0, 500.0, 4));

        // Sort by Time ascending, and at equal timestamps place uninherited red lines BEFORE inherited green SV lines
        rawTimingList.Sort((a, b) =>
        {
            int cmp = a.Time.CompareTo(b.Time);
            if (cmp != 0) return cmp;
            return b.Uninherited.CompareTo(a.Uninherited);
        });
        var (patternBpm, patternSv) = ManiaPatternAnalyzer.ConvertTimingPoints(rawTimingList, endTimeMs);
        bool isSvTiming = svIntervals > 1 && svTotalMs > 2000.0;

        return (notes, timingSegments, isSvTiming, patternBpm, patternSv);
    }

    private static (List<SunnyNote> Notes, int KeyCount, double Od, double Bpm) ParseManiaNotesFromOsuText(string osuText)
    {
        int keyCount = 4;
        double od = 8.0;
        double firstBeatLen = 500.0;
        bool gotBeatLen = false;
        var notes = new List<SunnyNote>();

        string section = string.Empty;
        using var reader = new StringReader(osuText ?? string.Empty);
        string? raw;
        while ((raw = reader.ReadLine()) != null)
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal)) continue;
            if (line[0] == '[' && line[^1] == ']')
            {
                section = line[1..^1];
                continue;
            }

            if (section == "Difficulty")
            {
                int idx = line.IndexOf(':');
                if (idx <= 0) continue;
                string k = line[..idx].Trim();
                string v = line[(idx + 1)..].Trim();
                if (k == "CircleSize" && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double csVal))
                    keyCount = Math.Clamp((int)Math.Truncate(csVal), 1, 18);
                else if (k == "OverallDifficulty" && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double odVal))
                    od = odVal;
            }
            else if (section == "TimingPoints" && !gotBeatLen)
            {
                var p = line.Split(',');
                if (p.Length >= 2 && double.TryParse(p[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double bl) && bl > 0)
                {
                    firstBeatLen = bl;
                    gotBeatLen = true;
                }
            }
            else if (section == "HitObjects")
            {
                var p = line.Split(',');
                if (p.Length < 5) continue;
                if (!double.TryParse(p[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double x)) continue;
                if (!double.TryParse(p[2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double t)) continue;
                if (!int.TryParse(p[3].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int typ)) continue;

                int col = Math.Clamp((int)Math.Floor(x * keyCount / 512.0), 0, keyCount - 1);
                int head = (int)Math.Truncate(t);
                int tail = -1;
                if ((typ & 128) != 0 && p.Length >= 6)
                {
                    string endPart = p[5].Split(':')[0].Trim();
                    if (double.TryParse(endPart, NumberStyles.Float, CultureInfo.InvariantCulture, out double et) && et > head)
                        tail = (int)Math.Truncate(et);
                }
                notes.Add(new SunnyNote(col, head, tail));
            }
        }

        double bpm = firstBeatLen > 0 ? 60000.0 / firstBeatLen : 120.0;
        return (notes, keyCount, od, bpm);
    }

    private static string BuildManiaPatternTag(int keys, string modeTag, string category)
    {
        string mode = string.IsNullOrWhiteSpace(modeTag) ? "RC" : modeTag;
        if (!string.IsNullOrWhiteSpace(category) && !string.Equals(category, "Uncategorised", StringComparison.OrdinalIgnoreCase))
            return $"{keys}K {mode} · {category}";
        return $"{keys}K {mode}";
    }

    private static string ComputeNonManiaPatternTag(int modeId, double bpm) => modeId switch
    {
        0 => bpm >= 210 ? "Speed/Stream" : "Standard",
        1 => bpm >= 200 ? "Taiko Stream" : "Taiko",
        2 => "Catch",
        _ => "osu!"
    };

    private static string DetermineNonManiaTier(double sr) => sr switch
    {
        < 2.0 => "Easy Tier",
        < 3.2 => "Normal Tier",
        < 4.5 => "Hard Tier",
        < 5.6 => "Insane Tier",
        < 6.7 => "Expert Tier",
        < 7.8 => "Master Tier",
        < 9.0 => "Grandmaster",
        _ => "Mythic Tier"
    };
}
