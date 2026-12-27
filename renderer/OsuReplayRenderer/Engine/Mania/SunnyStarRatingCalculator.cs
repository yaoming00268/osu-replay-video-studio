// Ported from SunnyXxy/Star-Rating-Rebirth, zzzzv/StarRatingRebirth, and
// LeoBlackMT/osumania_map_analyser (js/rework/sunnyAlgorithm.js & sunnyWindowAlgorithm.js) — MIT License.

using System.Globalization;

namespace OsuReplayRenderer.Engine.Mania;

public readonly record struct SunnyNote(int Key, int Head, int Tail)
{
    public bool IsLong => Tail >= 0 && Tail > Head;
}

public readonly record struct TimingSegment(double OffsetMs, double BeatLengthMs, int Signature);

public sealed class SunnyAnalysisResult
{
    public double StarRating { get; init; }
    public double LnStarRating { get; init; }
    public double LnRatio { get; init; }
    public double LnPartsRatio { get; init; }
    public int KeyCount { get; init; }
    public bool IsSv { get; init; }
    public float[] StrainBins { get; init; } = Array.Empty<float>();
    public int[] RawCornersMs { get; init; } = Array.Empty<int>();
    public double[] RawDAll { get; init; } = Array.Empty<double>();
    public int[] RawLnCornersMs { get; init; } = Array.Empty<int>();
    public double[] RawLnDAll { get; init; } = Array.Empty<double>();
}

public static class SunnyStarRatingCalculator
{
    private const double MinLnDensity = 0.20;
    private const double SvFixedBlockMs = 5000.0;

    private static readonly double[][] CrossMatrix =
    [
        [-1.0],
        [0.075, 0.075],
        [0.125, 0.05, 0.125],
        [0.125, 0.125, 0.125, 0.125],
        [0.175, 0.25, 0.05, 0.25, 0.175],
        [0.175, 0.25, 0.175, 0.175, 0.25, 0.175],
        [0.225, 0.35, 0.25, 0.05, 0.25, 0.35, 0.225],
        [0.225, 0.35, 0.25, 0.225, 0.225, 0.25, 0.35, 0.225],
        [0.275, 0.45, 0.35, 0.25, 0.05, 0.25, 0.35, 0.45, 0.275],
        [0.275, 0.45, 0.35, 0.25, 0.275, 0.275, 0.25, 0.35, 0.45, 0.275],
        [0.325, 0.55, 0.45, 0.35, 0.25, 0.05, 0.25, 0.35, 0.45, 0.55, 0.325]
    ];

    /// <summary>
    /// Computes both overall SunnyXxy Star-Rating-Rebirth SR and the Improved Sunny LN Window SR
    /// (filtering out pure-rice & low-density LN sections), matching LeoBlackMT/osumania_map_analyser.
    /// </summary>
    public static SunnyAnalysisResult Analyze(
        IReadOnlyList<SunnyNote> unscaledNotes,
        int keyCount,
        double baseOd,
        double clockRate = 1.0,
        bool isHardRock = false,
        bool isEasy = false,
        IReadOnlyList<TimingSegment>? timingSegments = null,
        bool isSv = false,
        int strainBinCount = 60)
    {
        if (unscaledNotes == null || unscaledNotes.Count == 0 || keyCount < 1 || keyCount > 10)
        {
            return new SunnyAnalysisResult
            {
                KeyCount = Math.Clamp(keyCount, 0, 18),
                IsSv = isSv
            };
        }

        double safeRate = double.IsFinite(clockRate) && clockRate > 0.05 ? clockRate : 1.0;
        double timeScale = 1.0 / safeRate;

        // Exact HR/EZ OD adjustment from sunnyAlgorithm.js
        double effectiveOd = baseOd;
        if (isHardRock)
            effectiveOd = 6.462 + 0.715 * baseOd;
        else if (isEasy)
            effectiveOd = -20.761 + 2.566 * baseOd;

        // Sort unscaled notes chronologically by Head then Key (required by getLNParts & Sunny)
        var sortedRaw = unscaledNotes
            .Where(n => n.Key >= 0 && n.Key < keyCount)
            .OrderBy(n => n.Head)
            .ThenBy(n => n.Key)
            .ToArray();

        if (sortedRaw.Length == 0)
            return new SunnyAnalysisResult { KeyCount = keyCount, IsSv = isSv };

        int lnCount = 0;
        for (int i = 0; i < sortedRaw.Length; i++)
        {
            if (sortedRaw[i].IsLong)
                lnCount++;
        }
        double lnRatio = (double)lnCount / sortedRaw.Length;

        // Shift negative timestamps if present so all corners remain >= 0
        int minHead = sortedRaw[0].Head;
        int timeShift = minHead < 0 ? -minHead : 0;

        var scaledNotes = new SunnyNote[sortedRaw.Length];
        for (int i = 0; i < sortedRaw.Length; i++)
        {
            var n = sortedRaw[i];
            int h = (int)Math.Floor((n.Head + timeShift) * timeScale);
            int t = n.IsLong ? (int)Math.Floor((n.Tail + timeShift) * timeScale) : -1;
            if (t >= 0 && t <= h)
                t = -1;
            scaledNotes[i] = new SunnyNote(n.Key, h, t);
        }

        double overallSr = CalculateCore(scaledNotes, keyCount, effectiveOd, useV2Overall: true, out int[] allCorners, out double[] dAll);
        float[] strainBins = BuildStrainBins(allCorners, dAll, strainBinCount);
        int[] lnCorners = Array.Empty<int>();
        double[] dAllLn = Array.Empty<double>();

        // Improved Sunny LN Window calculation (sunnyWindowAlgorithm.js)
        double lnSr = 0.0;
        double lnPartsRatio = 0.0;
        if (lnCount > 0)
        {
            var timings = (timingSegments != null && timingSegments.Count > 0)
                ? timingSegments
                : new[] { new TimingSegment(0, 500.0, 4) };

            var lnWindows = GetLnParts(sortedRaw, timings, isSv, safeRate, MinLnDensity);
            if (lnWindows.Count > 0)
            {
                var windowNotes = new List<SunnyNote>();
                foreach (var (startIdx, endIdx) in lnWindows)
                {
                    int s = Math.Clamp(startIdx, 0, sortedRaw.Length - 1);
                    int e = Math.Clamp(endIdx, s, sortedRaw.Length - 1);
                    for (int i = s; i <= e; i++)
                    {
                        var n = sortedRaw[i];
                        int h = (int)Math.Floor((n.Head + timeShift) * timeScale);
                        int t = n.IsLong ? (int)Math.Floor((n.Tail + timeShift) * timeScale) : -1;
                        if (t >= 0 && t <= h)
                            t = -1;
                        windowNotes.Add(new SunnyNote(n.Key, h, t));
                    }
                }

                var cutNotes = GetCuttedNoteSeq(windowNotes);
                if (cutNotes.Count >= 2)
                {
                    lnPartsRatio = (double)cutNotes.Count / sortedRaw.Length;
                    lnSr = CalculateCore(cutNotes.ToArray(), keyCount, effectiveOd, useV2Overall: false, out lnCorners, out dAllLn);
                }
            }
        }

        // Convert scaled corners back to original beatmap timeline ms for real-time lookup
        int[] rawCornersMs = new int[allCorners.Length];
        for (int i = 0; i < allCorners.Length; i++)
            rawCornersMs[i] = (int)Math.Round(allCorners[i] * safeRate - timeShift);

        int[] rawLnCornersMs = new int[lnCorners.Length];
        for (int i = 0; i < lnCorners.Length; i++)
            rawLnCornersMs[i] = (int)Math.Round(lnCorners[i] * safeRate - timeShift);

        return new SunnyAnalysisResult
        {
            StarRating = double.IsFinite(overallSr) ? Math.Round(overallSr, 4) : 0.0,
            LnStarRating = double.IsFinite(lnSr) ? Math.Round(lnSr, 4) : 0.0,
            LnRatio = lnRatio,
            LnPartsRatio = lnPartsRatio,
            KeyCount = keyCount,
            IsSv = isSv,
            StrainBins = strainBins,
            RawCornersMs = rawCornersMs,
            RawDAll = dAll,
            RawLnCornersMs = rawLnCornersMs,
            RawLnDAll = dAllLn
        };
    }

