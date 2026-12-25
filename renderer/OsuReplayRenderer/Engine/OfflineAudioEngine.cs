using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.InteropServices;
using ManagedBass;
using ManagedBass.Fx;
using osu.Framework.Audio.Sample;
using OsuReplayRenderer.Models;

namespace OsuReplayRenderer.Engine;

public sealed class AudioSampleEvent
{
    public int EventId { get; init; }
    public float[] PcmStereo48k { get; init; } = Array.Empty<float>();
    public double StartVideoTimeSec { get; init; }
    public double? StopVideoTimeSec { get; set; }
    public double Volume { get; set; }
    public double Balance { get; set; }
    public double Frequency { get; set; } = 1.0;
    public bool Looping { get; init; }
    public bool IsBeatmapKeysound { get; init; }
}

public sealed class MusicFrameState
{
    public double VideoTimeSec { get; init; }
    public double FrameDurationSec { get; init; }
    public double TrackTimeMs { get; init; }
    public bool IsRunning { get; init; }
    public double Tempo { get; init; } = 1.0;
    public double Frequency { get; init; } = 1.0;
    public double Volume { get; init; } = 1.0;
}

public sealed class OfflineAudioEngine : IDisposable
{
    public const int SampleRate = 48000;
    public const int Channels = 2;

    private static readonly PropertyInfo? SampleIdProp =
        typeof(Sample).Assembly.GetType("osu.Framework.Audio.Sample.SampleBass")
            ?.GetProperty("SampleId", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

    private readonly double masterVolume;
    private readonly double musicVolume;
    private readonly double keysoundVolume;
    private readonly double audioOffsetMs;
    private readonly Func<double> getVideoTimeMs;

    private readonly ConcurrentDictionary<int, float[]> samplePcmCache = new();
    private readonly ConcurrentDictionary<int, AudioSampleEvent> eventsById = new();
    private readonly List<MusicFrameState> musicFrames = new();
    private readonly object musicLock = new();
    private int nextEventId;

    private byte[]? musicRawBytes;
    private string musicFileExtension = string.Empty;
    private float[]? musicDecodedStereo48k;
    private bool bassInitializedByUs;

    public int CapturedSampleCount => eventsById.Count;

    public OfflineAudioEngine(
        double masterVolume,
        double musicVolume,
        double keysoundVolume,
        double audioOffsetMs,
        Func<double> getVideoTimeMs)
    {
        this.masterVolume = Math.Clamp(masterVolume, 0.0, 2.0);
        this.musicVolume = Math.Clamp(musicVolume, 0.0, 2.0);
        this.keysoundVolume = Math.Clamp(keysoundVolume, 0.0, 3.0);
        this.audioOffsetMs = audioOffsetMs;
        this.getVideoTimeMs = getVideoTimeMs;
    }

    public void EnsureBassNoSound()
    {
        // Device 0 is BASS "No Sound" which supports decode streams, BassFx tempo, and SampleLoad/SampleGetData!
        if (Bass.CurrentDevice < 0)
        {
            bassInitializedByUs = Bass.Init(0, SampleRate, DeviceInitFlags.Default);
        }
    }

    public double LoadMusicBytes(byte[]? bytes, string? audioExtension = null)
    {
        if (bytes == null || bytes.Length == 0)
            return 0;

        EnsureBassNoSound();
        musicRawBytes = bytes;
        musicFileExtension = (audioExtension ?? string.Empty).Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(musicFileExtension) && !musicFileExtension.StartsWith('.'))
            musicFileExtension = "." + musicFileExtension;
        musicDecodedStereo48k = DecodeAudioBytesToStereo48k(bytes, tempo: 1.0, frequency: 1.0).Pcm;
        if (musicDecodedStereo48k.Length == 0)
            return 0;

        return (musicDecodedStereo48k.Length / (double)Channels) / SampleRate * 1000.0;
    }

