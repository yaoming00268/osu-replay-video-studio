using System.Reflection;
using osu.Framework.Audio;
using osu.Framework.Audio.Sample;
using osu.Framework.Bindables;
using osu.Game.Skinning;

namespace OsuReplayRenderer.Engine;

/// <summary>
/// Wraps any osu!lazer SampleChannel to record exact playback timestamps and audio parameters into OfflineAudioEngine.
/// </summary>
public sealed class RecordingSampleChannel : SampleChannel
{
    private readonly ISample underlyingSample;
    private readonly SampleChannel? innerChannel;
    private readonly OfflineAudioEngine audioEngine;
    private readonly bool isBeatmapKeysound;
    private int activeEventId;
    private bool isPlaying;

    public override bool Playing => isPlaying;

    public RecordingSampleChannel(
        ISample underlyingSample,
        SampleChannel? innerChannel,
        OfflineAudioEngine audioEngine,
        bool isBeatmapKeysound)
        : base(underlyingSample.Name)
    {
        this.underlyingSample = underlyingSample;
        this.innerChannel = innerChannel;
        this.audioEngine = audioEngine;
        this.isBeatmapKeysound = isBeatmapKeysound;

        if (innerChannel != null)
        {
            AddAdjustment(AdjustableProperty.Balance, innerChannel.Balance);
            AddAdjustment(AdjustableProperty.Frequency, innerChannel.Frequency);
        }
    }

    public override void Play()
    {
        // RecordingSampleChannel is not attached to AudioManager's muted global mixer,
        // so AggregateVolume reflects authentic hitobject / timing-point / DrawableSample volume.
        double vol = Math.Clamp(AggregateVolume.Value * underlyingSample.Volume.Value, 0.0, 2.0);
        if (vol > 0.0001)
        {
            double bal = AggregateBalance.Value + underlyingSample.AggregateBalance.Value;
            double freq = AggregateFrequency.Value * underlyingSample.AggregateFrequency.Value;

            activeEventId = audioEngine.RecordSamplePlay(
                underlyingSample,
                vol,
                bal,
                freq,
                Looping,
                isBeatmapKeysound);
        }

        isPlaying = true;
        base.Play();
    }