    /// <summary>
    /// Parses uninherited timing segments and SV status directly from .osu file text.
    /// </summary>
    public static (List<TimingSegment> Timings, bool IsSv) ParseTimingsAndDetectSv(string osuText)
    {
        var uninherited = new List<TimingSegment>();
        if (string.IsNullOrWhiteSpace(osuText))
            return ([new TimingSegment(0, 500.0, 4)], false);

        bool inTiming = false;
        double svTotalMs = 0;
        int svIntervals = 0;
        bool inSv = false;
        double svStartTime = 0;
        const double svEps = 0.05;

        using var reader = new StringReader(osuText);
        string? rawLine;
        while ((rawLine = reader.ReadLine()) != null)
        {
            string t = rawLine.Trim();
            if (t == "[TimingPoints]") { inTiming = true; continue; }
            if (inTiming && t.StartsWith('[')) break;
            if (!inTiming || t.Length == 0 || t.StartsWith("//", StringComparison.Ordinal)) continue;

            var parts = t.Split(',');
            if (parts.Length < 2) continue;
            if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double offset)) continue;
            if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double beatLen)) continue;

            int sig = 4;
            if (parts.Length > 2 && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedSig) && parsedSig > 0)
                sig = parsedSig;

            if (beatLen > 0)
            {
                uninherited.Add(new TimingSegment(offset, beatLen, sig));
            }
            else if (beatLen < 0)
            {
                double vel = -100.0 / beatLen;
                bool isNonOne = Math.Abs(vel - 1.0) > svEps;
                if (isNonOne && !inSv)
                {
                    svIntervals++;
                    inSv = true;
                    svStartTime = offset;
                }
                else if (!isNonOne && inSv)
                {
                    svTotalMs += offset - svStartTime;
                    inSv = false;
                }
            }
        }

        if (inSv && uninherited.Count > 0)
            svTotalMs += uninherited[^1].OffsetMs - svStartTime;

        if (uninherited.Count == 0)
            uninherited.Add(new TimingSegment(0, 500.0, 4));

        bool isSv = svIntervals > 1 && svTotalMs > 2000.0;
        return (uninherited, isSv);
    }

    /// <summary>
    /// Core SunnyXxy Star-Rating-Rebirth algorithm on already rate-scaled notes.
    /// When useV2Overall is true, matches sunnyAlgorithm.js D1/D2 (stepInterp &lt; and CStepV2 heads+tails weights);
    /// when false, matches sunnyWindowAlgorithm.js for LN-window estimation.
    /// </summary>
    public static double CalculateCore(
        SunnyNote[] inputNotes,
        int K,
        double od,
        bool useV2Overall,
        out int[] allCorners,
        out double[] dAll)
    {
        allCorners = Array.Empty<int>();
        dAll = Array.Empty<double>();

        if (inputNotes == null || inputNotes.Length < 2 || K < 1 || K > 10)
            return 0.0;

        double odInner = Math.Max(1.0, 64.5 - Math.Ceiling(od * 3.0));
        double x = 0.3 * Math.Pow(odInner / 500.0, 0.5);
        x = Math.Min(x, 0.6 * (x - 0.09) + 0.09);
        x = Math.Max(x, 0.01);

        var noteSeq = inputNotes.OrderBy(n => n.Head).ThenBy(n => n.Key).ToArray();
        // D3: drop the earliest note in v2 overall mode, matching sunnyAlgorithm.js & osu! ManiaDifficultyCalculator (`for (int i = 1; ...)`)
        if (useV2Overall && noteSeq.Length > 2)
            noteSeq = noteSeq[1..];

        var noteCols = new List<SunnyNote>[K];
        var lnNotes = new List<SunnyNote>();
        for (int k = 0; k < K; k++)
            noteCols[k] = new List<SunnyNote>();

        foreach (var note in noteSeq)
        {
            if (note.Key >= 0 && note.Key < K)
            {
                noteCols[note.Key].Add(note);
                if (note.IsLong)
                    lnNotes.Add(note);
            }
        }

        var noteSeqByCol = new SunnyNote[K][];
        for (int k = 0; k < K; k++)
            noteSeqByCol[k] = noteCols[k].ToArray();

        var lnSeq = lnNotes.ToArray();
        var tailSeq = lnSeq.OrderBy(n => n.Tail).ToArray();

        int T = tailSeq.Length > 0
            ? Math.Max(noteSeq[^1].Head, tailSeq[^1].Tail) + 1
            : noteSeq[^1].Head + 1;

        if (T <= 1)
            return 0.0;

        GetCorners(noteSeq, T, out int[] baseCorners, out int[] aCorners, out allCorners);
        if (allCorners.Length < 2 || baseCorners.Length < 2)
            return 0.0;

        bool[,] keyUsage = GetKeyUsage(noteSeq, K, T, baseCorners);

        int[][] activeColumns = new int[baseCorners.Length][];
        for (int i = 0; i < baseCorners.Length; i++)
        {
            var act = new List<int>(K);
            for (int k = 0; k < K; k++)
            {
                if (keyUsage[k, i])
                    act.Add(k);
            }
            activeColumns[i] = act.ToArray();
        }

        double[,] keyUsage400 = GetKeyUsage400(noteSeq, K, T, baseCorners);
        double[] anchor = ComputeAnchor(K, keyUsage400, baseCorners);

        ComputeJbar(K, x, noteSeqByCol, baseCorners, out double[,] deltaKs, out double[] jBar);
        double[] jBarInterp = InterpValues(allCorners, baseCorners, jBar);

        double[] xBar = ComputeXbar(K, x, noteSeqByCol, activeColumns, baseCorners);
        double[] xBarInterp = InterpValues(allCorners, baseCorners, xBar);

        LnBodiesCountSparseRepresentation(lnSeq, T, out int[] points, out double[] cumsum, out double[] values);

        double[] pBar = ComputePbar(x, noteSeq, points, cumsum, values, anchor, baseCorners);
        double[] pBarInterp = InterpValues(allCorners, baseCorners, pBar);

        double[] aBar = ComputeAbar(K, activeColumns, deltaKs, aCorners, baseCorners);
        double[] aBarInterp = InterpValues(allCorners, aCorners, aBar);

        double[] rBar = ComputeRbar(x, noteSeqByCol, tailSeq, baseCorners);
        double[] rBarInterp = InterpValues(allCorners, baseCorners, rBar);

        ComputeCAndKs(K, noteSeq, keyUsage, baseCorners, out double[] cStep, out double[] cStepV2, out double[] ksStep);
        double[] cArr = useV2Overall ? StepInterpStrict(allCorners, baseCorners, cStep) : StepInterp(allCorners, baseCorners, cStep);
        double[] cArrV2 = useV2Overall ? StepInterpStrict(allCorners, baseCorners, cStepV2) : cArr;
        double[] ksArr = useV2Overall ? StepInterpStrict(allCorners, baseCorners, ksStep) : StepInterp(allCorners, baseCorners, ksStep);

        dAll = new double[allCorners.Length];
        for (int i = 0; i < allCorners.Length; i++)
        {
            double aVal = Math.Max(0.0, aBarInterp[i]);
            double ksVal = Math.Max(1.0, ksArr[i]);
            double jVal = Math.Max(0.0, jBarInterp[i]);
            double pVal = Math.Max(0.0, pBarInterp[i]);
            double rVal = Math.Max(0.0, rBarInterp[i]);
            double xVal = Math.Max(0.0, xBarInterp[i]);
            double cVal = Math.Max(0.0, cArr[i]);

            double term1 = Math.Pow(aVal, 3.0 / ksVal) * Math.Min(jVal, 8.0 + 0.85 * jVal);
            double term2 = Math.Pow(aVal, 2.0 / 3.0) * (0.8 * pVal + rVal * 35.0 / (cVal + 8.0));

            double sVal = Math.Pow(0.4 * Math.Pow(term1, 1.5) + 0.6 * Math.Pow(term2, 1.5), 2.0 / 3.0);
            double tVal = (Math.Pow(aVal, 3.0 / ksVal) * xVal) / (xVal + sVal + 1.0);
            dAll[i] = 2.7 * Math.Pow(sVal, 0.5) * Math.Pow(tVal, 1.5) + sVal * 0.27;
        }

        double[] gaps = new double[allCorners.Length];
        gaps[0] = (allCorners[1] - allCorners[0]) / 2.0;
        gaps[^1] = (allCorners[^1] - allCorners[^2]) / 2.0;
        for (int i = 1; i < allCorners.Length - 1; i++)
            gaps[i] = (allCorners[i + 1] - allCorners[i - 1]) / 2.0;

        double[] weightC = useV2Overall ? cArrV2 : cArr;
        double[] effectiveWeights = new double[allCorners.Length];
        for (int i = 0; i < allCorners.Length; i++)
            effectiveWeights[i] = Math.Max(0.0, weightC[i] * gaps[i]);

        int[] sortedIndices = new int[allCorners.Length];
        for (int i = 0; i < sortedIndices.Length; i++) sortedIndices[i] = i;
        double[] dLocal = dAll;
        Array.Sort(sortedIndices, (a, b) => dLocal[a].CompareTo(dLocal[b]));

        double[] dSorted = new double[allCorners.Length];
        double[] wSorted = new double[allCorners.Length];
        double[] cumWeights = new double[allCorners.Length];
        double running = 0.0;
        for (int i = 0; i < sortedIndices.Length; i++)
        {
            dSorted[i] = dAll[sortedIndices[i]];
            wSorted[i] = effectiveWeights[sortedIndices[i]];
            running += wSorted[i];
            cumWeights[i] = running;
        }

        double totalWeight = cumWeights[^1];
        if (totalWeight <= 1e-12)
            return 0.0;

        double[] normCumWeights = new double[cumWeights.Length];
        for (int i = 0; i < cumWeights.Length; i++)
            normCumWeights[i] = cumWeights[i] / totalWeight;

        double[] targetPercentiles = [0.945, 0.935, 0.925, 0.915, 0.845, 0.835, 0.825, 0.815];
        int[] indices = new int[targetPercentiles.Length];
        for (int i = 0; i < targetPercentiles.Length; i++)
        {
            int idx = SearchSortedLeftDouble(normCumWeights, targetPercentiles[i]);
            indices[i] = Math.Clamp(idx, 0, dSorted.Length - 1);
        }

        double percentile93 = (dSorted[indices[0]] + dSorted[indices[1]] + dSorted[indices[2]] + dSorted[indices[3]]) / 4.0;
        double percentile83 = (dSorted[indices[4]] + dSorted[indices[5]] + dSorted[indices[6]] + dSorted[indices[7]]) / 4.0;

        double weightedSum = 0.0;
        double weightSum = 0.0;
        for (int i = 0; i < dSorted.Length; i++)
        {
            weightedSum += Math.Pow(dSorted[i], 5.0) * wSorted[i];
            weightSum += wSorted[i];
        }
        double weightedMean = weightSum > 0 ? Math.Pow(weightedSum / weightSum, 1.0 / 5.0) : 0.0;

        double sr = (0.88 * percentile93) * 0.25 + (0.94 * percentile83) * 0.2 + weightedMean * 0.55;

        double lnLengthTerm = 0.0;
        foreach (var ln in lnSeq)
            lnLengthTerm += Math.Min(ln.Tail - ln.Head, 1000) / 200.0;

        double totalNotes = noteSeq.Length + 0.5 * lnLengthTerm;
        sr *= totalNotes / (totalNotes + 60.0);
        sr = RescaleHigh(sr);
        sr *= 0.975;

        return double.IsFinite(sr) && sr > 0 ? sr : 0.0;
    }

    #region Improved Sunny LN Window Filter (sunnyWindowAlgorithm.js)

    private static List<(int StartIdx, int EndIdx)> GetLnParts(
        SunnyNote[] notes,
        IReadOnlyList<TimingSegment> timings,
        bool isSv,
        double speedRate,
        double minLnDensity)
    {
        var windowList1 = new List<(int StartIdx, int EndIdx)>();
        if (notes.Length == 0)
            return windowList1;

        double GetBlockLength(double timeMs)
        {
            if (isSv)
                return SvFixedBlockMs * speedRate;

            var active = timings[0];
            for (int i = 0; i < timings.Count; i++)
            {
                if (timings[i].OffsetMs <= timeMs)
                    active = timings[i];
                else
                    break;
            }
            double unit = Math.Max(200.0, active.Signature * active.BeatLengthMs * 4.0);
            return unit * speedRate;
        }

        static bool IsLnPercentageValid(int rc, int ln, double minDensity)
            => (rc + ln) > 0 && ((double)ln / (rc + ln)) >= minDensity;

        double ComputeLnDuration(double timeEnd, int noteStartIdx, int noteEndIdx)
        {
            double merged = 0.0;
            double curStart = double.NegativeInfinity;
            double curEnd = double.NegativeInfinity;
            for (int k = noteStartIdx; k <= noteEndIdx; k++)
            {
                if (notes[k].Head >= timeEnd) break;
                if (notes[k].IsLong)
                {
                    if (!double.IsNegativeInfinity(curStart) && notes[k].Head > curEnd)
                    {
                        merged += curEnd - curStart;
                        curStart = double.NegativeInfinity;
                        curEnd = double.NegativeInfinity;
                    }
                    if (double.IsNegativeInfinity(curStart))
                    {
                        curStart = notes[k].Head;
                        curEnd = notes[k].Tail;
                    }
                    else
                    {
                        curEnd = Math.Max(curEnd, notes[k].Tail);
                    }
                }
            }
            if (!double.IsNegativeInfinity(curStart))
                merged += curEnd - curStart;
            return merged;
        }

        bool IsLnDurationValid(int noteStartIdx, int noteEndIdx, double blockStart, double blockEnd, double threshold)
        {
            if (noteStartIdx < 0 || blockEnd <= blockStart) return false;
            double dur = ComputeLnDuration(blockEnd, noteStartIdx, noteEndIdx);
            return (dur / (blockEnd - blockStart)) > threshold;
        }

        (int RiceCount, int LnCount, int NoteStartIdx, int NoteEndIdx, int NextIndex) CountNotesInRange(
            double timeStart, double timeEnd, int startIndex)
        {
            int rc = 0, ln = 0;
            int ns = -1, ne = -1;
            int idx = startIndex;
            while (idx < notes.Length && notes[idx].Head < timeEnd)
            {
                if (notes[idx].Head >= timeStart)
                {
                    if (notes[idx].IsLong) ln++; else rc++;
                    if (ns == -1) ns = idx;
                    ne = idx;
                }
                idx++;
            }
            return (rc, ln, ns, ne, idx);
        }

        double firstNoteTime = notes[0].Head;
        double lastNoteTime = notes[^1].Head;
        double blockStart = firstNoteTime;
        int scanIndex = 0;

        while (blockStart <= lastNoteTime)
        {
            double blockLen = GetBlockLength(blockStart);
            double blockEnd = blockStart + blockLen;
            var block = CountNotesInRange(blockStart, blockEnd, scanIndex);
            scanIndex = block.NextIndex;

            if (block.NoteStartIdx == -1)
            {
                blockStart = blockEnd;
                continue;
            }

            if (IsLnPercentageValid(block.RiceCount, block.LnCount, minLnDensity))
            {
                double extendEnd = blockEnd;
                int extendNoteEnd = block.NoteEndIdx;
                int accumRc = block.RiceCount;
                int accumLn = block.LnCount;

                while (true)
                {
                    double nextStart = extendEnd;
                    double nextEnd = nextStart + GetBlockLength(nextStart);
                    var peek = CountNotesInRange(nextStart, nextEnd, scanIndex);

                    if (peek.NoteStartIdx == -1) break;
                    if (!IsLnDurationValid(peek.NoteStartIdx, peek.NoteEndIdx, nextStart, nextEnd, 0.25)) break;
                    if (!IsLnPercentageValid(accumRc + peek.RiceCount, accumLn + peek.LnCount, minLnDensity)) break;

                    extendEnd = nextEnd;
                    extendNoteEnd = peek.NoteEndIdx;
                    accumRc += peek.RiceCount;
                    accumLn += peek.LnCount;
                    scanIndex = peek.NextIndex;
                }

                windowList1.Add((block.NoteStartIdx, extendNoteEnd));
                blockStart = extendEnd;
            }
            else
            {
                double nextStart = blockEnd;
                double nextEnd = nextStart + GetBlockLength(nextStart);
                var peek = CountNotesInRange(nextStart, nextEnd, scanIndex);

                if (peek.NoteStartIdx != -1 && IsLnDurationValid(peek.NoteStartIdx, peek.NoteEndIdx, nextStart, nextEnd, 0.25))
                    windowList1.Add((block.NoteStartIdx, peek.NoteEndIdx));

                scanIndex = peek.NextIndex;
                blockStart = nextEnd;
            }
        }

        if (windowList1.Count == 0)
            return windowList1;

        var mergedWindows = new List<(int StartIdx, int EndIdx)>();
        int ws = -1, we = -1;
        for (int i = 0; i < windowList1.Count; i++)
        {
            if (ws != -1)
            {
                if (windowList1[i].StartIdx <= we + 1)
                {
                    we = Math.Max(we, windowList1[i].EndIdx);
                }
                else
                {
                    mergedWindows.Add((ws, we));
                    ws = -1;
                }
            }
            if (ws == -1)
            {
                ws = windowList1[i].StartIdx;
                we = windowList1[i].EndIdx;
            }
            if (i + 1 >= windowList1.Count && ws != -1)
            {
                mergedWindows.Add((ws, we));
            }
        }

        return mergedWindows;
    }

    private static List<SunnyNote> GetCuttedNoteSeq(List<SunnyNote> noteSeqTemp)
    {
        var lnRangeList = new List<(int Start, int End)>();
        int? currentTime = null;
        int lnStart = int.MinValue;
        int lnEnd = int.MinValue;

        foreach (var n in noteSeqTemp)
        {
            if (!currentTime.HasValue || n.Head != currentTime.Value)
            {
                if (lnStart != int.MinValue && lnEnd < n.Head)
                {
                    lnRangeList.Add((lnStart, lnEnd));
                    lnStart = int.MinValue;
                    lnEnd = int.MinValue;
                }
                currentTime = n.Head;
            }

            if (n.IsLong)
            {
                if (lnStart == int.MinValue) lnStart = n.Head;
                lnEnd = Math.Max(lnEnd, n.Tail);
            }
        }

        if (lnStart != int.MinValue)
            lnRangeList.Add((lnStart, lnEnd));

        if (lnRangeList.Count == 0)
            return new List<SunnyNote>();

        int rIdx = 0;
        var outNotes = new List<SunnyNote>(noteSeqTemp.Count);
        foreach (var n in noteSeqTemp)
        {
            while (rIdx < lnRangeList.Count && n.Head > lnRangeList[rIdx].End)
                rIdx++;
            if (rIdx >= lnRangeList.Count)
                break;
            if (n.Head >= lnRangeList[rIdx].Start)
                outNotes.Add(n);
        }
        return outNotes;
    }

    #endregion

    #region Core Sunny Sub-Components

    private static void GetCorners(SunnyNote[] noteSeq, int T, out int[] baseCorners, out int[] aCorners, out int[] allCorners)
    {
        var baseSet = new HashSet<int>();
        foreach (var note in noteSeq)
        {
            baseSet.Add(note.Head);
            if (note.IsLong) baseSet.Add(note.Tail);
        }

        foreach (int s in baseSet.ToArray())
        {
            baseSet.Add(s + 501);
            baseSet.Add(s - 499);
            baseSet.Add(s + 1);
        }
        baseSet.Add(0);
        baseSet.Add(T);
        baseCorners = baseSet.Where(s => s >= 0 && s <= T).OrderBy(s => s).ToArray();

        var aSet = new HashSet<int>();
        foreach (var note in noteSeq)
        {
            aSet.Add(note.Head);
            if (note.IsLong) aSet.Add(note.Tail);
        }
        foreach (int s in aSet.ToArray())
        {
            aSet.Add(s + 1000);
            aSet.Add(s - 1000);
        }
        aSet.Add(0);
        aSet.Add(T);
        aCorners = aSet.Where(s => s >= 0 && s <= T).OrderBy(s => s).ToArray();

        allCorners = baseCorners.Union(aCorners).OrderBy(s => s).ToArray();
    }

    private static bool[,] GetKeyUsage(SunnyNote[] noteSeq, int K, int T, int[] baseCorners)
    {
        bool[,] keyUsage = new bool[K, baseCorners.Length];
        foreach (var note in noteSeq)
        {
            int startTime = Math.Max(note.Head - 150, 0);
            int endTime = !note.IsLong ? note.Head + 150 : Math.Min(note.Tail + 150, T - 1);
            int leftIdx = SearchSortedLeft(baseCorners, startTime);
            int rightIdx = SearchSortedLeft(baseCorners, endTime);
            for (int i = leftIdx; i < rightIdx; i++)
                keyUsage[note.Key, i] = true;
        }
        return keyUsage;
    }

    private static double[,] GetKeyUsage400(SunnyNote[] noteSeq, int K, int T, int[] baseCorners)
    {
        double[,] keyUsage400 = new double[K, baseCorners.Length];
        foreach (var note in noteSeq)
        {
            int startTime = Math.Max(note.Head, 0);
            int endTime = !note.IsLong ? note.Head : Math.Min(note.Tail, T - 1);
            int left400Idx = SearchSortedLeft(baseCorners, startTime - 400);
            int leftIdx = SearchSortedLeft(baseCorners, startTime);
            int rightIdx = SearchSortedLeft(baseCorners, endTime);
            int right400Idx = SearchSortedLeft(baseCorners, endTime + 400);

            for (int i = leftIdx; i < rightIdx; i++)
                keyUsage400[note.Key, i] += 3.75 + Math.Min(endTime - startTime, 1500) / 150.0;

            for (int i = left400Idx; i < leftIdx; i++)
            {
                double diff = baseCorners[i] - startTime;
                keyUsage400[note.Key, i] += 3.75 - 3.75 / (400.0 * 400.0) * diff * diff;
            }

            for (int i = rightIdx; i < right400Idx; i++)
            {
                double diff = baseCorners[i] - endTime;
                keyUsage400[note.Key, i] += 3.75 - 3.75 / (400.0 * 400.0) * diff * diff;
            }
        }
        return keyUsage400;
    }

    private static double[] ComputeAnchor(int K, double[,] keyUsage400, int[] baseCorners)
    {
        double[] anchor = new double[baseCorners.Length];
        var nonzero = new List<double>(K);

        for (int idx = 0; idx < baseCorners.Length; idx++)
        {
            nonzero.Clear();
            for (int k = 0; k < K; k++)
            {
                double v = keyUsage400[k, idx];
                if (v != 0.0)
                    nonzero.Add(v);
            }

            if (nonzero.Count > 1)
            {
                nonzero.Sort((a, b) => b.CompareTo(a));
                double walk = 0.0;
                double maxWalk = 0.0;
                for (int i = 0; i < nonzero.Count - 1; i++)
                {
                    double ratio = nonzero[i + 1] / nonzero[i];
                    walk += nonzero[i] * (1.0 - 4.0 * Math.Pow(0.5 - ratio, 2.0));
                    maxWalk += nonzero[i];
                }
                anchor[idx] = maxWalk > 0 ? walk / maxWalk : 0.0;
            }
            else
            {
                anchor[idx] = 0.0;
            }
        }

        for (int i = 0; i < anchor.Length; i++)
            anchor[i] = 1.0 + Math.Min(anchor[i] - 0.18, 5.0 * Math.Pow(anchor[i] - 0.22, 3.0));

        return anchor;
    }

    private static void LnBodiesCountSparseRepresentation(
        SunnyNote[] lnSeq, int T,
        out int[] points, out double[] cumsum, out double[] values)
    {
        var diff = new Dictionary<int, double>();
        foreach (var ln in lnSeq)
        {
            int t0 = Math.Min(ln.Head + 60, ln.Tail);
            int t1 = Math.Min(ln.Head + 120, ln.Tail);
            diff[t0] = diff.GetValueOrDefault(t0, 0.0) + 1.3;
            diff[t1] = diff.GetValueOrDefault(t1, 0.0) + (-1.3 + 1.0);
            diff[ln.Tail] = diff.GetValueOrDefault(ln.Tail, 0.0) - 1.0;
        }

        var pts = new HashSet<int> { 0, T };
        foreach (int k in diff.Keys) pts.Add(k);
        points = pts.OrderBy(p => p).ToArray();

        values = new double[Math.Max(1, points.Length - 1)];
        cumsum = new double[points.Length];
        double curr = 0.0;

        for (int i = 0; i < points.Length - 1; i++)
        {
            int t = points[i];
            if (diff.TryGetValue(t, out double delta))
                curr += delta;

            double v = Math.Min(curr, 2.5 + 0.5 * curr);
            values[i] = v;
            int segLen = points[i + 1] - points[i];
            cumsum[i + 1] = cumsum[i] + segLen * v;
        }
    }

    private static double LnSum(int a, int b, int[] points, double[] cumsum, double[] values)
    {
        if (b <= a || values.Length == 0 || points.Length < 2)
            return 0.0;

        int i = Math.Clamp(SearchSortedRight(points, a) - 1, 0, values.Length - 1);
        int j = Math.Clamp(SearchSortedRight(points, b) - 1, 0, values.Length - 1);

        if (i == j)
            return (b - a) * values[i];

        double total = (points[i + 1] - a) * values[i];
        total += cumsum[j] - cumsum[i + 1];
        total += (b - points[j]) * values[j];
        return total;
    }

    private static void ComputeJbar(
        int K, double x, SunnyNote[][] noteSeqByColumn, int[] baseCorners,
        out double[,] deltaKs, out double[] jBar)
    {
        int cornersLength = baseCorners.Length;
        double[,] jKs = new double[K, cornersLength];
        deltaKs = new double[K, cornersLength];

        for (int k = 0; k < K; k++)
            for (int i = 0; i < cornersLength; i++)
                deltaKs[k, i] = 1e9;

        static double JackNerfer(double delta)
            => 1.0 - 7e-5 * Math.Pow(0.15 + Math.Abs(delta - 0.08), -4.0);

        for (int k = 0; k < K; k++)
        {
            var notes = noteSeqByColumn[k];
            for (int i = 0; i < notes.Length - 1; i++)
            {
                int start = notes[i].Head;
                int end = notes[i + 1].Head;
                int leftIdx = SearchSortedLeft(baseCorners, start);
                int rightIdx = SearchSortedLeft(baseCorners, end);
                if (leftIdx >= rightIdx) continue;

                double delta = 0.001 * (end - start);
                double val = (1.0 / delta) * (1.0 / (delta + 0.11 * Math.Pow(x, 0.25)));
                double jVal = val * JackNerfer(delta);

                for (int idx = leftIdx; idx < rightIdx; idx++)
                {
                    jKs[k, idx] = jVal;
                    deltaKs[k, idx] = delta;
                }
            }
        }

        double[,] jBarKs = new double[K, cornersLength];
        double[] rowData = new double[cornersLength];
        for (int k = 0; k < K; k++)
        {
            for (int i = 0; i < cornersLength; i++)
                rowData[i] = jKs[k, i];

            double[] smoothed = SmoothOnCorners(baseCorners, rowData, 500, 0.001, averageMode: false);
            for (int i = 0; i < cornersLength; i++)
                jBarKs[k, i] = smoothed[i];
        }

        jBar = new double[cornersLength];
        for (int i = 0; i < cornersLength; i++)
        {
            double num = 0.0;
            double den = 0.0;
            for (int k = 0; k < K; k++)
            {
                double v = Math.Max(jBarKs[k, i], 0.0);
                double w = 1.0 / deltaKs[k, i];
                num += Math.Pow(v, 5.0) * w;
                den += w;
            }
            jBar[i] = Math.Pow(num / Math.Max(1e-9, den), 0.2);
        }
    }

    private static double[] ComputeXbar(
        int K, double x, SunnyNote[][] noteSeqByColumn, int[][] activeColumns, int[] baseCorners)
    {
        int cornersLength = baseCorners.Length;
        double[,] xKs = new double[K + 1, cornersLength];
        double[,] fastCross = new double[K + 1, cornersLength];
        double[] crossCoeff = CrossMatrix[K];

        for (int k = 0; k <= K; k++)
        {
            SunnyNote[] notesInPair;
            if (k == 0)
            {
                notesInPair = noteSeqByColumn[0];
            }
            else if (k == K)
            {
                notesInPair = noteSeqByColumn[K - 1];
            }
            else
            {
                notesInPair = MergeByHead(noteSeqByColumn[k - 1], noteSeqByColumn[k]);
            }

            for (int i = 1; i < notesInPair.Length; i++)
            {
                int start = notesInPair[i - 1].Head;
                int end = notesInPair[i].Head;
                int idxStart = SearchSortedLeft(baseCorners, start);
                int idxEnd = SearchSortedLeft(baseCorners, end);
                if (idxStart >= idxEnd) continue;

                double delta = 0.001 * (end - start);
                double val = 0.16 * Math.Pow(Math.Max(x, delta), -2.0);

                bool cond1 = !ContainsInt(activeColumns[idxStart], k - 1) && !ContainsInt(activeColumns[idxEnd], k - 1);
                bool cond2 = !ContainsInt(activeColumns[idxStart], k) && !ContainsInt(activeColumns[idxEnd], k);
                if (cond1 || cond2)
                    val *= (1.0 - crossCoeff[k]);

                double fcVal = Math.Max(0.0, 0.4 * Math.Pow(Math.Max(delta, Math.Max(0.06, 0.75 * x)), -2.0) - 80.0);
                for (int idx = idxStart; idx < idxEnd; idx++)
                {
                    xKs[k, idx] = val;
                    fastCross[k, idx] = fcVal;
                }
            }
        }

        double[] xBase = new double[cornersLength];
        for (int i = 0; i < cornersLength; i++)
        {
            double sum1 = 0.0;
            for (int k = 0; k <= K; k++)
                sum1 += xKs[k, i] * crossCoeff[k];

            double sum2 = 0.0;
            for (int k = 0; k < K; k++)
                sum2 += Math.Sqrt(Math.Max(0.0, fastCross[k, i] * crossCoeff[k] * fastCross[k + 1, i] * crossCoeff[k + 1]));

            xBase[i] = sum1 + sum2;
        }

        return SmoothOnCorners(baseCorners, xBase, 500, 0.001, averageMode: false);
    }

    private static double[] ComputePbar(
        double x, SunnyNote[] noteSeq, int[] points, double[] cumsum, double[] values, double[] anchor, int[] baseCorners)
    {
        int cornersLength = baseCorners.Length;
        double[] pStep = new double[cornersLength];

        static double StreamBooster(double delta)
        {
            double ratio = 7.5 / delta;
            return (160.0 < ratio && ratio < 360.0)
                ? 1.0 + 1.7e-7 * (ratio - 160.0) * Math.Pow(ratio - 360.0, 2.0)
                : 1.0;
        }

        for (int i = 0; i < noteSeq.Length - 1; i++)
        {
            int hL = noteSeq[i].Head;
            int hR = noteSeq[i + 1].Head;
            int deltaTime = hR - hL;

            if (deltaTime <= 0)
            {
                double inner = Math.Max(0.0, 0.02 * (4.0 / x - 24.0));
                double spike = 1000.0 * Math.Pow(inner, 0.25);
                int leftIdx = SearchSortedLeft(baseCorners, hL);
                int rightIdx = SearchSortedRight(baseCorners, hL);
                for (int idx = leftIdx; idx < rightIdx; idx++)
                    pStep[idx] += spike;
            }
            else
            {
                int leftIdx = SearchSortedLeft(baseCorners, hL);
                int rightIdx = SearchSortedLeft(baseCorners, hR);
                if (leftIdx >= rightIdx) continue;

                double delta = 0.001 * deltaTime;
                double v = 1.0 + 6.0 * 0.001 * LnSum(hL, hR, points, cumsum, values);
                double bVal = StreamBooster(delta);

                double term = delta < (2.0 * x / 3.0)
                    ? (0.08 / x) * (1.0 - (24.0 / x) * Math.Pow(delta - x / 2.0, 2.0))
                    : (0.08 / x) * (1.0 - (24.0 / x) * Math.Pow(x / 6.0, 2.0));

                double inc = (1.0 / delta) * Math.Pow(Math.Max(0.0, term), 0.25) * Math.Max(bVal, v);
                for (int idx = leftIdx; idx < rightIdx; idx++)
                    pStep[idx] += Math.Min(inc * anchor[idx], Math.Max(inc, inc * 2.0 - 10.0));
            }
        }

        return SmoothOnCorners(baseCorners, pStep, 500, 0.001, averageMode: false);
    }

    private static double[] ComputeAbar(
        int K, int[][] activeColumns, double[,] deltaKs, int[] aCorners, int[] baseCorners)
    {
        int cornersLength = baseCorners.Length;
        double[,] dks = new double[Math.Max(1, K - 1), cornersLength];

        for (int i = 0; i < cornersLength; i++)
        {
            int[] cols = activeColumns[i];
            for (int j = 0; j < cols.Length - 1; j++)
            {
                int k0 = cols[j];
                int k1 = cols[j + 1];
                if (k0 < dks.GetLength(0))
                {
                    dks[k0, i] = Math.Abs(deltaKs[k0, i] - deltaKs[k1, i])
                        + 0.4 * Math.Max(0.0, Math.Max(deltaKs[k0, i], deltaKs[k1, i]) - 0.11);
                }
            }
        }

        double[] aStep = new double[aCorners.Length];
        Array.Fill(aStep, 1.0);

        for (int i = 0; i < aCorners.Length; i++)
        {
            int s = aCorners[i];
            int idx = Math.Min(SearchSortedLeft(baseCorners, s), baseCorners.Length - 1);
            int[] cols = activeColumns[idx];
            for (int j = 0; j < cols.Length - 1; j++)
            {
                int k0 = cols[j];
                int k1 = cols[j + 1];
                double dVal = k0 < dks.GetLength(0) ? dks[k0, idx] : 1.0;

                if (dVal < 0.02)
                    aStep[i] *= Math.Min(0.75 + 0.5 * Math.Max(deltaKs[k0, idx], deltaKs[k1, idx]), 1.0);
                else if (dVal < 0.07)
                    aStep[i] *= Math.Min(0.65 + 5.0 * dVal + 0.5 * Math.Max(deltaKs[k0, idx], deltaKs[k1, idx]), 1.0);
            }
        }

        return SmoothOnCorners(aCorners, aStep, 250, 1.0, averageMode: true);
    }

    private static double[] ComputeRbar(
        double x, SunnyNote[][] noteSeqByColumn, SunnyNote[] tailSeq, int[] baseCorners)
    {
        int cornersLength = baseCorners.Length;
        double[] rStep = new double[cornersLength];
        if (tailSeq.Length < 2)
            return rStep;

        int[][] timesByColumn = new int[noteSeqByColumn.Length][];
        for (int k = 0; k < noteSeqByColumn.Length; k++)
            timesByColumn[k] = noteSeqByColumn[k].Select(n => n.Head).ToArray();

        double[] iList = new double[tailSeq.Length];
        for (int i = 0; i < tailSeq.Length; i++)
        {
            int k = tailSeq[i].Key;
            int hI = tailSeq[i].Head;
            int tI = tailSeq[i].Tail;

            int nextHead = FindNextNoteHeadInColumn(tailSeq[i], timesByColumn[k], noteSeqByColumn);
            double iH = 0.001 * Math.Abs(tI - hI - 80.0) / x;
            double iT = 0.001 * Math.Abs(nextHead - tI - 80.0) / x;
            iList[i] = 2.0 / (2.0 + Math.Exp(-5.0 * (iH - 0.75)) + Math.Exp(-5.0 * (iT - 0.75)));
        }

        for (int i = 0; i < tailSeq.Length - 1; i++)
        {
            int tStart = tailSeq[i].Tail;
            int tEnd = tailSeq[i + 1].Tail;
            int leftIdx = SearchSortedLeft(baseCorners, tStart);
            int rightIdx = SearchSortedLeft(baseCorners, tEnd);
            if (leftIdx >= rightIdx) continue;

            double deltaR = 0.001 * (tEnd - tStart);
            double rVal = 0.08 * Math.Pow(deltaR, -0.5) * (1.0 / x) * (1.0 + 0.8 * (iList[i] + iList[i + 1]));
            for (int idx = leftIdx; idx < rightIdx; idx++)
                rStep[idx] = rVal;
        }

        return SmoothOnCorners(baseCorners, rStep, 500, 0.001, averageMode: false);
    }

    private static void ComputeCAndKs(
        int K, SunnyNote[] noteSeq, bool[,] keyUsage, int[] baseCorners,
        out double[] cStep, out double[] cStepV2, out double[] ksStep)
    {
        int cornersLength = baseCorners.Length;
        int[] noteHitTimes = noteSeq.Select(n => n.Head).OrderBy(t => t).ToArray();

        var hitTimesV2List = new List<int>(noteSeq.Length * 2);
        foreach (var n in noteSeq)
        {
            hitTimesV2List.Add(n.Head);
            if (n.IsLong) hitTimesV2List.Add(n.Tail);
        }
        hitTimesV2List.Sort();
        int[] noteHitTimesV2 = hitTimesV2List.ToArray();

        cStep = new double[cornersLength];
        cStepV2 = new double[cornersLength];
        int lo = 0, hi = 0;
        int lo2 = 0, hi2 = 0;
        for (int i = 0; i < cornersLength; i++)
        {
            int s = baseCorners[i];
            int low = s - 500;
            int high = s + 500;
            while (lo < noteHitTimes.Length && noteHitTimes[lo] < low) lo++;
            while (hi < noteHitTimes.Length && noteHitTimes[hi] < high) hi++;
            cStep[i] = hi - lo;

            while (lo2 < noteHitTimesV2.Length && noteHitTimesV2[lo2] < low) lo2++;
            while (hi2 < noteHitTimesV2.Length && noteHitTimesV2[hi2] < high) hi2++;
            cStepV2[i] = hi2 - lo2;
        }

        ksStep = new double[cornersLength];
        for (int i = 0; i < cornersLength; i++)
        {
            int count = 0;
            for (int k = 0; k < K; k++)
                if (keyUsage[k, i]) count++;
            ksStep[i] = Math.Max(count, 1);
        }
    }

    #endregion

    #region Math Helpers

    private static float[] BuildStrainBins(int[] allCorners, double[] dAll, int binCount)
    {
        var bins = new float[Math.Max(1, binCount)];
        if (allCorners.Length < 2 || dAll.Length != allCorners.Length)
            return bins;

        int maxTime = Math.Max(1, allCorners[^1]);
        double[] binSum = new double[bins.Length];
        int[] binCnt = new int[bins.Length];

        for (int i = 0; i < allCorners.Length; i++)
        {
            int idx = Math.Clamp((int)((double)allCorners[i] / maxTime * bins.Length), 0, bins.Length - 1);
            if (double.IsFinite(dAll[i]) && dAll[i] > 0)
            {
                binSum[idx] += dAll[i];
                binCnt[idx]++;
            }
        }

        double maxVal = 0.0;
        for (int i = 0; i < bins.Length; i++)
        {
            double avg = binCnt[i] > 0 ? binSum[i] / binCnt[i] : 0.0;
            bins[i] = (float)avg;
            if (avg > maxVal) maxVal = avg;
        }

        if (maxVal > 1e-6)
        {
            for (int i = 0; i < bins.Length; i++)
                bins[i] = (float)(bins[i] / maxVal);
        }

        return bins;
    }

    private static SunnyNote[] MergeByHead(SunnyNote[] a, SunnyNote[] b)
    {
        var result = new SunnyNote[a.Length + b.Length];
        int i = 0, j = 0, idx = 0;
        while (i < a.Length && j < b.Length)
        {
            if (a[i].Head <= b[j].Head)
                result[idx++] = a[i++];
            else
                result[idx++] = b[j++];
        }
        while (i < a.Length) result[idx++] = a[i++];
        while (j < b.Length) result[idx++] = b[j++];
        return result;
    }

    private static bool ContainsInt(int[] array, int value)
    {
        for (int i = 0; i < array.Length; i++)
            if (array[i] == value) return true;
        return false;
    }

    private static int FindNextNoteHeadInColumn(SunnyNote note, int[] times, SunnyNote[][] noteSeqByColumn)
    {
        int idx = Array.BinarySearch(times, note.Head);
        if (idx < 0) idx = ~idx;
        return (idx + 1 < noteSeqByColumn[note.Key].Length)
            ? noteSeqByColumn[note.Key][idx + 1].Head
            : 1_000_000_000;
    }

    private static int SearchSortedLeft(int[] array, int value)
    {
        int lo = 0, hi = array.Length;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (array[mid] < value) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    private static int SearchSortedLeftDouble(double[] array, double value)
    {
        int lo = 0, hi = array.Length;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (array[mid] < value) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    private static int SearchSortedRight(int[] array, int value)
    {
        int lo = 0, hi = array.Length;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (array[mid] <= value) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    private static double[] CumulativeSum(int[] x, double[] f)
    {
        double[] F = new double[x.Length];
        for (int i = 1; i < x.Length; i++)
            F[i] = F[i - 1] + f[i - 1] * (x[i] - x[i - 1]);
        return F;
    }

    private static double QueryCumsum(int q, int[] x, double[] F, double[] f)
    {
        if (q <= x[0]) return 0.0;
        if (q >= x[^1]) return F[^1];
        int i = Math.Clamp(SearchSortedLeft(x, q) - 1, 0, f.Length - 1);
        return F[i] + f[i] * (q - x[i]);
    }

    private static double[] SmoothOnCorners(int[] x, double[] f, int window, double scale, bool averageMode)
    {
        double[] F = CumulativeSum(x, f);
        double[] g = new double[f.Length];
        for (int i = 0; i < x.Length; i++)
        {
            int s = x[i];
            int a = Math.Max(s - window, x[0]);
            int b = Math.Min(s + window, x[^1]);
            double val = QueryCumsum(b, x, F, f) - QueryCumsum(a, x, F, f);
            g[i] = averageMode
                ? ((b - a) > 0 ? val / (b - a) : 0.0)
                : scale * val;
        }
        return g;
    }

    private static double[] InterpValues(int[] newX, int[] oldX, double[] oldVals)
    {
        double[] newVals = new double[newX.Length];
        for (int i = 0; i < newX.Length; i++)
        {
            int idx = SearchSortedLeft(oldX, newX[i]);
            if (idx == 0)
                newVals[i] = oldVals[0];
            else if (idx >= oldX.Length)
                newVals[i] = oldVals[^1];
            else
            {
                double denom = oldX[idx] - oldX[idx - 1];
                double t = denom > 0 ? (newX[i] - oldX[idx - 1]) / denom : 0.0;
                newVals[i] = oldVals[idx - 1] + t * (oldVals[idx] - oldVals[idx - 1]);
            }
        }
        return newVals;
    }

    private static double[] StepInterp(int[] newX, int[] oldX, double[] oldVals)
    {
        double[] newVals = new double[newX.Length];
        for (int i = 0; i < newX.Length; i++)
        {
            int idx = Math.Clamp(SearchSortedRight(oldX, newX[i]) - 1, 0, oldVals.Length - 1);
            newVals[i] = oldVals[idx];
        }
        return newVals;
    }

    // D1 exact-match sampling from sunnyAlgorithm.js (oldX[idx + 1] < x)
    private static double[] StepInterpStrict(int[] newX, int[] oldX, double[] oldVals)
    {
        double[] newVals = new double[newX.Length];
        int idx = 0;
        for (int i = 0; i < newX.Length; i++)
        {
            int x = newX[i];
            while (idx + 1 < oldX.Length && oldX[idx + 1] < x)
                idx++;
            newVals[i] = oldVals[Math.Clamp(idx, 0, oldVals.Length - 1)];
        }
        return newVals;
    }

    private static double RescaleHigh(double sr)
        => sr <= 9.0 ? sr : 9.0 + (sr - 9.0) / 1.2;

    #endregion
}
