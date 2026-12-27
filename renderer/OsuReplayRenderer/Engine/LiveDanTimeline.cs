#nullable enable

using System;
using System.Collections.Generic;
using OsuReplayRenderer.Engine.Mania;

namespace OsuReplayRenderer.Engine;

/// <summary>
/// Represents a single 500 ms live difficulty / dan evaluation sample.
/// </summary>
public readonly record struct LiveDanSample(
    double TimeMs,
    double LiveRcSr,
    double LiveLnSr,
    double LiveLnRatio,
    string RcLabel,
    string RcBase,
    string RcDegree,
    double RcProgress,
    string LnLabel,
    string LnBase,
    string LnDegree,
    bool ShowLn);

/// <summary>
/// Result container returned by <see cref="LiveDanTimelineBuilder.Build"/>.
/// </summary>
public sealed record LiveDanTimelineResult(
    List<LiveDanSample> Samples,
    double PeakRcSr,
    double PeakLnSr);

/// <summary>
/// Builds a 500 ms live star-rating and dan progression timeline from raw Sunny corners
/// using a sliding Gaussian-weighted 90th-percentile window calibrated against overall map SR.
/// </summary>
public static class LiveDanTimelineBuilder
{
    public const double SampleStepMs = 500.0;
    private const double MinWindowSeconds = 2.0;
    private const double MaxWindowSeconds = 12.0;
    private const double PercentileTarget = 0.90;
    private const double LnDisplayThreshold = 0.20;
    private const double MinCalibrationScale = 0.50;
    private const double MaxCalibrationScale = 2.00;

    /// <summary>
    /// Delegate signature compatible with <c>ManiaDanIntervals.EvaluateRc</c> / <c>EvaluateLn</c>.
    /// </summary>
    public delegate (string Label, string Base, string Degree, double Progress) DanEvaluator(double sr);

    private readonly struct WeightedValue : IComparable<WeightedValue>
    {
        public readonly double Value;
        public readonly double Weight;

        public WeightedValue(double value, double weight)
        {
            Value = value;
            Weight = weight;
        }

        public int CompareTo(WeightedValue other) => Value.CompareTo(other.Value);
    }

