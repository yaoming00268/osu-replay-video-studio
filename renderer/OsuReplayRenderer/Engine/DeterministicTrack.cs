using System.Reflection;
using osu.Framework.Audio;
using osu.Framework.Audio.Track;
using osu.Framework.Bindables;

namespace OsuReplayRenderer.Engine;

/// <summary>
/// A deterministic osu!framework Track driven strictly by rendered video frame steps instead of wall-clock/audio hardware time.
/// Guarantees frame-exact A/V synchronization regardless of render speed, FPS, or rate mods (DT/HT/NC).
/// </summary>
public sealed class DeterministicTrack : Track
{
    private static readonly FieldInfo? AdjustmentsField =
        typeof(AdjustableAudioComponent).GetField("adjustments", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? VolumeAggregateField =
        typeof(AudioAdjustments).GetField("volumeAggregate", BindingFlags.Instance | BindingFlags.NonPublic);

    private static readonly FieldInfo? SourceMappingField =
        typeof(AggregateBindable<double>).GetField("sourceMapping", BindingFlags.Instance | BindingFlags.NonPublic);

    private readonly OfflineAudioEngine audioEngine;
    private readonly AudioManager? audioManager;
    private double currentTime;
    private bool isRunning;

    public DeterministicTrack(string name, double lengthMs, OfflineAudioEngine audioEngine, AudioManager? audioManager = null)
        : base(name)
    {
        this.audioEngine = audioEngine;
        this.audioManager = audioManager;
        Length = lengthMs > 0 ? lengthMs : 120_000;
    }

    public override bool IsLoaded => true;
    public override bool IsDummyDevice => true;
    public override double CurrentTime => currentTime;
    public override bool IsRunning => isRunning;

    public override void Start() => isRunning = true;

    public override Task StartAsync()
    {
        Start();
        return Task.CompletedTask;
    }

    public override void Stop() => isRunning = false;

    public override Task StopAsync()
    {
        Stop();
        return Task.CompletedTask;
    }

    public override bool Seek(double seek)
    {
        currentTime = Math.Clamp(seek, 0, Length);
        return true;
    }

    public override Task<bool> SeekAsync(double seek) => Task.FromResult(Seek(seek));

    public override ChannelAmplitudes CurrentAmplitudes
    {
        get
        {
            if (!isRunning)
                return ChannelAmplitudes.Empty;

            var (l, r) = audioEngine.GetMusicAmplitudeAt(currentTime);
            return new ChannelAmplitudes(l, r);
        }
    }

    /// <summary>
    /// Computes the true local volume of this track (including local fades/gameplay adjustments)
    /// while ignoring the muted global AudioManager / TrackStore volume used to keep speakers silent.
    /// </summary>
    private double ComputeLocalTrackVolume()
    {
        if (AdjustmentsField != null && VolumeAggregateField != null && SourceMappingField != null)
        {
            try
            {
                if (AdjustmentsField.GetValue(this) is AudioAdjustments adj &&
                    VolumeAggregateField.GetValue(adj) is AggregateBindable<double> agg &&
                    SourceMappingField.GetValue(agg) is System.Collections.IEnumerable entries)
                {
                    object? tracksAdj = audioManager?.Tracks;
                    var globalMutedRefs = new HashSet<object>(ReferenceEqualityComparer.Instance);
                    if (audioManager != null)
                    {
                        globalMutedRefs.Add(audioManager.Volume);
                        globalMutedRefs.Add(audioManager.AggregateVolume);
                        if (audioManager.Tracks is AdjustableAudioComponent tc)
                        {
                            globalMutedRefs.Add(tc.Volume);
                            globalMutedRefs.Add(tc.AggregateVolume);
                        }
                        if (tracksAdj != null)
                        {
                            var vtProp = tracksAdj.GetType().GetProperty("Volume", BindingFlags.Public | BindingFlags.Instance);
                            var avProp = tracksAdj.GetType().GetProperty("AggregateVolume", BindingFlags.Public | BindingFlags.Instance);
                            if (vtProp?.GetValue(tracksAdj) is object vt) globalMutedRefs.Add(vt);
                            if (avProp?.GetValue(tracksAdj) is object av) globalMutedRefs.Add(av);
                        }
                    }

                    double product = 1.0;
                    foreach (var entry in entries)
                    {
                        var pairType = entry.GetType();
                        var item1 = pairType.GetField("Item1")?.GetValue(entry);
                        var item2 = pairType.GetField("Item2")?.GetValue(entry);

                        if (item2 != null && globalMutedRefs.Contains(item2))
                            continue;

                        double v = 1.0;
                        if (item1 is IBindable<double> b)
                            v = b.Value;
                        else if (item2 is IBindable<double> b2)
                            v = b2.Value;

                        // Global muted AudioManager volume can also propagate through an intermediate wrapper
                        // whose value is exactly 0 when AudioManager.Volume.Value == 0 and no local fade zeroed Volume.
                        if (v <= 0.0001 && audioManager != null && audioManager.Volume.Value <= 0.0001 && !ReferenceEquals(item2, Volume))
                            continue;

                        product *= v;
                    }

                    return Math.Clamp(product, 0.0, 2.0);
                }
            }
            catch
            {
                // Fallback below
            }
        }

        return Math.Clamp(Volume.Value, 0.0, 2.0);
    }

    /// <summary>
    /// Advances the track by one exact deterministic video frame and records the audio state for offline mixdown.
    /// </summary>
    public void AdvanceVideoFrame(double videoTimeSec, double frameDurationMs)
    {
        double tempo = AggregateTempo.Value;
        double freq = AggregateFrequency.Value;
        double rate = tempo * freq;
        double volume = ComputeLocalTrackVolume();

        audioEngine.RecordMusicFrame(
            videoTimeSec,
            frameDurationMs / 1000.0,
            currentTime,
            isRunning,
            tempo,
            freq,
            volume);

        if (!isRunning)
            return;

        currentTime += frameDurationMs * rate;

        if (currentTime >= Length)
        {
            if (Looping)
            {
                currentTime = RestartPoint;
            }
            else
            {
                currentTime = Length;
                isRunning = false;
                RaiseCompleted();
            }
        }
        else if (currentTime < 0)
        {
            currentTime = 0;
        }
    }
}
