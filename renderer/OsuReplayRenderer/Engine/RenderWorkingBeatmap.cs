using System.Reflection;
using osu.Framework.Audio;
using osu.Framework.Audio.Track;
using osu.Framework.Graphics;
using osu.Framework.Graphics.Containers;
using osu.Framework.Graphics.Rendering;
using osu.Framework.Graphics.Textures;
using osu.Framework.Graphics.Video;
using osu.Framework.IO.Stores;
using osu.Framework.Platform;
using osu.Game.Beatmaps;
using osu.Game.Beatmaps.Formats;
using osu.Game.Database;
using osu.Game.IO;
using osu.Game.Rulesets;
using osu.Game.Rulesets.Mods;
using osu.Game.Skinning;
using osu.Game.Storyboards;
using osu.Game.Storyboards.Drawables;
using OsuReplayRenderer.DataSources;
using OsuReplayRenderer.Models;
using Realms;

namespace OsuReplayRenderer.Engine;

public sealed class ResolvedBeatmapResourceStore : IResourceStore<byte[]>
{
    private static readonly string[] ImageExtensionFallbacks = { ".png", ".jpg", ".jpeg", ".bmp" };
    private readonly ResolvedBeatmap resolved;

    public ResolvedBeatmapResourceStore(ResolvedBeatmap resolved)
    {
        this.resolved = resolved;
    }

    private string? ResolveStoryboardOrAssetKey(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;

        if (resolved.ResolveDiskPath(name) != null)
            return name;

        if (!Path.HasExtension(name))
        {
            foreach (string ext in ImageExtensionFallbacks)
            {
                string candidate = name + ext;
                if (resolved.ResolveDiskPath(candidate) != null)
                    return candidate;
            }
        }

        return null;
    }

    public byte[] Get(string name)
    {
        string? key = ResolveStoryboardOrAssetKey(name);
        return key != null ? resolved.ReadAllBytes(key)! : null!;
    }

    public Task<byte[]> GetAsync(string name, CancellationToken cancellationToken = default) =>
        Task.FromResult(Get(name));

    public Stream? GetStream(string name)
    {
        string? key = ResolveStoryboardOrAssetKey(name);
        return key != null ? resolved.OpenStream(key) : null;
    }

    public IEnumerable<string> GetAvailableResources() => resolved.FileMap.Keys;

    public void Dispose() { }
}