    public (float Left, float Right) GetMusicAmplitudeAt(double trackTimeMs)
    {
        var pcm = musicDecodedStereo48k;
        if (pcm == null || pcm.Length < 4 || trackTimeMs < 0)
            return (0f, 0f);

        int centerFrame = (int)(trackTimeMs / 1000.0 * SampleRate);
        int window = 512;
        int startFrame = Math.Max(0, centerFrame - window / 2);
        int endFrame = Math.Min(pcm.Length / 2, startFrame + window);
        if (endFrame <= startFrame)
            return (0f, 0f);

        float maxL = 0f, maxR = 0f;
        for (int f = startFrame; f < endFrame; f++)
        {
            float l = Math.Abs(pcm[f * 2]);
            float r = Math.Abs(pcm[f * 2 + 1]);
            if (l > maxL) maxL = l;
            if (r > maxR) maxR = r;
        }
        return (maxL, maxR);
    }

    public void RecordMusicFrame(
        double videoTimeSec,
        double frameDurationSec,
        double trackTimeMs,
        bool isRunning,
        double tempo,
        double frequency,
        double volume)
    {
        lock (musicLock)
        {
            musicFrames.Add(new MusicFrameState
            {
                VideoTimeSec = videoTimeSec,
                FrameDurationSec = frameDurationSec,
                TrackTimeMs = trackTimeMs,
                IsRunning = isRunning,
                Tempo = tempo,
                Frequency = frequency,
                Volume = volume
            });
        }
    }

    public int RecordSamplePlay(
        ISample underlyingSample,
        double channelVolume,
        double balance,
        double frequency,
        bool looping,
        bool isBeatmapKeysound)
    {
        if (SampleIdProp == null)
            return -1;

        int sampleId = 0;
        try
        {
            if (underlyingSample.GetType().Name == "SampleBass")
                sampleId = (int)(SampleIdProp.GetValue(underlyingSample) ?? 0);
        }
        catch
        {
            return -1;
        }

        if (sampleId == 0)
            return -1;

        float[]? pcm = ExtractSamplePcm48k(sampleId);
        if (pcm == null || pcm.Length == 0)
            return -1;

        int id = Interlocked.Increment(ref nextEventId);
        double videoTimeSec = Math.Max(0.0, (getVideoTimeMs() + audioOffsetMs) / 1000.0);

        var ev = new AudioSampleEvent
        {
            EventId = id,
            PcmStereo48k = pcm,
            StartVideoTimeSec = videoTimeSec,
            Volume = Math.Clamp(channelVolume, 0.0, 4.0),
            Balance = Math.Clamp(balance, -1.0, 1.0),
            Frequency = Math.Clamp(frequency <= 0 ? 1.0 : frequency, 0.1, 4.0),
            Looping = looping,
            IsBeatmapKeysound = isBeatmapKeysound
        };

        eventsById[id] = ev;
        return id;
    }

    public void RecordSampleStop(int eventId)
    {
        if (eventId <= 0)
            return;

        if (eventsById.TryGetValue(eventId, out var ev) && ev.StopVideoTimeSec == null)
        {
            ev.StopVideoTimeSec = Math.Max(ev.StartVideoTimeSec, (getVideoTimeMs() + audioOffsetMs) / 1000.0);
        }
    }

    private float[]? ExtractSamplePcm48k(int sampleId)
    {
        if (samplePcmCache.TryGetValue(sampleId, out var cached))
            return cached;

        SampleInfo info;
        try
        {
            info = Bass.SampleGetInfo(sampleId);
        }
        catch
        {
            return null;
        }
        if (info.Length <= 0 || info.Frequency <= 0 || info.Channels <= 0)
            return null;

        float[] srcFloats;
        if (info.Flags.HasFlag(BassFlags.Float))
        {
            srcFloats = new float[info.Length / sizeof(float)];
            if (!Bass.SampleGetData(sampleId, srcFloats))
                return null;
        }
        else if (info.Flags.HasFlag(BassFlags.Byte))
        {
            byte[] raw = new byte[info.Length];
            if (!Bass.SampleGetData(sampleId, raw))
                return null;
            srcFloats = new float[raw.Length];
            for (int i = 0; i < raw.Length; i++)
                srcFloats[i] = (raw[i] - 128f) / 128f;
        }
        else
        {
            short[] raw = new short[info.Length / sizeof(short)];
            if (!Bass.SampleGetData(sampleId, raw))
                return null;
            srcFloats = new float[raw.Length];
            for (int i = 0; i < raw.Length; i++)
                srcFloats[i] = raw[i] / 32768f;
        }

        float[] stereo48k = ConvertToStereo48k(srcFloats, info.Channels, info.Frequency);
        samplePcmCache[sampleId] = stereo48k;
        return stereo48k;
    }

