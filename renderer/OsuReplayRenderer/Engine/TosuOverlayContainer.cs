using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Effects;
using osu.Framework.Graphics.Shapes;
using osu.Framework.Graphics.Sprites;
using osu.Game.Graphics;
using osu.Game.Rulesets;
using osu.Game.Rulesets.Difficulty;
using osu.Game.Rulesets.Judgements;
using osu.Game.Rulesets.Mods;
using osu.Game.Rulesets.Objects;
using osu.Game.Rulesets.Scoring;
using osu.Game.Scoring;
using osu.Game.Screens.Play;
using OsuReplayRenderer.DataSources;
using OsuReplayRenderer.Engine.Mania;
using OsuReplayRenderer.Models;
using osuTK;
using osuTK.Graphics;

namespace OsuReplayRenderer.Engine
{
    /// <summary>
    /// Upgraded drop-in osu! Replay Video Studio overlay container providing
    /// 7 community themes, aspect-ratio adaptive layout, and 5 polished HUD widgets:
    /// Dan/Difficulty Card, UR + Hit-Error Bar, PP + Judgement Breakdown,
    /// Strain/Density Chart, and KPS Counter.
    /// </summary>
    public sealed partial class TosuOverlayContainer : Container
    {
        private readonly TosuOverlayConfig cfg;
        private readonly BeatmapAnalysisInfo analysis;
        private readonly Ruleset ruleset;
        private readonly IReadOnlyList<Mod> mods;
        private readonly string? comparisonLabel;
        private readonly ReplayKeyTimeline? keyTimeline;
        private readonly OverlayThemePalette theme;
        private readonly Typeface selectedTypeface;

        // ScoreProcessor reflection hook state
        private static readonly BindingFlags MemberFlags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;

        private Player? hookedPlayer;
        private ScoreProcessor? hookedScoreProcessor;
        private NativeUnmodifiedPpTracker? nativePpTracker;
        private Action<JudgementResult>? judgementAction;
        private Action<JudgementResult>? judgementRevertedAction;
        private readonly PerformanceCalculator? performanceCalculator;
        private readonly Mod[] clonedMods;
        private readonly ScoreInfo liveScoreInfo;
        private static readonly FieldInfo? LastAppliedResultField =
            typeof(JudgementProcessor).GetField("lastAppliedResult", BindingFlags.Instance | BindingFlags.NonPublic);
        private readonly object pendingLock = new();
        private readonly List<CapturedJudgement> pendingJudgements = new();

        // Live gameplay telemetry
        private readonly List<double> hitTimestampsMs = new(512);
        private readonly List<TimedHitError> hitErrors = new(256);
        private readonly List<TimedStrainPoint> timedStrains = new();
        private float[] strainBins = Array.Empty<float>();
        private float maxStrainBin = 1f;

        private int countPerfect;
        private int countGreat;
        private int countGood;
        private int countOk;
        private int countMeh;
        private int countMiss;
        private int currentCombo;
        private int maxCombo;
        private double currentAccuracy = 1.0;
        private double livePp;
        private double displayedPp;
        private double displayedUr;
        private double displayedMeanError;
        private double displayedKps;
        private double peakKps;
        private double currentGameplayTimeMs;
        private double lastGameplayTimeMs = double.NaN;

        // Timing windows (ms) derived from OD
        private readonly float window300Ms;
        private readonly float window100Ms;
        private readonly float window50Ms;
        private readonly float errorBarRangeMs;

        // Sub-step visual throttling & dirty-text tracking (skip redundant 500Hz+ UI rebuilds between drawn frames)
        public bool VisualUpdateEnabled { get; set; } = true;
        private double pendingVisualDtMs;
        private readonly Dictionary<SpriteText, string> lastRenderedTexts = new(ReferenceEqualityComparer.Instance);
        private float lastStrainProgress = -1f;
        private int lastLiveDanPlayedIdx = -2;

        // Adaptive layout tracking
        private float lastDrawWidth = -1f;
        private float lastDrawHeight = -1f;
        private float currentBaseScale = 1f;
        private readonly Dictionary<WidgetCard, float> lastCardHeights = new();

        // Widget containers
        private readonly List<WidgetSlot> widgetSlots = new();
        private WidgetCard? danCard;
        private WidgetCard? urCard;
        private WidgetCard? ppCard;
        private WidgetCard? strainCard;
        private WidgetCard? kpsCard;
        private WidgetCard? liveDanCard;
        private WidgetCard? keyOverlayCard;

        // Read-only telemetry snapshots for StableResultsOverlay
        public double CurrentUnstableRate => ComputeUnstableRate(out _, out _);
        public double CurrentMeanErrorMs
        {
            get
            {
                ComputeUnstableRate(out double m, out _);
                return m;
            }
        }
        public IReadOnlyList<double> HitErrorsSnapshot => hitErrors.Select(e => e.OffsetMs).ToList();

        // PP widget controls
        private SpriteText? ppValueText;
        private SpriteText? ppAccText;
        private SpriteText? ppComboText;
        private SpriteText? ppMaxText;
        private SpriteText? bucketMaxText;
        private SpriteText? bucket300Text;
        private SpriteText? bucket200Text;
        private SpriteText? bucket100Text;
        private SpriteText? bucket50Text;
        private SpriteText? bucketMissText;

        // UR widget controls
        private SpriteText? urValueText;
        private SpriteText? urMeanText;
        private SpriteText? urStdText;
        private Container? errorTickLayer;
        private Container? meanNeedleContainer;
        private Box? meanNeedleBox;
        private readonly Queue<ErrorTickVisual> errorTickPool = new();
        private const int MaxVisibleErrorTicks = 36;

        // Dan widget controls
        private SpriteText? danMetaRightText;

        // Strain widget controls
        private SpriteText? strainCurrentText;
        private SpriteText? strainTimeText;
        private readonly List<StrainBarVisual> strainBarVisuals = new();
        private Container? strainPlayhead;
        private Box? strainPlayheadLine;
        private Circle? strainPlayheadCap;

        // KPS widget controls
        private SpriteText? kpsValueText;
        private SpriteText? kpsPeakText;
        private SpriteText? kpsHitsText;
        private Box? kpsBarFill;
        private Box? kpsPeakMarker;
        private float kpsBarTargetRatio;
        private float kpsBarCurrentRatio;
        private double kpsBarPeakRatio;

        // Live Dan widget controls (Widget #6)
        private SpriteText? liveDanRcBadgeText;
        private Box? liveDanRcBadgeBg;
        private SpriteText? liveDanRcDegText;
        private Box? liveDanRcDegBg;
        private Container? liveDanRcDegPill;
        private SpriteText? liveDanLnText;
        private Container? liveDanLnPill;
        private SpriteText? liveDanSrText;
        private SpriteText? liveDanPeakText;
        private Box[]? liveDanProgressSegs;
        private readonly List<Box> liveDanSparkBars = new();
        private Box? liveDanPlayhead;
        private int lastLiveDanSampleIdx = -2;
        private double liveDanSparkPeakSr = 1.0;

        // User Key Overlay widget controls (Widget #7)
        private KeyCapVisual[]? keyCaps;
        private float keyOverlayBorderAlpha;
        private SpriteText? keyOverlayLiveKpsText;
        private SpriteText? keyOverlayPeakKpsText;
        private SpriteText? keyOverlayAvgKpsText;
        private SpriteText? keyOverlayTotalText;
        private double keyOverlayPeakKps;
        private readonly List<KeyPressSpan> keyTrailScratch = new(32);
        private const double KeyTrailWindowMs = 1400.0;
        private const float KeyTrailHeight = 68f;
        private const int MaxTrailsPerLane = 20;

        // Base unscaled reference sizes
        private const float DanWidth = 286f;
        private const float DanManiaWidth = 342f;
        private const float UrWidth = 308f;
        private const float PpWidth = 286f;
        private const float StrainWidth = 310f;
        private const float KpsWidth = 178f;
        private const float LiveDanWidth = 248f;
        private const float SafeScreenMargin = 14f;
        private const float MaxWidthFraction = 0.90f;

        private const double KpsWindowMs = 1000.0;
        private const double ErrorFadeWindowMs = 5500.0;

        public TosuOverlayContainer(
            TosuOverlayConfig cfg,
            BeatmapAnalysisInfo analysis,
            Ruleset ruleset,
            IReadOnlyList<Mod> mods,
            string? comparisonLabel = null,
            ReplayKeyTimeline? keyTimeline = null)
        {
            this.cfg = cfg ?? throw new ArgumentNullException(nameof(cfg));
            this.analysis = analysis ?? throw new ArgumentNullException(nameof(analysis));
            this.ruleset = ruleset ?? throw new ArgumentNullException(nameof(ruleset));
            this.mods = mods ?? Array.Empty<Mod>();
            this.comparisonLabel = string.IsNullOrWhiteSpace(comparisonLabel) ? null : comparisonLabel.Trim();
            this.keyTimeline = keyTimeline;

            clonedMods = this.mods.Select(m => m.DeepClone()).ToArray();
            performanceCalculator = this.ruleset.CreatePerformanceCalculator();
            liveScoreInfo = new ScoreInfo
            {
                Ruleset = this.ruleset.RulesetInfo,
                Mods = clonedMods
            };

            theme = ResolveTheme(this.cfg.Theme);
            selectedTypeface = ResolveTypeface(this.cfg.FontFamily);

            RelativeSizeAxes = Axes.Both;
            Alpha = Clamp01((float)this.cfg.Opacity);

            // Compute timing windows from OD (clamped cleanly across modes)
            double od = Math.Clamp(this.analysis.Od, 0.0, 11.5);
            window300Ms = (float)Math.Clamp(80.0 - 6.0 * od, 16.0, 80.0);
            window100Ms = (float)Math.Clamp(140.0 - 8.0 * od, 40.0, 140.0);
            window50Ms = (float)Math.Clamp(200.0 - 10.0 * od, 80.0, 200.0);
            errorBarRangeMs = Math.Max(window50Ms, 95f);

            PrepareStrainData();

            if (!this.cfg.Enabled)
            {
                Alpha = 0f;
                return;
            }

            BuildWidgets();
        }

        public void EnsureHookedToPlayer(Player? player)
        {
            if (player == null)
            {
                nativePpTracker = null;
                UnhookCurrentPlayer();
                return;
            }

            if (ReferenceEquals(hookedPlayer, player) && hookedScoreProcessor != null)
            {
                nativePpTracker ??= (player as RenderReplayPlayer)?.NativePpTracker;
                return;
            }

            var scoreProcessor = TryGetScoreProcessor(player);
            if (scoreProcessor == null)
                return;

            if (ReferenceEquals(hookedScoreProcessor, scoreProcessor))
            {
                hookedPlayer = player;
                nativePpTracker = (player as RenderReplayPlayer)?.NativePpTracker;
                return;
            }

            UnhookCurrentPlayer();

            hookedPlayer = player;
            hookedScoreProcessor = scoreProcessor;
            nativePpTracker = (player as RenderReplayPlayer)?.NativePpTracker;

            judgementAction = res => OnJudgementChanged(res, isReverted: false);
            judgementRevertedAction = res => OnJudgementChanged(res, isReverted: true);
            try
            {
                hookedScoreProcessor.NewJudgement += judgementAction;
            }
            catch
            {
                // Keep replay playback resilient even if a custom ruleset overrides event access.
                judgementAction = null;
            }

            try
            {
                hookedScoreProcessor.JudgementReverted += judgementRevertedAction;
            }
            catch
            {
                judgementRevertedAction = null;
            }

            // Mirror PerformancePointsCounter.LoadComplete: immediately sync if judgements already exist.
            if (hookedScoreProcessor.JudgedHits > 0)
            {
                var lastResult = LastAppliedResultField?.GetValue(hookedScoreProcessor) as JudgementResult;
                UpdateLazerPerformance(lastResult);
            }
        }

        public void UpdatePlaybackTime(double gameplayTimeMs)
        {
            if (!double.IsFinite(gameplayTimeMs))
                return;

            if (!double.IsNaN(lastGameplayTimeMs) && gameplayTimeMs + 50.0 < lastGameplayTimeMs)
            {
                ResetTelemetryForSeek(gameplayTimeMs);
            }

            lastGameplayTimeMs = gameplayTimeMs;
            currentGameplayTimeMs = gameplayTimeMs;
        }

        private void SetTextIfChanged(SpriteText? target, string value)
        {
            if (target == null)
                return;
            if (lastRenderedTexts.TryGetValue(target, out string? prev) && string.Equals(prev, value, StringComparison.Ordinal))
                return;
            lastRenderedTexts[target] = value;
            target.Text = value;
        }

        protected override void Update()
        {
            base.Update();

            if (!cfg.Enabled)
                return;

            pendingVisualDtMs += Math.Clamp(Clock.ElapsedFrameTime, 0.0, 100.0);

            // During intermediate 500Hz+ gameplay sub-steps, skip redundant UI/text/bar mutations until the
            // final sub-step right before DrawFrame() (cuts Tosu UI CPU & GC overhead by 5x at 120fps).
            if (!VisualUpdateEnabled)
                return;

            double dt = Math.Clamp(pendingVisualDtMs, 0.0, 100.0);
            pendingVisualDtMs = 0.0;

            // Preserve user's normalized alpha cleanly (avoid double-fading text when CardBgOpacity is low)
            Alpha = Clamp01((float)cfg.Opacity);

            // Detect DrawWidth/DrawHeight OR auto-sized card height changes and apply aspect-ratio adaptive layout
            if (DrawWidth > 1f && DrawHeight > 1f)
            {
                bool layoutDirty = Math.Abs(DrawWidth - lastDrawWidth) > 0.5f || Math.Abs(DrawHeight - lastDrawHeight) > 0.5f;
                if (!layoutDirty)
                {
                    foreach (var slot in widgetSlots)
                    {
                        float h = slot.Card.DrawHeight;
                        if (h > 1f && (!lastCardHeights.TryGetValue(slot.Card, out float prevH) || Math.Abs(h - prevH) > 0.5f))
                        {
                            layoutDirty = true;
                            break;
                        }
                    }
                }

                if (layoutDirty)
                {
                    lastDrawWidth = DrawWidth;
                    lastDrawHeight = DrawHeight;
                    ApplyAdaptiveLayout();
                }
            }

            DrainPendingJudgements();

            // Sync basic ScoreProcessor state if available
            SyncFromScoreProcessorFallback();

            // Compute live KPS sliding window
            double lerpFactor = 1.0 - Math.Exp(-dt / 95.0);
            double fastLerp = 1.0 - Math.Exp(-dt / 55.0);

            PruneSlidingWindows(currentGameplayTimeMs);

            double liveKps = ComputeLiveKps();
            if (liveKps > peakKps)
                peakKps = liveKps;

            displayedKps += (liveKps - displayedKps) * fastLerp;
            if (Math.Abs(displayedKps) < 0.01)
                displayedKps = 0;

            if (nativePpTracker != null)
                livePp = nativePpTracker.CurrentPp;
            displayedPp += (livePp - displayedPp) * lerpFactor;

            double targetUr = ComputeUnstableRate(out double meanErr, out double stdDev);
            displayedUr += (targetUr - displayedUr) * lerpFactor;
            displayedMeanError += (meanErr - displayedMeanError) * lerpFactor;

            UpdatePpWidget();
            UpdateUrWidget(stdDev);
            UpdateStrainWidget();
            UpdateKpsWidget(fastLerp);
            UpdateLiveDanWidget();
            UpdateKeyOverlayWidget();
        }

        protected override void Dispose(bool isDisposing)
        {
            if (isDisposing)
                UnhookCurrentPlayer();

            base.Dispose(isDisposing);
        }

