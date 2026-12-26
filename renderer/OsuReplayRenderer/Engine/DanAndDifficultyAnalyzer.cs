using System.Text.RegularExpressions;
using osu.Game.Beatmaps;
using osu.Game.Rulesets;
using osu.Game.Rulesets.Difficulty;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Objects.Types;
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
}

public static class DanAndDifficultyAnalyzer
{
    private static readonly Regex ExplicitDanRegex = new(
        @"(?i)\b((?:regular|extra|reform|malody|ln|jack|speed|tech|stamina)?\s*(?:1st|2nd|3rd|[4-9]th|1[0-9]th)\s*dan|dan\s*(?:[1-9]|1[0-9])|(?:alpha|beta|gamma|delta|epsilon|zeta|eta|theta|tachyon|luminosity|stellaris|overjoy|kaiden)\s*(?:dan|v\d+)?|(?:extra|ex)\s*[1-9]\b|lv\.?\s*\d{1,2})\b|(?:[一二三四五六七八九十]|10|[1-9])段|皆传|神段|星段|超段|[αβγδεζηθ]\s*(?:dan|段)?",
        RegexOptions.Compiled);

    public static BeatmapAnalysisInfo Analyze(
        WorkingBeatmap workingBeatmap,
        Ruleset ruleset,
        IReadOnlyList<Mod> mods,
        BeatmapSummary summary,
        string? customDanOverride = null)
    {
        double rate = 1.0;
        foreach (var m in mods)
        {
            if (m is IApplicableToRate r)
                rate = r.ApplyToRate(0, rate);
        }
        rate = Math.Clamp(rate, 0.25, 4.0);

        DifficultyAttributes? diffAttrs = null;
        var timedAttrs = new List<TimedDifficultyAttributes>();
        double moddedSr = summary.StarRating;
        try
        {
            var calc = ruleset.CreateDifficultyCalculator(workingBeatmap);
            diffAttrs = calc.Calculate(mods);
            if (diffAttrs != null && diffAttrs.StarRating > 0)
                moddedSr = Math.Round(diffAttrs.StarRating, 2);
            try
            {
                timedAttrs = calc.CalculateTimed(mods);
            }
            catch { }
        }
        catch { }

        IBeatmap? playable = null;
        try
        {
            playable = workingBeatmap.GetPlayableBeatmap(ruleset.RulesetInfo, mods);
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
        string patternTag = ComputePatternTag(modeId, cs, lnRatio, avgNps, peakNps, bpm);
        string danLabel = !string.IsNullOrWhiteSpace(customDanOverride)
            ? customDanOverride.Trim()
            : DetermineDanLabel(modeId, cs, moddedSr, summary, patternTag);

        double maxSsPp = 0;
        if (diffAttrs != null && playable != null)
        {
            try
            {
                var perfCalc = ruleset.CreatePerformanceCalculator();
                if (perfCalc != null)
                {
                    var ssScore = new osu.Game.Scoring.ScoreInfo(workingBeatmap.BeatmapInfo, ruleset.RulesetInfo)
                    {
                        Accuracy = 1.0,
                        MaxCombo = diffAttrs.MaxCombo > 0 ? diffAttrs.MaxCombo : playable.HitObjects.Count,
                        Mods = mods.ToArray(),
                        TotalScore = 1_000_000
                    };
                    if (modeId == 3)
                        ssScore.Statistics[osu.Game.Rulesets.Scoring.HitResult.Perfect] = playable.HitObjects.Count;
                    else
                        ssScore.Statistics[osu.Game.Rulesets.Scoring.HitResult.Great] = playable.HitObjects.Count;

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
            MaxSsPp = maxSsPp
        };
    }

    private static string ComputePatternTag(int modeId, float cs, double lnRatio, double avgNps, double peakNps, double bpm)
    {
        if (modeId == 3)
        {
            int keys = Math.Clamp((int)Math.Round(cs), 1, 18);
            string style = lnRatio switch
            {
                >= 0.55 => "LN",
                >= 0.25 => "Hybrid",
                _ when peakNps >= 28.0 || bpm >= 220 => "Speed",
                _ when avgNps >= 18.0 => "Stream",
                _ => "Rice"
            };
            return $"{keys}K {style}";
        }

        return modeId switch
        {
            0 => bpm >= 210 ? "Speed/Stream" : "Standard",
            1 => bpm >= 200 ? "Taiko Stream" : "Taiko",
            2 => "Catch",
            _ => "osu!"
        };
    }

    private static string DetermineDanLabel(int modeId, float cs, double sr, BeatmapSummary summary, string patternTag)
    {
        // Check explicit Dan naming in title / difficulty name first
        string combined = $"{summary.Title} {summary.Version}";
        var match = ExplicitDanRegex.Match(combined);
        if (match.Success)
        {
            string found = match.Value.Trim();
            if (found.Length is >= 1 and <= 24)
                return found;
        }

        if (modeId == 3)
        {
            int keys = Math.Clamp((int)Math.Round(cs), 1, 18);
            if (keys >= 7)
            {
                return sr switch
                {
                    < 2.4 => "7K Beginner",
                    < 3.1 => "7K 1st-2nd Dan",
                    < 3.8 => "7K 3rd-4th Dan",
                    < 4.5 => "7K 5th-6th Dan",
                    < 5.2 => "7K 7th-8th Dan",
                    < 5.9 => "7K 9th Dan",
                    < 6.6 => "7K 10th Dan",
                    < 7.4 => "7K Kaiden",
                    < 8.3 => "7K Overjoy",
                    _ => "7K Stellar+"
                };
            }

            // 4K / general mania Dan curve (Reform / Malody calibrated)
            return sr switch
            {
                < 2.0 => "Beginner",
                < 2.6 => "1st-2nd Dan",
                < 3.1 => "3rd Dan",
                < 3.6 => "4th-5th Dan",
                < 4.1 => "6th Dan",
                < 4.6 => "7th Dan",
                < 5.0 => "8th Dan",
                < 5.4 => "9th Dan",
                < 5.9 => "10th Dan",
                < 6.5 => "Alpha (α)",
                < 7.2 => "Beta (β)",
                < 8.0 => "Gamma (γ)",
                < 8.9 => "Delta (δ)",
                < 9.8 => "Epsilon (ε)",
                _ => "Zeta+ (ζ)"
            };
        }

        // Standard / Taiko / Catch skill tier badge
        return sr switch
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
}
