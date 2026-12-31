using System.Text.Json.Serialization;

namespace OsuReplayRenderer.Models;

public sealed class RenderConfig
{
    [JsonPropertyName("replay_path")]
    public string ReplayPath { get; set; } = string.Empty;

    [JsonPropertyName("skin_path")]
    public string SkinPath { get; set; } = string.Empty;

    [JsonPropertyName("beatmap_path")]
    public string? BeatmapPath { get; set; }

    [JsonPropertyName("osu_lazer_bin_dir")]
    public string? OsuLazerBinDir { get; set; }

    [JsonPropertyName("osu_lazer_data_dir")]
    public string? OsuLazerDataDir { get; set; }

    [JsonPropertyName("osu_stable_dir")]
    public string? OsuStableDir { get; set; }

    [JsonPropertyName("output_path")]
    public string OutputPath { get; set; } = string.Empty;

    [JsonPropertyName("ffmpeg_path")]
    public string FfmpegPath { get; set; } = "ffmpeg";

    // Video settings
    [JsonPropertyName("width")]
    public int Width { get; set; } = 1920;

    [JsonPropertyName("height")]
    public int Height { get; set; } = 1080;

    [JsonPropertyName("fps")]
    public int Fps { get; set; } = 60;

    [JsonPropertyName("video_codec")]
    public string VideoCodec { get; set; } = "libx264";

    [JsonPropertyName("crf")]
    public int Crf { get; set; } = 18;

    [JsonPropertyName("encoder_preset")]
    public string EncoderPreset { get; set; } = "medium";

    [JsonPropertyName("audio_bitrate")]
    public string AudioBitrate { get; set; } = "320k";

    // Render speed mode settings ("turbo", "balanced", "low")
    [JsonPropertyName("render_speed_mode")]
    public string RenderSpeedMode { get; set; } = "balanced";

    [JsonPropertyName("turbo_backend")]
    public string TurboBackend { get; set; } = "cpu_multi"; // "cpu_multi", "gpu"

    [JsonPropertyName("low_mode_frame_delay_ms")]
    public int LowModeFrameDelayMs { get; set; } = 12;

    [JsonPropertyName("encoder_threads")]
    public int EncoderThreads { get; set; } = 0; // 0 = auto; >0 = explicit cap for concurrent workers

    // Background / visual settings
    [JsonPropertyName("background_dim")]
    public double BackgroundDim { get; set; } = 0.80;

    [JsonPropertyName("background_blur")]
    public double BackgroundBlur { get; set; } = 0.0;

    [JsonPropertyName("show_storyboard_and_video")]
    public bool ShowStoryboardAndVideo { get; set; } = true;

    [JsonPropertyName("lighten_during_breaks")]
    public bool LightenDuringBreaks { get; set; } = true;

    [JsonPropertyName("use_beatmap_skins")]
    public bool UseBeatmapSkins { get; set; } = false;

    [JsonPropertyName("use_beatmap_colours")]
    public bool UseBeatmapColours { get; set; } = true;

    // Mania-specific settings
    [JsonPropertyName("mania_scroll_speed")]
    public double ManiaScrollSpeed { get; set; } = 28.0;

    [JsonPropertyName("mania_scroll_direction")]
    public string ManiaScrollDirection { get; set; } = "Down";

    // Audio / Keysound settings
    [JsonPropertyName("master_volume")]
    public double MasterVolume { get; set; } = 1.0;

    [JsonPropertyName("music_volume")]
    public double MusicVolume { get; set; } = 0.75;

    [JsonPropertyName("keysound_volume")]
    public double KeysoundVolume { get; set; } = 0.85;

    [JsonPropertyName("use_beatmap_hitsounds")]
    public bool UseBeatmapHitsounds { get; set; } = true;

    [JsonPropertyName("audio_offset_ms")]
    public double AudioOffsetMs { get; set; } = 0.0;

    // Gameplay HUD / Results settings
    [JsonPropertyName("show_hud")]
    public bool ShowHud { get; set; } = true;

    [JsonPropertyName("show_key_overlay")]
    public bool ShowKeyOverlay { get; set; } = true;

    [JsonPropertyName("show_leaderboard")]
    public bool ShowLeaderboard { get; set; } = false;

    [JsonPropertyName("show_replay_settings")]
    public bool ShowReplaySettings { get; set; } = false;

    [JsonPropertyName("auto_skip_intro")]
    public bool AutoSkipIntro { get; set; } = false;

    [JsonPropertyName("show_results_screen")]
    public bool ShowResultsScreen { get; set; } = true;

    [JsonPropertyName("results_screen_style")]
    public string ResultsScreenStyle { get; set; } = "lazer"; // "lazer" or "stable"

    [JsonPropertyName("use_skinned_results_v2")]
    public bool UseSkinnedResultsV2 { get; set; } = true;

    [JsonPropertyName("results_duration_seconds")]
    public double ResultsDurationSeconds { get; set; } = 6.0;

    [JsonPropertyName("preferred_beatmap_source")]
    public string PreferredBeatmapSource { get; set; } = "auto"; // "auto", "lazer", "stable"

    // Client compatibility & stable classic mode
    [JsonPropertyName("client_mode")]
    public string ClientMode { get; set; } = "auto"; // "auto", "lazer", "stable"

    [JsonPropertyName("use_classic_scoring")]
    public bool UseClassicScoring { get; set; } = false;

    // "auto" (follow replay), "v1" (ScoreV1 / Classic), "v2" (ScoreV2), "v3" (osu!lazer)
    [JsonPropertyName("scoring_version")]
    public string ScoringVersion { get; set; } = "auto";