    private static float[] ConvertToStereo48k(float[] src, int srcChannels, int srcRate)
    {
        int srcFrames = src.Length / srcChannels;
        if (srcFrames <= 0)
            return Array.Empty<float>();

        double ratio = (double)srcRate / SampleRate;
        int dstFrames = Math.Max(1, (int)Math.Round(srcFrames / ratio));
        float[] dst = new float[dstFrames * 2];

        for (int i = 0; i < dstFrames; i++)
        {
            double srcPos = i * ratio;
            int idx0 = (int)srcPos;
            int idx1 = Math.Min(srcFrames - 1, idx0 + 1);
            float frac = (float)(srcPos - idx0);

            if (srcChannels == 1)
            {
                float v = src[idx0] * (1f - frac) + src[idx1] * frac;
                dst[i * 2] = v;
                dst[i * 2 + 1] = v;
            }
            else
            {
                float l = src[idx0 * srcChannels] * (1f - frac) + src[idx1 * srcChannels] * frac;
                float r = src[idx0 * srcChannels + 1] * (1f - frac) + src[idx1 * srcChannels + 1] * frac;
                dst[i * 2] = l;
                dst[i * 2 + 1] = r;
            }
        }

        return dst;
    }

    private static (float[] Pcm, double AppliedTempo) DecodeAudioBytesToStereo48k(byte[] bytes, double tempo, double frequency)
    {
        int stream = Bass.CreateStream(bytes, 0, bytes.Length, BassFlags.Decode | BassFlags.Float | BassFlags.Prescan);
        if (stream == 0 && Bass.LastError == Errors.Init)
        {
            Bass.Init(0, SampleRate, DeviceInitFlags.Default);
            stream = Bass.CreateStream(bytes, 0, bytes.Length, BassFlags.Decode | BassFlags.Float | BassFlags.Prescan);
        }
        if (stream == 0)
        {
            IpcReporter.Status("audio", $"Warning: Bass.CreateStream failed ({Bass.LastError})");
            return (Array.Empty<float>(), 1.0);
        }

        int decodeHandle = stream;
        double appliedTempo = 1.0;
        try
        {
            if (Math.Abs(tempo - 1.0) > 0.001)
            {
                int tempoHandle = BassFx.TempoCreate(stream, BassFlags.Decode | BassFlags.FxFreeSource);
                if (tempoHandle != 0)
                {
                    decodeHandle = tempoHandle;
                    Bass.ChannelSetAttribute(decodeHandle, ChannelAttribute.Tempo, (tempo - 1.0) * 100.0);
                    appliedTempo = tempo;
                }
                else
                {
                    IpcReporter.Status("audio", $"Warning: BassFx.TempoCreate failed ({Bass.LastError}); falling back to unstretched decode with resampling.");
                }
            }

            if (!Bass.ChannelGetInfo(decodeHandle, out var info))
                return (Array.Empty<float>(), appliedTempo);

            var chunks = new List<float[]>();
            int totalFloats = 0;
            float[] buf = new float[16384];

            while (true)
            {
                int readBytes = Bass.ChannelGetData(decodeHandle, buf, buf.Length * sizeof(float));
                if (readBytes <= 0)
                    break;
                int count = readBytes / sizeof(float);
                float[] copy = new float[count];
                Array.Copy(buf, copy, count);
                chunks.Add(copy);
                totalFloats += count;
            }

            float[] combined = new float[totalFloats];
            int offset = 0;
            foreach (var c in chunks)
            {
                Array.Copy(c, 0, combined, offset, c.Length);
                offset += c.Length;
            }

            int effectiveRate = Math.Max(8000, (int)Math.Round(info.Frequency * Math.Clamp(frequency, 0.25, 4.0)));
            return (ConvertToStereo48k(combined, Math.Max(1, info.Channels), effectiveRate), appliedTempo);
        }
        finally
        {
            Bass.StreamFree(decodeHandle);
        }
    }

