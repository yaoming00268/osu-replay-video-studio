using System.Reflection;
using osu.Framework.Bindables;
using osu.Game.Beatmaps;
using osu.Game.Rulesets;
using osu.Game.Rulesets.Judgements;
using osu.Game.Rulesets.Mania.Objects;
using osu.Game.Rulesets.Mania.Scoring;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Objects;
using osu.Game.Rulesets.Scoring;
using osu.Game.Scoring;

namespace OsuReplayRenderer.Engine;

/// <summary>
/// Normalizes replay mods and HUD display scoring mode according to the user-selected
/// scoring ruleset version: "auto", "v1" (ScoreV1 / Classic), "v2" (ScoreV2), or "v3" (osu!lazer).
/// </summary>
public static class ScoringVersionHelper
{
    public static string Normalize(string? raw, bool legacyClassicFlag = false)
    {
        string key = (raw ?? "auto").Trim().ToLowerInvariant();
        string norm = key switch
        {
            "v1" or "scorev1" or "classic" or "stable" or "cl" => "v1",
            "v2" or "scorev2" or "sv2" => "v2",
            "v3" or "lazer" or "standardised" or "standardized" => "v3",
            _ => "auto"
        };

        if (norm == "auto" && legacyClassicFlag)
            return "v1";

        return norm;
    }

    public static Mod[] ApplyScoringMods(Ruleset ruleset, IReadOnlyList<Mod> originalMods, string effectiveVersion)
    {
        var baseMods = (originalMods ?? Array.Empty<Mod>())
            .Where(m => m != null)
            .Select(m => m.DeepClone());

        if (effectiveVersion == "auto")
            return baseMods.ToArray();

        // Strip existing Classic / ScoreV2 mods so the requested scoring version applies uniformly
        var filtered = baseMods
            .Where(m => m is not ModClassic && m is not ModScoreV2)
            .ToList();

        if (effectiveVersion == "v1")
        {
            var classicMod = ruleset.CreateAllMods().OfType<ModClassic>().FirstOrDefault();
            if (classicMod != null)
                filtered.Add(classicMod.DeepClone());
        }
        else if (effectiveVersion == "v2")
        {
            var sv2Mod = ruleset.CreateAllMods().OfType<ModScoreV2>().FirstOrDefault();
            if (sv2Mod != null)
                filtered.Add(sv2Mod.DeepClone());
        }

        return filtered.ToArray();
    }

    public static ScoringMode ResolveDisplayScoringMode(string effectiveVersion, int rulesetId, string? displayModeOverride = null)
    {
        string modeKey = (displayModeOverride ?? "auto").Trim().ToLowerInvariant();

        // Mania v1 computes an exact 0..1,000,000 ScoreV1 directly inside ManiaV1ScoreTracker,
        // so keep Standardised display mode to prevent double-conversion in osu!lazer's HUD.
        if (effectiveVersion == "v1" && rulesetId == 3)
            return ScoringMode.Standardised;

        if (modeKey is "classic" or "stable")
            return ScoringMode.Classic;
        if (modeKey is "standardised" or "standardized" or "lazer" or "1m")
            return ScoringMode.Standardised;

        if (effectiveVersion == "v1" && rulesetId != 3)
            return ScoringMode.Classic;

        return ScoringMode.Standardised;
    }
}

/// <summary>
/// Full osu!mania ScoreV1 (osu!stable classic) re-simulation tracker.
/// Hooks osu!lazer's ScoreProcessor.NewJudgement and overrides combo, max combo, accuracy
/// (where MAX and 300 both weight 300), combined LN (面条) judgements (no combo break on early
/// release when head was hit), ScoreV1 (0..1,000,000 with Bonus 0..100), rank, and hit counts.
/// </summary>
public sealed class ManiaV1ScoreTracker : IDisposable
{
    private sealed class HoldNoteState
    {
        public bool HeadJudged;
        public bool HeadHit;
        public double HeadOffsetMs;
        public bool ReleasedEarly;
        public bool Finalized;
    }