    // "auto" (follow scoring_version), "standardised" (1,000,000), "classic"
    [JsonPropertyName("score_display_mode")]
    public string ScoreDisplayMode { get; set; } = "auto";

    public string ResolveEffectiveScoringVersion() =>
        Engine.ScoringVersionHelper.Normalize(ScoringVersion, UseClassicScoring);

    // Optional tosu-style overlay plugins
    [JsonPropertyName("tosu_overlay")]
    public TosuOverlayConfig? TosuOverlay { get; set; }

    // Optional corner label (used by side-by-side comparison mode)
    [JsonPropertyName("comparison_label")]
    public string? ComparisonLabel { get; set; }

    // Preview & testing hooks
    [JsonPropertyName("preview_output_path")]
    public string? PreviewOutputPath { get; set; }

    [JsonPropertyName("preview_every_n_frames")]
    public int PreviewEveryNFrames { get; set; } = 30;

    [JsonPropertyName("max_gameplay_seconds")]
    public double? MaxGameplaySeconds { get; set; }

    [JsonPropertyName("jump_to_results_after_seconds")]
    public double? JumpToResultsAfterSeconds { get; set; }
}

public sealed class ReplaySummary
{
    [JsonPropertyName("replay_path")]
    public string ReplayPath { get; set; } = string.Empty;

    [JsonPropertyName("mode")]
    public int Mode { get; set; }

    [JsonPropertyName("mode_name")]
    public string ModeName { get; set; } = "osu!";

    [JsonPropertyName("version")]
    public int Version { get; set; }

    [JsonPropertyName("is_lazer_replay")]
    public bool IsLazerReplay { get; set; }

    [JsonPropertyName("beatmap_md5")]
    public string BeatmapMd5 { get; set; } = string.Empty;

    [JsonPropertyName("player_name")]
    public string PlayerName { get; set; } = string.Empty;

    [JsonPropertyName("mods")]
    public string[] Mods { get; set; } = Array.Empty<string>();

    [JsonPropertyName("legacy_mods")]
    public int LegacyMods { get; set; }

    [JsonPropertyName("total_score")]
    public long TotalScore { get; set; }

    [JsonPropertyName("max_combo")]
    public int MaxCombo { get; set; }

    [JsonPropertyName("accuracy")]
    public double Accuracy { get; set; }

    [JsonPropertyName("grade")]
    public string Grade { get; set; } = "D";

    [JsonPropertyName("count_geki")]
    public int CountGeki { get; set; }

    [JsonPropertyName("count_300")]
    public int Count300 { get; set; }

    [JsonPropertyName("count_katu")]
    public int CountKatu { get; set; }

    [JsonPropertyName("count_100")]
    public int Count100 { get; set; }

    [JsonPropertyName("count_50")]
    public int Count50 { get; set; }

    [JsonPropertyName("count_miss")]
    public int CountMiss { get; set; }

    [JsonPropertyName("replay_frame_count")]
    public int ReplayFrameCount { get; set; }

    [JsonPropertyName("replay_duration_ms")]
    public double ReplayDurationMs { get; set; }

    [JsonPropertyName("timestamp_utc")]
    public string TimestampUtc { get; set; } = string.Empty;

    [JsonPropertyName("beatmap")]
    public BeatmapSummary? Beatmap { get; set; }
}

public sealed class BeatmapSummary
{
    [JsonPropertyName("source")]
    public string Source { get; set; } = string.Empty; // "lazer", "stable", "file"

    [JsonPropertyName("md5")]
    public string Md5 { get; set; } = string.Empty;

    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    [JsonPropertyName("title_unicode")]
    public string TitleUnicode { get; set; } = string.Empty;

    [JsonPropertyName("artist")]
    public string Artist { get; set; } = string.Empty;

    [JsonPropertyName("artist_unicode")]
    public string ArtistUnicode { get; set; } = string.Empty;

    [JsonPropertyName("creator")]
    public string Creator { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("mode")]
    public int Mode { get; set; }

    [JsonPropertyName("mode_name")]
    public string ModeName { get; set; } = "osu!";

    [JsonPropertyName("length_ms")]
    public double LengthMs { get; set; }

    [JsonPropertyName("bpm")]
    public double Bpm { get; set; }

    [JsonPropertyName("ar")]
    public float Ar { get; set; }

    [JsonPropertyName("cs")]
    public float Cs { get; set; }

    [JsonPropertyName("od")]
    public float Od { get; set; }

    [JsonPropertyName("hp")]
    public float Hp { get; set; }

    [JsonPropertyName("star_rating")]
    public double StarRating { get; set; }

    [JsonPropertyName("audio_filename")]
    public string AudioFilename { get; set; } = string.Empty;

    [JsonPropertyName("background_filename")]
    public string BackgroundFilename { get; set; } = string.Empty;

    [JsonPropertyName("has_video")]
    public bool HasVideo { get; set; }

    [JsonPropertyName("has_storyboard")]
    public bool HasStoryboard { get; set; }

    [JsonPropertyName("osu_file_path")]
    public string OsuFilePath { get; set; } = string.Empty;

    [JsonPropertyName("beatmap_set_id")]
    public int BeatmapSetId { get; set; }

    [JsonPropertyName("beatmap_id")]
    public int BeatmapId { get; set; }
}

public sealed class SkinSummary
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("source")]
    public string Source { get; set; } = string.Empty; // "file", "lazer", "stable"

    [JsonPropertyName("path_or_id")]
    public string PathOrId { get; set; } = string.Empty;
}
