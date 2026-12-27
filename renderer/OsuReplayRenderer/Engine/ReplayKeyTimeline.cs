#nullable enable

using System;
using System.Collections.Generic;
using osu.Game.Rulesets.Replays;
using osu.Game.Rulesets.Catch;
using osu.Game.Rulesets.Catch.Replays;
using osu.Game.Rulesets.Mania;
using osu.Game.Rulesets.Mania.Replays;
using osu.Game.Rulesets.Osu;
using osu.Game.Rulesets.Osu.Replays;
using osu.Game.Rulesets.Taiko;
using osu.Game.Rulesets.Taiko.Replays;
using osu.Game.Scoring;

namespace OsuReplayRenderer.Engine;

/// <summary>
/// Represents a single deterministic key-press interval in milliseconds.
/// </summary>
public readonly record struct KeyPressSpan(double StartMs, double EndMs);

/// <summary>
/// Precomputed, read-only timeline of key-press spans extracted directly from an osu! replay.
/// Supports O(log n) press state checks, cumulative press counts, sliding-window KPS,
/// and zero-allocation visible-span queries for rendering key overlays.
/// </summary>
public sealed class ReplayKeyTimeline
{
    private readonly double[] _allPressStarts;

    /// <summary>
    /// Sorted, non-overlapping press intervals for each key index (<c>0..KeyCount-1</c>).
    /// </summary>
    public List<KeyPressSpan>[] PerKeySpans { get; }

    /// <summary>
    /// Total number of logical key lanes tracked by this timeline.
    /// </summary>
    public int KeyCount { get; }

    /// <summary>
    /// Total number of discrete key presses across all lanes.
    /// </summary>
    public int TotalPresses => _allPressStarts.Length;

    /// <summary>
    /// Timestamp (ms) of the earliest press, or <c>0</c> if the timeline is empty.
    /// </summary>
    public double FirstPressMs => _allPressStarts.Length > 0 ? _allPressStarts[0] : 0.0;

    /// <summary>
    /// Timestamp (ms) of the latest release across all lanes, or <c>0</c> if the timeline is empty.
    /// </summary>
    public double LastReleaseMs { get; }

    private ReplayKeyTimeline(List<KeyPressSpan>[] perKeySpans, int keyCount, double[] allPressStarts, double lastReleaseMs)
    {
        PerKeySpans = perKeySpans;
        KeyCount = keyCount;
        _allPressStarts = allPressStarts;
        LastReleaseMs = lastReleaseMs;
    }