    private static readonly FieldInfo? RankField =
        typeof(ScoreProcessor).GetField("rank", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? ScoreResultCountsField =
        typeof(ScoreProcessor).GetField("ScoreResultCounts", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? MaximumResultCountsField =
        typeof(ScoreProcessor).GetField("MaximumResultCounts", BindingFlags.Instance | BindingFlags.NonPublic);

    private readonly ScoreProcessor scoreProcessor;
    private readonly Dictionary<HitObject, HoldNote> holdNoteLookup = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(int Column, int TimeMs), HoldNote> headFallbackLookup = new();
    private readonly Dictionary<(int Column, int TimeMs), HoldNote> tailFallbackLookup = new();
    private readonly Dictionary<(int Column, int TimeMs), HoldNote> bodyFallbackLookup = new();
    private readonly Dictionary<HoldNote, HoldNoteState> holdStates = new(ReferenceEqualityComparer.Instance);
    private readonly int totalV1Notes;
    private readonly int riceNoteCount;
    private readonly int holdNoteCount;

    public int TotalV1Notes => totalV1Notes;
    public int RiceNoteCount => riceNoteCount;
    public int HoldNoteCount => holdNoteCount;
    public int JudgedV1Notes => judgedV1Notes;
    public long CurrentV1Score => currentV1Score;
    public double CurrentV1Accuracy => currentV1Accuracy;

    private readonly double wPerfect;
    private readonly double wGreat;
    private readonly double wGood;
    private readonly double wOk;
    private readonly double modMultiplier;
    private readonly bool hasSilverRankMod;

    // Live V1 counters
    private int countMax;
    private int count300;
    private int count200;
    private int count100;
    private int count50;
    private int countMiss;
    private int judgedV1Notes;
    private int bodyBrokenCount;
    private int tailMissCount;

    private int v1Combo;
    private int v1MaxCombo;

    private double baseScoreAccum;
    private double bonusScoreAccum;
    private double bonusState = 100.0;
    private long currentV1Score;
    private long currentV1ScoreNoMods;
    private double currentV1Accuracy = 1.0;
    private ScoreRank currentV1Rank = ScoreRank.X;

    private bool disposed;

    public ManiaV1ScoreTracker(
        ScoreProcessor scoreProcessor,
        IBeatmap playableBeatmap,
        IReadOnlyList<Mod> activeMods,
        double baseOd)
    {
        this.scoreProcessor = scoreProcessor ?? throw new ArgumentNullException(nameof(scoreProcessor));
        ArgumentNullException.ThrowIfNull(playableBeatmap);

        int rice = 0;
        int lns = 0;
        foreach (var ho in playableBeatmap.HitObjects)
        {
            if (ho is HoldNote hn)
            {
                lns++;
                holdNoteLookup[hn] = hn;
                if (hn.Head != null)
                {
                    holdNoteLookup[hn.Head] = hn;
                    headFallbackLookup[(hn.Head.Column, (int)Math.Round(hn.Head.StartTime))] = hn;
                }
                if (hn.Tail != null)
                {
                    holdNoteLookup[hn.Tail] = hn;
                    tailFallbackLookup[(hn.Tail.Column, (int)Math.Round(hn.Tail.StartTime))] = hn;
                }
                if (hn.Body != null)
                {
                    holdNoteLookup[hn.Body] = hn;
                    bodyFallbackLookup[(hn.Body.Column, (int)Math.Round(hn.Body.StartTime))] = hn;
                }
                holdStates[hn] = new HoldNoteState();
            }
            else if (ho is Note)
            {
                rice++;
            }
        }

        riceNoteCount = rice;
        holdNoteCount = lns;
        totalV1Notes = Math.Max(1, rice + lns);

        double clockRate = 1.0;
        if (activeMods != null)
        {
            foreach (var mod in activeMods)
            {
                if (mod is ModRateAdjust rateMod)
                    clockRate = rateMod.ApplyToRate(0, clockRate);
            }
        }
        clockRate = double.IsFinite(clockRate) ? Math.Max(0.25, clockRate) : 1.0;

        // Exact osu!mania ScoreV1 hit windows scaled to beatmap-time via clockRate (DT/HT/custom rate)
        var hw = new ManiaHitWindows
        {
            ClassicModActive = true,
            SpeedMultiplier = clockRate
        };
        double od = double.IsFinite(baseOd) ? Math.Clamp(baseOd, 0.0, 10.0) : 8.0;
        hw.SetDifficulty(od);
        wPerfect = Math.Max(1.0, hw.WindowFor(HitResult.Perfect));
        wGreat = Math.Max(wPerfect, hw.WindowFor(HitResult.Great));
        wGood = Math.Max(wGreat, hw.WindowFor(HitResult.Good));
        wOk = Math.Max(wGood, hw.WindowFor(HitResult.Ok));

        // Official Mania ScoreV1 mod multiplier (EZ/NF/HT = 0.5x each; DT/NC/HR/HD/FL/MR/CL = 1.0x)
        double mult = 1.0;
        bool silver = false;
        if (activeMods != null)
        {
            foreach (var mod in activeMods)
            {
                string acr = mod?.Acronym?.ToUpperInvariant() ?? string.Empty;
                if (acr is "EZ" or "NF" or "HT" or "DC")
                    mult *= 0.5;
                if (acr is "HD" or "FI" or "FL")
                    silver = true;
            }
        }
        modMultiplier = mult;
        hasSilverRankMod = silver;

        this.scoreProcessor.NewJudgement += OnNewJudgement;
    }

    private bool TryResolveHoldNote(HitObject hitObject, out HoldNote holdNote)
    {
        if (holdNoteLookup.TryGetValue(hitObject, out holdNote!))
            return true;

        if (hitObject is HeadNote head)
            return headFallbackLookup.TryGetValue((head.Column, (int)Math.Round(head.StartTime)), out holdNote!);

        if (hitObject is TailNote tail)
            return tailFallbackLookup.TryGetValue((tail.Column, (int)Math.Round(tail.StartTime)), out holdNote!);

        if (hitObject is HoldNoteBody body)
            return bodyFallbackLookup.TryGetValue((body.Column, (int)Math.Round(body.StartTime)), out holdNote!);

        holdNote = null!;
        return false;
    }

    private void OnNewJudgement(JudgementResult result)
    {
        if (disposed || result?.HitObject == null)
            return;

        if (TryResolveHoldNote(result.HitObject, out var holdNote))
        {
            HandleHoldNoteSubObject(holdNote, result);
        }
        else if (result.HitObject is Note && result.HitObject is not HeadNote && result.HitObject is not TailNote)
        {
            HandleStandaloneNote(result);
        }

        // Always sync so ScoreProcessor HUD bindables never revert to osu!lazer's internal numbers
        SyncIntoScoreProcessor();
    }

    private void HandleStandaloneNote(JudgementResult result)
    {
        HitResult r = NormalizeV1Result(result.Type);
        if (r == HitResult.None)
            return;

        RecordV1Judgement(r, updateCombo: true);
    }

    private void HandleHoldNoteSubObject(HoldNote holdNote, JudgementResult result)
    {
        if (!holdStates.TryGetValue(holdNote, out var state))
        {
            state = new HoldNoteState();
            holdStates[holdNote] = state;
        }

        if (ReferenceEquals(result.HitObject, holdNote.Head) || result.HitObject is HeadNote)
        {
            if (state.HeadJudged || state.Finalized)
                return;

            state.HeadJudged = true;
            state.HeadOffsetMs = result.TimeOffset;

            if (result.IsHit && result.Type != HitResult.Miss)
            {
                state.HeadHit = true;
                v1Combo++;
                if (v1Combo > v1MaxCombo)
                    v1MaxCombo = v1Combo;
            }
            else
            {
                // Missing the head breaks combo (cb) and finalizes the LN as a single Miss
                state.HeadHit = false;
                state.Finalized = true;
                RecordV1Judgement(HitResult.Miss, updateCombo: true);
            }
        }
        else if (ReferenceEquals(result.HitObject, holdNote.Body) || result.HitObject is HoldNoteBody)
        {
            // Early release in ScoreV1 does NOT break combo when the head was hit
            if (!result.IsHit)
                state.ReleasedEarly = true;
        }
        else if (ReferenceEquals(result.HitObject, holdNote.Tail) || result.HitObject is TailNote)
        {
            if (state.Finalized)
                return;

            state.Finalized = true;

            HitResult combined;
            if (!state.HeadJudged || !state.HeadHit)
            {
                combined = HitResult.Miss;
            }
            else if (state.ReleasedEarly || !result.IsHit)
            {
                // Authentic osu!stable Mania ScoreV1: early release drops LN to 50 without breaking combo
                if (state.ReleasedEarly) bodyBrokenCount++;
                if (!result.IsHit) tailMissCount++;
                combined = HitResult.Meh;
            }
            else
            {
                // Prefer the live beatmap-time hit windows on HeadNote so DT/NC/HT/HR/EZ/DA match osu!lazer exactly
                double pWin = wPerfect;
                double gWin = wGreat;
                double gdWin = wGood;
                double okWin = wOk;
                if (holdNote.Head?.HitWindows is HitWindows headHw)
                {
                    double hp = headHw.WindowFor(HitResult.Perfect);
                    double hg = headHw.WindowFor(HitResult.Great);
                    double hgd = headHw.WindowFor(HitResult.Good);
                    double hok = headHw.WindowFor(HitResult.Ok);
                    if (double.IsFinite(hp) && hp > 0.0) pWin = hp;
                    if (double.IsFinite(hg) && hg > 0.0) gWin = Math.Max(pWin, hg);
                    if (double.IsFinite(hgd) && hgd > 0.0) gdWin = Math.Max(gWin, hgd);
                    if (double.IsFinite(hok) && hok > 0.0) okWin = Math.Max(gdWin, hok);
                }

                double absHead = Math.Abs(state.HeadOffsetMs);
                double sumErr = absHead + Math.Abs(result.TimeOffset);

                if (absHead <= 1.2 * pWin && sumErr <= 2.4 * pWin)
                    combined = HitResult.Perfect;
                else if (absHead <= 1.1 * gWin && sumErr <= 2.2 * gWin)
                    combined = HitResult.Great;
                else if (absHead <= 1.0 * gdWin && sumErr <= 2.0 * gdWin)
                    combined = HitResult.Good;
                else if (absHead <= 1.0 * okWin && sumErr <= 2.0 * okWin)
                    combined = HitResult.Ok;
                else
                    combined = HitResult.Meh;
            }

            RecordV1Judgement(combined, updateCombo: false);
        }
    }

    private void RecordV1Judgement(HitResult r, bool updateCombo)
    {
        if (judgedV1Notes >= totalV1Notes)
            return;

        judgedV1Notes++;

        double hitValue;
        double hitBonusValue;
        double hitBonus;
        double hitPunishment;

        switch (r)
        {
            case HitResult.Perfect:
                countMax++;
                hitValue = 320.0;
                hitBonusValue = 32.0;
                hitBonus = 2.0;
                hitPunishment = 0.0;
                if (updateCombo) v1Combo++;
                break;

            case HitResult.Great:
                count300++;
                hitValue = 300.0;
                hitBonusValue = 32.0;
                hitBonus = 1.0;
                hitPunishment = 0.0;
                if (updateCombo) v1Combo++;
                break;

            case HitResult.Good:
                count200++;
                hitValue = 200.0;
                hitBonusValue = 16.0;
                hitBonus = 0.0;
                hitPunishment = 8.0;
                if (updateCombo) v1Combo++;
                break;

            case HitResult.Ok:
                count100++;
                hitValue = 100.0;
                hitBonusValue = 8.0;
                hitBonus = 0.0;
                hitPunishment = 24.0;
                if (updateCombo) v1Combo++;
                break;

            case HitResult.Meh:
                count50++;
                hitValue = 50.0;
                hitBonusValue = 4.0;
                hitBonus = 0.0;
                hitPunishment = 44.0;
                if (updateCombo) v1Combo++;
                break;

            default:
                countMiss++;
                hitValue = 0.0;
                hitBonusValue = 0.0;
                hitBonus = 0.0;
                hitPunishment = 100.0;
                if (updateCombo) v1Combo = 0;
                break;
        }

        if (v1Combo > v1MaxCombo)
            v1MaxCombo = v1Combo;

        // Official osu!mania ScoreV1 (0..1,000,000) formula
        bonusState = Math.Clamp(bonusState + hitBonus - hitPunishment, 0.0, 100.0);
        double denom = totalV1Notes;
        baseScoreAccum += (500_000.0 / denom) * (hitValue / 320.0);
        bonusScoreAccum += (500_000.0 / denom) * ((hitBonusValue * Math.Sqrt(bonusState)) / 320.0);

        double noModScore = Math.Clamp(baseScoreAccum + bonusScoreAccum, 0.0, 1_000_000.0);
        currentV1ScoreNoMods = (long)Math.Round(noModScore);
        currentV1Score = (long)Math.Round(noModScore * modMultiplier);

        // Official osu!mania ScoreV1 Accuracy: MAX (rainbow 300) and 300 (yellow 300) BOTH weight 300!
        double weighted = (countMax + count300) * 300.0 + count200 * 200.0 + count100 * 100.0 + count50 * 50.0;
        currentV1Accuracy = judgedV1Notes > 0
            ? Math.Clamp(weighted / (judgedV1Notes * 300.0), 0.0, 1.0)
            : 1.0;

        currentV1Rank = ComputeV1Rank(currentV1Accuracy, hasSilverRankMod);
    }

    private void SyncIntoScoreProcessor()
    {
        try
        {
            scoreProcessor.Combo.Value = v1Combo;
            scoreProcessor.HighestCombo.Value = v1MaxCombo;
            scoreProcessor.Accuracy.Value = currentV1Accuracy;
            scoreProcessor.TotalScoreWithoutMods.Value = currentV1ScoreNoMods;
            scoreProcessor.TotalScore.Value = currentV1Score;

            if (RankField?.GetValue(scoreProcessor) is Bindable<ScoreRank> rankBindable)
                rankBindable.Value = currentV1Rank;

            if (ScoreResultCountsField?.GetValue(scoreProcessor) is Dictionary<HitResult, int> counts)
            {
                counts[HitResult.Perfect] = countMax;
                counts[HitResult.Great] = count300;
                counts[HitResult.Good] = count200;
                counts[HitResult.Ok] = count100;
                counts[HitResult.Meh] = count50;
                counts[HitResult.Miss] = countMiss;
            }

            if (MaximumResultCountsField?.GetValue(scoreProcessor) is Dictionary<HitResult, int> maxCounts)
            {
                maxCounts.Clear();
                maxCounts[HitResult.Perfect] = totalV1Notes;
            }
        }
        catch
        {
            // Keep gameplay resilient if internal field layout changes in future osu!lazer versions
        }
    }

    public string FormatSummary() =>
        $"score={currentV1Score} acc={currentV1Accuracy * 100.0:0.00}% rank={currentV1Rank} combo={v1MaxCombo} judged={judgedV1Notes}/{totalV1Notes} " +
        $"MAX={countMax} 300={count300} 200={count200} 100={count100} 50={count50} MISS={countMiss} " +
        $"bodyBroken={bodyBrokenCount} tailMiss={tailMissCount} wPerf={wPerfect:0.00}ms wGreat={wGreat:0.00}ms";

    public void ApplyToScoreInfo(ScoreInfo score)
    {
        if (score == null)
            return;

        score.Combo = v1Combo;
        score.MaxCombo = v1MaxCombo;
        score.Accuracy = currentV1Accuracy;
        score.TotalScore = currentV1Score;
        score.TotalScoreWithoutMods = currentV1ScoreNoMods;
        score.LegacyTotalScore = currentV1Score;
        score.IsLegacyScore = true;
        score.Rank = currentV1Rank;

        score.Statistics.Clear();
        score.Statistics[HitResult.Perfect] = countMax;
        score.Statistics[HitResult.Great] = count300;
        score.Statistics[HitResult.Good] = count200;
        score.Statistics[HitResult.Ok] = count100;
        score.Statistics[HitResult.Meh] = count50;
        score.Statistics[HitResult.Miss] = countMiss;

        score.MaximumStatistics.Clear();
        score.MaximumStatistics[HitResult.Perfect] = totalV1Notes;
    }

    private static HitResult NormalizeV1Result(HitResult result) => result switch
    {
        HitResult.Perfect => HitResult.Perfect,
        HitResult.Great => HitResult.Great,
        HitResult.Good => HitResult.Good,
        HitResult.Ok => HitResult.Ok,
        HitResult.Meh => HitResult.Meh,
        HitResult.Miss => HitResult.Miss,
        _ => HitResult.None
    };

    private static ScoreRank ComputeV1Rank(double acc, bool silver)
    {
        if (acc >= 0.999999)
            return silver ? ScoreRank.XH : ScoreRank.X;
        if (acc > 0.95)
            return silver ? ScoreRank.SH : ScoreRank.S;
        if (acc > 0.90)
            return ScoreRank.A;
        if (acc > 0.80)
            return ScoreRank.B;
        if (acc > 0.70)
            return ScoreRank.C;
        return ScoreRank.D;
    }

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        scoreProcessor.NewJudgement -= OnNewJudgement;
    }
}
