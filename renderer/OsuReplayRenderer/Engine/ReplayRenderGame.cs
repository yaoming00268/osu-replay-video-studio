using System.IO.Compression;
using System.Reflection;
using osu.Framework.Allocation;
using osu.Framework.Bindables;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Textures;
using osu.Framework.Screens;
using osu.Framework.Timing;
using osu.Game;
using osu.Game.Beatmaps;
using osu.Game.Configuration;
using osu.Game.Database;
using osu.Game.Online;
using osu.Game.Online.API.Requests.Responses;
using osu.Game.Online.Leaderboards;
using osu.Game.Overlays;
using osu.Game.Rulesets;
using osu.Game.Rulesets.Difficulty;
using osu.Game.Rulesets.Mania;
using osu.Game.Rulesets.Mania.Configuration;
using osu.Game.Rulesets.Mania.UI;
using osu.Game.Rulesets.Mods;
using osu.Game.Scoring;
using osu.Game.Screens;
using osu.Game.Screens.Backgrounds;
using osu.Game.Screens.Play;
using osu.Game.Screens.Play.HUD;
using osu.Game.Screens.Ranking;
using osu.Game.Screens.RankingV2;
using osu.Game.Skinning;
using OsuReplayRenderer.DataSources;
using OsuReplayRenderer.Models;

namespace OsuReplayRenderer.Engine;

public enum RenderLifecyclePhase
{
    Loading,
    Playing,
    TransitioningToResults,
    ShowingResults,
    Finished
}