    /// <summary>
    /// Builds a deterministic <see cref="ReplayKeyTimeline"/> from an osu! <see cref="Score"/>.
    /// </summary>
    /// <param name="score">The replay score containing ordered <c>Replay.Frames</c>.</param>
    /// <param name="modeId">Ruleset ID: 0 = osu!, 1 = taiko, 2 = catch, 3 = mania.</param>
    /// <param name="maniaKeyCount">Key count (1..18) used when <paramref name="modeId"/> is 3 (mania).</param>
    public static ReplayKeyTimeline FromScore(Score? score, int modeId, int maniaKeyCount)
    {
        int keyCount = DetermineKeyCount(score, modeId, maniaKeyCount);
        var perKeySpans = new List<KeyPressSpan>[keyCount];
        for (int i = 0; i < keyCount; i++)
            perKeySpans[i] = new List<KeyPressSpan>();

        var rawFrames = score?.Replay?.Frames;
        if (rawFrames is null || rawFrames.Count == 0)
            return new ReplayKeyTimeline(perKeySpans, keyCount, Array.Empty<double>(), 0.0);

        // Copy and stably sort frames by time so downstream interval extraction is deterministic.
        var orderedFrames = new ReplayFrame[rawFrames.Count];
        for (int i = 0; i < rawFrames.Count; i++)
            orderedFrames[i] = rawFrames[i];

        Array.Sort(orderedFrames, static (a, b) =>
        {
            if (a is null && b is null) return 0;
            if (a is null) return -1;
            if (b is null) return 1;
            return a.Time.CompareTo(b.Time);
        });

        bool[] isDown = new bool[keyCount];
        bool[] nextDown = new bool[keyCount];
        double[] pressStart = new double[keyCount];
        double lastTime = 0.0;
        bool hasValidFrame = false;

        foreach (var frame in orderedFrames)
        {
            if (frame is null)
                continue;

            double t = frame.Time;
            if (!double.IsFinite(t))
                continue;

            if (!hasValidFrame)
            {
                lastTime = t;
                hasValidFrame = true;
            }
            else if (t > lastTime)
            {
                lastTime = t;
            }

            Array.Clear(nextDown, 0, keyCount);
            PopulateKeyState(frame, modeId, keyCount, nextDown);

            for (int k = 0; k < keyCount; k++)
            {
                bool wasPressed = isDown[k];
                bool nowPressed = nextDown[k];

                if (!wasPressed && nowPressed)
                {
                    isDown[k] = true;
                    pressStart[k] = t;
                }
                else if (wasPressed && !nowPressed)
                {
                    isDown[k] = false;
                    double start = pressStart[k];
                    double end = t >= start ? t : start;
                    perKeySpans[k].Add(new KeyPressSpan(start, end));
                }
            }
        }

        // Close any keys still held on the final replay frame.
        if (hasValidFrame)
        {
            for (int k = 0; k < keyCount; k++)
            {
                if (isDown[k])
                {
                    double start = pressStart[k];
                    double end = lastTime >= start ? lastTime : start;
                    perKeySpans[k].Add(new KeyPressSpan(start, end));
                }
            }
        }

        // Flatten all start timestamps for single-pass O(log M) total press / KPS queries.
        int totalPresses = 0;
        double maxRelease = 0.0;
        bool hasRelease = false;

        for (int k = 0; k < keyCount; k++)
        {
            var spans = perKeySpans[k];
            totalPresses += spans.Count;
            if (spans.Count > 0)
            {
                double laneEnd = spans[^1].EndMs;
                if (!hasRelease || laneEnd > maxRelease)
                {
                    maxRelease = laneEnd;
                    hasRelease = true;
                }
            }
        }

        double[] allStarts = totalPresses > 0 ? new double[totalPresses] : Array.Empty<double>();
        int offset = 0;
        for (int k = 0; k < keyCount; k++)
        {
            var spans = perKeySpans[k];
            for (int i = 0; i < spans.Count; i++)
                allStarts[offset++] = spans[i].StartMs;
        }

        if (allStarts.Length > 1)
            Array.Sort(allStarts);

        return new ReplayKeyTimeline(perKeySpans, keyCount, allStarts, hasRelease ? maxRelease : 0.0);
    }

    /// <summary>
    /// Returns <see langword="true"/> if the specified key is held at <paramref name="timeMs"/>
    /// (half-open interval <c>[StartMs, EndMs)</c>).
    /// </summary>
    public bool IsPressed(int keyIdx, double timeMs)
    {
        if ((uint)keyIdx >= (uint)KeyCount)
            return false;

        var spans = PerKeySpans[keyIdx];
        int count = spans.Count;
        if (count == 0)
            return false;

        int idx = FindLastSpanStartingAtOrBefore(spans, timeMs);
        if (idx < 0)
            return false;

        var span = spans[idx];
        return timeMs >= span.StartMs && timeMs < span.EndMs;
    }

    /// <summary>
    /// Returns the cumulative number of presses on <paramref name="keyIdx"/> whose
    /// <see cref="KeyPressSpan.StartMs"/> is less than or equal to <paramref name="timeMs"/>.
    /// </summary>
    public int GetPressCountUpTo(int keyIdx, double timeMs)
    {
        if ((uint)keyIdx >= (uint)KeyCount)
            return 0;

        var spans = PerKeySpans[keyIdx];
        if (spans.Count == 0)
            return 0;

        return FindLastSpanStartingAtOrBefore(spans, timeMs) + 1;
    }

    /// <summary>
    /// Returns the cumulative number of presses across all keys with
    /// <see cref="KeyPressSpan.StartMs"/> less than or equal to <paramref name="timeMs"/>.
    /// </summary>
    public int GetTotalPressesUpTo(double timeMs)
    {
        if (_allPressStarts.Length == 0)
            return 0;

        return UpperBound(_allPressStarts, timeMs);
    }