    /// <summary>
    /// Builds live dan samples every <c>500 ms</c> across the beatmap using a sliding window of
    /// <c>±windowSeconds / 2</c>. Expects <see cref="SunnyNote"/> items to expose numeric
    /// <c>HeadMs</c> and <c>TailMs</c> properties (where <c>TailMs &gt; HeadMs</c> indicates an LN).
    /// </summary>
    public static LiveDanTimelineResult Build(
        int[] allCornersMs,
        double[] dAll,
        int[] lnCornersMs,
        double[] dAllLn,
        double clockRate,
        double mapOverallSr,
        double mapLnSr,
        double windowSeconds,
        bool isMania,
        int keyCount,
        bool extendedDan,
        bool alwaysShowLn,
        IReadOnlyList<SunnyNote> rawNotes,
        Func<double, (string Label, string Base, string Degree, double Progress)>? evaluateRc,
        Func<double, (string Label, string Base, string Degree, double Progress)>? evaluateLn)
    {
        _ = keyCount;
        _ = extendedDan;

        var samples = new List<LiveDanSample>();

        if (allCornersMs is null || dAll is null || allCornersMs.Length == 0 || dAll.Length == 0)
            return new LiveDanTimelineResult(samples, 0.0, 0.0);

        int rcLen = Math.Min(allCornersMs.Length, dAll.Length);
        int lnLen = (lnCornersMs is not null && dAllLn is not null)
            ? Math.Min(lnCornersMs.Length, dAllLn.Length)
            : 0;

        double safeClockRate = (double.IsFinite(clockRate) && clockRate > 0.0) ? clockRate : 1.0;
        double clampedWindowSec = Math.Clamp(
            double.IsFinite(windowSeconds) ? windowSeconds : 6.0,
            MinWindowSeconds,
            MaxWindowSeconds);

        double halfWindowMs = (clampedWindowSec * safeClockRate * 1000.0) * 0.5;
        double sigmaMs = Math.Max(1.0, halfWindowMs * 0.60);
        double invTwoSigmaSq = 1.0 / (2.0 * sigmaMs * sigmaMs);

        // Keep corners in beatmap timeline ms (matching CurrentGameplayClockTimeMs).
        double[] rcTimes = new double[rcLen];
        double[] rcValues = new double[rcLen];
        for (int i = 0; i < rcLen; i++)
        {
            rcTimes[i] = allCornersMs[i];
            double v = dAll[i];
            rcValues[i] = (double.IsFinite(v) && v > 0.0) ? v : 0.0;
        }

        double[] lnTimes = lnLen > 0 ? new double[lnLen] : Array.Empty<double>();
        double[] lnValues = lnLen > 0 ? new double[lnLen] : Array.Empty<double>();
        for (int i = 0; i < lnLen; i++)
        {
            lnTimes[i] = lnCornersMs![i];
            double v = dAllLn![i];
            lnValues[i] = (double.IsFinite(v) && v > 0.0) ? v : 0.0;
        }

        // Sort corners by time in case caller supplied unsorted arrays.
        EnsureSortedByTime(rcTimes, rcValues);
        if (lnLen > 1)
            EnsureSortedByTime(lnTimes, lnValues);

        // Calibrate local raw Sunny difficulty against overall map SR / LN SR.
        double rcScale = ComputeCalibrationScale(rcValues, mapOverallSr);
        double lnScale = lnLen > 0 ? ComputeCalibrationScale(lnValues, mapLnSr) : 1.0;

        // Pre-extract sorted note timestamps in beatmap timeline ms for fast sliding-window LN ratio queries.
        // Note: osu! gameplay clock runs in beatmap timeline ms (matching CurrentGameplayClockTimeMs).
        int noteCount = rawNotes?.Count ?? 0;
        double[] noteHeads = noteCount > 0 ? new double[noteCount] : Array.Empty<double>();
        double[] noteTails = noteCount > 0 ? new double[noteCount] : Array.Empty<double>();
        bool[] noteIsLn = noteCount > 0 ? new bool[noteCount] : Array.Empty<bool>();

        if (noteCount > 0)
        {
            for (int i = 0; i < noteCount; i++)
            {
                var n = rawNotes![i];
                double head = n.Head;
                double tail = n.Tail;
                noteHeads[i] = head;
                noteTails[i] = tail;
                noteIsLn[i] = tail > head;
            }

            EnsureNotesSorted(noteHeads, noteTails, noteIsLn);
        }

        // Determine song span from corners and notes.
        double startMs = rcTimes[0];
        double endMs = rcTimes[^1];
        if (lnLen > 0)
        {
            if (lnTimes[0] < startMs) startMs = lnTimes[0];
            if (lnTimes[^1] > endMs) endMs = lnTimes[^1];
        }
        if (noteCount > 0)
        {
            if (noteHeads[0] < startMs) startMs = noteHeads[0];
            double lastNoteEnd = Math.Max(noteHeads[^1], noteTails[^1]);
            if (lastNoteEnd > endMs) endMs = lastNoteEnd;
        }

        if (endMs < startMs)
            return new LiveDanTimelineResult(samples, 0.0, 0.0);

        int estimatedSamples = (int)Math.Ceiling((endMs - startMs) / SampleStepMs) + 1;
        samples.Capacity = Math.Max(1, estimatedSamples);

        var scratch = new List<WeightedValue>(128);
        double peakRcSr = 0.0;
        double peakLnSr = 0.0;

        int rcLeft = 0;
        int rcRight = 0;
        int lnLeft = 0;
        int lnRight = 0;
        int noteLeft = 0;
        int noteRight = 0;

        for (double t = startMs; t <= endMs + 1e-6; t += SampleStepMs)
        {
            double winStart = t - halfWindowMs;
            double winEnd = t + halfWindowMs;

            // Slide RC corner window.
            while (rcLeft < rcLen && rcTimes[rcLeft] < winStart) rcLeft++;
            while (rcRight < rcLen && rcTimes[rcRight] <= winEnd) rcRight++;

            double rawRcLocal = ComputeWeightedPercentile(
                rcTimes, rcValues, rcLeft, rcRight, t, invTwoSigmaSq, PercentileTarget, scratch);
            double liveRcSr = Math.Max(0.0, rawRcLocal * rcScale);

            // Slide LN corner window.
            double liveLnSr = 0.0;
            if (lnLen > 0)
            {
                while (lnLeft < lnLen && lnTimes[lnLeft] < winStart) lnLeft++;
                while (lnRight < lnLen && lnTimes[lnRight] <= winEnd) lnRight++;

                double rawLnLocal = ComputeWeightedPercentile(
                    lnTimes, lnValues, lnLeft, lnRight, t, invTwoSigmaSq, PercentileTarget, scratch);
                liveLnSr = Math.Max(0.0, rawLnLocal * lnScale);
            }

            // Slide note window to compute local LN ratio.
            while (noteLeft < noteCount && noteHeads[noteLeft] < winStart) noteLeft++;
            while (noteRight < noteCount && noteHeads[noteRight] <= winEnd) noteRight++;

            double liveLnRatio = ComputeLocalLnRatio(
                noteHeads, noteTails, noteIsLn, noteLeft, noteRight, noteCount, winStart, winEnd);

            if (liveRcSr > peakRcSr) peakRcSr = liveRcSr;
            if (liveLnSr > peakLnSr) peakLnSr = liveLnSr;

            var rcEval = evaluateRc is not null
                ? evaluateRc(liveRcSr)
                : (Label: string.Empty, Base: string.Empty, Degree: string.Empty, Progress: 0.0);

            var lnEval = evaluateLn is not null
                ? evaluateLn(liveLnSr)
                : (Label: string.Empty, Base: string.Empty, Degree: string.Empty, Progress: 0.0);

            bool showLn = alwaysShowLn || (isMania && liveLnRatio >= LnDisplayThreshold && liveLnSr > 0.0);

            samples.Add(new LiveDanSample(
                TimeMs: t,
                LiveRcSr: liveRcSr,
                LiveLnSr: liveLnSr,
                LiveLnRatio: liveLnRatio,
                RcLabel: rcEval.Label,
                RcBase: rcEval.Base,
                RcDegree: rcEval.Degree,
                RcProgress: rcEval.Progress,
                LnLabel: lnEval.Label,
                LnBase: lnEval.Base,
                LnDegree: lnEval.Degree,
                ShowLn: showLn));
        }

        return new LiveDanTimelineResult(samples, peakRcSr, peakLnSr);
    }