/// <summary>
/// Subclass of osu!lazer's ReplayPlayer customized for clean video recording (hides interactive replay controls if configured,
/// reports completion & results transition).
/// </summary>
public sealed partial class RenderReplayPlayer : ReplayPlayer
{
    private static readonly FieldInfo? GameplayClockField =
        typeof(GameplayClockContainer).GetField("GameplayClock", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    private static readonly FieldInfo? DecoupledTrackField =
        typeof(FramedBeatmapClock).GetField("decoupledTrack", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? InterpolatedTrackField =
        typeof(FramedBeatmapClock).GetField("interpolatedTrack", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? DecouplingRealtimeRefField =
        typeof(DecouplingFramedClock).GetField("realtimeReferenceClock", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? DecouplingLastRefTimeField =
        typeof(DecouplingFramedClock).GetField("lastReferenceTime", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? InterpolatingRealtimeClockField =
        typeof(InterpolatingFramedClock).GetField("realtimeClock", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly PropertyInfo? AllowableErrorProp =
        typeof(InterpolatingFramedClock).GetProperty("AllowableErrorMilliseconds", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    private static readonly PropertyInfo? ShouldValidateRateProp =
        typeof(MasterGameplayClockContainer).GetProperty("ShouldValidatePlaybackRate", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    private static readonly PropertyInfo? InternalChildrenProp =
        typeof(CompositeDrawable).GetProperty("InternalChildren", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    private static readonly FieldInfo? PlayfieldSkinLayerField =
        typeof(HUDOverlay).GetField("PlayfieldSkinLayer", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    private readonly bool showReplaySettings;
    private readonly ManualClock? deterministicClock;
    private readonly string effectiveScoringVersion;
    private readonly int rulesetId;
    private readonly bool suppressLazerHud;
    private readonly Mod[]? originalMods;
    private readonly WorkingBeatmap? workingBeatmapForPp;
    private readonly Ruleset? rulesetForPp;
    private NativeUnmodifiedPpTracker? nativePpTracker;
    private ManiaV1ScoreTracker? maniaV1Tracker;
    private readonly List<PerformancePointsCounter> hudPpCounters = new();
    private readonly HashSet<PerformancePointsCounter> hookedHudPpCounters = new(ReferenceEqualityComparer.Instance);
    private readonly List<Drawable> suppressedLazerHudDrawables = new();
    private readonly HashSet<Drawable> suppressedLazerHudSet = new(ReferenceEqualityComparer.Instance);
    private int lazerHudScanCooldownFrames;
    private int lazerHudUpdateCount;
    private bool loggedLazerHudSuppression;
    private bool syncingHudPp;
    private int hudScanCooldownFrames;
    private bool pushedResults;

    public NativeUnmodifiedPpTracker? NativePpTracker => nativePpTracker;
    public bool HasEnteredGameplay { get; private set; }
    public bool HasCompletedGameplay { get; private set; }
    public bool DeterministicClockBound { get; private set; }
    public double GameplayElapsedMs => GameplayClockContainer?.CurrentTime ?? 0;

    public RenderReplayPlayer(
        Score score,
        PlayerConfiguration configuration,
        bool showReplaySettings,
        ManualClock? deterministicClock = null,
        string effectiveScoringVersion = "auto",
        int rulesetId = 0,
        Mod[]? originalMods = null,
        WorkingBeatmap? workingBeatmap = null,
        Ruleset? ruleset = null)
        : base(score, configuration)
    {
        this.showReplaySettings = showReplaySettings;
        this.deterministicClock = deterministicClock;
        this.effectiveScoringVersion = effectiveScoringVersion;
        this.rulesetId = rulesetId;
        suppressLazerHud = ScoringVersionHelper.ShouldSuppressLazerHud(effectiveScoringVersion);
        this.originalMods = originalMods;
        workingBeatmapForPp = workingBeatmap;
        rulesetForPp = ruleset;
    }

    public void BindDeterministicClock(ManualClock? clockOverride = null)
    {
        if (DeterministicClockBound)
            return;

        var clock = clockOverride ?? deterministicClock;
        if (clock == null || GameplayClockContainer == null)
            return;

        try
        {
            if (GameplayClockContainer is MasterGameplayClockContainer mgcc && ShouldValidateRateProp?.CanWrite == true)
                ShouldValidateRateProp.SetValue(mgcc, false);

            var gameplayClock = GameplayClockField?.GetValue(GameplayClockContainer) as FramedBeatmapClock;
            if (gameplayClock == null)
                return;

            // Replace BOTH internal wall-clock StopwatchClocks inside FramedBeatmapClock so that
            // any SyncActiveVideos() sleep, CPU/GPU jitter, or low-mode delay causes 0.00ms gameplay stutter!
            bool decoupledBound = false;
            if (DecoupledTrackField?.GetValue(gameplayClock) is DecouplingFramedClock decoupled &&
                DecouplingRealtimeRefField != null)
            {
                DecouplingRealtimeRefField.SetValue(decoupled, clock);
                DecouplingLastRefTimeField?.SetValue(decoupled, (double?)clock.CurrentTime);
                decoupledBound = true;
            }

            bool interpolatedBound = false;
            if (InterpolatedTrackField?.GetValue(gameplayClock) is InterpolatingFramedClock interpolated &&
                InterpolatingRealtimeClockField != null)
            {
                var detFramed = new FramedClock(clock);
                detFramed.ProcessFrame();
                InterpolatingRealtimeClockField.SetValue(interpolated, detFramed);
                if (AllowableErrorProp?.CanWrite == true)
                    AllowableErrorProp.SetValue(interpolated, 0.0);
                interpolatedBound = true;
            }

            DeterministicClockBound = true;
            if (decoupledBound && interpolatedBound)
            {
                IpcReporter.Status("clock", "Gameplay clock locked to deterministic frame clock (0ms jitter)");
            }
            else
            {
                IpcReporter.Status("clock",
                    $"Warning: Deterministic clock partially bound (decoupled={decoupledBound}, interpolated={interpolatedBound}); osu!lazer internal clock fields may have changed.");
            }
        }
        catch (Exception ex)
        {
            DeterministicClockBound = true;
            IpcReporter.Status("clock", $"Warning: Could not fully bind deterministic gameplay clock: {ex.Message}");
        }
    }

    protected override void LoadComplete()
    {
        base.LoadComplete();
        BindDeterministicClock();

        var activeMods = Score?.ScoreInfo?.Mods ?? Array.Empty<Mod>();
        IBeatmap? livePlayable = ScoreProcessor?.Beatmap.Value
            ?? DrawableRuleset?.GetType().GetProperty("Beatmap")?.GetValue(DrawableRuleset) as IBeatmap;
        double effectiveOd = livePlayable?.Difficulty.OverallDifficulty ?? double.NaN;
        if (!double.IsFinite(effectiveOd) && Beatmap.Value != null)
            effectiveOd = Beatmap.Value.BeatmapInfo.Difficulty.OverallDifficulty;

        // Attach NativeUnmodifiedPpTracker BEFORE ManiaV1ScoreTracker so it receives raw judgements first
        // and preserves the replay's unmodified PP when scoring_version != "auto".
        if (effectiveScoringVersion != "auto" &&
            ScoreProcessor != null &&
            workingBeatmapForPp != null &&
            rulesetForPp != null &&
            originalMods != null)
        {
            try
            {
                nativePpTracker = new NativeUnmodifiedPpTracker(
                    ScoreProcessor,
                    workingBeatmapForPp,
                    rulesetForPp,
                    originalMods,
                    activeMods,
                    rulesetId,
                    effectiveOd);
                IpcReporter.Status("scoring",
                    $"Attached NativeUnmodifiedPpTracker (preserving unmodified PP for scoring_version={effectiveScoringVersion})");
            }
            catch (Exception ex)
            {
                IpcReporter.Status("scoring", $"Warning: Failed to attach NativeUnmodifiedPpTracker: {ex.Message}");
            }
        }

        if (rulesetId == 3 &&
            string.Equals(effectiveScoringVersion, "v1", StringComparison.OrdinalIgnoreCase) &&
            ScoreProcessor != null &&
            Beatmap.Value != null)
        {
            try
            {
                var rulesetInfo = Beatmap.Value.BeatmapInfo.Ruleset;
                // Use the exact live playable beatmap instance judged by ScoreProcessor so ReferenceEquals
                // lookup for HoldNote Head/Body/Tail sub-objects matches 100% of judgements.
                bool usedLive = livePlayable != null;
                var playable = livePlayable ?? Beatmap.Value.GetPlayableBeatmap(
                    Dependencies.Get<RulesetStore>().GetRuleset(3) ?? rulesetInfo,
                    activeMods);
                double v1Od = playable.Difficulty.OverallDifficulty;
                if (!double.IsFinite(v1Od))
                    v1Od = Beatmap.Value.BeatmapInfo.Difficulty.OverallDifficulty;
                maniaV1Tracker = new ManiaV1ScoreTracker(ScoreProcessor, playable, activeMods, v1Od);
                IpcReporter.Status(
                    "scoring",
                    $"Active scoring engine: osu!mania ScoreV1 (liveBeatmap={usedLive}, totalV1Notes={maniaV1Tracker.TotalV1Notes}, rice={maniaV1Tracker.RiceNoteCount}, ln={maniaV1Tracker.HoldNoteCount}, od={v1Od:0.##})");
            }
            catch (Exception ex)
            {
                IpcReporter.Status("scoring", $"Warning: Failed to attach ManiaV1ScoreTracker: {ex.Message}");
            }
        }

        if (!showReplaySettings && ReplayOverlay != null)
        {
            ReplayOverlay.Alpha = 0;
        }

        if (!suppressLazerHud)
            SyncHudPerformanceCounters();
        else
            SuppressLazerHudElements();
    }

    private void SuppressLazerHudElements()
    {
        if (!suppressLazerHud || HUDOverlay == null)
            return;

        lazerHudUpdateCount++;

        if (HUDOverlay.ModDisplay != null)
            TrackSuppressedHudDrawable(HUDOverlay.ModDisplay);
        if (HUDOverlay.HoldToQuit != null)
            TrackSuppressedHudDrawable(HUDOverlay.HoldToQuit);

        if (lazerHudScanCooldownFrames <= 0)
        {
            // Scan frequently during early async skin loading, then back off to every 60 frames
            lazerHudScanCooldownFrames = lazerHudUpdateCount <= 120 ? 10 : 60;
            ScanAndSuppressLazerHud(HUDOverlay);

            if (!loggedLazerHudSuppression && suppressedLazerHudDrawables.Count > 0 && lazerHudUpdateCount >= 12)
            {
                loggedLazerHudSuppression = true;
                IpcReporter.Status(
                    "hud",
                    $"Suppressed {suppressedLazerHudDrawables.Count} osu!lazer-style HUD/leaderboard components for scoring_version={effectiveScoringVersion}");
            }
        }
        else
        {
            lazerHudScanCooldownFrames--;
        }

        for (int i = 0; i < suppressedLazerHudDrawables.Count; i++)
        {
            var d = suppressedLazerHudDrawables[i];
            if (d.Alpha != 0f)
                d.Alpha = 0f;
            if (d.AlwaysPresent)
                d.AlwaysPresent = false;
        }
    }

    private void TrackSuppressedHudDrawable(Drawable d)
    {
        if (suppressedLazerHudSet.Add(d))
            suppressedLazerHudDrawables.Add(d);

        d.Alpha = 0f;
        d.AlwaysPresent = false;
    }

    private void ScanAndSuppressLazerHud(Drawable root)
    {
        if (HUDOverlay != null && ReferenceEquals(root, PlayfieldSkinLayerField?.GetValue(HUDOverlay)))
            return;

        if (root is FailingLayer)
            return;

        if (!ReferenceEquals(root, HUDOverlay))
        {
            if (suppressedLazerHudSet.Contains(root))
                return;

            if (IsLazerStyleHudElement(root))
            {
                TrackSuppressedHudDrawable(root);
                return;
            }
        }

        if (root is CompositeDrawable composite)
        {
            try
            {
                if (InternalChildrenProp?.GetValue(composite) is IReadOnlyList<Drawable> children)
                {
                    for (int i = 0; i < children.Count; i++)
                        ScanAndSuppressLazerHud(children[i]);
                }
            }
            catch { }
        }
    }

    private static bool IsLazerStyleHudElement(Drawable d)
    {
        var type = d.GetType();
        string typeName = type.Name;

        // Strictly preserve all legacy/osu!stable skin HUD components
        if (typeName.StartsWith("Legacy", StringComparison.Ordinal))
            return false;

        // Explicitly suppress lazer leaderboard, mods, quit prompt, spectator list, PP & stats widgets
        if (d is DrawableGameplayLeaderboard ||
            d is ModDisplay ||
            d is SkinnableModDisplay ||
            d is HoldForMenuButton ||
            d is SpectatorList ||
            d is PerformancePointsCounter ||
            d is UnstableRateCounter ||
            d is BPMCounter ||
            d is LongestComboCounter ||
            d is MatchScoreDisplay ||
            d is PlayerAvatar ||
            d is PlayerFlag ||
            d is PlayerTeamFlag ||
            d is KeyCounterDisplay)
        {
            return true;
        }

        string ns = type.Namespace ?? string.Empty;
        if (ns.StartsWith("osu.Game.Screens.Play.HUD", StringComparison.Ordinal))
        {
            if (typeName is "ClicksPerSecondCounter" or "JudgementCounterDisplay" or "ModFlowDisplay" or "ColourHitErrorMeter" or "BarHitErrorMeter")
                return true;

            if (typeName.StartsWith("Argon", StringComparison.Ordinal) ||
                typeName.StartsWith("Default", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private void SyncHudPerformanceCounters()
    {
        if (nativePpTracker == null || HUDOverlay == null)
            return;

        if (hudPpCounters.Count == 0 || hudScanCooldownFrames <= 0)
        {
            hudScanCooldownFrames = hudPpCounters.Count == 0 ? 1 : 60;
            CollectPerformanceCounters(HUDOverlay, hudPpCounters);
            foreach (var counter in hudPpCounters)
            {
                if (hookedHudPpCounters.Add(counter))
                {
                    counter.Current.ValueChanged += _ =>
                    {
                        if (syncingHudPp || nativePpTracker == null)
                            return;
                        int target = (int)Math.Round(nativePpTracker.CurrentPp);
                        syncingHudPp = true;
                        try
                        {
                            counter.IsValid = true;
                            if (counter.Current.Value != target)
                                counter.Current.Value = target;
                        }
                        finally
                        {
                            syncingHudPp = false;
                        }
                    };
                }
            }
        }
        else
        {
            hudScanCooldownFrames--;
        }

        int pinned = (int)Math.Round(nativePpTracker.CurrentPp);
        syncingHudPp = true;
        try
        {
            foreach (var counter in hudPpCounters)
            {
                counter.IsValid = true;
                if (counter.Current.Value != pinned)
                    counter.Current.Value = pinned;
            }
        }
        finally
        {
            syncingHudPp = false;
        }
    }

    private static void CollectPerformanceCounters(Drawable root, List<PerformancePointsCounter> found)
    {
        if (root is PerformancePointsCounter ppc)
        {
            if (!found.Contains(ppc))
                found.Add(ppc);
            return;
        }

        if (root is CompositeDrawable composite)
        {
            try
            {
                if (InternalChildrenProp?.GetValue(composite) is IReadOnlyList<Drawable> children)
                {
                    for (int i = 0; i < children.Count; i++)
                        CollectPerformanceCounters(children[i], found);
                }
            }
            catch { }
        }
    }

    protected override void Update()
    {
        BindDeterministicClock();
        base.Update();

        if (!HasEnteredGameplay && LoadedBeatmapSuccessfully && GameplayClockContainer != null)
        {
            HasEnteredGameplay = true;
        }

        if (!showReplaySettings && ReplayOverlay != null && ReplayOverlay.Alpha > 0)
        {
            ReplayOverlay.Alpha = 0;
        }

        if (!suppressLazerHud)
            SyncHudPerformanceCounters();
        else
            SuppressLazerHudElements();
    }

    public ScoreInfo BuildSimulatedScoreInfo(ScoreInfo fallback)
    {
        var result = fallback.DeepClone();
        result.User = fallback.User;
        result.Date = fallback.Date;
        result.BeatmapInfo = fallback.BeatmapInfo;
        result.Ruleset = fallback.Ruleset;
        result.Mods = fallback.Mods;

        if (ScoreProcessor != null && (effectiveScoringVersion != "auto" || ScoreProcessor.JudgedHits > 0))
        {
            ScoreProcessor.PopulateScore(result);
            result.Mods = fallback.Mods;

            if (maniaV1Tracker != null)
            {
                maniaV1Tracker.ApplyToScoreInfo(result);
                IpcReporter.Status("scoring", $"Final ManiaV1 score: {maniaV1Tracker.FormatSummary()}");
            }
            else if (effectiveScoringVersion == "v1")
            {
                result.IsLegacyScore = true;
                result.LegacyTotalScore = null;
            }
            else if (effectiveScoringVersion is "v2" or "v3")
            {
                result.IsLegacyScore = false;
                result.LegacyTotalScore = null;
            }
        }

        if (nativePpTracker != null)
        {
            result.PP = nativePpTracker.CurrentPp;
            IpcReporter.Status("scoring", $"Preserved unmodified PP: {nativePpTracker.FormatSummary()}");
        }

        return result;
    }

    protected override IOsuScreen CreateResults(ScoreInfo score)
    {
        HasCompletedGameplay = true;
        pushedResults = true;
        return base.CreateResults(BuildSimulatedScoreInfo(score));
    }

    public void ForceJumpToResults(ScoreInfo fallbackScore)
    {
        if (pushedResults)
            return;

        HasCompletedGameplay = true;
        pushedResults = true;

        var results = CreateResults(Score?.ScoreInfo ?? fallbackScore);
        this.Push(results);
    }

    protected override void Dispose(bool isDisposing)
    {
        if (isDisposing)
        {
            maniaV1Tracker?.Dispose();
            maniaV1Tracker = null;
            nativePpTracker?.Dispose();
            nativePpTracker = null;
            hudPpCounters.Clear();
            hookedHudPpCounters.Clear();
            suppressedLazerHudDrawables.Clear();
            suppressedLazerHudSet.Clear();
        }
        base.Dispose(isDisposing);
    }
}

/// <summary>
/// Subclass of osu!lazer's real OsuGameBase that runs ReplayPlayer -> SoloResultsScreenV2 directly
/// with user's chosen skin, beatmap, and exact gameplay/audio/background settings.
/// </summary>
public sealed partial class ReplayRenderGame : OsuGameBase
{
    private readonly RenderConfig config;
    private readonly ResolvedBeatmap resolvedBeatmap;
    private readonly OfflineAudioEngine audioEngine;
    private readonly string? lazerDataDir;
    private readonly string? stableDir;
    private readonly ManualClock? deterministicClock;

    private static readonly FieldInfo? OnlineAssetStoreField =
        typeof(OsuGameBase).GetField("onlineAssetStore", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? OacsLargeTextureStoreField =
        typeof(osu.Game.Graphics.OnlineAssetCachingStore).GetField("largeTextureStore", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? LeaderboardScoresField =
        typeof(LeaderboardManager).GetField("scores", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? ResultsV2BreakdownField =
        typeof(SoloResultsScreenV2).GetField("performanceBreakdown", BindingFlags.Instance | BindingFlags.NonPublic);

    private DependencyContainer dependencies = null!;
    private OsuScreenStack screenStack = null!;
    private BackgroundScreenStack backgroundStack = null!;
    private Container overlayLayer = null!;
    private TosuOverlayContainer? tosuOverlay;
    private ReplayKeyTimeline? keyTimeline;
    private MusicController musicController = null!;
    private BeatmapDifficultyCache difficultyCache = null!;
    private UserStatisticsWatcher statisticsWatcher = null!;
    private LocalUserStatisticsProvider statisticsProvider = null!;

    private RenderWorkingBeatmap? workingBeatmap;
    private RenderReplayPlayer? replayPlayer;
    private Score? decodedScore;
    private Mod[]? originalReplayMods;
    private Ruleset? activeRulesetInstance;
    private PerformanceBreakdown? preservedResultsBreakdown;
    private string effectiveScoringVersion = "auto";
    private int activeRulesetId;
    private string? tempSkinZip;

    private bool initialized;
    private double? resultsShownAtVideoMs;
    private double? gameplayStartedAtVideoMs;
    private readonly HashSet<osu.Framework.Audio.Sample.SampleChannel> seenSampleChannels = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<osu.Framework.Audio.Sample.SampleChannel, int> activeSampleEventIds = new(ReferenceEqualityComparer.Instance);

    public RenderLifecyclePhase Phase { get; private set; } = RenderLifecyclePhase.Loading;
    public DeterministicTrack? ActiveTrack => workingBeatmap?.ActiveTrack;
    public double EstimatedTotalDurationMs { get; private set; } = 30_000;
    public Exception? FatalError { get; private set; }

    public void SyncBackgroundVideos(int maxWaitMs = 500, double frameDurationMs = 16.6667)
    {
        if (config.ShowStoryboardAndVideo)
            workingBeatmap?.SyncBackgroundVideos(maxWaitMs, frameDurationMs);
    }

    public void EnsureDeterministicGameplayClock(ManualClock clock)
    {
        replayPlayer?.BindDeterministicClock(clock);
    }

    public void SetTosuVisualUpdateEnabled(bool enabled)
    {
        if (tosuOverlay != null)
            tosuOverlay.VisualUpdateEnabled = enabled;
    }

    public double? CurrentGameplayClockTimeMs => replayPlayer?.GameplayElapsedMs;
    public double GameplayStartVideoMs => gameplayStartedAtVideoMs ?? 0.0;

    public string GetLoadingDiagnostic()
    {
        var cur = screenStack?.CurrentScreen;
        return $"initialized={initialized}, playerLoadState={replayPlayer?.LoadState}, loadedBeatmap={replayPlayer?.LoadedBeatmapSuccessfully}, hasEntered={replayPlayer?.HasEnteredGameplay}, curScreen={cur?.GetType().Name ?? "null"}, fatal={FatalError?.Message ?? "none"}";
    }

    public ReplayRenderGame(
        RenderConfig config,
        ResolvedBeatmap resolvedBeatmap,
        OfflineAudioEngine audioEngine,
        string? lazerDataDir,
        ManualClock? deterministicClock = null,
        string? stableDir = null)
    {
        this.config = config;
        this.resolvedBeatmap = resolvedBeatmap;
        this.audioEngine = audioEngine;
        this.lazerDataDir = lazerDataDir;
        this.deterministicClock = deterministicClock;
        this.stableDir = stableDir;
    }

    protected override IReadOnlyDependencyContainer CreateChildDependencies(IReadOnlyDependencyContainer parent) =>
        dependencies = new DependencyContainer(base.CreateChildDependencies(parent));

    [BackgroundDependencyLoader]
    private void load()
    {
        // Silence real-time AudioManager speaker output (OfflineAudioEngine renders 100% deterministic audio!)
        Audio.Volume.Value = 0;

        // Abort osu!lazer's background online.db.bz2 download (unneeded for offline replay rendering and otherwise
        // downloads 32.5 MB and leaves temporary .bz2 / _online.db_* files open during disposal).
        AbortLocalMetadataCacheFetch(waitForTask: false);

        // Provide dependencies required by OsuScreen, Player, ReplayPlayer, SoloResultsScreenV2
        musicController = new MusicController();
        dependencies.CacheAs(musicController);
        Add(musicController);

        difficultyCache = new BeatmapDifficultyCache();
        dependencies.CacheAs(difficultyCache);
        Add(difficultyCache);

        statisticsProvider = new LocalUserStatisticsProvider();
        dependencies.CacheAs(statisticsProvider);
        Add(statisticsProvider);

        statisticsWatcher = new UserStatisticsWatcher(statisticsProvider);
        dependencies.CacheAs(statisticsWatcher);
        Add(statisticsWatcher);

        // Inject our disk-cached avatar store into osu!lazer's OnlineAssetCachingStore so
        // DrawableAvatar renders real player avatars synchronously on frame 1 during offline rendering.
        InjectCachedAvatarStore();

        backgroundStack = new BackgroundScreenStack { RelativeSizeAxes = Axes.Both };
        dependencies.CacheAs(backgroundStack);

        // Keep osu!lazer's real SkinManager as ISkinSource (unwrapped!) so `skin is LegacySkin`
        // succeeds in ManiaLegacySkinTransformer / OsuLegacySkinTransformer / Taiko / Catch!
        screenStack = new OsuScreenStack { RelativeSizeAxes = Axes.Both };
        overlayLayer = new Container { RelativeSizeAxes = Axes.Both };

        Add(new Container
        {
            RelativeSizeAxes = Axes.Both,
            Children = new Drawable[]
            {
                backgroundStack,
                screenStack,
                overlayLayer
            }
        });
    }

    protected override void LoadComplete()
    {
        base.LoadComplete();
        // Hide ONLY MenuCursor (NOT GlobalCursorDisplay itself, which is the parent Content container!).
        // osu! standard's genuine replay cursor renders separately inside OsuPlayfield.
        if (GlobalCursorDisplay?.MenuCursor != null)
            GlobalCursorDisplay.MenuCursor.Alpha = 0;

        AbortLocalMetadataCacheFetch(waitForTask: false);
    }

    protected override void Update()
    {
        base.Update();

        if (GlobalCursorDisplay?.MenuCursor != null && GlobalCursorDisplay.MenuCursor.Alpha > 0)
            GlobalCursorDisplay.MenuCursor.Alpha = 0;

        if (!initialized && FatalError == null)
        {
            var rcc = Dependencies.Get<IRulesetConfigCache>() as Drawable;
            if (rcc != null && !rcc.IsLoaded)
                return;

            initialized = true;
            try
            {
                ApplySettings();
                LoadSelectedSkin();
                PrepareBeatmapAndReplay();
                LaunchReplayPlayer();
            }
            catch (Exception ex)
            {
                FatalError = ex;
                Phase = RenderLifecyclePhase.Finished;
            }
        }
    }

    private void ApplySettings()
    {
        LocalConfig.SetValue(OsuSetting.DimLevel, Math.Clamp(config.BackgroundDim, 0.0, 1.0));
        LocalConfig.SetValue(OsuSetting.BlurLevel, Math.Clamp(config.BackgroundBlur, 0.0, 1.0));
        LocalConfig.SetValue(OsuSetting.ShowStoryboard, config.ShowStoryboardAndVideo);
        LocalConfig.SetValue(OsuSetting.PreferNoVideo, !config.ShowStoryboardAndVideo);
        LocalConfig.SetValue(OsuSetting.LightenDuringBreaks, config.LightenDuringBreaks);
        LocalConfig.SetValue(OsuSetting.BeatmapHitsounds, config.UseBeatmapHitsounds);
        LocalConfig.SetValue(OsuSetting.BeatmapSkins, config.UseBeatmapSkins);
        LocalConfig.SetValue(OsuSetting.BeatmapColours, config.UseBeatmapColours);
        LocalConfig.SetValue(OsuSetting.KeyOverlay, config.ShowKeyOverlay);
        LocalConfig.SetValue(OsuSetting.GameplayLeaderboard, config.ShowLeaderboard);
        bool useStableStyle = string.Equals(config.ResultsScreenStyle, "stable", StringComparison.OrdinalIgnoreCase);
        // osu!lazer's SoloResultsScreenV2 is skinnable:
        // - With a legacy .osk skin active, it renders osu!stable's authentic LegacyRankingPanel.
        // - With ArgonSkin active, it renders osu!lazer's modern native Results V2 screen.
        LocalConfig.SetValue(OsuSetting.UseResultsV2, useStableStyle || config.UseSkinnedResultsV2);
        LocalConfig.SetValue(OsuSetting.HUDVisibilityMode,
            config.ShowHud ? HUDVisibilityMode.Always : HUDVisibilityMode.Never);

        effectiveScoringVersion = config.ResolveEffectiveScoringVersion();
        bool suppressLazerHud = ScoringVersionHelper.ShouldSuppressLazerHud(effectiveScoringVersion);
        LocalConfig.SetValue(OsuSetting.GameplayLeaderboard, !suppressLazerHud && config.ShowLeaderboard);
        try
        {
            LocalConfig.SetValue(
                OsuSetting.ScoreDisplayMode,
                ScoringVersionHelper.ResolveDisplayScoringMode(effectiveScoringVersion, activeRulesetId, config.ScoreDisplayMode));
        }
        catch { }

        // Configure osu!mania scroll speed & scroll direction directly in osu!lazer's ManiaRulesetConfigManager
        var maniaRulesetInfo = RulesetStore.GetRuleset(3);
        var rulesetConfigCache = Dependencies.Get<IRulesetConfigCache>();
        if (maniaRulesetInfo != null && rulesetConfigCache != null)
        {
            var maniaConfig = rulesetConfigCache.GetConfigFor(maniaRulesetInfo.CreateInstance());
            if (maniaConfig is ManiaRulesetConfigManager mcm)
            {
                double clampedSpeed = Math.Clamp(config.ManiaScrollSpeed, 1.0, 40.0);
                mcm.SetValue(ManiaRulesetSetting.ScrollSpeed, clampedSpeed);

                var dir = config.ManiaScrollDirection.Equals("Up", StringComparison.OrdinalIgnoreCase)
                    ? ManiaScrollingDirection.Up
                    : ManiaScrollingDirection.Down;
                mcm.SetValue(ManiaRulesetSetting.ScrollDirection, dir);
            }
        }
    }

    private void LoadSelectedSkin()
    {
        string skinPath = (config.SkinPath ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(skinPath) || skinPath.Equals("default", StringComparison.OrdinalIgnoreCase))
        {
            IpcReporter.Status("skin", "Using default osu!lazer skin");
            return;
        }

        string? oskToImport = null;

        if (skinPath.StartsWith("lazer:", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(lazerDataDir))
        {
            string guidStr = skinPath["lazer:".Length..];
            var lazerSkin = OsuLazerDatabase.FindSkinById(lazerDataDir, guidStr);
            if (lazerSkin != null)
            {
                tempSkinZip = PackFileMapToTempOsk(lazerSkin.FileMap, lazerSkin.Summary.Name);
                oskToImport = tempSkinZip;
            }
        }
        else if (File.Exists(skinPath))
        {
            oskToImport = skinPath;
        }
        else if (Directory.Exists(skinPath))
        {
            tempSkinZip = PackDirectoryToTempOsk(skinPath);
            oskToImport = tempSkinZip;
        }

        if (oskToImport != null)
        {
            IpcReporter.Status("skin", $"Importing skin into osu!lazer SkinManager: {Path.GetFileName(oskToImport)}");
            // IMPORTANT: Always import via Stream so osu!lazer's ImportTask NEVER deletes the user's original .osk file!
            using var stream = new FileStream(oskToImport, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var importTask = new ImportTask(stream, Path.GetFileName(oskToImport));
            var imported = SkinManager.Import(importTask, new ImportParameters { ImportImmediately = true }).GetAwaiter().GetResult();
            if (imported != null)
            {
                SkinManager.CurrentSkinInfo.Value = imported;
                IpcReporter.Status("skin", $"Active skin loaded: {imported.PerformRead(s => s.Name)}");
            }
            else
            {
                IpcReporter.Status("skin", "Warning: Skin import returned null, falling back to default skin");
            }
        }
    }

    private void PrepareBeatmapAndReplay()
    {
        var rawHeader = ReplayInspector.ReadRawHeader(config.ReplayPath);
        int rulesetId = rawHeader.Mode;
        var rulesetInfo = RulesetStore.GetRuleset(rulesetId)
            ?? throw new InvalidOperationException($"Ruleset id {rulesetId} not found in osu!lazer RulesetStore.");

        // Preserve beatmap's own native ruleset for accurate convert support (e.g. osu! -> taiko/catch/mania)
        var beatmapRulesetInfo = RulesetStore.GetRuleset(resolvedBeatmap.Summary.Mode) ?? rulesetInfo;

        Ruleset.Value = rulesetInfo;

        workingBeatmap = new RenderWorkingBeatmap(
            resolvedBeatmap,
            Audio,
            Host.Renderer,
            audioEngine,
            beatmapRulesetInfo);

        var scoreDecoder = new CustomLegacyScoreDecoder(workingBeatmap);
        using (var fs = File.OpenRead(config.ReplayPath))
        {
            decodedScore = scoreDecoder.Parse(fs);
        }

        decodedScore.ScoreInfo.Ruleset = rulesetInfo;
        decodedScore.ScoreInfo.BeatmapInfo = workingBeatmap.BeatmapInfo;
        activeRulesetId = rulesetId;

        var rulesetForScoring = rulesetInfo.CreateInstance();
        activeRulesetInstance = rulesetForScoring;
        Mod[] rawMods = (decodedScore.ScoreInfo.Mods ?? Array.Empty<Mod>())
            .Where(m => m != null)
            .Select(m => m.DeepClone())
            .ToArray();
        originalReplayMods = rawMods;
        decodedScore.ScoreInfo.Mods = rawMods;

        if (effectiveScoringVersion != "auto")
        {
            decodedScore.ScoreInfo.Mods = ScoringVersionHelper.ApplyScoringMods(
                rulesetForScoring,
                rawMods,
                effectiveScoringVersion);
            IpcReporter.Status("scoring",
                $"Applied scoring_version={effectiveScoringVersion} | mods=[{string.Join(", ", ModDisplayFormatter.FormatOsuMods(decodedScore.ScoreInfo.Mods))}]");
        }

        Mod[] activeModsForRender = decodedScore.ScoreInfo.Mods ?? rawMods;

        bool suppressLazerHud = ScoringVersionHelper.ShouldSuppressLazerHud(effectiveScoringVersion);
        try
        {
            LocalConfig.SetValue(OsuSetting.GameplayLeaderboard, !suppressLazerHud && config.ShowLeaderboard);
            LocalConfig.SetValue(
                OsuSetting.ScoreDisplayMode,
                ScoringVersionHelper.ResolveDisplayScoringMode(effectiveScoringVersion, rulesetId, config.ScoreDisplayMode));
        }
        catch { }

        // Apply mods from replay to SelectedMods so GameplayClockContainer & DrawableRuleset match osu!lazer identically
        SelectedMods.Value = decodedScore.ScoreInfo.Mods;
        Beatmap.Value = workingBeatmap;

        if (!suppressLazerHud)
            PopulateLocalLeaderboardAndAvatars(rulesetInfo, workingBeatmap.BeatmapInfo, decodedScore.ScoreInfo);
        else
            IpcReporter.Status("hud", $"Skipping lazer leaderboard population for scoring_version={effectiveScoringVersion}");

        int keyCount = rulesetId == 3
            ? Math.Clamp((int)Math.Round(workingBeatmap.BeatmapInfo.Difficulty.CircleSize), 1, 18)
            : 4;
        keyTimeline = ReplayKeyTimeline.FromScore(decodedScore, rulesetId, keyCount);

        // Mount optional tosu-style overlay plugins / comparison corner banner
        if ((config.TosuOverlay != null && config.TosuOverlay.Enabled) ||
            !string.IsNullOrWhiteSpace(config.ComparisonLabel))
        {
            try
            {
                var overlayCfg = config.TosuOverlay ?? new TosuOverlayConfig { Enabled = false };
                var rulesetInst = rulesetInfo.CreateInstance();
                var analysis = DanAndDifficultyAnalyzer.Analyze(
                    workingBeatmap,
                    rulesetInst,
                    rawMods,
                    resolvedBeatmap.Summary,
                    overlayCfg.CustomDanLabel,
                    overlayCfg);

                tosuOverlay = new TosuOverlayContainer(
                    overlayCfg,
                    analysis,
                    rulesetInst,
                    activeModsForRender,
                    config.ComparisonLabel,
                    keyTimeline);
                overlayLayer.Clear();
                overlayLayer.Add(tosuOverlay);
                IpcReporter.Status("overlay",
                    $"Tosu overlay active: {analysis.DanLabel} ★{analysis.ModdedStarRating:0.00} ({analysis.PatternTag})");
            }
            catch (Exception ex)
            {
                IpcReporter.Status("overlay", $"Warning: Failed to initialize tosu overlay: {ex.Message}");
            }
        }

        double rate = 1.0;
        foreach (var mod in activeModsForRender)
        {
            if (mod is osu.Game.Rulesets.Mods.IApplicableToRate rateMod)
                rate = rateMod.ApplyToRate(0, rate);
        }

        double effectiveMusicMs = workingBeatmap.MusicLengthMs;
        if (config.AutoSkipIntro && workingBeatmap.Beatmap?.HitObjects is { Count: > 0 } hitObjs)
        {
            double firstObjTime = hitObjs[0].StartTime;
            // osu!lazer skips to ~2000ms before the first hit object when intro skip triggers
            if (firstObjTime > 4500.0)
                effectiveMusicMs = Math.Max(3000.0, effectiveMusicMs - (firstObjTime - 2000.0));
        }

        double playMs = effectiveMusicMs / Math.Max(0.25, rate);
        if (config.MaxGameplaySeconds.HasValue)
            playMs = Math.Min(playMs, config.MaxGameplaySeconds.Value * 1000.0);
        if (config.JumpToResultsAfterSeconds.HasValue)
            playMs = Math.Min(playMs, config.JumpToResultsAfterSeconds.Value * 1000.0);

        double resultsMs = config.ShowResultsScreen ? config.ResultsDurationSeconds * 1000.0 : 0;
        EstimatedTotalDurationMs = playMs + resultsMs + (config.ShowResultsScreen ? 2200 : 1200); // lead-in + transition buffer
    }

    private void InjectCachedAvatarStore()
    {
        try
        {
            var oacs = OnlineAssetStoreField?.GetValue(this);
            if (oacs != null && OacsLargeTextureStoreField?.GetValue(oacs) is LargeTextureStore lts)
            {
                // Insert CachedAvatarResourceStore at the front so pre-cached avatars resolve instantaneously offline
                var avatarLoader = new TextureLoaderStore(new CachedAvatarResourceStore());
                lts.AddTextureSource(avatarLoader);
            }
        }
        catch (Exception ex)
        {
            IpcReporter.Status("leaderboard", $"Warning: Could not inject avatar store: {ex.Message}");
        }
    }

    private void PopulateLocalLeaderboardAndAvatars(RulesetInfo rulesetInfo, BeatmapInfo beatmapInfo, ScoreInfo replayScoreInfo)
    {
        try
        {
            string replayUsername = replayScoreInfo.User?.Username ?? "Guest";
            Dictionary<string, int> userIdMap = new(StringComparer.OrdinalIgnoreCase);
            var localRecords = config.ShowLeaderboard
                ? LocalScoreDatabase.LoadLocalScores(
                    resolvedBeatmap.Summary.Md5,
                    rulesetInfo.OnlineID,
                    lazerDataDir,
                    stableDir,
                    out userIdMap,
                    maxResults: 50)
                : new List<LocalScoreRecord>();

            if (!config.ShowLeaderboard)
            {
                // Still resolve & prefetch avatar for the replay player when leaderboard is hidden (results screen etc.)
                var singleMap = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                LocalScoreDatabase.LoadLocalScores(resolvedBeatmap.Summary.Md5, rulesetInfo.OnlineID, lazerDataDir, null, out singleMap, 1);
                int rpId = AvatarCacheService.ResolveUserId(replayUsername, singleMap);
                if (rpId > 1)
                {
                    AvatarCacheService.PrefetchAvatars(new[] { rpId });
                    replayScoreInfo.User = new APIUser
                    {
                        Id = rpId,
                        Username = replayUsername,
                        AvatarUrl = $"https://a.ppy.sh/{rpId}"
                    };
                }
                return;
            }

            // Resolve OnlineIDs for the replay player and all local score players
            int replayUserId = AvatarCacheService.ResolveUserId(replayUsername, userIdMap);
            var allUserIds = new HashSet<int>();
            if (replayUserId > 1)
                allUserIds.Add(replayUserId);

            foreach (var rec in localRecords)
            {
                if (rec.OnlineUserId <= 1)
                    rec.OnlineUserId = AvatarCacheService.ResolveUserId(rec.Username, userIdMap);
                if (rec.OnlineUserId > 1)
                    allUserIds.Add(rec.OnlineUserId);
            }

            int cachedAvatars = AvatarCacheService.PrefetchAvatars(allUserIds);

            // Attach resolved APIUser with real avatar URL to the active replay score
            replayScoreInfo.User = new APIUser
            {
                Id = replayUserId > 1 ? replayUserId : 1,
                Username = replayUsername,
                AvatarUrl = replayUserId > 1 ? $"https://a.ppy.sh/{replayUserId}" : null
            };

            var scoreInfos = new List<ScoreInfo>(localRecords.Count);
            foreach (var rec in localRecords)
            {
                var si = new ScoreInfo
                {
                    BeatmapInfo = beatmapInfo,
                    Ruleset = rulesetInfo,
                    TotalScore = rec.TotalScore,
                    LegacyTotalScore = rec.LegacyTotalScore,
                    MaxCombo = rec.MaxCombo,
                    Accuracy = rec.Accuracy,
                    Rank = rec.Rank,
                    Date = rec.DateUtc,
                    User = new APIUser
                    {
                        Id = rec.OnlineUserId > 1 ? rec.OnlineUserId : 1,
                        Username = rec.Username,
                        AvatarUrl = rec.OnlineUserId > 1 ? $"https://a.ppy.sh/{rec.OnlineUserId}" : null
                    }
                };
                scoreInfos.Add(si);
            }

            ScoreInfo? userBest = scoreInfos.FirstOrDefault(s =>
                string.Equals(s.User.Username, replayUsername, StringComparison.OrdinalIgnoreCase));

            if (LeaderboardManager != null &&
                LeaderboardScoresField?.GetValue(LeaderboardManager) is Bindable<LeaderboardScores> scoresBindable)
            {
                scoresBindable.Value = LeaderboardScores.Success(scoreInfos, scoreInfos.Count, scoreInfos.Count, userBest);
            }

            IpcReporter.Status("leaderboard",
                $"Loaded {scoreInfos.Count} local leaderboard scores ({cachedAvatars}/{allUserIds.Count} player avatars cached)");
        }
        catch (Exception ex)
        {
            IpcReporter.Status("leaderboard", $"Warning: Failed to populate local leaderboard: {ex.Message}");
        }
    }

    private void LaunchReplayPlayer()
    {
        if (workingBeatmap == null || decodedScore == null)
            throw new InvalidOperationException("Beatmap or replay score not initialized.");

        backgroundStack.Push(new BackgroundScreenBeatmap(workingBeatmap));

        var playerConfig = new PlayerConfiguration
        {
            AllowPause = false,
            AllowRestart = false,
            AllowUserInteraction = false,
            AllowSkipping = config.AutoSkipIntro,
            AutomaticallySkipIntro = config.AutoSkipIntro,
            ShowLeaderboard = !ScoringVersionHelper.ShouldSuppressLazerHud(effectiveScoringVersion) && config.ShowLeaderboard,
            ShowResults = config.ShowResultsScreen
        };

        replayPlayer = new RenderReplayPlayer(
            decodedScore,
            playerConfig,
            config.ShowReplaySettings,
            deterministicClock,
            effectiveScoringVersion,
            activeRulesetId,
            originalReplayMods,
            workingBeatmap,
            activeRulesetInstance);
        screenStack.Push(replayPlayer);
        IpcReporter.Status("loading", "Loading osu!lazer ReplayPlayer & beatmap assets...");
    }

    public void TickRecordingState(double videoTimeMs)
    {
        if (Phase == RenderLifecyclePhase.Finished)
            return;

        if (Phase != RenderLifecyclePhase.Loading)
        {
            SkinAudioHook.PollActiveAudioMixers(Audio, audioEngine, seenSampleChannels, activeSampleEventIds);
        }

        if (Phase == RenderLifecyclePhase.Loading)
        {
            if (replayPlayer != null && replayPlayer.HasEnteredGameplay)
            {
                Phase = RenderLifecyclePhase.Playing;
                gameplayStartedAtVideoMs = videoTimeMs;
                tosuOverlay?.EnsureHookedToPlayer(replayPlayer);
                IpcReporter.Status("playing", "Gameplay rendering started");
            }
            return;
        }

        if (Phase == RenderLifecyclePhase.Playing && tosuOverlay != null)
        {
            tosuOverlay.EnsureHookedToPlayer(replayPlayer);
            tosuOverlay.UpdatePlaybackTime(CurrentGameplayClockTimeMs ?? 0);
        }

        var currentScreen = screenStack.CurrentScreen;

        if (Phase == RenderLifecyclePhase.Playing)
        {
            double elapsedPlaySec = (videoTimeMs - (gameplayStartedAtVideoMs ?? 0)) / 1000.0;

            if (config.JumpToResultsAfterSeconds.HasValue &&
                elapsedPlaySec >= config.JumpToResultsAfterSeconds.Value &&
                config.ShowResultsScreen &&
                replayPlayer != null &&
                decodedScore != null)
            {
                preservedResultsBreakdown ??= replayPlayer.NativePpTracker?.BuildPerformanceBreakdown();
                PrepareResultsScreenSkin();
                replayPlayer.ForceJumpToResults(decodedScore.ScoreInfo);
                Phase = RenderLifecyclePhase.TransitioningToResults;
                IpcReporter.Status("results", UseStableResultsStyle
                    ? "Transitioning to osu!stable skinned results screen..."
                    : "Transitioning to osu!lazer native results screen...");
                return;
            }

            if (config.MaxGameplaySeconds.HasValue &&
                elapsedPlaySec >= config.MaxGameplaySeconds.Value)
            {
                if (config.ShowResultsScreen && replayPlayer != null && decodedScore != null)
                {
                    preservedResultsBreakdown ??= replayPlayer.NativePpTracker?.BuildPerformanceBreakdown();
                    PrepareResultsScreenSkin();
                    replayPlayer.ForceJumpToResults(decodedScore.ScoreInfo);
                    Phase = RenderLifecyclePhase.TransitioningToResults;
                }
                else
                {
                    Phase = RenderLifecyclePhase.Finished;
                }
                return;
            }

            if (currentScreen is ResultsScreen || currentScreen is SoloResultsScreenV2)
            {
                Phase = RenderLifecyclePhase.ShowingResults;
                resultsShownAtVideoMs = videoTimeMs;
                preservedResultsBreakdown ??= replayPlayer?.NativePpTracker?.BuildPerformanceBreakdown();
                PinResultsBreakdown(currentScreen);
                if (tosuOverlay != null) tosuOverlay.Alpha = 0;
                IpcReporter.Status("results", UseStableResultsStyle
                    ? "Rendering osu!stable skinned results screen..."
                    : "Rendering osu!lazer native results screen...");
                return;
            }

            if (replayPlayer != null && replayPlayer.HasCompletedGameplay)
            {
                if (!config.ShowResultsScreen)
                {
                    Phase = RenderLifecyclePhase.Finished;
                }
                else
                {
                    preservedResultsBreakdown ??= replayPlayer?.NativePpTracker?.BuildPerformanceBreakdown();
                    PrepareResultsScreenSkin();
                    Phase = RenderLifecyclePhase.TransitioningToResults;
                }
            }
        }
        else if (Phase == RenderLifecyclePhase.TransitioningToResults)
        {
            if (currentScreen is ResultsScreen || currentScreen is SoloResultsScreenV2)
            {
                Phase = RenderLifecyclePhase.ShowingResults;
                resultsShownAtVideoMs = videoTimeMs;
                preservedResultsBreakdown ??= replayPlayer?.NativePpTracker?.BuildPerformanceBreakdown();
                PinResultsBreakdown(currentScreen);
                if (tosuOverlay != null) tosuOverlay.Alpha = 0;
                IpcReporter.Status("results", UseStableResultsStyle
                    ? "Rendering osu!stable skinned results screen..."
                    : "Rendering osu!lazer native results screen...");
            }
        }
        else if (Phase == RenderLifecyclePhase.ShowingResults)
        {
            PinResultsBreakdown(currentScreen);
            double shownSec = (videoTimeMs - (resultsShownAtVideoMs ?? videoTimeMs)) / 1000.0;
            if (shownSec >= Math.Max(0.5, config.ResultsDurationSeconds))
            {
                Phase = RenderLifecyclePhase.Finished;
            }
        }
    }

    private void PinResultsBreakdown(IScreen? currentScreen)
    {
        if (preservedResultsBreakdown == null || currentScreen is not SoloResultsScreenV2 v2Results)
            return;

        try
        {
            if (ResultsV2BreakdownField?.GetValue(v2Results) is Bindable<PerformanceBreakdown> breakdownBindable &&
                !ReferenceEquals(breakdownBindable.Value, preservedResultsBreakdown))
            {
                breakdownBindable.Value = preservedResultsBreakdown;
            }
        }
        catch { }
    }

    private bool UseStableResultsStyle =>
        string.Equals(config.ResultsScreenStyle, "stable", StringComparison.OrdinalIgnoreCase);

    private void PrepareResultsScreenSkin()
    {
        try
        {
            if (UseStableResultsStyle)
            {
                // Keep user's legacy .osk skin active so SoloResultsScreenV2 renders authentic LegacyRankingPanel.
                // If user is on a modern lazer default skin (Argon/Triangles), switch to DefaultLegacySkin.
                bool isLegacy = SkinManager.CurrentSkin.Value is LegacySkin;
                if (!isLegacy)
                {
                    var classicInfo = DefaultLegacySkin.CreateInfo();
                    SkinManager.CurrentSkinInfo.Value = SkinManager.GetAllUsableSkins()
                        .FirstOrDefault(s => s.ID == classicInfo.ID) ?? classicInfo.ToLiveUnmanaged();
                }
                LocalConfig.SetValue(OsuSetting.UseResultsV2, true);
                IpcReporter.Status("results", "Results style=osu!stable (using osu!lazer built-in LegacyRankingPanel)");
            }
            else
            {
                // Force osu!lazer's native Argon skin so SoloResultsScreenV2 NEVER reverts to a legacy .osk ranking panel!
                if (config.UseSkinnedResultsV2)
                {
                    var argonInfo = ArgonSkin.CreateInfo();
                    SkinManager.CurrentSkinInfo.Value = SkinManager.GetAllUsableSkins()
                        .FirstOrDefault(s => s.ID == argonInfo.ID) ?? argonInfo.ToLiveUnmanaged();
                    LocalConfig.SetValue(OsuSetting.UseResultsV2, true);
                    IpcReporter.Status("results", "Results style=osu!lazer (Argon Results V2)");
                }
                else
                {
                    LocalConfig.SetValue(OsuSetting.UseResultsV2, false);
                    IpcReporter.Status("results", "Results style=osu!lazer (Classic Results V1)");
                }
            }
        }
        catch (Exception ex)
        {
            IpcReporter.Status("results", $"Warning: Could not switch results skin: {ex.Message}");
        }
    }

    private static string PackDirectoryToTempOsk(string folderPath)
    {
        string tempZip = Path.Combine(
            Path.GetTempPath(),
            "OsuReplayRenderer",
            $"skin_p{Environment.ProcessId}_{Guid.NewGuid().ToString("N")[..8]}.osk");
        Directory.CreateDirectory(Path.GetDirectoryName(tempZip)!);
        ZipFile.CreateFromDirectory(folderPath, tempZip, CompressionLevel.Fastest, includeBaseDirectory: false);
        return tempZip;
    }

    private static string PackFileMapToTempOsk(Dictionary<string, string> fileMap, string name)
    {
        string tempZip = Path.Combine(
            Path.GetTempPath(),
            "OsuReplayRenderer",
            $"skin_p{Environment.ProcessId}_{Guid.NewGuid().ToString("N")[..8]}.osk");
        Directory.CreateDirectory(Path.GetDirectoryName(tempZip)!);
        using var zip = ZipFile.Open(tempZip, ZipArchiveMode.Create);
        foreach (var kv in fileMap)
        {
            if (File.Exists(kv.Value))
                zip.CreateEntryFromFile(kv.Value, kv.Key, CompressionLevel.Fastest);
        }
        return tempZip;
    }

    private void AbortLocalMetadataCacheFetch(bool waitForTask)
    {
        try
        {
            var cacheField = typeof(OsuGameBase).GetField("localMetadataCache", BindingFlags.Instance | BindingFlags.NonPublic);
            var localCache = cacheField?.GetValue(this);
            if (localCache == null)
                return;

            var cacheType = localCache.GetType();
            var reqField = cacheType.GetField("cacheDownloadRequest", BindingFlags.Instance | BindingFlags.NonPublic);
            if (reqField?.GetValue(localCache) is osu.Framework.IO.Network.WebRequest req)
            {
                try { req.Abort(); } catch { }
                try { req.Dispose(); } catch { }
            }

            if (localCache is IDisposable disposable)
            {
                try { disposable.Dispose(); } catch { }
            }

            if (waitForTask)
            {
                var taskField = cacheType.GetField("ongoingFetchTask", BindingFlags.Instance | BindingFlags.NonPublic);
                if (taskField?.GetValue(localCache) is Task ongoing && !ongoing.IsCompleted)
                {
                    try { ongoing.Wait(500); } catch { }
                }
            }
        }
        catch { }
    }

    protected override void Dispose(bool isDisposing)
    {
        if (isDisposing)
        {
            AbortLocalMetadataCacheFetch(waitForTask: true);
        }
        base.Dispose(isDisposing);
        if (isDisposing && !string.IsNullOrEmpty(tempSkinZip))
        {
            try { File.Delete(tempSkinZip); } catch { }
        }
    }
}
