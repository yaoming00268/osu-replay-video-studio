using System.Text.Json.Serialization;

namespace OsuReplayRenderer.Models;

public sealed class TosuOverlayConfig
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = false;

    [JsonPropertyName("theme")]
    public string Theme { get; set; } = "argon_lazer"; // "argon_lazer", "acrylic_pill", "tosu_minimal", "stream_dock", "sakura_glass", "neon_cyber", "clean_light"

    [JsonPropertyName("font_family")]
    public string FontFamily { get; set; } = "torus"; // "torus", "torus_alternate", "inter", "venera"

    [JsonPropertyName("opacity")]
    public double Opacity { get; set; } = 0.92;

    [JsonPropertyName("card_bg_opacity")]
    public double CardBgOpacity { get; set; } = 0.78;

    [JsonPropertyName("border_opacity")]
    public double BorderOpacity { get; set; } = 0.55;

    [JsonPropertyName("corner_radius")]
    public float CornerRadius { get; set; } = 12f;

    [JsonPropertyName("scale")]
    public double Scale { get; set; } = 1.0;

    [JsonPropertyName("use_normalized_positions")]
    public bool UseNormalizedPositions { get; set; } = true;

    // 1. Dan / Difficulty Badge
    [JsonPropertyName("show_dan_difficulty")]
    public bool ShowDanDifficulty { get; set; } = true;

    [JsonPropertyName("dan_position")]
    public string DanPosition { get; set; } = "TopLeft";

    [JsonPropertyName("dan_offset_x")]
    public float DanOffsetX { get; set; } = 24f;

    [JsonPropertyName("dan_offset_y")]
    public float DanOffsetY { get; set; } = 134f;

    [JsonPropertyName("dan_norm_x")]
    public float DanNormX { get; set; } = 0.11f;

    [JsonPropertyName("dan_norm_y")]
    public float DanNormY { get; set; } = 0.22f;

    [JsonPropertyName("dan_opacity")]
    public double DanOpacity { get; set; } = 1.0;

    [JsonPropertyName("dan_scale")]
    public double DanScale { get; set; } = 1.0;

    [JsonPropertyName("dan_border_opacity")]
    public double? DanBorderOpacity { get; set; }

    [JsonPropertyName("custom_dan_label")]
    public string? CustomDanLabel { get; set; }

    [JsonPropertyName("show_ln_dan")]
    public bool ShowLnDan { get; set; } = true;

    [JsonPropertyName("always_show_ln_dan")]
    public bool AlwaysShowLnDan { get; set; } = false;

    [JsonPropertyName("show_pattern_analysis")]
    public bool ShowPatternAnalysis { get; set; } = true;

    [JsonPropertyName("show_sunny_sr")]
    public bool ShowSunnySr { get; set; } = true;

    [JsonPropertyName("extended_dan_range")]
    public bool ExtendedDanRange { get; set; } = false;

    // 2. UR & Hit Error Monitor
    [JsonPropertyName("show_ur_overlay")]
    public bool ShowUrOverlay { get; set; } = true;

    [JsonPropertyName("show_hit_error_bar")]
    public bool ShowHitErrorBar { get; set; } = true;

    [JsonPropertyName("ur_position")]
    public string UrPosition { get; set; } = "BottomCenter";

    [JsonPropertyName("ur_offset_x")]
    public float UrOffsetX { get; set; } = 0f;

    [JsonPropertyName("ur_offset_y")]
    public float UrOffsetY { get; set; } = -24f;

    [JsonPropertyName("ur_norm_x")]
    public float UrNormX { get; set; } = 0.50f;

    [JsonPropertyName("ur_norm_y")]
    public float UrNormY { get; set; } = 0.94f;

    [JsonPropertyName("ur_opacity")]
    public double UrOpacity { get; set; } = 1.0;

    [JsonPropertyName("ur_scale")]
    public double UrScale { get; set; } = 1.0;

    [JsonPropertyName("ur_border_opacity")]
    public double? UrBorderOpacity { get; set; }

    // 3. Live PP & Judgement Counter
    [JsonPropertyName("show_pp_counter")]
    public bool ShowPpCounter { get; set; } = true;

    [JsonPropertyName("show_hit_counts")]
    public bool ShowHitCounts { get; set; } = true;

    [JsonPropertyName("pp_position")]
    public string PpPosition { get; set; } = "BottomRight";

    [JsonPropertyName("pp_offset_x")]
    public float PpOffsetX { get; set; } = -24f;

    [JsonPropertyName("pp_offset_y")]
    public float PpOffsetY { get; set; } = -126f;

    [JsonPropertyName("pp_norm_x")]
    public float PpNormX { get; set; } = 0.89f;

    [JsonPropertyName("pp_norm_y")]
    public float PpNormY { get; set; } = 0.84f;

    [JsonPropertyName("pp_opacity")]
    public double PpOpacity { get; set; } = 1.0;

    [JsonPropertyName("pp_scale")]
    public double PpScale { get; set; } = 1.0;

    [JsonPropertyName("pp_border_opacity")]
    public double? PpBorderOpacity { get; set; }

    // 4. Strain / Note-Density Graph
    [JsonPropertyName("show_strain_graph")]
    public bool ShowStrainGraph { get; set; } = true;

    [JsonPropertyName("strain_position")]
    public string StrainPosition { get; set; } = "BottomLeft";

    [JsonPropertyName("strain_offset_x")]
    public float StrainOffsetX { get; set; } = 24f;

    [JsonPropertyName("strain_offset_y")]
    public float StrainOffsetY { get; set; } = -96f;

    [JsonPropertyName("strain_norm_x")]
    public float StrainNormX { get; set; } = 0.11f;

    [JsonPropertyName("strain_norm_y")]
    public float StrainNormY { get; set; } = 0.87f;

    [JsonPropertyName("strain_opacity")]
    public double StrainOpacity { get; set; } = 1.0;

    [JsonPropertyName("strain_scale")]
    public double StrainScale { get; set; } = 1.0;

    [JsonPropertyName("strain_border_opacity")]
    public double? StrainBorderOpacity { get; set; }

    // 5. KPS / Input Rate Monitor
    [JsonPropertyName("show_kps_counter")]
    public bool ShowKpsCounter { get; set; } = false;

    [JsonPropertyName("kps_position")]
    public string KpsPosition { get; set; } = "TopRight";

    [JsonPropertyName("kps_offset_x")]
    public float KpsOffsetX { get; set; } = -24f;

    [JsonPropertyName("kps_offset_y")]
    public float KpsOffsetY { get; set; } = 156f;

    [JsonPropertyName("kps_norm_x")]
    public float KpsNormX { get; set; } = 0.91f;

    [JsonPropertyName("kps_norm_y")]
    public float KpsNormY { get; set; } = 0.22f;

    [JsonPropertyName("kps_opacity")]
    public double KpsOpacity { get; set; } = 1.0;

    [JsonPropertyName("kps_scale")]
    public double KpsScale { get; set; } = 1.0;

    [JsonPropertyName("kps_border_opacity")]
    public double? KpsBorderOpacity { get; set; }

    // 6. Real-Time Live Dan Monitor
    [JsonPropertyName("show_live_dan")]
    public bool ShowLiveDan { get; set; } = true;

    [JsonPropertyName("live_dan_norm_x")]
    public float LiveDanNormX { get; set; } = 0.11f;

    [JsonPropertyName("live_dan_norm_y")]
    public float LiveDanNormY { get; set; } = 0.50f;

    [JsonPropertyName("live_dan_opacity")]
    public double LiveDanOpacity { get; set; } = 1.0;

    [JsonPropertyName("live_dan_scale")]
    public double LiveDanScale { get; set; } = 1.0;

    [JsonPropertyName("live_dan_border_opacity")]
    public double? LiveDanBorderOpacity { get; set; }

    [JsonPropertyName("live_dan_window_seconds")]
    public double LiveDanWindowSeconds { get; set; } = 5.0;

    // 7. User-Configurable Key Overlay Widget
    [JsonPropertyName("show_key_overlay_widget")]
    public bool ShowKeyOverlayWidget { get; set; } = false;

    [JsonPropertyName("key_overlay_keys")]
    public string KeyOverlayKeys { get; set; } = "D,F,J,K";

    [JsonPropertyName("key_overlay_show_trails")]
    public bool KeyOverlayShowTrails { get; set; } = true;

    [JsonPropertyName("key_overlay_show_kps")]
    public bool KeyOverlayShowKps { get; set; } = true;

    [JsonPropertyName("key_overlay_norm_x")]
    public float KeyOverlayNormX { get; set; } = 0.89f;

    [JsonPropertyName("key_overlay_norm_y")]
    public float KeyOverlayNormY { get; set; } = 0.52f;

    [JsonPropertyName("key_overlay_opacity")]
    public double KeyOverlayOpacity { get; set; } = 1.0;

    [JsonPropertyName("key_overlay_scale")]
    public double KeyOverlayScale { get; set; } = 1.0;

    [JsonPropertyName("key_overlay_border_opacity")]
    public double? KeyOverlayBorderOpacity { get; set; }
}