        #region ScoreProcessor & Timed Difficulty Reflection

        private static ScoreProcessor? TryGetScoreProcessor(Player player)
        {
            var prop = typeof(Player).GetProperty("ScoreProcessor", MemberFlags);
            if (prop != null && typeof(ScoreProcessor).IsAssignableFrom(prop.PropertyType))
            {
                try
                {
                    return prop.GetValue(player) as ScoreProcessor;
                }
                catch
                {
                    // Ignore inaccessible reflection read
                }
            }

            // Walk base types just in case a derived Player shadows the property
            Type? current = player.GetType();
            while (current != null)
            {
                var p = current.GetProperty("ScoreProcessor", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                if (p != null)
                {
                    try
                    {
                        if (p.GetValue(player) is ScoreProcessor sp)
                            return sp;
                    }
                    catch
                    {
                        // Continue searching base types
                    }
                }
                current = current.BaseType;
            }

            return null;
        }

        private void UnhookCurrentPlayer()
        {
            if (hookedScoreProcessor != null)
            {
                if (judgementAction != null)
                {
                    try { hookedScoreProcessor.NewJudgement -= judgementAction; } catch { }
                }
                if (judgementRevertedAction != null)
                {
                    try { hookedScoreProcessor.JudgementReverted -= judgementRevertedAction; } catch { }
                }
            }

            hookedScoreProcessor = null;
            hookedPlayer = null;
            judgementAction = null;
            judgementRevertedAction = null;
        }

        private void OnJudgementChanged(JudgementResult? result, bool isReverted)
        {
            // Ported directly from osu.Game.Screens.Play.HUD.PerformancePointsCounter.onJudgementChanged:
            // update live PP & exact ScoreProcessor stats on EVERY judgement and revert (including slider ticks/tails/bonus).
            UpdateLazerPerformance(result);

            if (isReverted || result == null || !IsPrimaryHitResult(result.Type))
                return;

            double timeMs = result.HitObject?.StartTime ?? currentGameplayTimeMs;
            double timeOffsetMs = result.TimeOffset;

            lock (pendingLock)
            {
                pendingJudgements.Add(new CapturedJudgement(result.Type, timeMs, timeOffsetMs));
            }
        }

        private DifficultyAttributes? GetAttributeAtTime(JudgementResult judgement)
        {
            var timed = analysis.TimedDifficultyAttributes;
            if (timed == null || timed.Count == 0 || judgement.HitObject == null)
                return null;

            int attribIndex = timed.BinarySearch(new TimedDifficultyAttributes(judgement.HitObject.GetEndTime(), null!));
            if (attribIndex < 0)
                attribIndex = ~attribIndex - 1;

            return timed[Math.Clamp(attribIndex, 0, timed.Count - 1)].Attributes;
        }

        private void SyncScoreProcessorState()
        {
            if (hookedScoreProcessor == null)
                return;

            try
            {
                currentCombo = hookedScoreProcessor.Combo.Value;
                maxCombo = hookedScoreProcessor.HighestCombo.Value;
                currentAccuracy = Math.Clamp(hookedScoreProcessor.Accuracy.Value, 0.0, 1.0);

                var stats = hookedScoreProcessor.Statistics;
                countPerfect = stats.GetValueOrDefault(HitResult.Perfect);
                countGreat = stats.GetValueOrDefault(HitResult.Great);
                countGood = stats.GetValueOrDefault(HitResult.Good);
                countOk = stats.GetValueOrDefault(HitResult.Ok);
                countMeh = stats.GetValueOrDefault(HitResult.Meh);
                countMiss = stats.GetValueOrDefault(HitResult.Miss);
            }
            catch
            {
                // Graceful fallback if ScoreProcessor is mid-dispose
            }
        }

        private void UpdateLazerPerformance(JudgementResult? judgement)
        {
            if (hookedScoreProcessor == null)
                return;

            SyncScoreProcessorState();

            if (nativePpTracker != null)
            {
                livePp = nativePpTracker.CurrentPp;
                return;
            }

            if (hookedScoreProcessor.JudgedHits <= 0 || judgement == null)
            {
                livePp = 0.0;
                return;
            }

            try
            {
                var attrib = GetAttributeAtTime(judgement);
                if (attrib == null || performanceCalculator == null)
                    return;

                hookedScoreProcessor.PopulateScore(liveScoreInfo);
                liveScoreInfo.Mods = clonedMods;

                var perf = performanceCalculator.Calculate(liveScoreInfo, attrib);
                if (perf != null && double.IsFinite(perf.Total))
                    livePp = Math.Max(0.0, perf.Total);
            }
            catch
            {
                // Keep live PP resilient on unusual custom rulesets/converts
            }
        }

        private static bool IsPrimaryHitResult(HitResult result)
        {
            return result switch
            {
                HitResult.Perfect => true,
                HitResult.Great => true,
                HitResult.Good => true,
                HitResult.Ok => true,
                HitResult.Meh => true,
                HitResult.Miss => true,
                _ => false
            };
        }

        private void DrainPendingJudgements()
        {
            List<CapturedJudgement>? batch = null;
            lock (pendingLock)
            {
                if (pendingJudgements.Count > 0)
                {
                    batch = new List<CapturedJudgement>(pendingJudgements);
                    pendingJudgements.Clear();
                }
            }

            if (batch == null)
                return;

            foreach (var j in batch)
            {
                ApplyJudgement(j);
            }
        }

        private void ApplyJudgement(CapturedJudgement j)
        {
            switch (j.Result)
            {
                case HitResult.Perfect:
                case HitResult.Great:
                case HitResult.Good:
                case HitResult.Ok:
                case HitResult.Meh:
                    hitTimestampsMs.Add(j.TimeMs);
                    if (double.IsFinite(j.TimeOffsetMs))
                        AddHitError(j.TimeMs, j.TimeOffsetMs, j.Result);
                    break;

                case HitResult.Miss:
                    break;
            }
        }

        private void AddHitError(double timeMs, double offsetMs, HitResult result)
        {
            hitErrors.Add(new TimedHitError(timeMs, offsetMs, result));
            if (hitErrors.Count > 180)
                hitErrors.RemoveAt(0);

            if (errorTickLayer == null)
                return;

            var tick = new Box
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Width = 2.5f,
                Height = 14f,
                Colour = GetJudgementColor(result),
                Alpha = 0.95f
            };

            float norm = (float)Math.Clamp(offsetMs / errorBarRangeMs, -1.0, 1.0);
            tick.RelativePositionAxes = Axes.X;
            tick.X = norm * 0.485f;

            errorTickLayer.Add(tick);
            errorTickPool.Enqueue(new ErrorTickVisual(tick, timeMs));

            while (errorTickPool.Count > MaxVisibleErrorTicks)
            {
                var old = errorTickPool.Dequeue();
                old.Visual.Expire();
            }
        }

        private void SyncFromScoreProcessorFallback()
        {
            SyncScoreProcessorState();
        }

        private void ResetTelemetryForSeek(double newTimeMs)
        {
            lock (pendingLock)
            {
                pendingJudgements.Clear();
            }

            hitTimestampsMs.RemoveAll(t => t > newTimeMs);
            hitErrors.RemoveAll(e => e.TimeMs > newTimeMs);

            while (errorTickPool.Count > 0)
            {
                var tick = errorTickPool.Dequeue();
                tick.Visual.Expire();
            }

            if (newTimeMs <= 500.0)
            {
                countPerfect = 0;
                countGreat = 0;
                countGood = 0;
                countOk = 0;
                countMeh = 0;
                countMiss = 0;
                currentCombo = 0;
                maxCombo = 0;
                currentAccuracy = 1.0;
                livePp = 0;
                displayedPp = 0;
                displayedUr = 0;
                displayedMeanError = 0;
                displayedKps = 0;
                peakKps = 0;
                kpsBarPeakRatio = 0;
            }
        }

        private void PrepareStrainData()
        {
            timedStrains.Clear();

            // 1) Read precomputed TimedDifficultyAttributes from analysis if present
            if (analysis.TimedDifficultyAttributes != null)
            {
                ExtractTimedDifficultyPoints(analysis.TimedDifficultyAttributes, timedStrains);
            }

            // 2) If absent, inspect ruleset DifficultyCalculator for a CalculateTimed method
            if (timedStrains.Count == 0)
            {
                TryLookupCalculateTimedMethod();
            }

            // 3) Build normalized density/strain bars from analysis.DensityBins or timed strains
            if (analysis.DensityBins != null && analysis.DensityBins.Length > 0)
            {
                strainBins = analysis.DensityBins
                    .Select(v => float.IsFinite(v) && v > 0f ? v : 0f)
                    .ToArray();
            }
            else if (timedStrains.Count > 0)
            {
                const int targetBars = 48;
                strainBins = new float[targetBars];
                double totalLen = Math.Max(1.0, analysis.BeatmapLengthMs > 0 ? analysis.BeatmapLengthMs : timedStrains[^1].TimeMs);

                foreach (var pt in timedStrains)
                {
                    int idx = Math.Clamp((int)(pt.TimeMs / totalLen * targetBars), 0, targetBars - 1);
                    strainBins[idx] = Math.Max(strainBins[idx], (float)pt.StarRating);
                }
            }
            else
            {
                strainBins = new float[40];
                double baseVal = Math.Max(0.25, analysis.ModdedStarRating * 0.5);
                for (int i = 0; i < strainBins.Length; i++)
                {
                    float t = i / (float)(strainBins.Length - 1);
                    strainBins[i] = (float)(baseVal * (0.45 + 0.55 * Math.Sin(t * Math.PI)));
                }
            }

            maxStrainBin = Math.Max(0.01f, strainBins.Length > 0 ? strainBins.Max() : 1f);
        }

        private static void ExtractTimedDifficultyPoints(object source, List<TimedStrainPoint> target)
        {
            if (source is not System.Collections.IEnumerable enumerable)
                return;

            foreach (var item in enumerable)
            {
                if (item == null)
                    continue;

                var type = item.GetType();
                var timeProp = type.GetProperty("Time", MemberFlags);
                var attrsProp = type.GetProperty("Attributes", MemberFlags);
                if (timeProp == null || attrsProp == null)
                    continue;

                double timeMs = ConvertToDouble(timeProp.GetValue(item));
                var attrsObj = attrsProp.GetValue(item);
                if (attrsObj is DifficultyAttributes da)
                {
                    target.Add(new TimedStrainPoint(timeMs, da.StarRating));
                }
                else if (attrsObj != null)
                {
                    var srProp = attrsObj.GetType().GetProperty("StarRating", MemberFlags);
                    double sr = srProp != null ? ConvertToDouble(srProp.GetValue(attrsObj)) : 0.0;
                    target.Add(new TimedStrainPoint(timeMs, sr));
                }
            }

            target.Sort((a, b) => a.TimeMs.CompareTo(b.TimeMs));
        }

        private void TryLookupCalculateTimedMethod()
        {
            try
            {
                // Keep exact CalculateTimed reflection lookup pattern for compatibility with osu.Game versions
                var calcType = ruleset.GetType().Assembly
                    .GetTypes()
                    .FirstOrDefault(t => typeof(DifficultyCalculator).IsAssignableFrom(t) && !t.IsAbstract);

                if (calcType == null)
                    return;

                var timedMethod = calcType.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                    .FirstOrDefault(m => string.Equals(m.Name, "CalculateTimed", StringComparison.Ordinal));

                // Method presence verified; actual invocation requires an IWorkingBeatmap instance
                // which is pre-analyzed into BeatmapAnalysisInfo.DensityBins / TimedDifficultyAttributes.
                _ = timedMethod;
            }
            catch
            {
                // Safe fallback when assembly scanning is restricted
            }
        }

        #endregion

        #region Widget Construction

        private void BuildWidgets()
        {
            widgetSlots.Clear();

            if (cfg.ShowDanDifficulty)
            {
                float danW = analysis.IsMania && (cfg.ShowPatternAnalysis || cfg.ShowLnDan || cfg.ShowSunnySr)
                    ? DanManiaWidth
                    : DanWidth;
                danCard = BuildDanWidget(danW);
                AddWidget(danCard, danW, cfg.DanPosition, cfg.DanOffsetX, cfg.DanOffsetY, cfg.DanNormX, cfg.DanNormY, cfg.DanOpacity, cfg.DanScale);
            }

            if (cfg.ShowUrOverlay)
            {
                urCard = BuildUrWidget();
                AddWidget(urCard, UrWidth, cfg.UrPosition, cfg.UrOffsetX, cfg.UrOffsetY, cfg.UrNormX, cfg.UrNormY, cfg.UrOpacity, cfg.UrScale);
            }

            if (cfg.ShowPpCounter)
            {
                ppCard = BuildPpWidget();
                AddWidget(ppCard, PpWidth, cfg.PpPosition, cfg.PpOffsetX, cfg.PpOffsetY, cfg.PpNormX, cfg.PpNormY, cfg.PpOpacity, cfg.PpScale);
            }

            if (cfg.ShowStrainGraph)
            {
                strainCard = BuildStrainWidget();
                AddWidget(strainCard, StrainWidth, cfg.StrainPosition, cfg.StrainOffsetX, cfg.StrainOffsetY, cfg.StrainNormX, cfg.StrainNormY, cfg.StrainOpacity, cfg.StrainScale);
            }

            if (cfg.ShowKpsCounter)
            {
                kpsCard = BuildKpsWidget();
                AddWidget(kpsCard, KpsWidth, cfg.KpsPosition, cfg.KpsOffsetX, cfg.KpsOffsetY, cfg.KpsNormX, cfg.KpsNormY, cfg.KpsOpacity, cfg.KpsScale);
            }

            if (cfg.ShowLiveDan)
            {
                liveDanCard = BuildLiveDanWidget();
                AddWidget(liveDanCard, LiveDanWidth, "CenterLeft", 24f, 0f, cfg.LiveDanNormX, cfg.LiveDanNormY, cfg.LiveDanOpacity, cfg.LiveDanScale);
            }

            if (cfg.ShowKeyOverlayWidget && keyTimeline != null && keyTimeline.KeyCount > 0)
            {
                float koW = Math.Clamp(keyTimeline.KeyCount * 46f + 24f, 152f, 390f);
                keyOverlayCard = BuildKeyOverlayWidget(koW, keyTimeline);
                AddWidget(keyOverlayCard, koW, "CenterRight", -24f, 0f, cfg.KeyOverlayNormX, cfg.KeyOverlayNormY, cfg.KeyOverlayOpacity, cfg.KeyOverlayScale);
            }
        }

        private void AddWidget(
            WidgetCard card,
            float baseWidth,
            string? position,
            double offsetX,
            double offsetY,
            double normX,
            double normY,
            double widgetOpacity,
            double widgetScale = 1.0)
        {
            card.Alpha = Clamp01((float)widgetOpacity);
            Add(card);
            float clampedScale = double.IsFinite(widgetScale) ? (float)Math.Clamp(widgetScale, 0.4, 2.5) : 1f;
            widgetSlots.Add(new WidgetSlot(card, baseWidth, position, (float)offsetX, (float)offsetY, (float)normX, (float)normY, clampedScale));
        }

        private float ResolveWidgetBorderOpacity(double? perWidgetOverride)
        {
            double raw = perWidgetOverride ?? cfg.BorderOpacity;
            return double.IsFinite(raw) ? Clamp01((float)raw) : 0f;
        }

        private WidgetCard CreateCardShell(float width, float borderAlpha)
        {
            float corner = Math.Clamp((float)cfg.CornerRadius, 0f, 36f);
            float bgAlpha = Clamp01((float)cfg.CardBgOpacity);

            return new WidgetCard(width, corner, bgAlpha, Clamp01(borderAlpha), theme);
        }