    public void MixToWav(string outputWavPath, double totalVideoDurationSec)
    {
        int totalFrames = Math.Max(1, (int)Math.Ceiling(totalVideoDurationSec * SampleRate));
        float[] mix = new float[totalFrames * Channels];

        // 1. Mix Music Track
        MixMusicTrack(mix, totalFrames);

        // 2. Mix All Captured Keysounds / Hitsounds / Skin Samples / Applause
        float sampleGainBase = (float)(masterVolume * keysoundVolume);
        if (sampleGainBase > 0.0001f)
        {
            foreach (var ev in eventsById.Values)
            {
                MixSampleEvent(mix, totalFrames, ev, sampleGainBase);
            }
        }

        // 3. Smooth soft limiter + write 24-bit PCM WAV (144 dB dynamic range for lossless FLAC/ALAC/PCM)
        WriteWav24(outputWavPath, mix, totalFrames);
    }

    /// <summary>
    /// Attempts to prepare a zero-reencode original beatmap audio stream copy when there are no
    /// keysounds, no speed mods (1.0x), unity volume, no mid-song seeks, and a container-compatible codec.
    /// </summary>
    public bool TryPrepareOriginalAudioStreamCopy(
        string targetDir,
        string containerExt,
        out string? rawAudioPath,
        out double startOffsetSec,
        out string reason)
    {
        rawAudioPath = null;
        startOffsetSec = 0;

        if (musicRawBytes == null || musicRawBytes.Length == 0 || string.IsNullOrEmpty(musicFileExtension))
        {
            reason = "原曲原始数据不可用，已切换为 24-bit 无损混音";
            return false;
        }

        if (keysoundVolume > 0.0001 && !eventsById.IsEmpty)
        {
            reason = "已包含 Key 音/打击音效，需要混音，已自动采用 24-bit 无损封装";
            return false;
        }

        if (Math.Abs(masterVolume * musicVolume - 1.0) >= 0.02)
        {
            reason = "已调整总音量/音乐音量，需要混音，已自动采用 24-bit 无损封装";
            return false;
        }

        string cExt = containerExt.ToLowerInvariant();
        bool compatible = cExt switch
        {
            ".mp4" or ".mov" => musicFileExtension is ".mp3" or ".aac" or ".m4a" or ".flac",
            ".mkv" => musicFileExtension is ".mp3" or ".ogg" or ".opus" or ".aac" or ".m4a" or ".flac" or ".wav",
            _ => false
        };
        if (!compatible)
        {
            reason = $"容器 {cExt} 不支持直接封装 {musicFileExtension} 原曲流，已自动采用无损封装";
            return false;
        }

        List<MusicFrameState> running;
        lock (musicLock)
        {
            running = musicFrames.Where(f => f.IsRunning).ToList();
        }
        if (running.Count == 0)
        {
            reason = "未检测到有效音乐播放帧，已切换为混音输出";
            return false;
        }

        var first = running[0];
        if (first.TrackTimeMs > 50.0)
        {
            reason = $"曲目从 {first.TrackTimeMs / 1000.0:F2}s 处起播（跳过前奏/跳转），已自动采用 24-bit 无损混音";
            return false;
        }

        for (int i = 0; i < running.Count; i++)
        {
            var mf = running[i];
            if (Math.Abs(mf.Tempo - 1.0) >= 0.001 || Math.Abs(mf.Frequency - 1.0) >= 0.001)
            {
                reason = "检测到变速/变调 Mod (DT/HT/NC)，已自动采用 24-bit 无损混音";
                return false;
            }
            if (i > 0)
            {
                double dt = mf.TrackTimeMs - running[i - 1].TrackTimeMs;
                if (dt < -10.0 || dt > 120.0)
                {
                    reason = "检测到曲目中段跳转，已自动采用 24-bit 无损混音";
                    return false;
                }
            }
        }

        Directory.CreateDirectory(targetDir);
        rawAudioPath = Path.Combine(targetDir, "original_audio" + musicFileExtension);
        File.WriteAllBytes(rawAudioPath, musicRawBytes);
        startOffsetSec = first.VideoTimeSec + audioOffsetMs / 1000.0;
        reason = $"已无损直出原曲音轨 ({musicFileExtension}, 零重编码)";
        return true;
    }