public sealed class CompareRenderConfig
{
    [JsonPropertyName("left_config")]
    public RenderConfig LeftConfig { get; set; } = new();

    [JsonPropertyName("right_config")]
    public RenderConfig RightConfig { get; set; } = new();

    [JsonPropertyName("slots")]
    public List<RenderConfig>? Slots { get; set; }

    [JsonPropertyName("output_path")]
    public string OutputPath { get; set; } = string.Empty;

    [JsonPropertyName("ffmpeg_path")]
    public string FfmpegPath { get; set; } = "ffmpeg";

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

    // "side_by_side_fill", "side_by_side_16_9", "top_bottom", "pip_bottom_right"
    [JsonPropertyName("layout")]
    public string Layout { get; set; } = "auto_grid";

    [JsonPropertyName("cell_fit_mode")]
    public string CellFitMode { get; set; } = "fill"; // "fill" or "keep_16_9"

    [JsonPropertyName("audio_source")]
    public string AudioSource { get; set; } = "slot_0";

    [JsonPropertyName("show_divider")]
    public bool ShowDivider { get; set; } = true;

    [JsonPropertyName("max_parallel")]
    public int MaxParallel { get; set; } = 0; // 0 = hardware-adaptive

    [JsonPropertyName("left_label")]
    public string? LeftLabel { get; set; }