        // 1) DAN / DIFFICULTY CARD: Mania RC/LN Dan + Degree + Sunny SR + Pattern Analysis (or Standard tier badge)
        private WidgetCard BuildDanWidget(float cardWidth)
        {
            float danBorderAlpha = ResolveWidgetBorderOpacity(cfg.DanBorderOpacity);
            var card = CreateCardShell(cardWidth, danBorderAlpha);

            bool hasCustomDan = !string.IsNullOrWhiteSpace(cfg.CustomDanLabel);
            bool isManiaRich = analysis.IsMania && !hasCustomDan && !string.IsNullOrWhiteSpace(analysis.RcDanLabel);

            double sr = analysis.ModdedStarRating;
            Color4 starColor = GetStarRatingColor(sr);

            var topBadges = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Full,
                Spacing = new Vector2(5f, 4f)
            };

            if (isManiaRich)
            {
                // RC Dan base + difficulty degree pill (e.g. REFORM 10 · MID-HIGH)
                string rcBase = !string.IsNullOrWhiteSpace(analysis.RcDanBase) ? analysis.RcDanBase : analysis.RcDanLabel;
                string rcDeg = ManiaDanIntervals.FormatDegreeShort(analysis.RcDanDegree);
                Color4 rcBadgeCol = GetDanBadgeColor(analysis.RcDanLabel, theme);
                topBadges.Add(CreatePillBadge(rcBase.ToUpperInvariant(), rcBadgeCol, GetReadableTextOn(rcBadgeCol), 11.5f, true));

                if (!string.IsNullOrEmpty(rcDeg))
                {
                    Color4 degCol = GetDegreeBadgeColor(analysis.RcDanDegree);
                    topBadges.Add(CreatePillBadge(
                        rcDeg,
                        WithAlpha(degCol, theme.IsLight ? 0.18f : 0.25f),
                        theme.IsLight ? Darken(degCol, 0.35f) : Brighten(degCol, 0.28f),
                        10f,
                        true,
                        WithAlpha(degCol, 0.55f),
                        danBorderAlpha));
                }

                // LN Dan badge + degree pill (4K/6K/7K LN Dan)
                bool showLn = cfg.ShowLnDan && analysis.ShowLnDan && !string.IsNullOrWhiteSpace(analysis.LnDanLabel);
                if (showLn)
                {
                    string lnBase = !string.IsNullOrWhiteSpace(analysis.LnDanBase) ? analysis.LnDanBase : analysis.LnDanLabel;
                    string lnDeg = ManiaDanIntervals.FormatDegreeShort(analysis.LnDanDegree);
                    string lnDisplay = string.IsNullOrEmpty(lnDeg)
                        ? lnBase.ToUpperInvariant()
                        : $"{lnBase.ToUpperInvariant()} · {lnDeg}";
                    Color4 lnCol = Hex("#06B6D4");
                    topBadges.Add(CreatePillBadge(
                        lnDisplay,
                        WithAlpha(lnCol, theme.IsLight ? 0.18f : 0.28f),
                        theme.IsLight ? Darken(lnCol, 0.40f) : Brighten(lnCol, 0.35f),
                        10.5f,
                        true,
                        WithAlpha(lnCol, 0.65f),
                        danBorderAlpha));
                }

                // ModeTag capsule (4K RC / LN / HB / Mix) + SV / VIBRO flags
                if (!string.IsNullOrWhiteSpace(analysis.ModeTag))
                {
                    Color4 modeCol = GetModeTagColor(analysis.ModeTag);
                    topBadges.Add(CreatePillBadge(
                        $"{analysis.KeyCount}K {analysis.ModeTag}",
                        WithAlpha(modeCol, theme.IsLight ? 0.16f : 0.22f),
                        theme.IsLight ? Darken(modeCol, 0.32f) : Brighten(modeCol, 0.25f),
                        10f,
                        true,
                        WithAlpha(modeCol, 0.45f),
                        danBorderAlpha));
                }

                if (analysis.HasSv)
                {
                    Color4 svCol = Hex("#F59E0B");
                    topBadges.Add(CreatePillBadge("SV", WithAlpha(svCol, 0.22f), theme.IsLight ? Darken(svCol, 0.35f) : Brighten(svCol, 0.25f), 9.5f, true, WithAlpha(svCol, 0.55f), danBorderAlpha));
                }

                if (analysis.IsVibro)
                {
                    Color4 vibCol = Hex("#F43F5E");
                    topBadges.Add(CreatePillBadge("VIBRO", WithAlpha(vibCol, 0.22f), theme.IsLight ? Darken(vibCol, 0.35f) : Brighten(vibCol, 0.25f), 9.5f, true, WithAlpha(vibCol, 0.55f), danBorderAlpha));
                }
            }
            else
            {
                string danText = hasCustomDan
                    ? cfg.CustomDanLabel!.Trim()
                    : (!string.IsNullOrWhiteSpace(analysis.DanLabel) ? analysis.DanLabel.Trim() : "UNRANKED");

                string patternTag = analysis.PatternTag?.Trim() ?? string.Empty;
                Color4 danBadgeColor = GetDanBadgeColor(danText, theme);

                topBadges.Add(CreatePillBadge(danText.ToUpperInvariant(), danBadgeColor, GetReadableTextOn(danBadgeColor), 12f, true, null, danBorderAlpha, cardWidth - 36f));
                topBadges.Add(CreatePillBadge($"★ {sr:0.00}", WithAlpha(starColor, theme.IsLight ? 0.20f : 0.24f), theme.IsLight ? Darken(starColor, 0.35f) : Brighten(starColor, 0.25f), 11.5f, true, WithAlpha(starColor, 0.55f), danBorderAlpha));

                if (!string.IsNullOrEmpty(patternTag))
                {
                    topBadges.Add(CreatePillBadge(
                        patternTag,
                        WithAlpha(theme.AccentSecondary, theme.IsLight ? 0.16f : 0.20f),
                        theme.IsLight ? Darken(theme.AccentSecondary, 0.30f) : Brighten(theme.AccentSecondary, 0.25f),
                        10.5f,
                        false,
                        null,
                        danBorderAlpha));
                }
            }

            // Star ratings + Mods row
            var modRow = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Full,
                Spacing = new Vector2(4f, 4f)
            };

            if (isManiaRich)
            {
                modRow.Add(CreatePillBadge(
                    $"★ {sr:0.00}",
                    WithAlpha(starColor, theme.IsLight ? 0.18f : 0.22f),
                    theme.IsLight ? Darken(starColor, 0.35f) : Brighten(starColor, 0.25f),
                    10.5f,
                    true,
                    WithAlpha(starColor, 0.50f),
                    danBorderAlpha));

                if (cfg.ShowSunnySr && analysis.SunnyStarRating > 0)
                {
                    Color4 ssrCol = GetStarRatingColor(analysis.SunnyStarRating);
                    modRow.Add(CreatePillBadge(
                        $"SSR {analysis.SunnyStarRating:0.00}",
                        WithAlpha(ssrCol, theme.IsLight ? 0.18f : 0.24f),
                        theme.IsLight ? Darken(ssrCol, 0.35f) : Brighten(ssrCol, 0.28f),
                        10.5f,
                        true,
                        WithAlpha(ssrCol, 0.55f),
                        danBorderAlpha));
                }

                if (cfg.ShowSunnySr && cfg.ShowLnDan && analysis.ShowLnDan && analysis.SunnyLnStarRating > 0)
                {
                    Color4 lnSrCol = Hex("#22D3EE");
                    modRow.Add(CreatePillBadge(
                        $"LN★ {analysis.SunnyLnStarRating:0.00}",
                        WithAlpha(lnSrCol, theme.IsLight ? 0.16f : 0.20f),
                        theme.IsLight ? Darken(lnSrCol, 0.38f) : Brighten(lnSrCol, 0.28f),
                        10.5f,
                        true,
                        WithAlpha(lnSrCol, 0.50f),
                        danBorderAlpha));
                }
            }

            var formattedMods = ModDisplayFormatter.FormatOsuMods(mods);

            if (formattedMods.Length == 0)
            {
                modRow.Add(CreatePillBadge("NM", WithAlpha(theme.TextMuted, 0.16f), theme.TextMuted, 10f, true, null, danBorderAlpha));
            }
            else
            {
                foreach (var modText in formattedMods)
                {
                    string baseAcr = modText.Split('(')[0].ToUpperInvariant();
                    Color4 mc = GetModColor(baseAcr);
                    modRow.Add(CreatePillBadge(
                        modText,
                        WithAlpha(mc, theme.IsLight ? 0.18f : 0.24f),
                        theme.IsLight ? Darken(mc, 0.32f) : Brighten(mc, 0.28f),
                        10f,
                        true,
                        WithAlpha(mc, 0.45f),
                        danBorderAlpha));
                }
            }

            card.Body.Add(topBadges);
            card.Body.Add(modRow);

            // Mania 5-tier intra-dan degree progress strip (low -> mid/low -> mid -> mid/high -> high)
            if (isManiaRich && !string.IsNullOrEmpty(analysis.RcDanDegree))
            {
                card.Body.Add(BuildDanDegreeProgressBar(analysis.RcDanProgress, GetDanBadgeColor(analysis.RcDanLabel, theme)));
            }

            // Mania Pattern Analysis section (键型分析: Category + Top 3 clusters with BPM & share bars)
            if (analysis.IsMania && cfg.ShowPatternAnalysis && analysis.TopPatterns.Count > 0)
            {
                card.Body.Add(BuildManiaPatternSection(danBorderAlpha));
            }

            string bpmText = $"{analysis.ModdedBpm:0.#} BPM";
            string statsLeft = analysis.IsMania
                ? $"OD {analysis.Od:0.#}  LN {analysis.LnRatio * 100.0:0}%  {analysis.AverageNps:0.0} NPS"
                : $"AR {analysis.Ar:0.#}  CS {analysis.Cs:0.#}  OD {analysis.Od:0.#}  HP {analysis.Hp:0.#}";

            danMetaRightText = new SpriteText
            {
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
                Text = bpmText,
                Font = TabularFont(11f, true),
                Colour = theme.TextPrimary
            };