    private void MixMusicTrack(float[] mix, int totalOutFrames)
    {
        float musicGainBase = (float)(masterVolume * musicVolume);
        if (musicRawBytes == null || musicGainBase <= 0.0001f)
            return;

        List<MusicFrameState> frames;
        lock (musicLock)
        {
            frames = new List<MusicFrameState>(musicFrames);
        }

        if (frames.Count == 0)
            return;

        // Detect dominant tempo & frequency during running playback (e.g., DT = 1.5 tempo or NC = 1.5 freq)
        var runningFrames = frames.Where(f => f.IsRunning).ToList();
        if (runningFrames.Count == 0)
            return;

        double dominantTempo = runningFrames[runningFrames.Count / 2].Tempo;
        double dominantFreq = runningFrames[runningFrames.Count / 2].Frequency;

        float[]? musicPcm;
        double appliedTempo = 1.0;
        if (Math.Abs(dominantTempo - 1.0) < 0.001 && Math.Abs(dominantFreq - 1.0) < 0.001)
        {
            musicPcm = musicDecodedStereo48k;
        }
        else
        {
            var decoded = DecodeAudioBytesToStereo48k(musicRawBytes, dominantTempo, dominantFreq);
            musicPcm = decoded.Pcm;
            appliedTempo = decoded.AppliedTempo;
        }

        if (musicPcm == null || musicPcm.Length < 2)
        {
            IpcReporter.Status("audio", "Warning: Music PCM is empty; music track will be silent.");
            return;
        }

        int musicSrcFrames = musicPcm.Length / 2;
        double effectiveRate = appliedTempo * dominantFreq;
        int audibleFrames = 0;

        foreach (var mf in frames)
        {
            if (!mf.IsRunning || mf.Volume <= 0.0001)
                continue;

            audibleFrames++;
            int outStart = (int)Math.Round(mf.VideoTimeSec * SampleRate);
            int outEnd = (int)Math.Round((mf.VideoTimeSec + mf.FrameDurationSec) * SampleRate);
            int outLen = outEnd - outStart;
            if (outStart >= totalOutFrames || outLen <= 0)
                continue;

            // Map original beatmap TrackTimeMs -> tempo/freq-adjusted PCM frame position
            double pcmStartFrame = (mf.TrackTimeMs / 1000.0 / effectiveRate) * SampleRate;
            double frameStep = (mf.Tempo * mf.Frequency) / effectiveRate;
            float gain = musicGainBase * (float)mf.Volume;

            for (int i = 0; i < outLen; i++)
            {
                int outIdx = outStart + i;
                if (outIdx < 0 || outIdx >= totalOutFrames)
                    continue;

                double srcPos = pcmStartFrame + i * frameStep;
                if (srcPos < 0 || srcPos >= musicSrcFrames - 1)
                    continue;

                int s0 = (int)srcPos;
                float frac = (float)(srcPos - s0);
                float l = musicPcm[s0 * 2] * (1f - frac) + musicPcm[(s0 + 1) * 2] * frac;
                float r = musicPcm[s0 * 2 + 1] * (1f - frac) + musicPcm[(s0 + 1) * 2 + 1] * frac;

                mix[outIdx * 2] += l * gain;
                mix[outIdx * 2 + 1] += r * gain;
            }
        }

        IpcReporter.Status("audio",
            $"Music mixed: pcm={(musicSrcFrames / (double)SampleRate):F2}s, runningFrames={runningFrames.Count}, audibleFrames={audibleFrames}, tempo={dominantTempo:F2}, freq={dominantFreq:F2}");
    }