    /// <summary>
    /// Binary-searches for the index of the sample whose <see cref="LiveDanSample.TimeMs"/> is
    /// closest to and less than or equal to <paramref name="timeMs"/>.
    /// Returns <c>-1</c> if <paramref name="samples"/> is null or empty.
    /// </summary>
    public static int FindSampleIndex(IReadOnlyList<LiveDanSample> samples, double timeMs)
    {
        if (samples is null || samples.Count == 0)
            return -1;

        int count = samples.Count;
        if (timeMs <= samples[0].TimeMs)
            return 0;

        if (timeMs >= samples[count - 1].TimeMs)
            return count - 1;

        int lo = 0;
        int hi = count;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (samples[mid].TimeMs <= timeMs)
                lo = mid + 1;
            else
                hi = mid;
        }

        return lo - 1;
    }

    private static double ComputeWeightedPercentile(
        double[] times,
        double[] values,
        int left,
        int right,
        double centerTime,
        double invTwoSigmaSq,
        double percentile,
        List<WeightedValue> scratch)
    {
        scratch.Clear();
        int count = right - left;
        if (count <= 0)
            return 0.0;

        double totalWeight = 0.0;
        for (int i = left; i < right; i++)
        {
            double dt = times[i] - centerTime;
            double weight = Math.Exp(-(dt * dt) * invTwoSigmaSq);
            if (weight <= 1e-12)
                continue;

            scratch.Add(new WeightedValue(values[i], weight));
            totalWeight += weight;
        }

        if (scratch.Count == 0 || totalWeight <= 0.0)
            return 0.0;

        if (scratch.Count == 1)
            return scratch[0].Value;

        scratch.Sort();

        double targetWeight = totalWeight * percentile;
        double cumulative = 0.0;

        for (int i = 0; i < scratch.Count; i++)
        {
            cumulative += scratch[i].Weight;
            if (cumulative >= targetWeight)
                return scratch[i].Value;
        }

        return scratch[^1].Value;
    }

    private static double ComputeCalibrationScale(double[] values, double targetOverallSr)
    {
        if (values.Length == 0 || !double.IsFinite(targetOverallSr) || targetOverallSr <= 0.0)
            return 1.0;

        double[] copy = new double[values.Length];
        Array.Copy(values, copy, values.Length);
        Array.Sort(copy);

        // Smoothly calibrate global 90th-percentile local SR against the official map SR.
        int p90Index = Math.Clamp((int)Math.Floor((copy.Length - 1) * PercentileTarget), 0, copy.Length - 1);
        double globalP90 = copy[p90Index];

        if (globalP90 <= 1e-6)
            return 1.0;

        double rawScale = targetOverallSr / globalP90;
        return Math.Clamp(rawScale, MinCalibrationScale, MaxCalibrationScale);
    }

    private static double ComputeLocalLnRatio(
        double[] heads,
        double[] tails,
        bool[] isLn,
        int left,
        int right,
        int totalNotes,
        double winStart,
        double winEnd)
    {
        int headsInWindow = right - left;
        if (headsInWindow > 0)
        {
            int lnHeads = 0;
            for (int i = left; i < right; i++)
            {
                if (isLn[i])
                    lnHeads++;
            }

            return (double)lnHeads / headsInWindow;
        }

        // If no note heads start inside this window, check whether any long note body holds through it.
        int checkStart = Math.Max(0, left - 64);
        for (int i = checkStart; i < left && i < totalNotes; i++)
        {
            if (isLn[i] && heads[i] <= winEnd && tails[i] >= winStart)
                return 1.0;
        }

        return 0.0;
    }

    private static void EnsureSortedByTime(double[] times, double[] values)
    {
        bool sorted = true;
        for (int i = 1; i < times.Length; i++)
        {
            if (times[i] < times[i - 1])
            {
                sorted = false;
                break;
            }
        }

        if (!sorted)
            Array.Sort(times, values);
    }

    private static void EnsureNotesSorted(double[] heads, double[] tails, bool[] isLn)
    {
        bool sorted = true;
        for (int i = 1; i < heads.Length; i++)
        {
            if (heads[i] < heads[i - 1])
            {
                sorted = false;
                break;
            }
        }

        if (sorted)
            return;

        int n = heads.Length;
        int[] indices = new int[n];
        for (int i = 0; i < n; i++)
            indices[i] = i;

        Array.Sort(indices, (a, b) => heads[a].CompareTo(heads[b]));

        double[] sortedHeads = new double[n];
        double[] sortedTails = new double[n];
        bool[] sortedIsLn = new bool[n];

        for (int i = 0; i < n; i++)
        {
            int idx = indices[i];
            sortedHeads[i] = heads[idx];
            sortedTails[i] = tails[idx];
            sortedIsLn[i] = isLn[idx];
        }

        Array.Copy(sortedHeads, heads, n);
        Array.Copy(sortedTails, tails, n);
        Array.Copy(sortedIsLn, isLn, n);
    }
}