            card.Body.Add(new Container
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Margin = new MarginPadding { Top = 2f },
                Children = new Drawable[]
                {
                    new SpriteText
                    {
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        Text = statsLeft,
                        Font = TabularFont(10.5f, false),
                        Colour = theme.TextMuted
                    },
                    danMetaRightText
                }
            });

            return card;
        }

        private Drawable BuildDanDegreeProgressBar(double progress, Color4 accentColor)
        {
            const int segments = 5;
            int activeIdx = Math.Clamp((int)Math.Floor(progress * segments), 0, segments - 1);

            var grid = new GridContainer
            {
                RelativeSizeAxes = Axes.X,
                Height = 4f,
                Margin = new MarginPadding { Top = 1f, Bottom = 1f },
                ColumnDimensions = Enumerable.Range(0, segments).Select(_ => new Dimension(GridSizeMode.Distributed)).ToArray(),
                RowDimensions = [new Dimension(GridSizeMode.Absolute, 4f)]
            };

            var cells = new Drawable[segments];
            for (int i = 0; i < segments; i++)
            {
                bool filled = i <= activeIdx;
                cells[i] = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Padding = new MarginPadding { Horizontal = 1.5f },
                    Child = new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Masking = true,
                        CornerRadius = Math.Clamp((float)cfg.CornerRadius * 0.25f, 0f, 2f),
                        Child = new Box
                        {
                            RelativeSizeAxes = Axes.Both,
                            Colour = filled
                                ? (i == activeIdx ? accentColor : WithAlpha(accentColor, 0.72f))
                                : WithAlpha(theme.TextMuted, 0.22f)
                        }
                    }
                };
            }
            grid.Content = new[] { cells };
            return grid;
        }

        private Drawable BuildManiaPatternSection(float borderAlpha)
        {
            var container = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Vertical,
                Spacing = new Vector2(0f, 3f),
                Margin = new MarginPadding { Top = 2f }
            };

            // Subtle separator (strictly respects per-widget border opacity; omitted at 0%)
            if (borderAlpha > 0.005f)
            {
                container.Add(new Box
                {
                    RelativeSizeAxes = Axes.X,
                    Height = 1f,
                    Colour = WithAlpha(theme.Border, 0.35f * borderAlpha),
                    Margin = new MarginPadding { Bottom = 2f }
                });
            }

            string cat = string.IsNullOrWhiteSpace(analysis.PatternCategory) ? "Pattern" : analysis.PatternCategory;
            container.Add(new Container
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Children = new Drawable[]
                {
                    new SpriteText
                    {
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        Text = "PATTERNS",
                        Font = UiFont(9.5f, true),
                        Colour = theme.TextMuted
                    },
                    new SpriteText
                    {
                        Anchor = Anchor.CentreRight,
                        Origin = Anchor.CentreRight,
                        Text = cat,
                        Font = UiFont(10.5f, true),
                        Colour = theme.Accent
                    }
                }
            });

            foreach (var cluster in analysis.TopPatterns.Take(3))
            {
                Color4 pCol = GetPatternColor(cluster.Pattern);
                string bpmLabel = cluster.EffectiveBpm > 0
                    ? (cluster.Mixed ? $"~{cluster.EffectiveBpm} BPM" : $"{cluster.EffectiveBpm} BPM")
                    : "LN";
                string title = cluster.Mixed ? $"{cluster.DisplayName} (Tech)" : cluster.DisplayName;
                float ratio = (float)Math.Clamp(cluster.SharePercent / 100.0, 0.05, 1.0);

                var row = new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Vertical,
                    Spacing = new Vector2(0f, 2f),
                    Children = new Drawable[]
                    {
                        new Container
                        {
                            RelativeSizeAxes = Axes.X,
                            AutoSizeAxes = Axes.Y,
                            Children = new Drawable[]
                            {
                                new SpriteText
                                {
                                    Anchor = Anchor.CentreLeft,
                                    Origin = Anchor.CentreLeft,
                                    Text = title,
                                    Font = UiFont(10f, false),
                                    Colour = theme.TextPrimary
                                },
                                new SpriteText
                                {
                                    Anchor = Anchor.CentreRight,
                                    Origin = Anchor.CentreRight,
                                    Text = $"{bpmLabel}  {cluster.SharePercent:0}%",
                                    Font = TabularFont(9.5f, true),
                                    Colour = theme.IsLight ? Darken(pCol, 0.25f) : Brighten(pCol, 0.20f)
                                }
                            }
                        },
                        new Container
                        {
                            RelativeSizeAxes = Axes.X,
                            Height = 3.5f,
                            Masking = true,
                            CornerRadius = Math.Clamp((float)cfg.CornerRadius * 0.25f, 0f, 1.75f),
                            Children = new Drawable[]
                            {
                                new Box
                                {
                                    RelativeSizeAxes = Axes.Both,
                                    Colour = WithAlpha(theme.CardBgAlt, 0.80f)
                                },
                                new Box
                                {
                                    RelativeSizeAxes = Axes.Both,
                                    Width = ratio,
                                    Colour = pCol
                                }
                            }
                        }
                    }
                };

                container.Add(row);
            }

            return container;
        }

        // 2) UR OVERLAY: rounded pill error bar + alpha-faded ticks + mean needle
        private WidgetCard BuildUrWidget()
        {
            float urBorderAlpha = ResolveWidgetBorderOpacity(cfg.UrBorderOpacity);
            var card = CreateCardShell(UrWidth, urBorderAlpha);

            urValueText = new SpriteText
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                Text = "0.00 UR",
                Font = TabularFont(18f, true),
                Colour = theme.TextPrimary
            };

            urMeanText = new SpriteText
            {
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
                Text = "0.0 ms",
                Font = TabularFont(12f, true),
                Colour = theme.Accent
            };

            urStdText = new SpriteText
            {
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
                Text = "σ 0.0ms",
                Font = TabularFont(10f, false),
                Colour = theme.TextMuted
            };

            var header = new Container
            {
                RelativeSizeAxes = Axes.X,
                Height = 24f,
                Children = new Drawable[]
                {
                    urValueText,
                    new FillFlowContainer
                    {
                        Anchor = Anchor.CentreRight,
                        Origin = Anchor.CentreRight,
                        AutoSizeAxes = Axes.Both,
                        Direction = FillDirection.Horizontal,
                        Spacing = new Vector2(8f, 0f),
                        Children = new Drawable[] { urMeanText, urStdText }
                    }
                }
            };

            card.Body.Add(header);

            if (cfg.ShowHitErrorBar)
            {
                float ratio300 = Math.Clamp(window300Ms / errorBarRangeMs, 0.05f, 1f);
                float ratio100 = Math.Clamp(window100Ms / errorBarRangeMs, 0.05f, 1f);

                errorTickLayer = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Masking = true
                };

                meanNeedleBox = new Box
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Width = 3f,
                    Height = 20f,
                    Colour = theme.MeanNeedleColor
                };

                meanNeedleContainer = new Container
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    RelativePositionAxes = Axes.X,
                    Width = 10f,
                    Height = 24f,
                    Child = new CircularContainer
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        Width = 3.5f,
                        Height = 20f,
                        Masking = true,
                        Child = meanNeedleBox
                    }
                };

                float pillBarRadius = Math.Clamp((float)cfg.CornerRadius * 0.45f, 0f, 6f);
                bool pillBarBorder = urBorderAlpha > 0.005f;
                var pillBarBorderCol = pillBarBorder
                    ? WithAlpha(theme.Border, Math.Clamp(urBorderAlpha * 0.7f, 0.0f, 0.6f))
                    : Color4.Transparent;
                bool pillBarNativeBorder = pillBarBorder && pillBarRadius > 0.5f;
                var pillBarTrackChildren = new List<Drawable>
                {
                    // Outer 50 window track
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = WithAlpha(theme.Colour50, theme.IsLight ? 0.35f : 0.28f)
                    },
                    // Middle 100 window
                    new Box
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        RelativeSizeAxes = Axes.Both,
                        Width = ratio100,
                        Colour = WithAlpha(theme.Colour100, theme.IsLight ? 0.42f : 0.34f)
                    },
                    // Inner 300 window
                    new Box
                    {
                        Anchor = Anchor.Centre,
                        Origin = Anchor.Centre,
                        RelativeSizeAxes = Axes.Both,
                        Width = ratio300,
                        Colour = WithAlpha(theme.Colour300, theme.IsLight ? 0.48f : 0.40f)
                    },
                    // Subtle dark pill veil for crisp tick contrast
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = WithAlpha(theme.ErrorBarTrack, 0.45f)
                    }
                };
                if (pillBarBorder && !pillBarNativeBorder)
                    pillBarTrackChildren.Add(new SquareBorderOverlay(1.5f, pillBarBorderCol));

                var pillBar = new Container
                {
                    RelativeSizeAxes = Axes.X,
                    Height = 22f,
                    Margin = new MarginPadding { Top = 2f },
                    Children = new Drawable[]
                    {
                        new Container
                        {
                            RelativeSizeAxes = Axes.X,
                            Height = 12f,
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                            Masking = true,
                            CornerRadius = pillBarRadius,
                            BorderThickness = pillBarNativeBorder ? 1f : 0f,
                            BorderColour = pillBarNativeBorder ? pillBarBorderCol : Color4.Transparent,
                            Children = pillBarTrackChildren
                        },
                        // Center 0ms hairline
                        new Box
                        {
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                            Width = 1.5f,
                            Height = 16f,
                            Colour = WithAlpha(theme.TextPrimary, 0.65f)
                        },
                        errorTickLayer,
                        meanNeedleContainer
                    }
                };

                card.Body.Add(pillBar);

                card.Body.Add(new Container
                {
                    RelativeSizeAxes = Axes.X,
                    Height = 12f,
                    Children = new Drawable[]
                    {
                        new SpriteText
                        {
                            Anchor = Anchor.CentreLeft,
                            Origin = Anchor.CentreLeft,
                            Text = $"-{errorBarRangeMs:0}ms EARLY",
                            Font = UiFont(8.5f, false),
                            Colour = theme.TextMuted
                        },
                        new SpriteText
                        {
                            Anchor = Anchor.CentreRight,
                            Origin = Anchor.CentreRight,
                            Text = $"LATE +{errorBarRangeMs:0}ms",
                            Font = UiFont(8.5f, false),
                            Colour = theme.TextMuted
                        }
                    }
                });
            }

            return card;
        }

        // 3) PP COUNTER: live PP + accuracy + individually color-coded judgement buckets with colored dots
        private WidgetCard BuildPpWidget()
        {
            float ppBorderAlpha = ResolveWidgetBorderOpacity(cfg.PpBorderOpacity);
            var card = CreateCardShell(PpWidth, ppBorderAlpha);

            ppValueText = new SpriteText
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                Text = "0 pp",
                Font = TabularFont(24f, true),
                Colour = theme.TextPrimary
            };

            ppAccText = new SpriteText
            {
                Anchor = Anchor.TopRight,
                Origin = Anchor.TopRight,
                Text = "100.00%",
                Font = TabularFont(14f, true),
                Colour = theme.Accent
            };

            ppComboText = new SpriteText
            {
                Anchor = Anchor.BottomRight,
                Origin = Anchor.BottomRight,
                Text = "0x",
                Font = TabularFont(11f, false),
                Colour = theme.TextMuted
            };

            var topRow = new Container
            {
                RelativeSizeAxes = Axes.X,
                Height = 32f,
                Children = new Drawable[]
                {
                    ppValueText,
                    new Container
                    {
                        Anchor = Anchor.CentreRight,
                        Origin = Anchor.CentreRight,
                        AutoSizeAxes = Axes.X,
                        RelativeSizeAxes = Axes.Y,
                        Children = new Drawable[] { ppAccText, ppComboText }
                    }
                }
            };

            card.Body.Add(topRow);

            var subRow = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(6f, 0f)
            };

            double maxSs = analysis.MaxSsPp;
            ppMaxText = new SpriteText
            {
                Text = maxSs > 0 ? $"SS {maxSs:0} pp" : "SS -- pp",
                Font = TabularFont(10f, false),
                Colour = theme.TextMuted
            };
            subRow.Add(ppMaxText);

            if (!string.IsNullOrEmpty(comparisonLabel))
            {
                subRow.Add(CreatePillBadge(
                    comparisonLabel,
                    WithAlpha(theme.AccentSecondary, 0.20f),
                    theme.IsLight ? Darken(theme.AccentSecondary, 0.25f) : Brighten(theme.AccentSecondary, 0.22f),
                    9.5f,
                    true,
                    null,
                    ppBorderAlpha,
                    PpWidth - 96f));
            }

            card.Body.Add(subRow);

            if (cfg.ShowHitCounts)
            {
                if (ppBorderAlpha > 0.005f)
                {
                    var divider = new Box
                    {
                        RelativeSizeAxes = Axes.X,
                        Height = 1f,
                        Margin = new MarginPadding { Vertical = 2f },
                        Colour = WithAlpha(theme.Border, Math.Clamp(ppBorderAlpha * 0.65f, 0f, 0.45f))
                    };
                    card.Body.Add(divider);
                }

                // Individually color-coded judgement buckets + colored dots:
                // MAX gold/white, 300 cyan, 200 lavender, 100 emerald, 50 amber, Miss coral
                var row1 = new GridContainer
                {
                    RelativeSizeAxes = Axes.X,
                    Height = 20f,
                    ColumnDimensions = new[]
                    {
                        new Dimension(GridSizeMode.Relative, 1f / 3f),
                        new Dimension(GridSizeMode.Relative, 1f / 3f),
                        new Dimension(GridSizeMode.Relative, 1f / 3f)
                    },
                    Content = new[]
                    {
                        new Drawable[]
                        {
                            CreateJudgementBucket("MAX", theme.ColourMax, out bucketMaxText),
                            CreateJudgementBucket("300", theme.Colour300, out bucket300Text),
                            CreateJudgementBucket("200", theme.Colour200, out bucket200Text)
                        }
                    }
                };

                var row2 = new GridContainer
                {
                    RelativeSizeAxes = Axes.X,
                    Height = 20f,
                    ColumnDimensions = new[]
                    {
                        new Dimension(GridSizeMode.Relative, 1f / 3f),
                        new Dimension(GridSizeMode.Relative, 1f / 3f),
                        new Dimension(GridSizeMode.Relative, 1f / 3f)
                    },
                    Content = new[]
                    {
                        new Drawable[]
                        {
                            CreateJudgementBucket("100", theme.Colour100, out bucket100Text),
                            CreateJudgementBucket("50", theme.Colour50, out bucket50Text),
                            CreateJudgementBucket("MISS", theme.ColourMiss, out bucketMissText)
                        }
                    }
                };

                card.Body.Add(row1);
                card.Body.Add(row2);
            }

            return card;
        }

        private Drawable CreateJudgementBucket(string label, Color4 color, out SpriteText valueText)
        {
            valueText = new SpriteText
            {
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
                Text = "0",
                Font = TabularFont(12f, true),
                Colour = color
            };

            return new Container
            {
                RelativeSizeAxes = Axes.Both,
                Padding = new MarginPadding { Horizontal = 4f },
                Children = new Drawable[]
                {
                    new FillFlowContainer
                    {
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        AutoSizeAxes = Axes.Both,
                        Direction = FillDirection.Horizontal,
                        Spacing = new Vector2(4f, 0f),
                        Children = new Drawable[]
                        {
                            new Circle
                            {
                                Anchor = Anchor.CentreLeft,
                                Origin = Anchor.CentreLeft,
                                Size = new Vector2(7f),
                                Colour = color
                            },
                            new SpriteText
                            {
                                Anchor = Anchor.CentreLeft,
                                Origin = Anchor.CentreLeft,
                                Text = label,
                                Font = UiFont(9.5f, true),
                                Colour = theme.TextMuted
                            }
                        }
                    },
                    valueText
                }
            };
        }

        // 4) STRAIN / DENSITY GRAPH: glowing played bars vs dimmed unplayed bars + playhead
        private WidgetCard BuildStrainWidget()
        {
            float strainBorderAlpha = ResolveWidgetBorderOpacity(cfg.StrainBorderOpacity);
            var card = CreateCardShell(StrainWidth, strainBorderAlpha);

            strainCurrentText = new SpriteText
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                Text = $"STRAIN  {analysis.AverageNps:0.0} / {analysis.PeakNps:0.0} NPS",
                Font = TabularFont(10.5f, true),
                Colour = theme.TextPrimary
            };

            strainTimeText = new SpriteText
            {
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
                Text = "0:00",
                Font = TabularFont(10.5f, false),
                Colour = theme.TextMuted
            };

            card.Body.Add(new Container
            {
                RelativeSizeAxes = Axes.X,
                Height = 16f,
                Children = new Drawable[] { strainCurrentText, strainTimeText }
            });

            var barsContainer = new Container
            {
                RelativeSizeAxes = Axes.X,
                Height = 52f,
                Masking = true,
                CornerRadius = Math.Clamp((float)cfg.CornerRadius * 0.45f, 0f, 6f),
                Child = new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = WithAlpha(theme.CardBgAlt, 0.55f * Clamp01((float)cfg.CardBgOpacity))
                }
            };

            strainBarVisuals.Clear();
            int count = Math.Max(1, strainBins.Length);
            float relBarSlot = 1f / count;

            for (int i = 0; i < count; i++)
            {
                float normVal = Math.Clamp(strainBins[i] / maxStrainBin, 0.08f, 1f);
                float t = count > 1 ? i / (float)(count - 1) : 0f;

                var barBox = new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = theme.BarUnplayed
                };

                var barWrapper = new Container
                {
                    Anchor = Anchor.BottomLeft,
                    Origin = Anchor.BottomLeft,
                    RelativePositionAxes = Axes.X,
                    RelativeSizeAxes = Axes.Both,
                    X = i * relBarSlot,
                    Width = relBarSlot,
                    Height = normVal,
                    Padding = new MarginPadding { Horizontal = 0.75f, Top = 1f },
                    Child = new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Masking = true,
                        CornerRadius = 1.5f,
                        Child = barBox
                    }
                };

                barsContainer.Add(barWrapper);
                strainBarVisuals.Add(new StrainBarVisual(barWrapper, barBox, t));
            }

            strainPlayheadLine = new Box
            {
                Anchor = Anchor.Centre,
                Origin = Anchor.Centre,
                Width = 2f,
                RelativeSizeAxes = Axes.Y,
                Colour = theme.PlayheadColor
            };

            strainPlayheadCap = new Circle
            {
                Anchor = Anchor.TopCentre,
                Origin = Anchor.Centre,
                Size = new Vector2(6f),
                Colour = theme.PlayheadColor
            };

            strainPlayhead = new Container
            {
                Anchor = Anchor.TopLeft,
                Origin = Anchor.TopCentre,
                RelativePositionAxes = Axes.X,
                RelativeSizeAxes = Axes.Y,
                Width = 6f,
                X = 0f,
                Children = new Drawable[] { strainPlayheadLine, strainPlayheadCap }
            };

            barsContainer.Add(strainPlayhead);
            card.Body.Add(barsContainer);

            return card;
        }

        // 5) KPS COUNTER: bold tabular readout + live horizontal activity bar
        private WidgetCard BuildKpsWidget()
        {
            float kpsBorderAlpha = ResolveWidgetBorderOpacity(cfg.KpsBorderOpacity);
            var card = CreateCardShell(KpsWidth, kpsBorderAlpha);

            kpsValueText = new SpriteText
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                Text = "0.0",
                Font = TabularFont(22f, true),
                Colour = theme.TextPrimary
            };

            var kpsLabel = new SpriteText
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                Text = "KPS",
                Font = UiFont(10f, true),
                Colour = theme.Accent,
                Margin = new MarginPadding { Top = 5f }
            };

            kpsPeakText = new SpriteText
            {
                Anchor = Anchor.TopRight,
                Origin = Anchor.TopRight,
                Text = "PK 0.0",
                Font = TabularFont(9.5f, true),
                Colour = theme.TextMuted
            };

            kpsHitsText = new SpriteText
            {
                Anchor = Anchor.BottomRight,
                Origin = Anchor.BottomRight,
                Text = "0 HITS",
                Font = TabularFont(9f, false),
                Colour = theme.TextMuted
            };

            card.Body.Add(new Container
            {
                RelativeSizeAxes = Axes.X,
                Height = 28f,
                Children = new Drawable[]
                {
                    new FillFlowContainer
                    {
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        AutoSizeAxes = Axes.Both,
                        Direction = FillDirection.Horizontal,
                        Spacing = new Vector2(5f, 0f),
                        Children = new Drawable[] { kpsValueText, kpsLabel }
                    },
                    new Container
                    {
                        Anchor = Anchor.CentreRight,
                        Origin = Anchor.CentreRight,
                        AutoSizeAxes = Axes.X,
                        RelativeSizeAxes = Axes.Y,
                        Children = new Drawable[] { kpsPeakText, kpsHitsText }
                    }
                }
            });

            kpsBarFill = new Box
            {
                RelativeSizeAxes = Axes.Both,
                Width = 0f,
                Colour = theme.Accent
            };

            kpsPeakMarker = new Box
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.Centre,
                RelativePositionAxes = Axes.X,
                RelativeSizeAxes = Axes.Y,
                Width = 2f,
                X = 0f,
                Colour = WithAlpha(theme.TextPrimary, 0.85f)
            };

            var barTrack = new Container
            {
                RelativeSizeAxes = Axes.X,
                Height = 8f,
                Masking = true,
                CornerRadius = Math.Clamp((float)cfg.CornerRadius * 0.35f, 0f, 4f),
                Margin = new MarginPadding { Top = 2f },
                Children = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = WithAlpha(theme.CardBgAlt, Math.Max(0.28f, 0.85f * Clamp01((float)cfg.CardBgOpacity)))
                    },
                    kpsBarFill,
                    kpsPeakMarker
                }
            };

            card.Body.Add(barTrack);
            return card;
        }

        // 6) LIVE DAN WIDGET: real-time windowed RC/LN Dan + degree + live/peak SR + sparkline
        private WidgetCard BuildLiveDanWidget()
        {
            float liveDanBorderAlpha = ResolveWidgetBorderOpacity(cfg.LiveDanBorderOpacity);
            var card = CreateCardShell(LiveDanWidth, liveDanBorderAlpha);
            double winSec = Math.Clamp(cfg.LiveDanWindowSeconds, 2.0, 12.0);

            card.Body.Add(new Container
            {
                RelativeSizeAxes = Axes.X,
                Height = 16f,
                Children = new Drawable[]
                {
                    new SpriteText
                    {
                        Anchor = Anchor.CentreLeft,
                        Origin = Anchor.CentreLeft,
                        Text = "LIVE DAN",
                        Font = UiFont(10f, true),
                        Colour = theme.Accent
                    },
                    new SpriteText
                    {
                        Anchor = Anchor.CentreRight,
                        Origin = Anchor.CentreRight,
                        Text = $"{winSec:0.#}s WIN",
                        Font = TabularFont(9.5f, true),
                        Colour = theme.TextMuted
                    }
                }
            });

            liveDanRcBadgeBg = new Box
            {
                RelativeSizeAxes = Axes.Both,
                Colour = theme.Accent
            };
            liveDanRcBadgeText = new SpriteText
            {
                Text = analysis.IsMania ? "INTRO" : "LIVE SR",
                Font = UiFont(12f, true),
                Colour = Color4.White,
                Margin = new MarginPadding { Horizontal = 8f, Vertical = 3f }
            };

            liveDanRcDegBg = new Box
            {
                RelativeSizeAxes = Axes.Both,
                Colour = WithAlpha(theme.TextMuted, 0.25f)
            };
            liveDanRcDegText = new SpriteText
            {
                Text = "MID",
                Font = UiFont(9.5f, true),
                Colour = theme.TextPrimary,
                Margin = new MarginPadding { Horizontal = 6f, Vertical = 3f }
            };
            float liveDanBadgeRadius = Math.Clamp((float)cfg.CornerRadius * 0.5f, 0f, 9f);
            liveDanRcDegPill = new Container
            {
                AutoSizeAxes = Axes.Both,
                Masking = true,
                CornerRadius = liveDanBadgeRadius,
                Alpha = 0f,
                Children = new Drawable[] { liveDanRcDegBg, liveDanRcDegText }
            };

            liveDanLnText = new SpriteText
            {
                Text = "LN",
                Font = UiFont(9.5f, true),
                Colour = Hex("#22D3EE"),
                Margin = new MarginPadding { Horizontal = 6f, Vertical = 3f }
            };
            bool liveDanLnHasBorder = liveDanBorderAlpha > 0.005f;
            var liveDanLnBorderCol = liveDanLnHasBorder
                ? WithAlpha(Hex("#06B6D4"), 0.65f * liveDanBorderAlpha)
                : Color4.Transparent;
            bool liveDanLnNativeBorder = liveDanLnHasBorder && liveDanBadgeRadius > 0.5f;
            var liveDanLnChildren = new List<Drawable>
            {
                new Box { RelativeSizeAxes = Axes.Both, Colour = WithAlpha(Hex("#06B6D4"), 0.22f) },
                liveDanLnText
            };
            if (liveDanLnHasBorder && !liveDanLnNativeBorder)
                liveDanLnChildren.Add(new SquareBorderOverlay(1.5f, liveDanLnBorderCol));

            liveDanLnPill = new Container
            {
                AutoSizeAxes = Axes.Both,
                Masking = true,
                CornerRadius = liveDanBadgeRadius,
                BorderThickness = liveDanLnNativeBorder ? 1f : 0f,
                BorderColour = liveDanLnNativeBorder ? liveDanLnBorderCol : Color4.Transparent,
                Alpha = 0f,
                Children = liveDanLnChildren
            };

            card.Body.Add(new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Full,
                Spacing = new Vector2(4f, 4f),
                Children = new Drawable[]
                {
                    new Container
                    {
                        AutoSizeAxes = Axes.Both,
                        Masking = true,
                        CornerRadius = liveDanBadgeRadius,
                        Children = new Drawable[] { liveDanRcBadgeBg, liveDanRcBadgeText }
                    },
                    liveDanRcDegPill,
                    liveDanLnPill
                }
            });

            liveDanSrText = new SpriteText
            {
                Anchor = Anchor.CentreLeft,
                Origin = Anchor.CentreLeft,
                Text = "LIVE 0.00★",
                Font = TabularFont(11.5f, true),
                Colour = theme.TextPrimary
            };

            double peakInit = analysis.LiveDanTimeline != null && analysis.LiveDanTimeline.PeakRcSr > 0
                ? analysis.LiveDanTimeline.PeakRcSr
                : analysis.ModdedStarRating;
            liveDanPeakText = new SpriteText
            {
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
                Text = $"PEAK {peakInit:0.00}★",
                Font = TabularFont(10f, false),
                Colour = theme.TextMuted
            };

            card.Body.Add(new Container
            {
                RelativeSizeAxes = Axes.X,
                Height = 16f,
                Children = new Drawable[] { liveDanSrText, liveDanPeakText }
            });

            // 5-segment degree progress strip
            const int segs = 5;
            liveDanProgressSegs = new Box[segs];
            var segGrid = new GridContainer
            {
                RelativeSizeAxes = Axes.X,
                Height = 4f,
                ColumnDimensions = Enumerable.Range(0, segs).Select(_ => new Dimension(GridSizeMode.Distributed)).ToArray(),
                RowDimensions = [new Dimension(GridSizeMode.Absolute, 4f)]
            };
            var segCells = new Drawable[segs];
            for (int i = 0; i < segs; i++)
            {
                var box = new Box { RelativeSizeAxes = Axes.Both, Colour = WithAlpha(theme.TextMuted, 0.22f) };
                liveDanProgressSegs[i] = box;
                segCells[i] = new Container
                {
                    RelativeSizeAxes = Axes.Both,
                    Padding = new MarginPadding { Horizontal = 1.5f },
                    Child = new Container
                    {
                        RelativeSizeAxes = Axes.Both,
                        Masking = true,
                        CornerRadius = Math.Clamp((float)cfg.CornerRadius * 0.25f, 0f, 2f),
                        Child = box
                    }
                };
            }
            segGrid.Content = new[] { segCells };
            card.Body.Add(segGrid);

            // Live sparkline across the full beatmap
            liveDanSparkBars.Clear();
            var sparkHolder = new Container
            {
                RelativeSizeAxes = Axes.X,
                Height = 32f,
                Masking = true,
                CornerRadius = Math.Clamp((float)cfg.CornerRadius * 0.35f, 0f, 6f),
                Child = new Box { RelativeSizeAxes = Axes.Both, Colour = WithAlpha(theme.CardBgAlt, 0.55f * Clamp01((float)cfg.CardBgOpacity)) }
            };

            const int sparkBuckets = 48;
            float[] sparkVals = new float[sparkBuckets];
            var timeline = analysis.LiveDanTimeline;
            if (timeline != null && timeline.Samples.Count > 0)
            {
                liveDanSparkPeakSr = Math.Max(0.5, timeline.PeakRcSr);
                for (int i = 0; i < sparkBuckets; i++)
                {
                    int idx = Math.Clamp((int)((i / (double)sparkBuckets) * timeline.Samples.Count), 0, timeline.Samples.Count - 1);
                    sparkVals[i] = (float)Math.Clamp(timeline.Samples[idx].LiveRcSr / liveDanSparkPeakSr, 0.08, 1.0);
                }
            }
            else if (timedStrains.Count > 0)
            {
                liveDanSparkPeakSr = Math.Max(0.5, timedStrains.Max(p => p.StarRating));
                for (int i = 0; i < sparkBuckets; i++)
                {
                    int idx = Math.Clamp((int)((i / (double)sparkBuckets) * timedStrains.Count), 0, timedStrains.Count - 1);
                    sparkVals[i] = (float)Math.Clamp(timedStrains[idx].StarRating / liveDanSparkPeakSr, 0.08, 1.0);
                }
            }
            else
            {
                liveDanSparkPeakSr = Math.Max(0.5, analysis.ModdedStarRating);
                for (int i = 0; i < sparkBuckets; i++)
                {
                    int idx = Math.Clamp((int)((i / (double)sparkBuckets) * Math.Max(1, strainBins.Length)), 0, Math.Max(0, strainBins.Length - 1));
                    sparkVals[i] = strainBins.Length > 0 ? Math.Clamp(strainBins[idx] / maxStrainBin, 0.08f, 1f) : 0.35f;
                }
            }

            float slotW = 1f / sparkBuckets;
            for (int i = 0; i < sparkBuckets; i++)
            {
                var bar = new Box
                {
                    Anchor = Anchor.BottomLeft,
                    Origin = Anchor.BottomLeft,
                    RelativePositionAxes = Axes.X,
                    RelativeSizeAxes = Axes.Both,
                    X = i * slotW,
                    Width = slotW * 0.88f,
                    Height = sparkVals[i],
                    Colour = theme.BarUnplayed,
                    Alpha = 0.55f
                };
                liveDanSparkBars.Add(bar);
                sparkHolder.Add(bar);
            }

            liveDanPlayhead = new Box
            {
                Anchor = Anchor.TopLeft,
                Origin = Anchor.TopCentre,
                RelativePositionAxes = Axes.X,
                RelativeSizeAxes = Axes.Y,
                Width = 2f,
                X = 0f,
                Colour = theme.PlayheadColor
            };
            sparkHolder.Add(liveDanPlayhead);
            card.Body.Add(sparkHolder);

            return card;
        }

        // 7) USER KEY OVERLAY WIDGET: customizable key labels + trails + per-key counts + KPS footer
        private WidgetCard BuildKeyOverlayWidget(float cardWidth, ReplayKeyTimeline timeline)
        {
            keyOverlayBorderAlpha = ResolveWidgetBorderOpacity(cfg.KeyOverlayBorderOpacity);
            var card = CreateCardShell(cardWidth, keyOverlayBorderAlpha);
            int keyCount = timeline.KeyCount;
            string[] labels = ReplayKeyTimeline.ParseUserKeyLabels(cfg.KeyOverlayKeys, keyCount);
            keyCaps = new KeyCapVisual[keyCount];

            var lanesGrid = new GridContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                ColumnDimensions = Enumerable.Range(0, keyCount).Select(_ => new Dimension(GridSizeMode.Distributed)).ToArray(),
                RowDimensions = [new Dimension(GridSizeMode.AutoSize)]
            };

            var laneDrawables = new Drawable[keyCount];
            for (int k = 0; k < keyCount; k++)
            {
                var laneStack = new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Vertical,
                    Spacing = new Vector2(0f, 3f),
                    Padding = new MarginPadding { Horizontal = 2f }
                };

                Box[]? trailPool = null;
                if (cfg.KeyOverlayShowTrails)
                {
                    trailPool = new Box[MaxTrailsPerLane];
                    var trailBox = new Container
                    {
                        RelativeSizeAxes = Axes.X,
                        Height = KeyTrailHeight,
                        Masking = true,
                        CornerRadius = Math.Clamp((float)cfg.CornerRadius * 0.35f, 0f, 6f),
                        Child = new Box { RelativeSizeAxes = Axes.Both, Colour = WithAlpha(theme.CardBgAlt, 0.40f * Clamp01((float)cfg.CardBgOpacity)) }
                    };
                    for (int t = 0; t < MaxTrailsPerLane; t++)
                    {
                        var bar = new Box
                        {
                            Anchor = Anchor.BottomCentre,
                            Origin = Anchor.BottomCentre,
                            RelativePositionAxes = Axes.Y,
                            RelativeSizeAxes = Axes.Both,
                            Width = 0.72f,
                            Height = 0f,
                            Colour = theme.Accent,
                            Alpha = 0f
                        };
                        trailPool[t] = bar;
                        trailBox.Add(bar);
                    }
                    laneStack.Add(trailBox);
                }

                float capRadius = Math.Clamp((float)cfg.CornerRadius * 0.5f, 0f, 12f);
                bool capHasBorder = keyOverlayBorderAlpha > 0.005f;
                bool capUseNativeBorder = capHasBorder && capRadius > 0.5f;
                float initCapBgAlpha = Clamp01((float)cfg.CardBgOpacity * 1.15f);
                float effectiveInitCapBgAlpha = initCapBgAlpha > 0.005f ? initCapBgAlpha : (capUseNativeBorder ? 0.0005f : 0f);
                var capBg = new Box { RelativeSizeAxes = Axes.Both, Colour = WithAlpha(theme.CardBgAlt, effectiveInitCapBgAlpha) };
                var capLabel = new SpriteText
                {
                    Anchor = Anchor.Centre,
                    Origin = Anchor.Centre,
                    Y = -5f,
                    Text = labels[k],
                    Font = UiFont(keyCount >= 7 ? 10.5f : 12.5f, true),
                    Colour = theme.TextPrimary
                };
                var capCount = new SpriteText
                {
                    Anchor = Anchor.BottomCentre,
                    Origin = Anchor.BottomCentre,
                    Y = -3f,
                    Text = "0",
                    Font = TabularFont(8.5f, false),
                    Colour = theme.TextMuted
                };

                var capInitBorderCol = capHasBorder
                    ? WithAlpha(theme.Border, 0.70f * keyOverlayBorderAlpha)
                    : Color4.Transparent;
                SquareBorderOverlay? capSquareBorder = (capHasBorder && !capUseNativeBorder)
                    ? new SquareBorderOverlay(1.5f, capInitBorderCol)
                    : null;

                var capChildren = new List<Drawable> { capBg, capLabel, capCount };
                if (capSquareBorder != null)
                    capChildren.Add(capSquareBorder);

                var capContainer = new Container
                {
                    RelativeSizeAxes = Axes.X,
                    Height = 36f,
                    Masking = true,
                    CornerRadius = capRadius,
                    BorderThickness = capUseNativeBorder ? 1.5f : 0f,
                    BorderColour = capUseNativeBorder ? capInitBorderCol : Color4.Transparent,
                    Children = capChildren
                };

                laneStack.Add(capContainer);
                laneDrawables[k] = laneStack;
                keyCaps[k] = new KeyCapVisual(capContainer, capBg, capLabel, capCount, trailPool, capSquareBorder);
            }

            lanesGrid.Content = new[] { laneDrawables };
            card.Body.Add(lanesGrid);

            if (cfg.KeyOverlayShowKps)
            {
                keyOverlayLiveKpsText = new SpriteText
                {
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                    Text = "0.0 KPS",
                    Font = TabularFont(11.5f, true),
                    Colour = theme.Accent
                };
                keyOverlayPeakKpsText = new SpriteText
                {
                    Anchor = Anchor.CentreRight,
                    Origin = Anchor.CentreRight,
                    Text = "PK 0.0",
                    Font = TabularFont(9.5f, true),
                    Colour = theme.TextMuted
                };
                keyOverlayAvgKpsText = new SpriteText
                {
                    Anchor = Anchor.CentreLeft,
                    Origin = Anchor.CentreLeft,
                    Text = "AVG 0.0",
                    Font = TabularFont(9.5f, false),
                    Colour = theme.TextMuted
                };
                keyOverlayTotalText = new SpriteText
                {
                    Anchor = Anchor.CentreRight,
                    Origin = Anchor.CentreRight,
                    Text = "0 KEYS",
                    Font = TabularFont(9.5f, false),
                    Colour = theme.TextMuted
                };

                if (keyOverlayBorderAlpha > 0.005f)
                {
                    card.Body.Add(new Box
                    {
                        RelativeSizeAxes = Axes.X,
                        Height = 1f,
                        Colour = WithAlpha(theme.Border, 0.30f * keyOverlayBorderAlpha)
                    });
                }
                card.Body.Add(new Container
                {
                    RelativeSizeAxes = Axes.X,
                    Height = 15f,
                    Children = new Drawable[] { keyOverlayLiveKpsText, keyOverlayPeakKpsText }
                });
                card.Body.Add(new Container
                {
                    RelativeSizeAxes = Axes.X,
                    Height = 13f,
                    Children = new Drawable[] { keyOverlayAvgKpsText, keyOverlayTotalText }
                });
            }

            return card;
        }

        private Drawable CreatePillBadge(
            string text,
            Color4 bg,
            Color4 fg,
            float fontSize,
            bool bold,
            Color4? borderColor = null,
            float? borderOpacityOverride = null,
            float? maxTextWidth = null)
        {
            float bdAlpha = borderOpacityOverride.HasValue ? Clamp01(borderOpacityOverride.Value) : Clamp01((float)cfg.BorderOpacity);
            bool showBorder = borderColor.HasValue && bdAlpha > 0.005f;
            var label = new SpriteText
            {
                Text = text,
                Font = UiFont(fontSize, bold),
                Colour = fg,
                Margin = new MarginPadding { Horizontal = 8f, Vertical = 3f }
            };
            if (maxTextWidth.HasValue && maxTextWidth.Value > 16f)
            {
                label.MaxWidth = maxTextWidth.Value;
                label.Truncate = true;
            }
            float badgeRadius = Math.Clamp((float)cfg.CornerRadius * 0.5f, 0f, 9f);
            var resolvedBorderCol = showBorder ? WithAlpha(borderColor!.Value, borderColor.Value.A * bdAlpha) : Color4.Transparent;
            bool useNativeBorder = showBorder && badgeRadius > 0.5f;
            var pillChildren = new List<Drawable>
            {
                new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = bg
                },
                label
            };
            if (showBorder && !useNativeBorder)
                pillChildren.Add(new SquareBorderOverlay(1.5f, resolvedBorderCol));

            var pill = new Container
            {
                AutoSizeAxes = Axes.Both,
                Masking = true,
                CornerRadius = badgeRadius,
                BorderThickness = useNativeBorder ? 1f : 0f,
                BorderColour = useNativeBorder ? resolvedBorderCol : Color4.Transparent,
                Children = pillChildren
            };

            return pill;
        }

        #endregion

        #region Adaptive Layout

        private void ApplyAdaptiveLayout()
        {
            float baseScale = Math.Clamp(Math.Min(DrawWidth, DrawHeight) / 1080f, 0.45f, 2.2f) * (float)cfg.Scale;
            currentBaseScale = float.IsFinite(baseScale) && baseScale > 0.1f ? baseScale : 1f;

            float maxAllowedWidth = DrawWidth * MaxWidthFraction;

            foreach (var slot in widgetSlots)
            {
                float widgetScale = currentBaseScale * slot.WidgetScale;
                if (slot.BaseWidth > 0f && widgetScale * slot.BaseWidth > maxAllowedWidth)
                    widgetScale = Math.Max(0.25f, maxAllowedWidth / slot.BaseWidth);

                slot.Card.Scale = new Vector2(widgetScale);

                float halfW = slot.BaseWidth * widgetScale * 0.5f;
                float actualH = slot.Card.DrawHeight;
                if (actualH > 1f)
                    lastCardHeights[slot.Card] = actualH;
                float estHeight = actualH > 1f ? actualH : (slot.Card.Height > 0 ? slot.Card.Height : 72f);
                float halfH = estHeight * widgetScale * 0.5f;

                if (cfg.UseNormalizedPositions)
                {
                    slot.Card.Anchor = Anchor.TopLeft;
                    slot.Card.Origin = Anchor.Centre;

                    float targetX = slot.NormX * DrawWidth;
                    float targetY = slot.NormY * DrawHeight;

                    float minX = Math.Min(DrawWidth * 0.5f, SafeScreenMargin + halfW);
                    float maxX = Math.Max(DrawWidth * 0.5f, DrawWidth - SafeScreenMargin - halfW);
                    float minY = Math.Min(DrawHeight * 0.5f, SafeScreenMargin + halfH);
                    float maxY = Math.Max(DrawHeight * 0.5f, DrawHeight - SafeScreenMargin - halfH);

                    slot.Card.Position = new Vector2(
                        Math.Clamp(targetX, minX, maxX),
                        Math.Clamp(targetY, minY, maxY));
                }
                else
                {
                    Anchor legacyAnchor = ParseLegacyAnchor(slot.LegacyPosition);
                    slot.Card.Anchor = legacyAnchor;
                    slot.Card.Origin = legacyAnchor;

                    float marginX = (legacyAnchor & Anchor.x0) != 0 ? SafeScreenMargin :
                                    (legacyAnchor & Anchor.x2) != 0 ? -SafeScreenMargin : 0f;
                    float marginY = (legacyAnchor & Anchor.y0) != 0 ? SafeScreenMargin :
                                    (legacyAnchor & Anchor.y2) != 0 ? -SafeScreenMargin : 0f;

                    slot.Card.Position = new Vector2(
                        marginX + slot.OffsetX * currentBaseScale,
                        marginY + slot.OffsetY * currentBaseScale);
                }
            }
        }

        private static Anchor ParseLegacyAnchor(string? pos)
        {
            if (string.IsNullOrWhiteSpace(pos))
                return Anchor.TopLeft;

            string normalized = pos.Trim().ToLowerInvariant()
                .Replace("_", string.Empty)
                .Replace("-", string.Empty)
                .Replace(" ", string.Empty);

            return normalized switch
            {
                "topleft" or "tl" => Anchor.TopLeft,
                "topcenter" or "topcentre" or "tc" => Anchor.TopCentre,
                "topright" or "tr" => Anchor.TopRight,
                "centerleft" or "centreleft" or "cl" or "middleleft" => Anchor.CentreLeft,
                "center" or "centre" or "c" or "middle" => Anchor.Centre,
                "centerright" or "centreright" or "cr" or "middleright" => Anchor.CentreRight,
                "bottomleft" or "bl" => Anchor.BottomLeft,
                "bottomcenter" or "bottomcentre" or "bc" => Anchor.BottomCentre,
                "bottomright" or "br" => Anchor.BottomRight,
                _ => Anchor.TopLeft
            };
        }

        #endregion

        #region Live Telemetry & Widget Updates

        private void PruneSlidingWindows(double nowMs)
        {
            hitTimestampsMs.RemoveAll(t => t < nowMs - KpsWindowMs || t > nowMs + 100.0);

            foreach (var tick in errorTickPool)
            {
                double age = nowMs - tick.TimeMs;
                float fade = age <= 0 ? 1f : (float)Math.Clamp(1.0 - age / ErrorFadeWindowMs, 0.10, 1.0);
                tick.Visual.Alpha = fade * fade;
            }
        }

        private double ComputeLiveKps()
        {
            if (hitTimestampsMs.Count == 0)
                return 0.0;

            return hitTimestampsMs.Count / (KpsWindowMs / 1000.0);
        }

        private int GetTotalJudgements()
        {
            return countPerfect + countGreat + countGood + countOk + countMeh + countMiss;
        }

        private double ComputeUnstableRate(out double meanMs, out double stdDevMs)
        {
            meanMs = 0.0;
            stdDevMs = 0.0;

            int n = hitErrors.Count;
            if (n == 0)
                return 0.0;

            double sum = 0.0;
            for (int i = 0; i < n; i++)
                sum += hitErrors[i].OffsetMs;

            meanMs = sum / n;

            double varSum = 0.0;
            for (int i = 0; i < n; i++)
            {
                double d = hitErrors[i].OffsetMs - meanMs;
                varSum += d * d;
            }

            stdDevMs = Math.Sqrt(varSum / n);
            return stdDevMs * 10.0;
        }

        private void UpdatePpWidget()
        {
            if (ppCard == null)
                return;

            SetTextIfChanged(ppValueText, $"{Math.Round(displayedPp):0} pp");
            SetTextIfChanged(ppAccText, $"{currentAccuracy * 100.0:0.00}%");
            SetTextIfChanged(ppComboText, $"{currentCombo}x");

            SetTextIfChanged(bucketMaxText, countPerfect.ToString(CultureInfo.InvariantCulture));
            SetTextIfChanged(bucket300Text, countGreat.ToString(CultureInfo.InvariantCulture));
            SetTextIfChanged(bucket200Text, countGood.ToString(CultureInfo.InvariantCulture));
            SetTextIfChanged(bucket100Text, countOk.ToString(CultureInfo.InvariantCulture));
            SetTextIfChanged(bucket50Text, countMeh.ToString(CultureInfo.InvariantCulture));
            SetTextIfChanged(bucketMissText, countMiss.ToString(CultureInfo.InvariantCulture));
        }

        internal static string FormatMeanErrorMs(double meanErrorMs)
        {
            if (!double.IsFinite(meanErrorMs))
                return "0.0 ms";

            double rounded = Math.Round(meanErrorMs, 1, MidpointRounding.AwayFromZero);
            if (Math.Abs(rounded) < 0.05)
                return "0.0 ms";

            return rounded > 0.0
                ? $"+{rounded.ToString("0.0", CultureInfo.InvariantCulture)} ms"
                : $"{rounded.ToString("0.0", CultureInfo.InvariantCulture)} ms";
        }

        private void UpdateUrWidget(double stdDevMs)
        {
            if (urCard == null)
                return;

            SetTextIfChanged(urValueText, $"{displayedUr:0.00} UR");

            if (urMeanText != null)
            {
                SetTextIfChanged(urMeanText, FormatMeanErrorMs(displayedMeanError));
                urMeanText.Colour = Math.Abs(displayedMeanError) <= 5.0
                    ? theme.Colour300
                    : (displayedMeanError < 0 ? theme.Colour100 : theme.Colour50);
            }

            SetTextIfChanged(urStdText, $"σ {stdDevMs:0.0}ms");

            if (meanNeedleContainer != null)
            {
                float norm = (float)Math.Clamp(displayedMeanError / errorBarRangeMs, -1.0, 1.0);
                meanNeedleContainer.X = norm * 0.485f;
            }
        }

        private void UpdateStrainWidget()
        {
            if (strainCard == null)
                return;

            double totalMs = Math.Max(1.0, analysis.BeatmapLengthMs);
            float progress = (float)Math.Clamp(currentGameplayTimeMs / totalMs, 0.0, 1.0);

            if (strainPlayhead != null)
                strainPlayhead.X = Math.Clamp(progress, 0.008f, 0.992f);

            SetTextIfChanged(strainTimeText, $"{FormatTime(currentGameplayTimeMs)} / {FormatTime(totalMs)}");

            if (strainCurrentText != null && timedStrains.Count > 0)
            {
                double liveSr = LookupTimedStarRating(currentGameplayTimeMs);
                if (liveSr > 0)
                    SetTextIfChanged(strainCurrentText, $"STRAIN  ★ {liveSr:0.00}  ({analysis.PeakNps:0.0} PK)");
            }

            if (Math.Abs(progress - lastStrainProgress) >= 0.0005f)
            {
                lastStrainProgress = progress;
                for (int i = 0; i < strainBarVisuals.Count; i++)
                {
                    var bar = strainBarVisuals[i];
                    bool played = bar.NormalizedPosition <= progress;

                    if (played)
                    {
                        float nearHead = Math.Clamp(1f - Math.Abs(progress - bar.NormalizedPosition) * 10f, 0f, 1f);
                        bar.Box.Colour = Blend(theme.BarPlayed, theme.PlayheadColor, nearHead * 0.45f);
                        bar.Box.Alpha = 0.88f + nearHead * 0.12f;
                    }
                    else
                    {
                        bar.Box.Colour = theme.BarUnplayed;
                        bar.Box.Alpha = theme.IsLight ? 0.40f : 0.32f;
                    }
                }
            }
        }

        private double LookupTimedStarRating(double timeMs)
        {
            if (timedStrains.Count == 0)
                return 0.0;

            int lo = 0, hi = timedStrains.Count - 1;
            int best = 0;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (timedStrains[mid].TimeMs <= timeMs)
                {
                    best = mid;
                    lo = mid + 1;
                }
                else
                {
                    hi = mid - 1;
                }
            }

            return timedStrains[best].StarRating;
        }

        private void UpdateKpsWidget(double fastLerp)
        {
            if (kpsCard == null)
                return;

            SetTextIfChanged(kpsValueText, $"{displayedKps:0.0}");
            SetTextIfChanged(kpsPeakText, $"PK {peakKps:0.0}");
            SetTextIfChanged(kpsHitsText, $"{GetTotalJudgements()} HITS");

            double maxRef = Math.Max(8.0, Math.Max(analysis.PeakNps * 1.15, peakKps * 1.05));
            kpsBarTargetRatio = (float)Math.Clamp(displayedKps / maxRef, 0.0, 1.0);
            kpsBarCurrentRatio += (float)((kpsBarTargetRatio - kpsBarCurrentRatio) * fastLerp);

            double candidatePeakRatio = Math.Clamp(peakKps / maxRef, 0.0, 1.0);
            if (candidatePeakRatio > kpsBarPeakRatio)
                kpsBarPeakRatio = candidatePeakRatio;
            else
                kpsBarPeakRatio = Math.Max(candidatePeakRatio, kpsBarPeakRatio - 0.0005);

            if (kpsBarFill != null)
            {
                kpsBarFill.Width = kpsBarCurrentRatio;
                kpsBarFill.Colour = Blend(theme.Accent, theme.AccentSecondary, Math.Clamp(kpsBarCurrentRatio * 1.15f, 0f, 1f));
            }

            if (kpsPeakMarker != null)
            {
                kpsPeakMarker.X = (float)Math.Clamp(kpsBarPeakRatio, 0.0, 0.99);
                kpsPeakMarker.Alpha = kpsBarPeakRatio > 0.03 ? 0.85f : 0f;
            }
        }

        private void UpdateLiveDanWidget()
        {
            if (liveDanCard == null)
                return;

            double totalMs = Math.Max(1.0, analysis.BeatmapLengthMs);
            float progress = (float)Math.Clamp(currentGameplayTimeMs / totalMs, 0.0, 1.0);
            if (liveDanPlayhead != null)
                liveDanPlayhead.X = Math.Clamp(progress, 0.008f, 0.992f);

            int playedIdx = (int)Math.Floor(progress * liveDanSparkBars.Count);
            if (playedIdx != lastLiveDanPlayedIdx)
            {
                lastLiveDanPlayedIdx = playedIdx;
                for (int i = 0; i < liveDanSparkBars.Count; i++)
                {
                    var bar = liveDanSparkBars[i];
                    if (i <= playedIdx)
                    {
                        bar.Colour = theme.BarPlayed;
                        bar.Alpha = i == playedIdx ? 1f : 0.85f;
                    }
                    else
                    {
                        bar.Colour = theme.BarUnplayed;
                        bar.Alpha = 0.35f;
                    }
                }
            }

            var timeline = analysis.LiveDanTimeline;
            if (timeline != null && timeline.Samples.Count > 0)
            {
                int idx = LiveDanTimelineBuilder.FindSampleIndex(timeline.Samples, currentGameplayTimeMs);
                if (idx >= 0 && idx != lastLiveDanSampleIdx)
                {
                    lastLiveDanSampleIdx = idx;
                    var sample = timeline.Samples[idx];
                    Color4 rcCol = GetDanBadgeColor(sample.RcLabel, theme);
                    string rcBase = !string.IsNullOrWhiteSpace(sample.RcBase) ? sample.RcBase : sample.RcLabel;
                    string rcDeg = ManiaDanIntervals.FormatDegreeShort(sample.RcDegree);

                    if (liveDanRcBadgeBg != null) liveDanRcBadgeBg.Colour = rcCol;
                    if (liveDanRcBadgeText != null)
                    {
                        liveDanRcBadgeText.Text = string.IsNullOrWhiteSpace(rcBase) ? "UNRANKED" : rcBase.ToUpperInvariant();
                        liveDanRcBadgeText.Colour = GetReadableTextOn(rcCol);
                    }

                    if (liveDanRcDegPill != null && liveDanRcDegBg != null && liveDanRcDegText != null)
                    {
                        if (!string.IsNullOrEmpty(rcDeg))
                        {
                            Color4 degCol = GetDegreeBadgeColor(sample.RcDegree);
                            liveDanRcDegBg.Colour = WithAlpha(degCol, theme.IsLight ? 0.18f : 0.28f);
                            liveDanRcDegText.Text = rcDeg;
                            liveDanRcDegText.Colour = theme.IsLight ? Darken(degCol, 0.35f) : Brighten(degCol, 0.28f);
                            liveDanRcDegPill.Alpha = 1f;
                        }
                        else
                        {
                            liveDanRcDegPill.Alpha = 0f;
                        }
                    }

                    if (liveDanLnPill != null && liveDanLnText != null)
                    {
                        if (sample.ShowLn && !string.IsNullOrWhiteSpace(sample.LnLabel))
                        {
                            string lnBase = !string.IsNullOrWhiteSpace(sample.LnBase) ? sample.LnBase : sample.LnLabel;
                            string lnDeg = ManiaDanIntervals.FormatDegreeShort(sample.LnDegree);
                            liveDanLnText.Text = string.IsNullOrEmpty(lnDeg) ? lnBase.ToUpperInvariant() : $"{lnBase.ToUpperInvariant()} {lnDeg}";
                            liveDanLnPill.Alpha = 1f;
                        }
                        else
                        {
                            liveDanLnPill.Alpha = 0f;
                        }
                    }

                    if (liveDanSrText != null)
                    {
                        liveDanSrText.Text = sample.ShowLn && sample.LiveLnSr > 0
                            ? $"LIVE {sample.LiveRcSr:0.00}★ | LN {sample.LiveLnSr:0.00}★"
                            : $"LIVE {sample.LiveRcSr:0.00}★";
                    }

                    if (liveDanProgressSegs != null)
                    {
                        int activeSeg = Math.Clamp((int)Math.Floor(sample.RcProgress * liveDanProgressSegs.Length), 0, liveDanProgressSegs.Length - 1);
                        for (int s = 0; s < liveDanProgressSegs.Length; s++)
                        {
                            liveDanProgressSegs[s].Colour = s <= activeSeg
                                ? (s == activeSeg ? rcCol : WithAlpha(rcCol, 0.72f))
                                : WithAlpha(theme.TextMuted, 0.22f);
                        }
                    }
                }
            }
            else if (timedStrains.Count > 0)
            {
                double sr = LookupTimedStarRating(currentGameplayTimeMs);
                Color4 srCol = GetStarRatingColor(sr);
                if (liveDanRcBadgeBg != null) liveDanRcBadgeBg.Colour = srCol;
                if (liveDanRcBadgeText != null)
                {
                    liveDanRcBadgeText.Text = $"LIVE ★ {sr:0.00}";
                    liveDanRcBadgeText.Colour = GetReadableTextOn(srCol);
                }
                if (liveDanSrText != null)
                    liveDanSrText.Text = $"LIVE {sr:0.00}★";
            }
        }

        private void UpdateKeyOverlayWidget()
        {
            if (keyOverlayCard == null || keyTimeline == null || keyCaps == null)
                return;

            double now = currentGameplayTimeMs;
            int keyCount = Math.Min(keyTimeline.KeyCount, keyCaps.Length);

            for (int k = 0; k < keyCount; k++)
            {
                var cap = keyCaps[k];
                bool pressed = keyTimeline.IsPressed(k, now);
                int count = keyTimeline.GetPressCountUpTo(k, now);

                SetTextIfChanged(cap.CountText, count.ToString(CultureInfo.InvariantCulture));

                if (pressed)
                {
                    cap.Bg.Colour = theme.Accent;
                    cap.Label.Colour = GetReadableTextOn(theme.Accent);
                    cap.CountText.Colour = WithAlpha(GetReadableTextOn(theme.Accent), 0.85f);
                    var pressedBd = keyOverlayBorderAlpha > 0.005f
                        ? WithAlpha(Brighten(theme.Accent, 0.35f), keyOverlayBorderAlpha)
                        : Color4.Transparent;
                    if (cap.SquareBorder != null)
                        cap.SquareBorder.SetBorderColour(pressedBd);
                    else if (cap.Container.BorderThickness > 0f)
                        cap.Container.BorderColour = pressedBd;
                }
                else
                {
                    float idleBgAlpha = Clamp01((float)cfg.CardBgOpacity * 1.15f);
                    float effectiveIdleBgAlpha = idleBgAlpha > 0.005f ? idleBgAlpha : (cap.Container.BorderThickness > 0f ? 0.0005f : 0f);
                    cap.Bg.Colour = WithAlpha(theme.CardBgAlt, effectiveIdleBgAlpha);
                    cap.Label.Colour = theme.TextPrimary;
                    cap.CountText.Colour = theme.TextMuted;
                    var idleBd = keyOverlayBorderAlpha > 0.005f
                        ? WithAlpha(theme.Border, 0.70f * keyOverlayBorderAlpha)
                        : Color4.Transparent;
                    if (cap.SquareBorder != null)
                        cap.SquareBorder.SetBorderColour(idleBd);
                    else if (cap.Container.BorderThickness > 0f)
                        cap.Container.BorderColour = idleBd;
                }

                if (cap.TrailPool != null)
                {
                    double winStart = now - KeyTrailWindowMs;
                    keyTimeline.GetVisibleSpans(k, winStart, now, keyTrailScratch);
                    for (int t = 0; t < cap.TrailPool.Length; t++)
                    {
                        var bar = cap.TrailPool[t];
                        if (t < keyTrailScratch.Count)
                        {
                            var span = keyTrailScratch[keyTrailScratch.Count - 1 - t];
                            double clampedStart = Math.Max(span.StartMs, winStart);
                            double clampedEnd = Math.Min(span.EndMs, now);
                            if (clampedEnd <= clampedStart)
                            {
                                bar.Alpha = 0f;
                                continue;
                            }
                            float yBottomNorm = (float)Math.Clamp((now - clampedEnd) / KeyTrailWindowMs, 0.0, 1.0);
                            double maxH = Math.Max(0.0, 1.0 - yBottomNorm);
                            if (maxH <= 0.002)
                            {
                                bar.Alpha = 0f;
                                continue;
                            }
                            float heightNorm = (float)Math.Clamp((clampedEnd - clampedStart) / KeyTrailWindowMs, Math.Min(0.03, maxH), maxH);
                            bar.Y = -yBottomNorm;
                            bar.Height = heightNorm;
                            bar.Colour = (span.EndMs >= now - 20.0) ? Brighten(theme.Accent, 0.25f) : theme.Accent;
                            bar.Alpha = Math.Clamp(1.0f - yBottomNorm * 0.72f, 0.25f, 0.95f);
                        }
                        else
                        {
                            bar.Alpha = 0f;
                        }
                    }
                }
            }

            if (cfg.KeyOverlayShowKps)
            {
                double liveKps = keyTimeline.GetWindowKps(now, 1000.0);
                if (liveKps > keyOverlayPeakKps) keyOverlayPeakKps = liveKps;
                int totalUpTo = keyTimeline.GetTotalPressesUpTo(now);
                double elapsedSec = Math.Max(1.0, (now - keyTimeline.FirstPressMs) / 1000.0 / Math.Max(0.25, analysis.ClockRate));
                double avgKps = totalUpTo > 0 ? totalUpTo / elapsedSec : 0.0;

                SetTextIfChanged(keyOverlayLiveKpsText, $"{liveKps:0.0} KPS");
                SetTextIfChanged(keyOverlayPeakKpsText, $"PK {keyOverlayPeakKps:0.0}");
                SetTextIfChanged(keyOverlayAvgKpsText, $"AVG {avgKps:0.0}");
                SetTextIfChanged(keyOverlayTotalText, $"{totalUpTo} KEYS");
            }
        }

        #endregion

        #region Themes & Color Helpers

        private static OverlayThemePalette ResolveTheme(string? rawTheme)
        {
            string key = (rawTheme ?? "argon_lazer").Trim().ToLowerInvariant().Replace("-", "_").Replace(" ", "_");

            return key switch
            {
                "acrylic_pill" => new OverlayThemePalette
                {
                    Name = "acrylic_pill",
                    IsLight = false,
                    CardBg = Hex("#151923"),
                    CardBgAlt = Hex("#222838"),
                    Border = Hex("#FFFFFF"),
                    TextPrimary = Hex("#F5F7FA"),
                    TextMuted = Hex("#A6B0C3"),
                    Accent = Hex("#6CE5E8"),
                    AccentSecondary = Hex("#A78BFA"),
                    BarPlayed = Hex("#6CE5E8"),
                    BarUnplayed = Hex("#525E75"),
                    PlayheadColor = Hex("#FFFFFF"),
                    MeanNeedleColor = Hex("#FDE047"),
                    ErrorBarTrack = Hex("#0B0E14"),
                    ColourMax = Hex("#F8FAFC"),
                    Colour300 = Hex("#38BDF8"),
                    Colour200 = Hex("#C4B5FD"),
                    Colour100 = Hex("#34D399"),
                    Colour50 = Hex("#FBBF24"),
                    ColourMiss = Hex("#FB7185"),
                    ShadowColor = Color4.Black,
                    GlowIntensity = 0.25f
                },

                "tosu_minimal" => new OverlayThemePalette
                {
                    Name = "tosu_minimal",
                    IsLight = false,
                    CardBg = Hex("#0E1014"),
                    CardBgAlt = Hex("#1B1F27"),
                    Border = Hex("#3A4150"),
                    TextPrimary = Hex("#FFFFFF"),
                    TextMuted = Hex("#8C96A8"),
                    Accent = Hex("#FF66AB"),
                    AccentSecondary = Hex("#66CCFF"),
                    BarPlayed = Hex("#FF66AB"),
                    BarUnplayed = Hex("#3E4452"),
                    PlayheadColor = Hex("#FFFFFF"),
                    MeanNeedleColor = Hex("#FFFFFF"),
                    ErrorBarTrack = Hex("#080A0D"),
                    ColourMax = Hex("#FFF6D1"),
                    Colour300 = Hex("#66CCFF"),
                    Colour200 = Hex("#C792EA"),
                    Colour100 = Hex("#7CE38B"),
                    Colour50 = Hex("#FFCB6B"),
                    ColourMiss = Hex("#FF5370"),
                    ShadowColor = Color4.Black,
                    GlowIntensity = 0.14f
                },

                "stream_dock" => new OverlayThemePalette
                {
                    Name = "stream_dock",
                    IsLight = false,
                    CardBg = Hex("#111318"),
                    CardBgAlt = Hex("#1C2029"),
                    Border = Hex("#5865F2"),
                    TextPrimary = Hex("#F2F4F8"),
                    TextMuted = Hex("#9AA4B8"),
                    Accent = Hex("#38F2AF"),
                    AccentSecondary = Hex("#5865F2"),
                    BarPlayed = Hex("#38F2AF"),
                    BarUnplayed = Hex("#394052"),
                    PlayheadColor = Hex("#F8FAFC"),
                    MeanNeedleColor = Hex("#38F2AF"),
                    ErrorBarTrack = Hex("#0A0B0F"),
                    ColourMax = Hex("#F8FAFC"),
                    Colour300 = Hex("#5BC0EB"),
                    Colour200 = Hex("#B892FF"),
                    Colour100 = Hex("#38F2AF"),
                    Colour50 = Hex("#FDE74C"),
                    ColourMiss = Hex("#FF5E7E"),
                    ShadowColor = Color4.Black,
                    GlowIntensity = 0.28f
                },

                "sakura_glass" => new OverlayThemePalette
                {
                    Name = "sakura_glass",
                    IsLight = false,
                    CardBg = Hex("#241521"),
                    CardBgAlt = Hex("#362031"),
                    Border = Hex("#FFC1DC"),
                    TextPrimary = Hex("#FFF4F9"),
                    TextMuted = Hex("#D8B4C6"),
                    Accent = Hex("#FF8EC7"),
                    AccentSecondary = Hex("#FBCFE8"),
                    BarPlayed = Hex("#FF8EC7"),
                    BarUnplayed = Hex("#6C4860"),
                    PlayheadColor = Hex("#FFF4F9"),
                    MeanNeedleColor = Hex("#FDE68A"),
                    ErrorBarTrack = Hex("#170C15"),
                    ColourMax = Hex("#FFF7ED"),
                    Colour300 = Hex("#7DD3FC"),
                    Colour200 = Hex("#E9D5FF"),
                    Colour100 = Hex("#6EE7B7"),
                    Colour50 = Hex("#FCD34D"),
                    ColourMiss = Hex("#FB7185"),
                    ShadowColor = Hex("#1A0714"),
                    GlowIntensity = 0.30f
                },

                "neon_cyber" => new OverlayThemePalette
                {
                    Name = "neon_cyber",
                    IsLight = false,
                    CardBg = Hex("#090C1A"),
                    CardBgAlt = Hex("#141933"),
                    Border = Hex("#00F0FF"),
                    TextPrimary = Hex("#ECFDF5"),
                    TextMuted = Hex("#8BA3C7"),
                    Accent = Hex("#00F0FF"),
                    AccentSecondary = Hex("#FF2E97"),
                    BarPlayed = Hex("#00F0FF"),
                    BarUnplayed = Hex("#2B355B"),
                    PlayheadColor = Hex("#FF2E97"),
                    MeanNeedleColor = Hex("#FFE600"),
                    ErrorBarTrack = Hex("#04060E"),
                    ColourMax = Hex("#FFFBE6"),
                    Colour300 = Hex("#00F0FF"),
                    Colour200 = Hex("#C084FC"),
                    Colour100 = Hex("#22FF88"),
                    Colour50 = Hex("#FFE600"),
                    ColourMiss = Hex("#FF2E63"),
                    ShadowColor = Hex("#001020"),
                    GlowIntensity = 0.38f
                },

                "clean_light" => new OverlayThemePalette
                {
                    Name = "clean_light",
                    IsLight = true,
                    CardBg = Hex("#F8FAFC"),
                    CardBgAlt = Hex("#E2E8F0"),
                    Border = Hex("#94A3B8"),
                    TextPrimary = Hex("#0F172A"),
                    TextMuted = Hex("#475569"),
                    Accent = Hex("#0284C7"),
                    AccentSecondary = Hex("#7C3AED"),
                    BarPlayed = Hex("#0284C7"),
                    BarUnplayed = Hex("#94A3B8"),
                    PlayheadColor = Hex("#0F172A"),
                    MeanNeedleColor = Hex("#EA580C"),
                    ErrorBarTrack = Hex("#CBD5E1"),
                    ColourMax = Hex("#B45309"),
                    Colour300 = Hex("#0284C7"),
                    Colour200 = Hex("#7C3AED"),
                    Colour100 = Hex("#059669"),
                    Colour50 = Hex("#D97706"),
                    ColourMiss = Hex("#E11D48"),
                    ShadowColor = Hex("#334155"),
                    GlowIntensity = 0.08f
                },

                // Default: argon_lazer
                _ => new OverlayThemePalette
                {
                    Name = "argon_lazer",
                    IsLight = false,
                    CardBg = Hex("#1C1A24"),
                    CardBgAlt = Hex("#2B2738"),
                    Border = Hex("#6B6488"),
                    TextPrimary = Hex("#F4F2F8"),
                    TextMuted = Hex("#ABA5BE"),
                    Accent = Hex("#66CCFF"),
                    AccentSecondary = Hex("#B388FF"),
                    BarPlayed = Hex("#66CCFF"),
                    BarUnplayed = Hex("#4B455E"),
                    PlayheadColor = Hex("#FFE066"),
                    MeanNeedleColor = Hex("#FFE066"),
                    ErrorBarTrack = Hex("#110F18"),
                    ColourMax = Hex("#FFF6CC"),
                    Colour300 = Hex("#5CE1E6"),
                    Colour200 = Hex("#C09BFF"),
                    Colour100 = Hex("#5BE49B"),
                    Colour50 = Hex("#FFC857"),
                    ColourMiss = Hex("#FF6B6B"),
                    ShadowColor = Color4.Black,
                    GlowIntensity = 0.22f
                }
            };
        }

        private Color4 GetJudgementColor(HitResult result)
        {
            return result switch
            {
                HitResult.Perfect => theme.ColourMax,
                HitResult.Great => theme.Colour300,
                HitResult.Good => theme.Colour200,
                HitResult.Ok => theme.Colour100,
                HitResult.Meh => theme.Colour50,
                HitResult.Miss => theme.ColourMiss,
                _ => theme.TextMuted
            };
        }

        private static Color4 GetDanBadgeColor(string label, OverlayThemePalette palette)
        {
            string u = label.ToUpperInvariant();
            if (u.Contains("THETA") || u.Contains("ETA") || u.Contains("ZETA") || u.Contains("IOTA") || u.Contains("KAPPA") ||
                u.Contains("EPSILON") || u.Contains("DELTA") || u.Contains("OMEGA") || u.Contains("TACHYON") || u.Contains("STELLIUM") || u.Contains("ZENITH"))
                return Hex("#F43F5E");
            if (u.Contains("GAMMA") || u.Contains("BETA") || u.Contains("AZIMUTH") || u.Contains("HYPERSOVAE") || u.Contains("LNLISM"))
                return Hex("#A855F7");
            if (u.Contains("ALPHA") || u.Contains("10") || u.Contains("9") || u.Contains("10TH") || u.Contains("9TH"))
                return Hex("#3B82F6");
            if (u.Contains("8") || u.Contains("7") || u.Contains("6") || u.Contains("5"))
                return Hex("#10B981");
            if (u.Contains("4") || u.Contains("3") || u.Contains("2") || u.Contains("1") || u.Contains("INTRO"))
                return Hex("#F59E0B");
            return palette.Accent;
        }

        private static Color4 GetDegreeBadgeColor(string degree)
        {
            return degree.ToLowerInvariant() switch
            {
                "low" => Hex("#38BDF8"),
                "mid/low" => Hex("#34D399"),
                "mid" => Hex("#FBBF24"),
                "mid/high" => Hex("#FB923C"),
                "high" => Hex("#F43F5E"),
                _ => Hex("#94A3B8")
            };
        }

        private static Color4 GetModeTagColor(string modeTag)
        {
            return modeTag.ToUpperInvariant() switch
            {
                "LN" => Hex("#22D3EE"),
                "HB" => Hex("#A78BFA"),
                "MIX" => Hex("#F472B6"),
                _ => Hex("#60A5FA")
            };
        }

        private static Color4 GetPatternColor(string corePattern)
        {
            return corePattern switch
            {
                "Jacks" => Hex("#FB7185"),
                "Chordstream" => Hex("#A78BFA"),
                "Stream" => Hex("#38BDF8"),
                "Coordination" => Hex("#2DD4BF"),
                "Density" => Hex("#FBBF24"),
                "Wildcard" => Hex("#F472B6"),
                _ => Hex("#60A5FA")
            };
        }

        private static Color4 GetStarRatingColor(double sr)
        {
            if (sr < 2.0) return Hex("#4FD1C5");
            if (sr < 3.0) return Hex("#68D391");
            if (sr < 4.5) return Hex("#F6E05E");
            if (sr < 5.5) return Hex("#F6AD55");
            if (sr < 6.5) return Hex("#FC8181");
            if (sr < 7.5) return Hex("#D53F8C");
            return Hex("#9F7AEA");
        }

        private static Color4 GetModColor(string acronym)
        {
            return acronym.ToUpperInvariant() switch
            {
                "DT" or "NC" => Hex("#F472B6"),
                "HR" => Hex("#F87171"),
                "HD" => Hex("#FBBF24"),
                "FL" => Hex("#CBD5E1"),
                "EZ" => Hex("#4ADE80"),
                "HT" => Hex("#60A5FA"),
                "NF" => Hex("#94A3B8"),
                "SD" or "PF" => Hex("#FB923C"),
                "MR" => Hex("#A78BFA"),
                _ => Hex("#38BDF8")
            };
        }

        private static Color4 Hex(string hex)
        {
            hex = hex.TrimStart('#');
            if (hex.Length == 6)
            {
                byte r = byte.Parse(hex.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                byte g = byte.Parse(hex.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                byte b = byte.Parse(hex.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                return new Color4(r, g, b, 255);
            }
            return Color4.White;
        }

        private static Color4 WithAlpha(Color4 color, float alpha)
            => new(color.R, color.G, color.B, Clamp01(alpha));

        private static Color4 Blend(Color4 a, Color4 b, float t)
        {
            t = Clamp01(t);
            return new Color4(
                a.R + (b.R - a.R) * t,
                a.G + (b.G - a.G) * t,
                a.B + (b.B - a.B) * t,
                a.A + (b.A - a.A) * t);
        }

        private static Color4 Brighten(Color4 c, float amount)
            => Blend(c, Color4.White, amount);

        private static Color4 Darken(Color4 c, float amount)
            => Blend(c, Color4.Black, amount);

        private static Color4 GetReadableTextOn(Color4 bg)
        {
            double luma = 0.299 * bg.R + 0.587 * bg.G + 0.114 * bg.B;
            return luma > 0.62 ? Hex("#0F172A") : Color4.White;
        }

        private static Typeface ResolveTypeface(string? rawFont) =>
            (rawFont ?? "torus").Trim().ToLowerInvariant().Replace("-", "_").Replace(" ", "_") switch
            {
                "torus_alternate" or "torusalt" => Typeface.TorusAlternate,
                "inter" => Typeface.Inter,
                "venera" => Typeface.Venera,
                _ => Typeface.Torus
            };

        private FontUsage UiFont(float size, bool bold)
            => OsuFont.GetFont(typeface: selectedTypeface, size: size, weight: bold ? FontWeight.Bold : FontWeight.Regular);

        private FontUsage TabularFont(float size, bool bold)
            => OsuFont.GetFont(typeface: selectedTypeface, size: size, weight: bold ? FontWeight.Bold : FontWeight.Regular, fixedWidth: true);

        private static string FormatTime(double ms)
        {
            var ts = TimeSpan.FromMilliseconds(Math.Max(0, ms));
            return ts.TotalHours >= 1
                ? $"{(int)ts.TotalHours}:{ts.Minutes:00}:{ts.Seconds:00}"
                : $"{ts.Minutes}:{ts.Seconds:00}";
        }

        private static float Clamp01(float v)
            => float.IsFinite(v) ? Math.Clamp(v, 0f, 1f) : 1f;

        private static double ConvertToDouble(object? value)
        {
            if (value == null) return 0.0;
            try
            {
                return Convert.ToDouble(value, CultureInfo.InvariantCulture);
            }
            catch
            {
                return 0.0;
            }
        }

        #endregion

        #region Internal Types

        private sealed partial class WidgetCard : Container
        {
            public FillFlowContainer Body { get; }

            public WidgetCard(
                float width,
                float cornerRadius,
                float cardBgOpacity,
                float borderOpacity,
                OverlayThemePalette theme)
            {
                Width = width;
                AutoSizeAxes = Axes.Y;
                Masking = true;
                CornerRadius = cornerRadius;
                bool hasBorder = borderOpacity > 0.005f;
                var resolvedBorderCol = hasBorder ? WithAlpha(theme.Border, borderOpacity) : Color4.Transparent;
                // Strictly mutually exclusive:
                // - Rounded corners (> 0.5f): native osu.Framework masking border (getRoundedColor in sh_Masking.h)
                //   composites borderColour via Porter-Duff Source-Over independently of content alpha, requiring
                //   only a full-size background Box (with 0.0005f sub-quantization alpha floor when cardBgOpacity == 0).
                // - Square corners (<= 0.5f): osu.Framework skips the rounded border shader at CornerRadius == 0,
                //   so draw an exact 4-edge pixel-crisp SquareBorderOverlay instead.
                bool useNativeBorder = hasBorder && cornerRadius > 0.5f;
                BorderThickness = useNativeBorder ? 1.5f : 0f;
                BorderColour = useNativeBorder ? resolvedBorderCol : Color4.Transparent;

                // Only cast interior drop shadow when card background itself has opacity;
                // otherwise a 0%-bg widget with a custom border gets an unwanted dark filled shadow backdrop.
                float shadowStrength = cardBgOpacity;
                if (shadowStrength > 0.02f)
                {
                    EdgeEffect = new EdgeEffectParameters
                    {
                        Type = EdgeEffectType.Shadow,
                        Colour = WithAlpha(theme.ShadowColor, (theme.IsLight ? 0.16f : 0.42f) * shadowStrength),
                        Offset = new Vector2(0f, 4f),
                        Radius = 12f,
                        Roundness = cornerRadius
                    };
                }

                Body = new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Vertical,
                    Spacing = new Vector2(0f, 5f),
                    Padding = new MarginPadding { Horizontal = 12f, Vertical = 10f }
                };

                var children = new List<Drawable>();
                if (cardBgOpacity > 0.005f || useNativeBorder)
                {
                    // Use sub-quantization alpha (0.0005f -> 0/255 in RGBA8) when bg is 0% with a native border
                    // so the Box is not culled and runs the native border shader with zero interior tint.
                    float effectiveBgAlpha = cardBgOpacity > 0.005f ? cardBgOpacity : 0.0005f;
                    children.Add(new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = WithAlpha(theme.CardBg, effectiveBgAlpha)
                    });
                }
                children.Add(Body);
                if (hasBorder && !useNativeBorder)
                {
                    children.Add(new SquareBorderOverlay(1.5f, resolvedBorderCol));
                }

                Children = children;
            }
        }

        private readonly record struct WidgetSlot(
            WidgetCard Card,
            float BaseWidth,
            string? LegacyPosition,
            float OffsetX,
            float OffsetY,
            float NormX,
            float NormY,
            float WidgetScale = 1.0f);

        private readonly record struct CapturedJudgement(
            HitResult Result,
            double TimeMs,
            double TimeOffsetMs);

        private readonly record struct TimedHitError(
            double TimeMs,
            double OffsetMs,
            HitResult Result);

        private readonly record struct ErrorTickVisual(
            Drawable Visual,
            double TimeMs);

        private readonly record struct TimedStrainPoint(
            double TimeMs,
            double StarRating);

        private readonly record struct StrainBarVisual(
            Container Wrapper,
            Box Box,
            float NormalizedPosition);

        /// <summary>
        /// Pixel-crisp 4-edge frame used strictly when cornerRadius &lt;= 0.5f (since osu.Framework skips
        /// native BorderThickness rendering at CornerRadius == 0).
        /// </summary>
        private sealed partial class SquareBorderOverlay : Container
        {
            private readonly Box[] edgeBoxes;

            public SquareBorderOverlay(float thickness, Color4 borderColour)
            {
                RelativeSizeAxes = Axes.Both;
                float edgeT = Math.Max(1.5f, thickness);
                var top = new Box { RelativeSizeAxes = Axes.X, Height = edgeT, Anchor = Anchor.TopLeft, Origin = Anchor.TopLeft, Colour = borderColour };
                var bottom = new Box { RelativeSizeAxes = Axes.X, Height = edgeT, Anchor = Anchor.BottomLeft, Origin = Anchor.BottomLeft, Colour = borderColour };
                var left = new Box { RelativeSizeAxes = Axes.Both, Colour = borderColour };
                var right = new Box { RelativeSizeAxes = Axes.Both, Colour = borderColour };
                edgeBoxes = new[] { top, bottom, left, right };
                Children = new Drawable[]
                {
                    top,
                    bottom,
                    new Container
                    {
                        RelativeSizeAxes = Axes.Y,
                        Width = edgeT,
                        Anchor = Anchor.TopLeft,
                        Origin = Anchor.TopLeft,
                        Padding = new MarginPadding { Vertical = edgeT },
                        Child = left
                    },
                    new Container
                    {
                        RelativeSizeAxes = Axes.Y,
                        Width = edgeT,
                        Anchor = Anchor.TopRight,
                        Origin = Anchor.TopRight,
                        Padding = new MarginPadding { Vertical = edgeT },
                        Child = right
                    }
                };
            }

            public void SetBorderColour(Color4 colour)
            {
                foreach (var b in edgeBoxes)
                    b.Colour = colour;
            }
        }

        private readonly record struct KeyCapVisual(
            Container Container,
            Box Bg,
            SpriteText Label,
            SpriteText CountText,
            Box[]? TrailPool,
            SquareBorderOverlay? SquareBorder);

        private sealed class OverlayThemePalette
        {
            public string Name { get; init; } = "argon_lazer";
            public bool IsLight { get; init; }
            public Color4 CardBg { get; init; }
            public Color4 CardBgAlt { get; init; }
            public Color4 Border { get; init; }
            public Color4 TextPrimary { get; init; }
            public Color4 TextMuted { get; init; }
            public Color4 Accent { get; init; }
            public Color4 AccentSecondary { get; init; }
            public Color4 BarPlayed { get; init; }
            public Color4 BarUnplayed { get; init; }
            public Color4 PlayheadColor { get; init; }
            public Color4 MeanNeedleColor { get; init; }
            public Color4 ErrorBarTrack { get; init; }
            public Color4 ColourMax { get; init; }
            public Color4 Colour300 { get; init; }
            public Color4 Colour200 { get; init; }
            public Color4 Colour100 { get; init; }
            public Color4 Colour50 { get; init; }
            public Color4 ColourMiss { get; init; }
            public Color4 ShadowColor { get; init; }
            public float GlowIntensity { get; init; }
        }

        #endregion
    }
}
