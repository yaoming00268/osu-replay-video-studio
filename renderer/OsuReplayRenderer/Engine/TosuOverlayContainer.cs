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
using osu.Game.Rulesets.Scoring;
using osu.Game.Screens.Play;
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
        private readonly OverlayThemePalette theme;

        // ScoreProcessor reflection hook state
        private static readonly BindingFlags MemberFlags =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;

        private Player? hookedPlayer;
        private ScoreProcessor? hookedScoreProcessor;
        private Action<JudgementResult>? judgementAction;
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

        // Adaptive layout tracking
        private float lastDrawWidth = -1f;
        private float lastDrawHeight = -1f;
        private float currentBaseScale = 1f;

        // Widget containers
        private readonly List<WidgetSlot> widgetSlots = new();
        private WidgetCard? danCard;
        private WidgetCard? urCard;
        private WidgetCard? ppCard;
        private WidgetCard? strainCard;
        private WidgetCard? kpsCard;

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

        // Base unscaled reference sizes
        private const float DanWidth = 286f;
        private const float UrWidth = 308f;
        private const float PpWidth = 286f;
        private const float StrainWidth = 310f;
        private const float KpsWidth = 178f;
        private const float SafeScreenMargin = 14f;
        private const float MaxWidthFraction = 0.90f;

        private const double KpsWindowMs = 1000.0;
        private const double ErrorFadeWindowMs = 5500.0;

        public TosuOverlayContainer(
            TosuOverlayConfig cfg,
            BeatmapAnalysisInfo analysis,
            Ruleset ruleset,
            IReadOnlyList<Mod> mods,
            string? comparisonLabel = null)
        {
            this.cfg = cfg ?? throw new ArgumentNullException(nameof(cfg));
            this.analysis = analysis ?? throw new ArgumentNullException(nameof(analysis));
            this.ruleset = ruleset ?? throw new ArgumentNullException(nameof(ruleset));
            this.mods = mods ?? Array.Empty<Mod>();
            this.comparisonLabel = string.IsNullOrWhiteSpace(comparisonLabel) ? null : comparisonLabel.Trim();

            theme = ResolveTheme(this.cfg.Theme);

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
                UnhookCurrentPlayer();
                return;
            }

            if (ReferenceEquals(hookedPlayer, player) && hookedScoreProcessor != null)
                return;

            var scoreProcessor = TryGetScoreProcessor(player);
            if (scoreProcessor == null)
                return;

            if (ReferenceEquals(hookedScoreProcessor, scoreProcessor))
            {
                hookedPlayer = player;
                return;
            }

            UnhookCurrentPlayer();

            hookedPlayer = player;
            hookedScoreProcessor = scoreProcessor;

            judgementAction = res => OnNewJudgement(hookedScoreProcessor, res);
            try
            {
                hookedScoreProcessor.NewJudgement += judgementAction;
            }
            catch
            {
                // Keep replay playback resilient even if a custom ruleset overrides event access.
                judgementAction = null;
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

        protected override void Update()
        {
            base.Update();

            if (!cfg.Enabled)
                return;

            // Preserve user's normalized alpha cleanly (avoid double-fading text when CardBgOpacity is low)
            Alpha = Clamp01((float)cfg.Opacity);

            // Detect DrawWidth/DrawHeight changes and apply aspect-ratio adaptive layout
            if (DrawWidth > 1f && DrawHeight > 1f)
            {
                if (Math.Abs(DrawWidth - lastDrawWidth) > 0.5f || Math.Abs(DrawHeight - lastDrawHeight) > 0.5f)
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
            double dt = Math.Clamp(Clock.ElapsedFrameTime, 0.0, 100.0);
            double lerpFactor = 1.0 - Math.Exp(-dt / 95.0);
            double fastLerp = 1.0 - Math.Exp(-dt / 55.0);

            PruneSlidingWindows(currentGameplayTimeMs);

            double liveKps = ComputeLiveKps();
            if (liveKps > peakKps)
                peakKps = liveKps;

            displayedKps += (liveKps - displayedKps) * fastLerp;
            if (Math.Abs(displayedKps) < 0.01)
                displayedKps = 0;

            displayedPp += (livePp - displayedPp) * lerpFactor;

            double targetUr = ComputeUnstableRate(out double meanErr, out double stdDev);
            displayedUr += (targetUr - displayedUr) * lerpFactor;
            displayedMeanError += (meanErr - displayedMeanError) * lerpFactor;

            UpdatePpWidget();
            UpdateUrWidget(stdDev, meanErr);
            UpdateStrainWidget();
            UpdateKpsWidget(fastLerp);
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
            if (hookedScoreProcessor != null && judgementAction != null)
            {
                try
                {
                    hookedScoreProcessor.NewJudgement -= judgementAction;
                }
                catch { }
            }

            hookedScoreProcessor = null;
            hookedPlayer = null;
            judgementAction = null;
        }

        private void OnNewJudgement(object? sender, JudgementResult result)
        {
            if (result == null)
                return;

            // Strict primary hit-result filtering
            if (!IsPrimaryHitResult(result.Type))
                return;

            double timeMs = result.HitObject?.StartTime ?? currentGameplayTimeMs;
            double timeOffsetMs = result.TimeOffset;

            lock (pendingLock)
            {
                pendingJudgements.Add(new CapturedJudgement(result.Type, timeMs, timeOffsetMs));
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

            RecomputeAccuracyAndPp();
        }

        private void ApplyJudgement(CapturedJudgement j)
        {
            switch (j.Result)
            {
                case HitResult.Perfect:
                    countPerfect++;
                    currentCombo++;
                    hitTimestampsMs.Add(j.TimeMs);
                    if (double.IsFinite(j.TimeOffsetMs))
                        AddHitError(j.TimeMs, j.TimeOffsetMs, j.Result);
                    break;

                case HitResult.Great:
                    countGreat++;
                    currentCombo++;
                    hitTimestampsMs.Add(j.TimeMs);
                    if (double.IsFinite(j.TimeOffsetMs))
                        AddHitError(j.TimeMs, j.TimeOffsetMs, j.Result);
                    break;

                case HitResult.Good:
                    countGood++;
                    currentCombo++;
                    hitTimestampsMs.Add(j.TimeMs);
                    if (double.IsFinite(j.TimeOffsetMs))
                        AddHitError(j.TimeMs, j.TimeOffsetMs, j.Result);
                    break;

                case HitResult.Ok:
                    countOk++;
                    currentCombo++;
                    hitTimestampsMs.Add(j.TimeMs);
                    if (double.IsFinite(j.TimeOffsetMs))
                        AddHitError(j.TimeMs, j.TimeOffsetMs, j.Result);
                    break;

                case HitResult.Meh:
                    countMeh++;
                    currentCombo++;
                    hitTimestampsMs.Add(j.TimeMs);
                    if (double.IsFinite(j.TimeOffsetMs))
                        AddHitError(j.TimeMs, j.TimeOffsetMs, j.Result);
                    break;

                case HitResult.Miss:
                    countMiss++;
                    currentCombo = 0;
                    break;
            }

            if (currentCombo > maxCombo)
                maxCombo = currentCombo;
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
            if (hookedScoreProcessor == null)
                return;

            try
            {
                // Keep combo/accuracy grounded in ScoreProcessor when judgement events lag behind on seek
                int spCombo = hookedScoreProcessor.Combo.Value;
                if (spCombo > currentCombo && spCombo > 0)
                    currentCombo = spCombo;

                int spHighest = hookedScoreProcessor.HighestCombo.Value;
                if (spHighest > maxCombo)
                    maxCombo = spHighest;

                int totalPrimary = GetTotalJudgements();
                if (totalPrimary == 0 && hookedScoreProcessor.Accuracy.Value > 0)
                    currentAccuracy = Math.Clamp(hookedScoreProcessor.Accuracy.Value, 0.0, 1.0);
            }
            catch
            {
                // Graceful fallback
            }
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
                danCard = BuildDanWidget();
                AddWidget(danCard, DanWidth, cfg.DanPosition, cfg.DanOffsetX, cfg.DanOffsetY, cfg.DanNormX, cfg.DanNormY, cfg.DanOpacity);
            }

            if (cfg.ShowUrOverlay)
            {
                urCard = BuildUrWidget();
                AddWidget(urCard, UrWidth, cfg.UrPosition, cfg.UrOffsetX, cfg.UrOffsetY, cfg.UrNormX, cfg.UrNormY, cfg.UrOpacity);
            }

            if (cfg.ShowPpCounter)
            {
                ppCard = BuildPpWidget();
                AddWidget(ppCard, PpWidth, cfg.PpPosition, cfg.PpOffsetX, cfg.PpOffsetY, cfg.PpNormX, cfg.PpNormY, cfg.PpOpacity);
            }

            if (cfg.ShowStrainGraph)
            {
                strainCard = BuildStrainWidget();
                AddWidget(strainCard, StrainWidth, cfg.StrainPosition, cfg.StrainOffsetX, cfg.StrainOffsetY, cfg.StrainNormX, cfg.StrainNormY, cfg.StrainOpacity);
            }

            if (cfg.ShowKpsCounter)
            {
                kpsCard = BuildKpsWidget();
                AddWidget(kpsCard, KpsWidth, cfg.KpsPosition, cfg.KpsOffsetX, cfg.KpsOffsetY, cfg.KpsNormX, cfg.KpsNormY, cfg.KpsOpacity);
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
            double widgetOpacity)
        {
            card.Alpha = Clamp01((float)widgetOpacity);
            Add(card);
            widgetSlots.Add(new WidgetSlot(card, baseWidth, position, (float)offsetX, (float)offsetY, (float)normX, (float)normY));
        }

        private WidgetCard CreateCardShell(float width)
        {
            float corner = Math.Clamp((float)cfg.CornerRadius, 0f, 36f);
            float bgAlpha = Clamp01((float)cfg.CardBgOpacity);
            float borderAlpha = Clamp01((float)cfg.BorderOpacity);

            return new WidgetCard(width, corner, bgAlpha, borderAlpha, theme);
        }

        // 1) DAN / DIFFICULTY CARD: colored badge pill + star pill + mod badges
        private WidgetCard BuildDanWidget()
        {
            var card = CreateCardShell(DanWidth);

            string danText = !string.IsNullOrWhiteSpace(cfg.CustomDanLabel)
                ? cfg.CustomDanLabel.Trim()
                : (!string.IsNullOrWhiteSpace(analysis.DanLabel) ? analysis.DanLabel.Trim() : "UNRANKED");

            string patternTag = analysis.PatternTag?.Trim() ?? string.Empty;
            double sr = analysis.ModdedStarRating;
            Color4 starColor = GetStarRatingColor(sr);
            Color4 danBadgeColor = GetDanBadgeColor(danText, theme);

            var topBadges = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(6f, 4f),
                Children = new Drawable[]
                {
                    CreatePillBadge(danText.ToUpperInvariant(), danBadgeColor, GetReadableTextOn(danBadgeColor), 12f, true),
                    CreatePillBadge($"★ {sr:0.00}", WithAlpha(starColor, theme.IsLight ? 0.20f : 0.24f), theme.IsLight ? Darken(starColor, 0.35f) : Brighten(starColor, 0.25f), 11.5f, true, WithAlpha(starColor, 0.55f))
                }
            };

            if (!string.IsNullOrEmpty(patternTag))
            {
                topBadges.Add(CreatePillBadge(
                    patternTag,
                    WithAlpha(theme.AccentSecondary, theme.IsLight ? 0.16f : 0.20f),
                    theme.IsLight ? Darken(theme.AccentSecondary, 0.30f) : Brighten(theme.AccentSecondary, 0.25f),
                    10.5f,
                    false));
            }

            var modRow = new FillFlowContainer
            {
                RelativeSizeAxes = Axes.X,
                AutoSizeAxes = Axes.Y,
                Direction = FillDirection.Horizontal,
                Spacing = new Vector2(4f, 4f)
            };

            var activeAcronyms = mods
                .Select(m => m.Acronym?.ToUpperInvariant())
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .Distinct()
                .ToList();

            if (activeAcronyms.Count == 0)
            {
                modRow.Add(CreatePillBadge("NM", WithAlpha(theme.TextMuted, 0.16f), theme.TextMuted, 10f, true));
            }
            else
            {
                foreach (var acr in activeAcronyms)
                {
                    Color4 mc = GetModColor(acr!);
                    modRow.Add(CreatePillBadge(
                        acr!,
                        WithAlpha(mc, theme.IsLight ? 0.18f : 0.24f),
                        theme.IsLight ? Darken(mc, 0.32f) : Brighten(mc, 0.28f),
                        10f,
                        true,
                        WithAlpha(mc, 0.45f)));
                }
            }

            string bpmText = $"{analysis.ModdedBpm:0.#} BPM";
            string statsLeft = $"AR {analysis.Ar:0.#}  CS {analysis.Cs:0.#}  OD {analysis.Od:0.#}  HP {analysis.Hp:0.#}";

            danMetaRightText = new SpriteText
            {
                Anchor = Anchor.CentreRight,
                Origin = Anchor.CentreRight,
                Text = bpmText,
                Font = TabularFont(11f, true),
                Colour = theme.TextPrimary
            };

            card.Body.AddRange(new Drawable[]
            {
                topBadges,
                modRow,
                new Container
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
                }
            });

            return card;
        }

        // 2) UR OVERLAY: rounded pill error bar + alpha-faded ticks + mean needle
        private WidgetCard BuildUrWidget()
        {
            var card = CreateCardShell(UrWidth);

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
                    RelativeSizeAxes = Axes.Both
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
                        EdgeEffect = new EdgeEffectParameters
                        {
                            Type = EdgeEffectType.Glow,
                            Colour = WithAlpha(theme.MeanNeedleColor, 0.55f),
                            Radius = 5f,
                            Roundness = 2f
                        },
                        Child = meanNeedleBox
                    }
                };

                var pillBar = new Container
                {
                    RelativeSizeAxes = Axes.X,
                    Height = 22f,
                    Margin = new MarginPadding { Top = 2f },
                    Children = new Drawable[]
                    {
                        new CircularContainer
                        {
                            RelativeSizeAxes = Axes.X,
                            Height = 12f,
                            Anchor = Anchor.Centre,
                            Origin = Anchor.Centre,
                            Masking = true,
                            BorderThickness = 1f,
                            BorderColour = WithAlpha(theme.Border, Math.Clamp((float)cfg.BorderOpacity * 0.7f, 0.08f, 0.6f)),
                            Children = new Drawable[]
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
                            }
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
            var card = CreateCardShell(PpWidth);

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
                    true));
            }

            card.Body.Add(subRow);

            if (cfg.ShowHitCounts)
            {
                var divider = new Box
                {
                    RelativeSizeAxes = Axes.X,
                    Height = 1f,
                    Margin = new MarginPadding { Vertical = 2f },
                    Colour = WithAlpha(theme.Border, Math.Clamp((float)cfg.BorderOpacity * 0.65f, 0.10f, 0.45f))
                };
                card.Body.Add(divider);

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
            var card = CreateCardShell(StrainWidth);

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
                CornerRadius = Math.Min(6f, Math.Max(2f, (float)cfg.CornerRadius * 0.45f)),
                Child = new Box
                {
                    RelativeSizeAxes = Axes.Both,
                    Colour = WithAlpha(theme.CardBgAlt, 0.55f)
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
            var card = CreateCardShell(KpsWidth);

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

            var barTrack = new CircularContainer
            {
                RelativeSizeAxes = Axes.X,
                Height = 8f,
                Masking = true,
                CornerRadius = 4f,
                Margin = new MarginPadding { Top = 2f },
                Children = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = WithAlpha(theme.CardBgAlt, 0.85f)
                    },
                    kpsBarFill,
                    kpsPeakMarker
                }
            };

            card.Body.Add(barTrack);
            return card;
        }

        private static Drawable CreatePillBadge(
            string text,
            Color4 bg,
            Color4 fg,
            float fontSize,
            bool bold,
            Color4? borderColor = null)
        {
            var pill = new CircularContainer
            {
                AutoSizeAxes = Axes.Both,
                Masking = true,
                BorderThickness = borderColor.HasValue ? 1f : 0f,
                BorderColour = borderColor ?? Color4.Transparent,
                Children = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = bg
                    },
                    new SpriteText
                    {
                        Text = text,
                        Font = UiFont(fontSize, bold),
                        Colour = fg,
                        Margin = new MarginPadding { Horizontal = 8f, Vertical = 3f }
                    }
                }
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
                float widgetScale = currentBaseScale;
                if (slot.BaseWidth > 0f && widgetScale * slot.BaseWidth > maxAllowedWidth)
                    widgetScale = Math.Max(0.25f, maxAllowedWidth / slot.BaseWidth);

                slot.Card.Scale = new Vector2(widgetScale);

                float halfW = slot.BaseWidth * widgetScale * 0.5f;
                float estHeight = Math.Max(slot.Card.DrawHeight, slot.Card.Height > 0 ? slot.Card.Height : 72f);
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
                .Replace("_", "-")
                .Replace(" ", "-");

            return normalized switch
            {
                "top-left" or "tl" => Anchor.TopLeft,
                "top-center" or "top-centre" or "tc" => Anchor.TopCentre,
                "top-right" or "tr" => Anchor.TopRight,
                "center-left" or "centre-left" or "cl" or "middle-left" => Anchor.CentreLeft,
                "center" or "centre" or "c" or "middle" => Anchor.Centre,
                "center-right" or "centre-right" or "cr" or "middle-right" => Anchor.CentreRight,
                "bottom-left" or "bl" => Anchor.BottomLeft,
                "bottom-center" or "bottom-centre" or "bc" => Anchor.BottomCentre,
                "bottom-right" or "br" => Anchor.BottomRight,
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

        private void RecomputeAccuracyAndPp()
        {
            int total = GetTotalJudgements();
            if (total <= 0)
            {
                currentAccuracy = 1.0;
                livePp = 0;
                return;
            }

            double weightedHits =
                (countPerfect + countGreat) * 300.0 +
                countGood * 200.0 +
                countOk * 100.0 +
                countMeh * 50.0;

            currentAccuracy = Math.Clamp(weightedHits / (total * 300.0), 0.0, 1.0);

            // Smooth progressive PP approximation anchored to analysis.MaxSsPp
            double maxSs = analysis.MaxSsPp > 0 ? analysis.MaxSsPp : Math.Pow(Math.Max(1.0, analysis.ModdedStarRating), 2.1) * 14.0;
            double progress = analysis.BeatmapLengthMs > 0
                ? Math.Clamp(currentGameplayTimeMs / analysis.BeatmapLengthMs, 0.0, 1.0)
                : Math.Clamp(total / 200.0, 0.0, 1.0);

            double accScale = Math.Pow(currentAccuracy, 3.2);
            double missPenalty = Math.Pow(0.97, countMiss);
            double ramp = 0.12 + 0.88 * Math.Pow(Math.Max(progress, 0.02), 0.65);

            livePp = Math.Max(0.0, maxSs * accScale * missPenalty * ramp);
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

            if (ppValueText != null)
                ppValueText.Text = $"{Math.Round(displayedPp):0} pp";

            if (ppAccText != null)
                ppAccText.Text = $"{currentAccuracy * 100.0:0.00}%";

            if (ppComboText != null)
                ppComboText.Text = $"{currentCombo}x";

            if (bucketMaxText != null) bucketMaxText.Text = countPerfect.ToString(CultureInfo.InvariantCulture);
            if (bucket300Text != null) bucket300Text.Text = countGreat.ToString(CultureInfo.InvariantCulture);
            if (bucket200Text != null) bucket200Text.Text = countGood.ToString(CultureInfo.InvariantCulture);
            if (bucket100Text != null) bucket100Text.Text = countOk.ToString(CultureInfo.InvariantCulture);
            if (bucket50Text != null) bucket50Text.Text = countMeh.ToString(CultureInfo.InvariantCulture);
            if (bucketMissText != null) bucketMissText.Text = countMiss.ToString(CultureInfo.InvariantCulture);
        }

        private void UpdateUrWidget(double stdDevMs, double meanMs)
        {
            if (urCard == null)
                return;

            if (urValueText != null)
                urValueText.Text = $"{displayedUr:0.00} UR";

            if (urMeanText != null)
            {
                string sign = meanMs > 0.05 ? "+" : string.Empty;
                urMeanText.Text = $"{sign}{displayedMeanError:0.0} ms";
                urMeanText.Colour = Math.Abs(displayedMeanError) <= 5.0
                    ? theme.Colour300
                    : (displayedMeanError < 0 ? theme.Colour100 : theme.Colour50);
            }

            if (urStdText != null)
                urStdText.Text = $"σ {stdDevMs:0.0}ms";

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
                strainPlayhead.X = progress;

            if (strainTimeText != null)
                strainTimeText.Text = $"{FormatTime(currentGameplayTimeMs)} / {FormatTime(totalMs)}";

            if (strainCurrentText != null && timedStrains.Count > 0)
            {
                double liveSr = LookupTimedStarRating(currentGameplayTimeMs);
                if (liveSr > 0)
                    strainCurrentText.Text = $"STRAIN  ★ {liveSr:0.00}  ({analysis.PeakNps:0.0} PK)";
            }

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

            if (kpsValueText != null)
                kpsValueText.Text = $"{displayedKps:0.0}";

            if (kpsPeakText != null)
                kpsPeakText.Text = $"PK {peakKps:0.0}";

            if (kpsHitsText != null)
                kpsHitsText.Text = $"{GetTotalJudgements()} HITS";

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
            if (u.Contains("DELTA") || u.Contains("EPSILON") || u.Contains("OMEGA") || u.Contains("TACHYON") || u.Contains("LUMINOUS"))
                return Hex("#F43F5E");
            if (u.Contains("GAMMA") || u.Contains("BETA"))
                return Hex("#A855F7");
            if (u.Contains("ALPHA") || u.Contains("10TH") || u.Contains("9TH"))
                return Hex("#3B82F6");
            if (u.Contains("8TH") || u.Contains("7TH") || u.Contains("6TH") || u.Contains("5TH"))
                return Hex("#10B981");
            if (u.Contains("4TH") || u.Contains("3RD") || u.Contains("2ND") || u.Contains("1ST"))
                return Hex("#F59E0B");
            return palette.Accent;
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

        private static FontUsage UiFont(float size, bool bold)
            => OsuFont.GetFont(size: size, weight: bold ? FontWeight.Bold : FontWeight.Regular);

        private static FontUsage TabularFont(float size, bool bold)
            => OsuFont.GetFont(size: size, weight: bold ? FontWeight.Bold : FontWeight.Regular, fixedWidth: true);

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
                BorderThickness = borderOpacity > 0.01f ? 1.25f : 0f;
                BorderColour = WithAlpha(theme.Border, borderOpacity);
                EdgeEffect = new EdgeEffectParameters
                {
                    Type = EdgeEffectType.Shadow,
                    Colour = WithAlpha(theme.ShadowColor, theme.IsLight ? 0.16f : 0.42f),
                    Offset = new Vector2(0f, 4f),
                    Radius = 12f,
                    Roundness = cornerRadius
                };

                Body = new FillFlowContainer
                {
                    RelativeSizeAxes = Axes.X,
                    AutoSizeAxes = Axes.Y,
                    Direction = FillDirection.Vertical,
                    Spacing = new Vector2(0f, 5f),
                    Padding = new MarginPadding { Horizontal = 12f, Vertical = 10f }
                };

                Children = new Drawable[]
                {
                    new Box
                    {
                        RelativeSizeAxes = Axes.Both,
                        Colour = WithAlpha(theme.CardBg, cardBgOpacity)
                    },
                    Body
                };
            }
        }

        private readonly record struct WidgetSlot(
            WidgetCard Card,
            float BaseWidth,
            string? LegacyPosition,
            float OffsetX,
            float OffsetY,
            float NormX,
            float NormY);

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