    public override void Stop()
    {
        isPlaying = false;
        if (activeEventId > 0)
        {
            audioEngine.RecordSampleStop(activeEventId);
            activeEventId = 0;
        }
        innerChannel?.Stop();
        base.Stop();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            isPlaying = false;
            if (activeEventId > 0)
                audioEngine.RecordSampleStop(activeEventId);
            innerChannel?.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>
/// Wraps an osu!lazer ISample so every GetChannel() / Play() call is captured deterministically.
/// </summary>
public sealed class RecordingSample : ISample
{
    private readonly ISample inner;
    private readonly OfflineAudioEngine audioEngine;
    private readonly bool isBeatmapKeysound;

    public RecordingSample(ISample inner, OfflineAudioEngine audioEngine, bool isBeatmapKeysound)
    {
        this.inner = inner;
        this.audioEngine = audioEngine;
        this.isBeatmapKeysound = isBeatmapKeysound;
    }

    public string Name => inner.Name;
    public double Length => inner.Length;
    public bool IsLoaded => inner.IsLoaded;
    public Bindable<int> PlaybackConcurrency => inner.PlaybackConcurrency;
    public BindableNumber<double> Volume => inner.Volume;
    public BindableNumber<double> Balance => inner.Balance;
    public BindableNumber<double> Frequency => inner.Frequency;
    public BindableNumber<double> Tempo => inner.Tempo;
    public IBindable<double> AggregateVolume => inner.AggregateVolume;
    public IBindable<double> AggregateBalance => inner.AggregateBalance;
    public IBindable<double> AggregateFrequency => inner.AggregateFrequency;
    public IBindable<double> AggregateTempo => inner.AggregateTempo;

    public void AddAdjustment(AdjustableProperty type, IBindable<double> adjustBindable) => inner.AddAdjustment(type, adjustBindable);
    public void RemoveAdjustment(AdjustableProperty type, IBindable<double> adjustBindable) => inner.RemoveAdjustment(type, adjustBindable);
    public void RemoveAllAdjustments(AdjustableProperty type) => inner.RemoveAllAdjustments(type);
    public void BindAdjustments(IAggregateAudioAdjustment component) => inner.BindAdjustments(component);
    public void UnbindAdjustments(IAggregateAudioAdjustment component) => inner.UnbindAdjustments(component);

    public SampleChannel GetChannel()
    {
        SampleChannel? innerCh = null;
        try { innerCh = inner.GetChannel(); } catch { }
        return new RecordingSampleChannel(inner, innerCh, audioEngine, isBeatmapKeysound);
    }

    public SampleChannel Play()
    {
        var ch = GetChannel();
        ch.Play();
        return ch;
    }
}

/// <summary>
/// Hooks audio sample playback on osu!lazer skins while preserving exact concrete Skin types
/// (LegacySkin, ArgonSkin, TrianglesSkin) so all 4 ruleset skin transformers work 100% identically to osu!lazer!
/// </summary>
public static class SkinAudioHook
{
    private static readonly FieldInfo? ActiveChannelsField =
        typeof(AudioManager).Assembly
            .GetType("osu.Framework.Audio.Mixing.Bass.BassAudioMixer")
            ?.GetField("activeChannels", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    private static readonly FieldInfo? SampleField =
        typeof(SampleChannel).Assembly
            .GetType("osu.Framework.Audio.Sample.SampleChannelBass")
            ?.GetField("sample", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    private static readonly PropertyInfo? ActiveMixersProp =
        typeof(AudioManager).GetProperty("ActiveMixers", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    private static readonly FieldInfo? AdjustmentsField =
        typeof(AdjustableAudioComponent).GetField("adjustments", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? VolumeAggregateField =
        typeof(AudioAdjustments).GetField("volumeAggregate", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? SourceMappingField =
        typeof(AggregateBindable<double>).GetField("sourceMapping", BindingFlags.Instance | BindingFlags.NonPublic);

    /// <summary>
    /// Computes the true local volume of a SampleChannel (including DrawableSample / timing-point adjustments)
    /// while ignoring the muted global AudioManager volume (which zeros underlying.AggregateVolume).
    /// </summary>
    private static double ComputeLocalChannelVolume(SampleChannel sc, ISample underlying)
    {
        double vol = sc.Volume.Value * underlying.Volume.Value;

        if (AdjustmentsField != null && VolumeAggregateField != null && SourceMappingField != null)
        {
            try
            {
                if (AdjustmentsField.GetValue(sc) is AudioAdjustments adj &&
                    VolumeAggregateField.GetValue(adj) is AggregateBindable<double> agg &&
                    SourceMappingField.GetValue(agg) is System.Collections.IEnumerable entries)
                {
                    double product = 1.0;
                    foreach (var entry in entries)
                    {
                        var pairType = entry.GetType();
                        var item1 = pairType.GetField("Item1")?.GetValue(entry); // weak
                        var item2 = pairType.GetField("Item2")?.GetValue(entry); // strong (original source)

                        if (ReferenceEquals(item2, underlying.AggregateVolume))
                            continue;

                        if (item1 is IBindable<double> b)
                            product *= b.Value;
                        else if (item2 is IBindable<double> b2)
                            product *= b2.Value;
                    }
                    vol = product * underlying.Volume.Value;
                }
            }
            catch
            {
                // Fallback to direct sc.Volume * underlying.Volume
            }
        }

        return Math.Clamp(vol, 0.0, 2.0);
    }

    /// <summary>
    /// Scans all active AudioMixers in AudioManager for newly started SampleChannelBass instances
    /// and records them into OfflineAudioEngine. Captures ALL sounds across user skin, beatmap keysounds,
    /// fallback default skin, combo break, spinner, and results screen applause without altering ANY Skin type!
    /// </summary>
    public static void PollActiveAudioMixers(
        AudioManager audioManager,
        OfflineAudioEngine audioEngine,
        HashSet<SampleChannel> seenPlaying,
        Dictionary<SampleChannel, int> activeEventIds)
    {
        if (ActiveChannelsField == null || SampleField == null)
            return;

        var activeChannelsField = ActiveChannelsField;
        var sampleField = SampleField;
        var currentlyPlaying = new HashSet<SampleChannel>(ReferenceEqualityComparer.Instance);

        void InspectMixer(object? mixer)
        {
            if (mixer == null)
                return;

            if (activeChannelsField.GetValue(mixer) is not System.Collections.IEnumerable channels)
                return;

            List<object> snapshot;
            try
            {
                snapshot = channels.Cast<object>().ToList();
            }
            catch
            {
                return;
            }

            foreach (var chObj in snapshot)
            {
                if (chObj is not SampleChannel sc)
                    continue;

                if (sc.Playing || sc.Played)
                {
                    currentlyPlaying.Add(sc);
                    if (seenPlaying.Add(sc))
                    {
                        if (sampleField.GetValue(sc) is ISample underlying)
                        {
                            // Audio.Volume is muted (0) to keep speakers silent during offline render;
                            // extract true local volume (including timing-point & DrawableSample adjustments)
                            // without forcing intentionally silent (0%) samples to 1.0.
                            double vol = ComputeLocalChannelVolume(sc, underlying);
                            if (vol > 0.0001)
                            {
                                double bal = sc.AggregateBalance.Value;
                                double freq = sc.AggregateFrequency.Value;
                                int evId = audioEngine.RecordSamplePlay(
                                    underlying,
                                    vol,
                                    bal,
                                    freq,
                                    sc.Looping,
                                    isBeatmapKeysound: false);
                                if (evId > 0)
                                    activeEventIds[sc] = evId;
                            }
                        }
                    }
                }
            }
        }

        InspectMixer(audioManager.SampleMixer);
        if (ActiveMixersProp?.GetValue(audioManager) is System.Collections.IEnumerable mixers)
        {
            foreach (var m in mixers)
                InspectMixer(m);
        }

        // Detect stopped looping channels
        var stopped = new List<SampleChannel>();
        foreach (var kv in activeEventIds)
        {
            if (!kv.Key.Playing && !currentlyPlaying.Contains(kv.Key))
            {
                audioEngine.RecordSampleStop(kv.Value);
                stopped.Add(kv.Key);
            }
        }
        foreach (var s in stopped)
            activeEventIds.Remove(s);
    }
}