    [JsonPropertyName("right_label")]
    public string? RightLabel { get; set; }

    [JsonPropertyName("render_parallel")]
    public bool RenderParallel { get; set; } = false;

    [JsonPropertyName("preview_output_path")]
    public string? PreviewOutputPath { get; set; }

    public List<RenderConfig> ResolveEffectiveSlots()
    {
        if (Slots != null && Slots.Count >= 2)
            return Slots.Take(8).ToList();

        var list = new List<RenderConfig>();
        LeftConfig.ComparisonLabel ??= string.IsNullOrWhiteSpace(LeftLabel) ? null : LeftLabel;
        RightConfig.ComparisonLabel ??= string.IsNullOrWhiteSpace(RightLabel) ? null : RightLabel;
        list.Add(LeftConfig);
        list.Add(RightConfig);
        return list;
    }
}

public sealed class LibrarySnapshot
{
    [JsonPropertyName("source")]
    public string Source { get; set; } = "lazer"; // "lazer" or "stable"

    [JsonPropertyName("data_dir")]
    public string DataDir { get; set; } = string.Empty;

    [JsonPropertyName("beatmaps")]
    public List<LibraryBeatmapItem> Beatmaps { get; set; } = new();

    [JsonPropertyName("scores")]
    public List<LibraryScoreItem> Scores { get; set; } = new();

    [JsonPropertyName("collections")]
    public List<LibraryCollectionItem> Collections { get; set; } = new();
}

public sealed class LibraryBeatmapItem
{
    [JsonPropertyName("source")]
    public string Source { get; set; } = string.Empty;

    [JsonPropertyName("set_key")]
    public string SetKey { get; set; } = string.Empty;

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

    [JsonPropertyName("source_tag")]
    public string SourceTag { get; set; } = string.Empty;

    [JsonPropertyName("tags")]
    public string Tags { get; set; } = string.Empty;

    [JsonPropertyName("mode")]
    public int Mode { get; set; }