/// <summary>
/// DrawableStoryboard subclass that resolves video & storyboard sprite streams directly from ResolvedBeatmap
/// instead of relying on the isolated host's empty RealmFileStore.
/// </summary>
public sealed partial class RenderDrawableStoryboard : DrawableStoryboard
{
    private static readonly FieldInfo? VideoDecoderField =
        typeof(Video).GetField("decoder", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly PropertyInfo? VideoAvailableFramesProp =
        typeof(Video).GetProperty("AvailableFrames", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    private static readonly PropertyInfo? CompositeInternalChildrenProp =
        typeof(CompositeDrawable).GetProperty("InternalChildren", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly PropertyInfo? DecoderLastFrameTimeProp =
        typeof(Video).Assembly.GetType("osu.Framework.Graphics.Video.VideoDecoder")
            ?.GetProperty("LastDecodedFrameTime", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    private static readonly PropertyInfo? DecoderStateProp =
        typeof(Video).Assembly.GetType("osu.Framework.Graphics.Video.VideoDecoder")
            ?.GetProperty("State", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    private readonly IResourceStore<byte[]> beatmapStore;
    private readonly List<Video> cachedVideos = new();
    private int videoScanCooldownFrames;
    private bool hasScannedVideosOnce;

    public RenderDrawableStoryboard(Storyboard storyboard, IReadOnlyList<Mod>? mods, IResourceStore<byte[]> beatmapStore)
        : base(storyboard, mods)
    {
        this.beatmapStore = beatmapStore;
    }

    protected override IResourceStore<byte[]> CreateResourceLookupStore() => beatmapStore;

    /// <summary>
    /// Waits for any active background VideoDecoder to catch up to the current playback time
    /// so offline frame capture stays synchronized with background videos (.mp4/.avi/.flv) without frame-freezes.
    /// </summary>
    public void SyncActiveVideos(int maxWaitMs = 500, double frameDurationMs = 16.6667)
    {
        if (VideoDecoderField == null || DecoderLastFrameTimeProp == null)
            return;

        if (!hasScannedVideosOnce || --videoScanCooldownFrames <= 0)
        {
            cachedVideos.Clear();
            CollectVideos(this, cachedVideos);
            hasScannedVideosOnce = true;
            // Re-scan periodically (every ~2s at 120fps) in case a delayed storyboard video spawns later.
            videoScanCooldownFrames = cachedVideos.Count > 0 ? 120 : 240;
        }

        if (cachedVideos.Count == 0)
            return;

        double toleranceMs = Math.Clamp(frameDurationMs * 0.75, 4.0, 16.0);

        foreach (var video in cachedVideos)
        {
            if (!video.IsAlive || video.IsFaulted || !video.IsLoaded)
                continue;

            object? decoder = VideoDecoderField.GetValue(video);
            if (decoder == null)
                continue;

            double targetMs = video.PlaybackPosition;
            if (targetMs < 0)
                continue;

            int effectiveWaitMs = video.Buffering ? Math.Max(maxWaitMs, 1500) : maxWaitMs;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < effectiveWaitMs)
            {
                string? stateName = DecoderStateProp?.GetValue(decoder)?.ToString();
                if (stateName is "EndOfStream" or "Faulted" or "Stopped")
                    break;

                float lastDecodedMs = Convert.ToSingle(DecoderLastFrameTimeProp.GetValue(decoder) ?? 0f);
                int availFrames = Convert.ToInt32(VideoAvailableFramesProp?.GetValue(video) ?? 0);
                // Once decoder has buffered past (or within one sub-frame of) our current playback position, stop waiting.
                if (availFrames > 0 && lastDecodedMs >= targetMs - toleranceMs)
                    break;
                if (!video.Buffering && video.FramesProcessed > 0 && lastDecodedMs >= targetMs - toleranceMs)
                    break;

                Thread.Sleep(2);
            }
        }
    }

    private static void CollectVideos(Drawable node, List<Video> output)
    {
        if (node is Video v)
        {
            output.Add(v);
            return;
        }

        if (node is CompositeDrawable comp &&
            CompositeInternalChildrenProp?.GetValue(comp) is IReadOnlyList<Drawable> children)
        {
            foreach (var child in children)
                CollectVideos(child, output);
        }
    }
}

public sealed class RenderStoryboard : Storyboard
{
    private readonly IResourceStore<byte[]> beatmapStore;
    private readonly Action<RenderDrawableStoryboard> onCreated;

    public RenderStoryboard(IResourceStore<byte[]> beatmapStore, Action<RenderDrawableStoryboard> onCreated)
    {
        this.beatmapStore = beatmapStore;
        this.onCreated = onCreated;
    }

    public override DrawableStoryboard CreateDrawable(IReadOnlyList<Mod>? mods = null)
    {
        var drawable = new RenderDrawableStoryboard(this, mods, beatmapStore);
        onCreated(drawable);
        return drawable;
    }
}

public sealed class RenderLegacyStoryboardDecoder : LegacyStoryboardDecoder
{
    private readonly IResourceStore<byte[]> beatmapStore;
    private readonly Action<RenderDrawableStoryboard> onCreated;

    public RenderLegacyStoryboardDecoder(IResourceStore<byte[]> beatmapStore, Action<RenderDrawableStoryboard> onCreated)
    {
        this.beatmapStore = beatmapStore;
        this.onCreated = onCreated;
    }

    public override Storyboard CreateTemplateObject() => new RenderStoryboard(beatmapStore, onCreated);
}

public sealed class BeatmapStorageResourceProvider : IStorageResourceProvider
{
    private readonly AudioManager audioManager;
    private readonly IRenderer renderer;
    private readonly IResourceStore<byte[]> files;

    public BeatmapStorageResourceProvider(AudioManager audioManager, IRenderer renderer, IResourceStore<byte[]> files)
    {
        this.audioManager = audioManager;
        this.renderer = renderer;
        this.files = files;
    }

    public IRenderer Renderer => renderer;
    public AudioManager AudioManager => audioManager;
    public IResourceStore<byte[]> Files => files;
    public IResourceStore<byte[]> Resources => files;
    public RealmAccess RealmAccess => null!;
    public IResourceStore<TextureUpload> CreateTextureLoaderStore(IResourceStore<byte[]> underlyingStore) =>
        new TextureLoaderStore(underlyingStore);
}

public sealed class CustomBeatmapLegacySkin : LegacySkin
{
    private readonly OfflineAudioEngine audioEngine;

    public CustomBeatmapLegacySkin(
        SkinInfo skin,
        IStorageResourceProvider resources,
        IResourceStore<byte[]> fallbackStore,
        OfflineAudioEngine audioEngine)
        : base(skin, resources, fallbackStore, string.Empty)
    {
        this.audioEngine = audioEngine;
    }

    public override osu.Framework.Audio.Sample.ISample? GetSample(osu.Game.Audio.ISampleInfo sampleInfo)
    {
        var s = base.GetSample(sampleInfo);
        if (s == null || s is RecordingSample)
            return s;
        return new RecordingSample(s, audioEngine, isBeatmapKeysound: true);
    }
}

/// <summary>
/// WorkingBeatmap implementation backed by ResolvedBeatmap (works identically for osu!lazer Realm, osu!stable Songs, .osz, and .osu).
/// Drives playback via DeterministicTrack and intercepts beatmap keysounds/hitsounds via RecordingSkin.
/// </summary>
public sealed class RenderWorkingBeatmap : WorkingBeatmap
{
    private readonly ResolvedBeatmap resolved;
    private readonly AudioManager audioManager;
    private readonly IRenderer renderer;
    private readonly OfflineAudioEngine audioEngine;
    private readonly ResolvedBeatmapResourceStore resourceStore;
    private readonly LargeTextureStore textureStore;
    private readonly Beatmap decodedBeatmap;

    public DeterministicTrack? ActiveTrack { get; private set; }
    public RenderDrawableStoryboard? ActiveStoryboard { get; private set; }
    public double MusicLengthMs { get; }

    public RenderWorkingBeatmap(
        ResolvedBeatmap resolved,
        AudioManager audioManager,
        IRenderer renderer,
        OfflineAudioEngine audioEngine,
        RulesetInfo beatmapRulesetInfo)
        : base(CreateInitialBeatmapInfo(resolved, beatmapRulesetInfo, out var parsed), audioManager)
    {
        this.resolved = resolved;
        this.audioManager = audioManager;
        this.renderer = renderer;
        this.audioEngine = audioEngine;
        decodedBeatmap = parsed;

        resourceStore = new ResolvedBeatmapResourceStore(resolved);
        textureStore = new LargeTextureStore(renderer, new TextureLoaderStore(resourceStore));

        // Decode audio bytes into OfflineAudioEngine so we have exact track length + FFT amplitudes + offline music mix
        string audioFile = (BeatmapInfo.Metadata.AudioFile ?? string.Empty).Trim();
        byte[]? audioBytes = string.IsNullOrEmpty(audioFile) ? null : resolved.ReadAllBytes(audioFile);
        if (audioBytes == null || audioBytes.Length == 0)
        {
            IpcReporter.Status("audio", $"Warning: Could not read beatmap audio file '{audioFile}'");
        }
        MusicLengthMs = audioEngine.LoadMusicBytes(audioBytes, Path.GetExtension(audioFile));
        if (MusicLengthMs <= 0)
        {
            IpcReporter.Status("audio", $"Warning: Failed to decode music audio '{audioFile}' (bytes={audioBytes?.Length ?? 0})");
            MusicLengthMs = Math.Max(resolved.Summary.LengthMs, decodedBeatmap.HitObjects.Count > 0
                ? decodedBeatmap.HitObjects[^1].StartTime + 3000
                : 30_000);
        }
        else
        {
            IpcReporter.Status("audio", $"Decoded beatmap music '{audioFile}': {MusicLengthMs / 1000.0:F2}s");
        }
    }

    private static BeatmapInfo CreateInitialBeatmapInfo(ResolvedBeatmap resolved, RulesetInfo beatmapRulesetInfo, out Beatmap parsed)
    {
        using var stream = resolved.OpenStream(resolved.OsuFilename)
            ?? throw new FileNotFoundException($"Beatmap .osu not found in resolved set: {resolved.OsuFilename}");
        using var reader = new LineBufferedReader(stream);

        var decoder = Decoder.GetDecoder<Beatmap>(reader);
        parsed = decoder.Decode(reader);

        var info = parsed.BeatmapInfo;
        info.MD5Hash = resolved.Summary.Md5;
        info.Hash = resolved.Summary.Md5;
        // Preserve the beatmap's native ruleset so converts (e.g. osu! -> taiko/catch/mania) convert properly!
        info.Ruleset = beatmapRulesetInfo;
        info.Length = resolved.Summary.LengthMs > 0 ? resolved.Summary.LengthMs : info.Length;
        info.StarRating = resolved.Summary.StarRating;
        info.OnlineID = resolved.Summary.BeatmapId;

        if (string.IsNullOrEmpty(info.Metadata.AudioFile) && !string.IsNullOrEmpty(resolved.Summary.AudioFilename))
            info.Metadata.AudioFile = resolved.Summary.AudioFilename;
        if (string.IsNullOrEmpty(info.Metadata.BackgroundFile) && !string.IsNullOrEmpty(resolved.Summary.BackgroundFilename))
            info.Metadata.BackgroundFile = resolved.Summary.BackgroundFilename;

        return info;
    }

    protected override IBeatmap GetBeatmap() => decodedBeatmap;

    public override Texture? GetBackground()
    {
        string bg = BeatmapInfo.Metadata.BackgroundFile;
        if (string.IsNullOrWhiteSpace(bg))
            return null;

        try
        {
            return textureStore.Get(bg);
        }
        catch
        {
            return null;
        }
    }

    protected override Track GetBeatmapTrack()
    {
        ActiveTrack = new DeterministicTrack(
            BeatmapInfo.Metadata.AudioFile ?? "beatmap-audio",
            MusicLengthMs,
            audioEngine,
            audioManager);
        return ActiveTrack;
    }

    protected override Storyboard GetStoryboard()
    {
        try
        {
            var sbDecoder = new RenderLegacyStoryboardDecoder(resourceStore, dsb => ActiveStoryboard = dsb);
            string? osbKey = resolved.FileMap.Keys.FirstOrDefault(k => k.EndsWith(".osb", StringComparison.OrdinalIgnoreCase));
            using var osuStream = resolved.OpenStream(resolved.OsuFilename);
            if (osuStream == null)
                return base.GetStoryboard();
            using var reader = new LineBufferedReader(osuStream);

            Storyboard sb;
            if (osbKey != null)
            {
                using var osbStream = resolved.OpenStream(osbKey);
                if (osbStream != null)
                {
                    using var osbReader = new LineBufferedReader(osbStream);
                    sb = sbDecoder.Decode(reader, osbReader);
                }
                else
                {
                    sb = sbDecoder.Decode(reader);
                }
            }
            else
            {
                sb = sbDecoder.Decode(reader);
            }

            sb.BeatmapInfo = BeatmapInfo;
            sb.Beatmap = decodedBeatmap;
            return sb;
        }
        catch
        {
            return base.GetStoryboard();
        }
    }

    public void SyncBackgroundVideos(int maxWaitMs = 500, double frameDurationMs = 16.6667)
    {
        ActiveStoryboard?.SyncActiveVideos(maxWaitMs, frameDurationMs);
    }

    protected override ISkin GetSkin()
    {
        var provider = new BeatmapStorageResourceProvider(audioManager, renderer, resourceStore);
        // Return CustomBeatmapLegacySkin directly (which IS a LegacySkin!) so LegacySkin type checks succeed!
        return new CustomBeatmapLegacySkin(
            new SkinInfo { Name = "BeatmapSkin" },
            provider,
            resourceStore,
            audioEngine);
    }

    public override Stream? GetStream(string storagePath) => resolved.OpenStream(storagePath);

    public void DisposeStores()
    {
        textureStore.Dispose();
        resourceStore.Dispose();
    }
}