    private static void MixSampleEvent(float[] mix, int totalOutFrames, AudioSampleEvent ev, float sampleGainBase)
    {
        float[] pcm = ev.PcmStereo48k;
        int srcFrames = pcm.Length / 2;
        if (srcFrames <= 0)
            return;

        int outStart = (int)Math.Round(ev.StartVideoTimeSec * SampleRate);
        if (outStart >= totalOutFrames)
            return;

        int maxOutFrame = totalOutFrames;
        if (ev.StopVideoTimeSec.HasValue)
            maxOutFrame = Math.Min(totalOutFrames, (int)Math.Round(ev.StopVideoTimeSec.Value * SampleRate));

        float gain = sampleGainBase * (float)ev.Volume;
        if (gain <= 0.0001f)
            return;

        // BASS pan/balance law: balance in [-1, 1]
        float bal = (float)ev.Balance;
        float gainL = gain * (bal > 0 ? 1f - bal : 1f);
        float gainR = gain * (bal < 0 ? 1f + bal : 1f);

        double step = ev.Frequency;
        double srcPos = 0.0;

        for (int outIdx = outStart; outIdx < maxOutFrame; outIdx++)
        {
            if (srcPos >= srcFrames)
            {
                if (ev.Looping)
                    srcPos %= srcFrames;
                else
                    break;
            }

            if (outIdx >= 0)
            {
                int s0 = (int)srcPos;
                int s1 = s0 + 1 < srcFrames ? s0 + 1 : (ev.Looping ? 0 : s0);
                float frac = (float)(srcPos - s0);

                float l = pcm[s0 * 2] * (1f - frac) + pcm[s1 * 2] * frac;
                float r = pcm[s0 * 2 + 1] * (1f - frac) + pcm[s1 * 2 + 1] * frac;

                mix[outIdx * 2] += l * gainL;
                mix[outIdx * 2 + 1] += r * gainR;
            }

            srcPos += step;
        }
    }

    private static void WriteWav24(string path, float[] mix, int totalFrames)
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        const int bytesPerSample = 3;
        int dataBytes = totalFrames * Channels * bytesPerSample;
        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using var bw = new BinaryWriter(fs);

        bw.Write("RIFF"u8);
        bw.Write(36 + dataBytes);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);
        bw.Write((short)1); // PCM
        bw.Write((short)Channels);
        bw.Write(SampleRate);
        bw.Write(SampleRate * Channels * bytesPerSample);
        bw.Write((short)(Channels * bytesPerSample));
        bw.Write((short)24);
        bw.Write("data"u8);
        bw.Write(dataBytes);

        byte[] outBuf = new byte[Math.Min(dataBytes, 1024 * 1024 - ((1024 * 1024) % 3))];
        int outPos = 0;
        for (int i = 0; i < totalFrames * Channels; i++)
        {
            float v = SoftClip(mix[i]);
            int s = Math.Clamp((int)Math.Round(v * 8388607f), -8388608, 8388607);
            outBuf[outPos++] = (byte)(s & 0xFF);
            outBuf[outPos++] = (byte)((s >> 8) & 0xFF);
            outBuf[outPos++] = (byte)((s >> 16) & 0xFF);

            if (outPos >= outBuf.Length)
            {
                bw.Write(outBuf, 0, outPos);
                outPos = 0;
            }
        }
        if (outPos > 0)
            bw.Write(outBuf, 0, outPos);
    }

    private static float SoftClip(float x)
    {
        const float threshold = 0.92f;
        float ax = Math.Abs(x);
        if (ax <= threshold)
            return x;
        float excess = (ax - threshold) / (1f - threshold);
        float limited = threshold + (1f - threshold) * MathF.Tanh(excess);
        return MathF.CopySign(Math.Min(0.9999f, limited), x);
    }

    public void Dispose()
    {
        if (bassInitializedByUs)
        {
            try { Bass.Free(); } catch { }
        }
    }
}