    [JsonPropertyName("mode_name")]
    public string ModeName { get; set; } = "osu!";

    [JsonPropertyName("star_rating")]
    public double StarRating { get; set; }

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

    [JsonPropertyName("length_ms")]
    public double LengthMs { get; set; }

    [JsonPropertyName("drain_time_s")]
    public int DrainTimeSec { get; set; }

    [JsonPropertyName("object_count")]
    public int ObjectCount { get; set; }

    [JsonPropertyName("ranked_status")]
    public int RankedStatus { get; set; }

    [JsonPropertyName("ranked_status_name")]
    public string RankedStatusName { get; set; } = "Unknown";

    [JsonPropertyName("beatmap_id")]
    public int BeatmapId { get; set; }

    [JsonPropertyName("beatmap_set_id")]
    public int BeatmapSetId { get; set; }

    [JsonPropertyName("last_played_utc")]
    public string LastPlayedUtc { get; set; } = string.Empty;

    [JsonPropertyName("date_added_utc")]
    public string DateAddedUtc { get; set; } = string.Empty;

    [JsonPropertyName("best_grade")]
    public string BestGrade { get; set; } = string.Empty;

    [JsonPropertyName("score_count")]
    public int ScoreCount { get; set; }

    [JsonPropertyName("replay_count")]
    public int ReplayCount { get; set; }

    [JsonPropertyName("collections")]
    public List<string> Collections { get; set; } = new();

    [JsonPropertyName("osu_file_path")]
    public string OsuFilePath { get; set; } = string.Empty;

    [JsonPropertyName("background_path")]
    public string BackgroundPath { get; set; } = string.Empty;
}

public sealed class LibraryScoreItem
{
    [JsonPropertyName("score_id")]
    public string ScoreId { get; set; } = string.Empty;

    [JsonPropertyName("source")]
    public string Source { get; set; } = string.Empty; // "lazer" or "stable"

    [JsonPropertyName("beatmap_md5")]
    public string BeatmapMd5 { get; set; } = string.Empty;

    [JsonPropertyName("mode")]
    public int Mode { get; set; }

    [JsonPropertyName("mode_name")]
    public string ModeName { get; set; } = "osu!";

    [JsonPropertyName("player_name")]
    public string PlayerName { get; set; } = string.Empty;

    [JsonPropertyName("online_user_id")]
    public int OnlineUserId { get; set; } = 1;

    [JsonPropertyName("total_score")]
    public long TotalScore { get; set; }

    [JsonPropertyName("legacy_total_score")]
    public long? LegacyTotalScore { get; set; }

    [JsonPropertyName("max_combo")]
    public int MaxCombo { get; set; }

    [JsonPropertyName("accuracy")]
    public double Accuracy { get; set; } // 0..100

    [JsonPropertyName("grade")]
    public string Grade { get; set; } = "D";

    [JsonPropertyName("pp")]
    public double? Pp { get; set; }

    [JsonPropertyName("mods")]
    public string[] Mods { get; set; } = Array.Empty<string>();

    [JsonPropertyName("legacy_mods")]
    public int LegacyMods { get; set; }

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

    [JsonPropertyName("date_utc")]
    public string DateUtc { get; set; } = string.Empty;

    [JsonPropertyName("has_replay")]
    public bool HasReplay { get; set; }

    [JsonPropertyName("replay_path")]
    public string ReplayPath { get; set; } = string.Empty;

    [JsonPropertyName("beatmap_title")]
    public string BeatmapTitle { get; set; } = string.Empty;

    [JsonPropertyName("beatmap_artist")]
    public string BeatmapArtist { get; set; } = string.Empty;

    [JsonPropertyName("beatmap_version")]
    public string BeatmapVersion { get; set; } = string.Empty;

    [JsonPropertyName("beatmap_creator")]
    public string BeatmapCreator { get; set; } = string.Empty;

    [JsonPropertyName("beatmap_star_rating")]
    public double BeatmapStarRating { get; set; }
}

public sealed class LibraryCollectionItem
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("beatmap_md5s")]
    public List<string> BeatmapMd5s { get; set; } = new();

    [JsonPropertyName("count")]
    public int Count { get; set; }
}