    /// <summary>
    /// Computes aggregate keys-per-second (KPS) over the trailing window
    /// <c>(timeMs - windowMs, timeMs]</c>.
    /// </summary>
    public double GetWindowKps(double timeMs, double windowMs = 1000.0)
    {
        if (_allPressStarts.Length == 0 || !double.IsFinite(windowMs) || windowMs <= 0.0)
            return 0.0;

        int endCount = UpperBound(_allPressStarts, timeMs);
        int startCount = UpperBound(_allPressStarts, timeMs - windowMs);
        int pressesInWindow = endCount - startCount;

        if (pressesInWindow <= 0)
            return 0.0;

        return pressesInWindow / (windowMs / 1000.0);
    }

    /// <summary>
    /// Populates <paramref name="output"/> with all spans on <paramref name="keyIdx"/>
    /// that intersect <c>[startMs, endMs]</c>.
    /// </summary>
    public void GetVisibleSpans(int keyIdx, double startMs, double endMs, List<KeyPressSpan> output)
    {
        ArgumentNullException.ThrowIfNull(output);
        output.Clear();

        if ((uint)keyIdx >= (uint)KeyCount || endMs < startMs)
            return;

        var spans = PerKeySpans[keyIdx];
        int count = spans.Count;
        if (count == 0)
            return;

        // Spans are strictly non-overlapping and ordered, so EndMs is monotonically non-decreasing.
        int lo = 0;
        int hi = count;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (spans[mid].EndMs < startMs)
                lo = mid + 1;
            else
                hi = mid;
        }

        for (int i = lo; i < count; i++)
        {
            var span = spans[i];
            if (span.StartMs > endMs)
                break;

            output.Add(span);
        }
    }

    /// <summary>
    /// Parses a user-supplied key-label string (split by comma, semicolon, or whitespace),
    /// normalizes common key names (<c>Space</c>-&gt;<c>SPC</c>, <c>Shift</c>-&gt;<c>SHF</c>,
    /// <c>Enter</c>-&gt;<c>ENT</c>), and pads missing slots with mode-appropriate defaults.
    /// </summary>
    public static string[] ParseUserKeyLabels(string? rawKeys, int targetCount)
    {
        if (targetCount <= 0)
            return Array.Empty<string>();

        string[] result = new string[targetCount];
        string[] defaults = GetDefaultKeyLabels(targetCount);

        int filled = 0;
        if (!string.IsNullOrWhiteSpace(rawKeys))
        {
            string[] tokens = rawKeys.Split(
                new[] { ',', ';', ' ', '\t', '\r', '\n' },
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            for (int i = 0; i < tokens.Length && filled < targetCount; i++)
            {
                string normalized = NormalizeKeyLabel(tokens[i]);
                if (!string.IsNullOrEmpty(normalized))
                    result[filled++] = normalized;
            }
        }

        for (int i = filled; i < targetCount; i++)
            result[i] = defaults[i];

        return result;
    }

    private static int DetermineKeyCount(Score? score, int modeId, int maniaKeyCount)
    {
        switch (modeId)
        {
            case 3: // osu!mania
                return Math.Clamp(maniaKeyCount > 0 ? maniaKeyCount : 4, 1, 18);

            case 1: // osu!taiko
                return 4;

            case 2: // osu!catch
                return 3;

            case 0: // osu!standard
            default:
                if (HasSmokeAction(score?.Replay?.Frames))
                    return 4;
                return 2;
        }
    }

    private static bool HasSmokeAction(IReadOnlyList<ReplayFrame>? frames)
    {
        if (frames is null || frames.Count == 0)
            return false;

        for (int i = 0; i < frames.Count; i++)
        {
            if (frames[i] is OsuReplayFrame osuFrame && osuFrame.Actions.Contains(OsuAction.Smoke))
                return true;
        }

        return false;
    }

    private static void PopulateKeyState(ReplayFrame frame, int modeId, int keyCount, bool[] target)
    {
        switch (modeId)
        {
            case 3 when frame is ManiaReplayFrame maniaFrame:
            {
                var actions = maniaFrame.Actions;
                for (int i = 0; i < actions.Count; i++)
                {
                    ManiaAction action = actions[i];
                    if (action >= ManiaAction.Key1 && action <= ManiaAction.Key18)
                    {
                        int keyIdx = (int)(action - ManiaAction.Key1);
                        if ((uint)keyIdx < (uint)keyCount)
                            target[keyIdx] = true;
                    }
                }
                break;
            }

            case 0 when frame is OsuReplayFrame osuFrame:
            {
                var actions = osuFrame.Actions;
                for (int i = 0; i < actions.Count; i++)
                {
                    switch (actions[i])
                    {
                        case OsuAction.LeftButton:
                            if (keyCount > 0) target[0] = true;
                            break;
                        case OsuAction.RightButton:
                            if (keyCount > 1) target[1] = true;
                            break;
                        case OsuAction.Smoke:
                            if (keyCount > 2) target[2] = true;
                            break;
                    }
                }
                break;
            }

            case 1 when frame is TaikoReplayFrame taikoFrame:
            {
                var actions = taikoFrame.Actions;
                for (int i = 0; i < actions.Count; i++)
                {
                    switch (actions[i])
                    {
                        case TaikoAction.LeftRim:
                            if (keyCount > 0) target[0] = true;
                            break;
                        case TaikoAction.LeftCentre:
                            if (keyCount > 1) target[1] = true;
                            break;
                        case TaikoAction.RightCentre:
                            if (keyCount > 2) target[2] = true;
                            break;
                        case TaikoAction.RightRim:
                            if (keyCount > 3) target[3] = true;
                            break;
                    }
                }
                break;
            }

            case 2 when frame is CatchReplayFrame catchFrame:
            {
                var actions = catchFrame.Actions;
                for (int i = 0; i < actions.Count; i++)
                {
                    switch (actions[i])
                    {
                        case CatchAction.MoveLeft:
                            if (keyCount > 0) target[0] = true;
                            break;
                        case CatchAction.MoveRight:
                            if (keyCount > 1) target[1] = true;
                            break;
                        case CatchAction.Dash:
                            if (keyCount > 2) target[2] = true;
                            break;
                    }
                }
                break;
            }
        }
    }

    private static string NormalizeKeyLabel(string token)
    {
        if (token.Equals("Space", StringComparison.OrdinalIgnoreCase) ||
            token.Equals("Spacebar", StringComparison.OrdinalIgnoreCase) ||
            token.Equals("SPC", StringComparison.OrdinalIgnoreCase))
        {
            return "SPC";
        }

        if (token.Equals("Shift", StringComparison.OrdinalIgnoreCase) ||
            token.Equals("LShift", StringComparison.OrdinalIgnoreCase) ||
            token.Equals("RShift", StringComparison.OrdinalIgnoreCase) ||
            token.Equals("SHF", StringComparison.OrdinalIgnoreCase))
        {
            return "SHF";
        }

        if (token.Equals("Enter", StringComparison.OrdinalIgnoreCase) ||
            token.Equals("Return", StringComparison.OrdinalIgnoreCase) ||
            token.Equals("ENT", StringComparison.OrdinalIgnoreCase))
        {
            return "ENT";
        }

        return token.ToUpperInvariant();
    }

    private static string[] GetDefaultKeyLabels(int targetCount)
    {
        return targetCount switch
        {
            2 => new[] { "Z", "X" },
            4 => new[] { "D", "F", "J", "K" },
            7 => new[] { "S", "D", "F", "SPC", "J", "K", "L" },
            _ => BuildGenericKeyLabels(targetCount)
        };
    }

    private static string[] BuildGenericKeyLabels(int targetCount)
    {
        var labels = new string[targetCount];
        for (int i = 0; i < targetCount; i++)
            labels[i] = $"K{i + 1}";
        return labels;
    }

    private static int FindLastSpanStartingAtOrBefore(List<KeyPressSpan> spans, double timeMs)
    {
        int lo = 0;
        int hi = spans.Count;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (spans[mid].StartMs <= timeMs)
                lo = mid + 1;
            else
                hi = mid;
        }
        return lo - 1;
    }

    private static int UpperBound(double[] sortedValues, double target)
    {
        int lo = 0;
        int hi = sortedValues.Length;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (sortedValues[mid] <= target)
                lo = mid + 1;
            else
                hi = mid;
        }
        return lo;
    }
}
