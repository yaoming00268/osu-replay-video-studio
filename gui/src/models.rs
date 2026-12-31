use serde::{Deserialize, Serialize};

#[derive(Debug, Clone, Copy, PartialEq, Eq, Default, Serialize, Deserialize)]
pub enum NavPage {
    #[default]
    Library,
    Studio,
    Compare,
    Plugins,
    Queue,
    Settings,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Default, Serialize, Deserialize)]
pub enum UiThemePreset {
    #[default]
    ObsidianGlass,
    SakuraFrosted,
    ArcticAurora,
    LightFrosted,
}

impl UiThemePreset {
    pub fn display_name(self) -> &'static str {
        match self {
            Self::ObsidianGlass => "曜石琉璃 (Obsidian Glass)",
            Self::SakuraFrosted => "樱雾冰晶 (Sakura Frosted)",
            Self::ArcticAurora => "极光冰蓝 (Arctic Aurora)",
            Self::LightFrosted => "晴空毛玻璃 (Light Frosted)",
        }
    }

    #[allow(dead_code)]
    pub fn is_light(self) -> bool {
        matches!(self, Self::LightFrosted)
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Default, Serialize, Deserialize)]
pub enum SidebarMode {
    #[default]
    Auto,
    Expanded,
    Compact,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(default)]
pub struct UiSettings {
    pub theme_preset: UiThemePreset,
    pub accent_rgb: [u8; 3],
    pub glass_opacity: f32,
    pub corner_radius: f32,
    pub ui_scale: f32,
    pub ambient_glow: bool,
    pub compact_density: bool,
    pub sidebar_mode: SidebarMode,
    pub show_header_telemetry: bool,
}

impl Default for UiSettings {
    fn default() -> Self {
        Self {
            theme_preset: UiThemePreset::ObsidianGlass,
            accent_rgb: [255, 102, 171],
            glass_opacity: 0.84,
            corner_radius: 12.0,
            ui_scale: 1.0,
            ambient_glow: true,
            compact_density: false,
            sidebar_mode: SidebarMode::Auto,
            show_header_telemetry: true,
        }
    }
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(default)]
pub struct TosuOverlayConfig {
    pub enabled: bool,
    pub theme: String,
    pub font_family: String,
    pub opacity: f64,
    pub card_bg_opacity: f64,
    pub border_opacity: f64,
    pub corner_radius: f32,
    pub scale: f64,
    pub use_normalized_positions: bool,

    pub show_dan_difficulty: bool,
    pub dan_position: String,
    pub dan_offset_x: f32,
    pub dan_offset_y: f32,
    pub dan_norm_x: f32,
    pub dan_norm_y: f32,
    pub dan_opacity: f64,
    pub dan_scale: f64,
    pub dan_border_opacity: Option<f64>,
    pub custom_dan_label: Option<String>,
    pub show_ln_dan: bool,
    pub always_show_ln_dan: bool,
    pub show_pattern_analysis: bool,
    pub show_sunny_sr: bool,
    pub extended_dan_range: bool,

    pub show_ur_overlay: bool,
    pub show_hit_error_bar: bool,
    pub ur_position: String,
    pub ur_offset_x: f32,
    pub ur_offset_y: f32,
    pub ur_norm_x: f32,
    pub ur_norm_y: f32,
    pub ur_opacity: f64,
    pub ur_scale: f64,
    pub ur_border_opacity: Option<f64>,

    pub show_pp_counter: bool,
    pub show_hit_counts: bool,
    pub pp_position: String,
    pub pp_offset_x: f32,
    pub pp_offset_y: f32,
    pub pp_norm_x: f32,
    pub pp_norm_y: f32,
    pub pp_opacity: f64,
    pub pp_scale: f64,
    pub pp_border_opacity: Option<f64>,

    pub show_strain_graph: bool,
    pub strain_position: String,
    pub strain_offset_x: f32,
    pub strain_offset_y: f32,
    pub strain_norm_x: f32,
    pub strain_norm_y: f32,
    pub strain_opacity: f64,
    pub strain_scale: f64,
    pub strain_border_opacity: Option<f64>,

    pub show_kps_counter: bool,
    pub kps_position: String,
    pub kps_offset_x: f32,
    pub kps_offset_y: f32,
    pub kps_norm_x: f32,
    pub kps_norm_y: f32,
    pub kps_opacity: f64,
    pub kps_scale: f64,
    pub kps_border_opacity: Option<f64>,

    // 6. Real-Time Live Dan Monitor
    pub show_live_dan: bool,
    pub live_dan_norm_x: f32,
    pub live_dan_norm_y: f32,
    pub live_dan_opacity: f64,
    pub live_dan_scale: f64,
    pub live_dan_border_opacity: Option<f64>,
    pub live_dan_window_seconds: f64,

    // 7. User-Configurable Key Overlay Widget
    pub show_key_overlay_widget: bool,
    pub key_overlay_keys: String,
    pub key_overlay_show_trails: bool,
    pub key_overlay_show_kps: bool,
    pub key_overlay_norm_x: f32,
    pub key_overlay_norm_y: f32,
    pub key_overlay_opacity: f64,
    pub key_overlay_scale: f64,
    pub key_overlay_border_opacity: Option<f64>,
}

impl TosuOverlayConfig {
    pub fn effective_border_opacity(&self, per_widget: Option<f64>) -> f64 {
        per_widget.unwrap_or(self.border_opacity).clamp(0.0, 1.0)
    }

    pub fn has_any_border_override(&self) -> bool {
        self.dan_border_opacity.is_some()
            || self.ur_border_opacity.is_some()
            || self.pp_border_opacity.is_some()
            || self.strain_border_opacity.is_some()
            || self.kps_border_opacity.is_some()
            || self.live_dan_border_opacity.is_some()
            || self.key_overlay_border_opacity.is_some()
    }

    pub fn clear_all_border_overrides(&mut self) {
        self.dan_border_opacity = None;
        self.ur_border_opacity = None;
        self.pp_border_opacity = None;
        self.strain_border_opacity = None;
        self.kps_border_opacity = None;
        self.live_dan_border_opacity = None;
        self.key_overlay_border_opacity = None;
    }
}

impl Default for TosuOverlayConfig {
    fn default() -> Self {
        Self {
            enabled: false,
            theme: "argon_lazer".to_string(),
            font_family: "torus".to_string(),
            opacity: 0.92,
            card_bg_opacity: 0.78,
            border_opacity: 0.55,
            corner_radius: 12.0,
            scale: 1.0,
            use_normalized_positions: true,

            show_dan_difficulty: true,
            dan_position: "TopLeft".to_string(),
            dan_offset_x: 24.0,
            dan_offset_y: 134.0,
            dan_norm_x: 0.11,
            dan_norm_y: 0.22,
            dan_opacity: 1.0,
            dan_scale: 1.0,
            dan_border_opacity: None,
            custom_dan_label: None,
            show_ln_dan: true,
            always_show_ln_dan: false,
            show_pattern_analysis: true,
            show_sunny_sr: true,
            extended_dan_range: false,

            show_ur_overlay: true,
            show_hit_error_bar: true,
            ur_position: "BottomCenter".to_string(),
            ur_offset_x: 0.0,
            ur_offset_y: -24.0,
            ur_norm_x: 0.50,
            ur_norm_y: 0.94,
            ur_opacity: 1.0,
            ur_scale: 1.0,
            ur_border_opacity: None,

            show_pp_counter: true,
            show_hit_counts: true,
            pp_position: "BottomRight".to_string(),
            pp_offset_x: -24.0,
            pp_offset_y: -126.0,
            pp_norm_x: 0.89,
            pp_norm_y: 0.84,
            pp_opacity: 1.0,
            pp_scale: 1.0,
            pp_border_opacity: None,

            show_strain_graph: true,
            strain_position: "BottomLeft".to_string(),
            strain_offset_x: 24.0,
            strain_offset_y: -96.0,
            strain_norm_x: 0.11,
            strain_norm_y: 0.87,
            strain_opacity: 1.0,
            strain_scale: 1.0,
            strain_border_opacity: None,

            show_kps_counter: false,
            kps_position: "TopRight".to_string(),
            kps_offset_x: -24.0,
            kps_offset_y: 156.0,
            kps_norm_x: 0.91,
            kps_norm_y: 0.22,
            kps_opacity: 1.0,
            kps_scale: 1.0,
            kps_border_opacity: None,

            show_live_dan: true,
            live_dan_norm_x: 0.11,
            live_dan_norm_y: 0.50,
            live_dan_opacity: 1.0,
            live_dan_scale: 1.0,
            live_dan_border_opacity: None,
            live_dan_window_seconds: 5.0,

            show_key_overlay_widget: false,
            key_overlay_keys: "D,F,J,K".to_string(),
            key_overlay_show_trails: true,
            key_overlay_show_kps: true,
            key_overlay_norm_x: 0.89,
            key_overlay_norm_y: 0.52,
            key_overlay_opacity: 1.0,
            key_overlay_scale: 1.0,
            key_overlay_border_opacity: None,
        }
    }
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(default)]
pub struct RenderConfig {
    pub replay_path: String,
    pub skin_path: String,
    pub beatmap_path: Option<String>,
    pub osu_lazer_bin_dir: Option<String>,
    pub osu_lazer_data_dir: Option<String>,
    pub osu_stable_dir: Option<String>,
    pub preferred_beatmap_source: String,
    pub client_mode: String,
    pub use_classic_scoring: bool,
    pub scoring_version: String, // "auto", "v1", "v2", "v3"
    pub score_display_mode: String, // "auto", "standardised", "classic"
    pub tosu_overlay: Option<TosuOverlayConfig>,
    pub comparison_label: Option<String>,
    pub output_path: String,
    pub ffmpeg_path: String,

    pub width: u32,
    pub height: u32,
    pub fps: u32,
    pub video_codec: String,
    pub crf: u32,
    pub encoder_preset: String,
    pub audio_bitrate: String,

    pub render_speed_mode: String,
    pub turbo_backend: String,
    pub turbo_max_concurrent: u32, // 0 = adaptive hardware auto-detect
    pub encoder_threads: u32,      // 0 = auto
    pub low_mode_frame_delay_ms: u32,

    pub background_dim: f64,
    pub background_blur: f64,
    pub show_storyboard_and_video: bool,
    pub lighten_during_breaks: bool,
    pub use_beatmap_skins: bool,
    pub use_beatmap_colours: bool,

    pub mania_scroll_speed: f64,
    pub mania_scroll_direction: String,

    pub master_volume: f64,
    pub music_volume: f64,
    pub keysound_volume: f64,
    pub use_beatmap_hitsounds: bool,
    pub audio_offset_ms: f64,

    pub show_hud: bool,
    pub show_key_overlay: bool,
    pub show_leaderboard: bool,
    pub show_replay_settings: bool,
    pub auto_skip_intro: bool,
    pub show_results_screen: bool,
    pub results_screen_style: String, // "lazer" or "stable"
    pub use_skinned_results_v2: bool,
    pub results_duration_seconds: f64,

    pub preview_output_path: Option<String>,
    pub preview_every_n_frames: u32,
    pub max_gameplay_seconds: Option<f64>,
    pub jump_to_results_after_seconds: Option<f64>,
}

impl Default for RenderConfig {
    fn default() -> Self {
        Self {
            replay_path: String::new(),
            skin_path: String::new(),
            beatmap_path: None,
            osu_lazer_bin_dir: None,
            osu_lazer_data_dir: None,
            osu_stable_dir: None,
            preferred_beatmap_source: "auto".to_string(),
            client_mode: "auto".to_string(),
            use_classic_scoring: false,
            scoring_version: "auto".to_string(),
            score_display_mode: "auto".to_string(),
            tosu_overlay: Some(TosuOverlayConfig::default()),
            comparison_label: None,
            output_path: String::new(),
            ffmpeg_path: "ffmpeg".to_string(),

            width: 1920,
            height: 1080,
            fps: 60,
            video_codec: "libx264".to_string(),
            crf: 18,
            encoder_preset: "medium".to_string(),
            audio_bitrate: "320k".to_string(),

            render_speed_mode: "balanced".to_string(),
            turbo_backend: "cpu_multi".to_string(),
            turbo_max_concurrent: 0,
            encoder_threads: 0,
            low_mode_frame_delay_ms: 12,

            background_dim: 0.80,
            background_blur: 0.0,
            show_storyboard_and_video: true,
            lighten_during_breaks: true,
            use_beatmap_skins: false,
            use_beatmap_colours: true,

            mania_scroll_speed: 32.0,
            mania_scroll_direction: "Down".to_string(),

            master_volume: 1.0,
            music_volume: 0.75,
            keysound_volume: 0.90,
            use_beatmap_hitsounds: true,
            audio_offset_ms: 0.0,

            show_hud: true,
            show_key_overlay: true,
            show_leaderboard: false,
            show_replay_settings: false,
            auto_skip_intro: false,
            show_results_screen: true,
            results_screen_style: "lazer".to_string(),
            use_skinned_results_v2: true,
            results_duration_seconds: 6.0,

            preview_output_path: None,
            preview_every_n_frames: 20,
            max_gameplay_seconds: None,
            jump_to_results_after_seconds: None,
        }
    }
}

pub const MIN_VIDEO_DIM: u32 = 360;
pub const MAX_VIDEO_DIM: u32 = 3840;
pub const MAX_COMPARE_SLOTS: usize = 8;

pub const ASPECT_PRESETS: [(&str, &str, u32, u32); 7] = [
    ("16:9", "16:9 横屏", 16, 9),
    ("9:16", "9:16 竖屏", 9, 16),
    ("4:3", "4:3 传统", 4, 3),
    ("1:1", "1:1 方形", 1, 1),
    ("21:9", "21:9 超宽", 21, 9),
    ("16:10", "16:10", 16, 10),
    ("3:2", "3:2", 3, 2),
];

pub fn make_even_clamped(v: u32) -> u32 {
    let c = v.clamp(MIN_VIDEO_DIM, MAX_VIDEO_DIM);
    let e = c & !1;
    e.clamp(MIN_VIDEO_DIM, MAX_VIDEO_DIM)
}

pub fn preset_ratio(preset: &str) -> Option<(u32, u32)> {
    ASPECT_PRESETS
        .iter()
        .find(|(id, _, _, _)| *id == preset)
        .map(|(_, _, rw, rh)| (*rw, *rh))
}

pub fn compute_dimensions_for_tier(rw: u32, rh: u32, short_edge: u32) -> (u32, u32) {
    let rw_f = rw.max(1) as f64;
    let rh_f = rh.max(1) as f64;
    let s = short_edge.clamp(MIN_VIDEO_DIM, MAX_VIDEO_DIM) as f64;
    let (mut w, mut h) = if rw >= rh {
        let long = s * rw_f / rh_f;
        (long, s)
    } else {
        let long = s * rh_f / rw_f;
        (s, long)
    };
    if w > MAX_VIDEO_DIM as f64 {
        let scale = MAX_VIDEO_DIM as f64 / w;
        w *= scale;
        h *= scale;
    }
    if h > MAX_VIDEO_DIM as f64 {
        let scale = MAX_VIDEO_DIM as f64 / h;
        w *= scale;
        h *= scale;
    }
    (make_even_clamped(w.round() as u32), make_even_clamped(h.round() as u32))
}

pub fn simplified_ratio_label(w: u32, h: u32) -> String {
    if w == 0 || h == 0 {
        return "?".to_string();
    }
    let mut a = w;
    let mut b = h;
    while b != 0 {
        let t = a % b;
        a = b;
        b = t;
    }
    let g = a.max(1);
    let (sw, sh) = (w / g, h / g);
    if sw <= 32 && sh <= 32 {
        format!("{sw}:{sh}")
    } else {
        format!("{:.2}:1", w as f64 / h as f64)
    }
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(default)]
pub struct CompareSlotState {
    pub replay_path: String,
    pub beatmap_path: Option<String>,
    pub skin_path: String,
    pub source: String, // "auto", "lazer", "stable"
    pub label: String,
    pub background_dim: f64,
    pub background_blur: f64,
    pub show_storyboard_and_video: bool,
    pub lighten_during_breaks: bool,
    pub use_beatmap_skins: bool,
    pub use_beatmap_colours: bool,
    pub mania_scroll_speed: f64,
    pub mania_scroll_direction: String,
    pub show_hud: bool,
    pub show_key_overlay: bool,
    pub show_leaderboard: bool,
    pub auto_skip_intro: bool,
    pub show_results_screen: bool,
    pub results_screen_style: String, // "lazer" or "stable"
    pub use_skinned_results_v2: bool,
    pub use_classic_scoring: bool,
    pub scoring_version: String,
    pub score_display_mode: String,
    pub master_volume: f64,
    pub music_volume: f64,
    pub keysound_volume: f64,
    pub use_beatmap_hitsounds: bool,
    pub audio_offset_ms: f64,
    pub enable_tosu_overlay: bool,
    pub tosu_theme_override: String, // "" = inherit global Plugins theme
}

impl Default for CompareSlotState {
    fn default() -> Self {
        Self {
            replay_path: String::new(),
            beatmap_path: None,
            skin_path: "default".to_string(),
            source: "auto".to_string(),
            label: String::new(),
            background_dim: 0.80,
            background_blur: 0.0,
            show_storyboard_and_video: true,
            lighten_during_breaks: true,
            use_beatmap_skins: false,
            use_beatmap_colours: true,
            mania_scroll_speed: 32.0,
            mania_scroll_direction: "Down".to_string(),
            show_hud: true,
            show_key_overlay: true,
            show_leaderboard: false,
            auto_skip_intro: false,
            show_results_screen: true,
            results_screen_style: "lazer".to_string(),
            use_skinned_results_v2: true,
            use_classic_scoring: false,
            scoring_version: "auto".to_string(),
            score_display_mode: "auto".to_string(),
            master_volume: 1.0,
            music_volume: 0.75,
            keysound_volume: 0.90,
            use_beatmap_hitsounds: true,
            audio_offset_ms: 0.0,
            enable_tosu_overlay: true,
            tosu_theme_override: String::new(),
        }
    }
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(default)]
pub struct CompareSessionSettings {
    pub slots: Vec<CompareSlotState>,
    pub selected_slot_idx: usize,
    pub left: CompareSlotState,
    pub right: CompareSlotState,
    pub layout: String,
    pub cell_fit_mode: String, // "fill" or "keep_16_9"
    pub audio_source: String,  // "slot_0".."slot_7", "mix_all", "mix_stereo"
    pub show_divider: bool,
    pub max_parallel: u32, // 0 = auto
    pub render_parallel: bool,
    pub output_filename: String,
}

impl CompareSessionSettings {
    pub fn migrate_legacy(&mut self) {
        if self.slots.len() < 2 {
            let mut a = self.left.clone();
            if a.label.trim().is_empty() {
                a.label = "Slot 1".to_string();
            }
            let mut b = self.right.clone();
            if b.label.trim().is_empty() {
                b.label = "Slot 2".to_string();
            }
            self.slots = vec![a, b];
        }
        if self.slots.len() > MAX_COMPARE_SLOTS {
            self.slots.truncate(MAX_COMPARE_SLOTS);
        }
        if self.selected_slot_idx >= self.slots.len() {
            self.selected_slot_idx = 0;
        }
        if self.audio_source == "left" {
            self.audio_source = "slot_0".to_string();
        } else if self.audio_source == "right" {
            self.audio_source = "slot_1".to_string();
        } else if self.audio_source == "mix_mono" {
            self.audio_source = "mix_all".to_string();
        }
    }

    pub fn sync_legacy_mirrors(&mut self) {
        if let Some(s0) = self.slots.first() {
            self.left = s0.clone();
        }
        if let Some(s1) = self.slots.get(1) {
            self.right = s1.clone();
        }
    }
}

impl Default for CompareSessionSettings {
    fn default() -> Self {
        let left = CompareSlotState {
            label: "Player 1".to_string(),
            ..Default::default()
        };
        let right = CompareSlotState {
            label: "Player 2".to_string(),
            ..Default::default()
        };
        Self {
            slots: vec![left.clone(), right.clone()],
            selected_slot_idx: 0,
            left,
            right,
            layout: "auto_grid".to_string(),
            cell_fit_mode: "fill".to_string(),
            audio_source: "slot_0".to_string(),
            show_divider: true,
            max_parallel: 0,
            render_parallel: false,
            output_filename: "osu_compare_output".to_string(),
        }
    }
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct CompareRenderConfig {
    pub left_config: RenderConfig,
    pub right_config: RenderConfig,
    pub slots: Vec<RenderConfig>,
    pub output_path: String,
    pub ffmpeg_path: String,
    pub width: u32,
    pub height: u32,
    pub fps: u32,
    pub video_codec: String,
    pub crf: u32,
    pub encoder_preset: String,
    pub audio_bitrate: String,
    pub layout: String,
    pub cell_fit_mode: String,
    pub audio_source: String,
    pub show_divider: bool,
    pub max_parallel: u32,
    pub left_label: Option<String>,
    pub right_label: Option<String>,
    pub render_parallel: bool,
    pub preview_output_path: Option<String>,
}

#[derive(Debug, Clone, Default, Serialize, Deserialize)]
pub struct DetectedPaths {
    pub osu_lazer_bin_dir: Option<String>,
    pub osu_lazer_data_dir: Option<String>,
    pub osu_stable_dir: Option<String>,
}

#[derive(Debug, Clone, Default, Serialize, Deserialize)]
pub struct BeatmapSummary {
    pub source: String,
    pub md5: String,
    pub title: String,
    pub title_unicode: String,
    pub artist: String,
    pub artist_unicode: String,
    pub creator: String,
    pub version: String,
    pub mode: i32,
    pub mode_name: String,
    pub length_ms: f64,
    pub bpm: f64,
    pub ar: f32,
    pub cs: f32,
    pub od: f32,
    pub hp: f32,
    pub star_rating: f64,
    pub audio_filename: String,
    pub background_filename: String,
    pub has_video: bool,
    pub has_storyboard: bool,
    pub osu_file_path: String,
    pub beatmap_set_id: i32,
    pub beatmap_id: i32,
}

#[derive(Debug, Clone, Default, Serialize, Deserialize)]
pub struct ReplaySummary {
    pub replay_path: String,
    pub mode: i32,
    pub mode_name: String,
    pub version: i32,
    pub is_lazer_replay: bool,
    pub beatmap_md5: String,
    pub player_name: String,
    pub mods: Vec<String>,
    pub legacy_mods: i32,
    pub total_score: i64,
    pub max_combo: i32,
    pub accuracy: f64,
    pub grade: String,
    pub count_geki: i32,
    pub count_300: i32,
    pub count_katu: i32,
    pub count_100: i32,
    pub count_50: i32,
    pub count_miss: i32,
    pub replay_frame_count: i32,
    pub replay_duration_ms: f64,
    pub timestamp_utc: String,
    pub beatmap: Option<BeatmapSummary>,
}

#[derive(Debug, Clone, Default, Serialize, Deserialize)]
pub struct SkinSummary {
    pub name: String,
    pub source: String,
    pub path_or_id: String,
}

#[derive(Debug, Clone, Default, Serialize, Deserialize)]
#[serde(default)]
pub struct LibraryBeatmapItem {
    pub source: String,
    pub set_key: String,
    pub md5: String,
    pub title: String,
    pub title_unicode: String,
    pub artist: String,
    pub artist_unicode: String,
    pub creator: String,
    pub version: String,
    pub source_tag: String,
    pub tags: String,
    pub mode: i32,
    pub mode_name: String,
    pub star_rating: f64,
    pub bpm: f64,
    pub ar: f32,
    pub cs: f32,
    pub od: f32,
    pub hp: f32,
    pub length_ms: f64,
    pub drain_time_s: i32,
    pub object_count: i32,
    pub ranked_status: i32,
    pub ranked_status_name: String,
    pub beatmap_id: i32,
    pub beatmap_set_id: i32,
    pub last_played_utc: String,
    pub date_added_utc: String,
    pub best_grade: String,
    pub score_count: i32,
    pub replay_count: i32,
    pub collections: Vec<String>,
    pub osu_file_path: String,
    pub background_path: String,
}

#[derive(Debug, Clone, Default, Serialize, Deserialize)]
#[serde(default)]
pub struct LibraryScoreItem {
    pub score_id: String,
    pub source: String,
    pub beatmap_md5: String,
    pub mode: i32,
    pub mode_name: String,
    pub player_name: String,
    pub online_user_id: i32,
    pub total_score: i64,
    pub legacy_total_score: Option<i64>,
    pub max_combo: i32,
    pub accuracy: f64,
    pub grade: String,
    pub pp: Option<f64>,
    pub mods: Vec<String>,
    pub legacy_mods: i32,
    pub count_geki: i32,
    pub count_300: i32,
    pub count_katu: i32,
    pub count_100: i32,
    pub count_50: i32,
    pub count_miss: i32,
    pub date_utc: String,
    pub has_replay: bool,
    pub replay_path: String,
    pub beatmap_title: String,
    pub beatmap_artist: String,
    pub beatmap_version: String,
    pub beatmap_creator: String,
    pub beatmap_star_rating: f64,
}

#[derive(Debug, Clone, Default, Serialize, Deserialize)]
#[serde(default)]
pub struct LibraryCollectionItem {
    pub name: String,
    pub beatmap_md5s: Vec<String>,
    pub count: usize,
}

#[derive(Debug, Clone, Default, Serialize, Deserialize)]
#[serde(default)]
pub struct LibrarySnapshot {
    pub source: String,
    pub data_dir: String,
    pub beatmaps: Vec<LibraryBeatmapItem>,
    pub scores: Vec<LibraryScoreItem>,
    pub collections: Vec<LibraryCollectionItem>,
}

#[derive(Debug, Clone)]
pub enum RendererEvent {
    Status {
        phase: String,
        message: String,
    },
    Progress {
        phase: String,
        frame: u32,
        estimated_total_frames: u32,
        video_time_ms: f64,
        render_fps: f64,
        eta_seconds: f64,
        preview_path: Option<String>,
    },
    Completed {
        output_path: String,
        total_frames: u32,
        duration_seconds: f64,
        #[allow(dead_code)]
        captured_samples: u32,
    },
    Error {
        message: String,
    },
    LogLine(String),
}

pub fn sanitize_filename(name: &str) -> String {
    name.chars()
        .map(|c| match c {
            '<' | '>' | ':' | '"' | '/' | '\\' | '|' | '?' | '*' => '_',
            _ if c.is_control() => '_',
            _ => c,
        })
        .collect::<String>()
        .trim()
        .to_string()
}

pub fn format_duration_ms(ms: f64) -> String {
    let total_sec = (ms / 1000.0).max(0.0).round() as u64;
    let mins = total_sec / 60;
    let secs = total_sec % 60;
    format!("{mins:02}:{secs:02}")
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub enum QueueItemStatus {
    Pending,
    Rendering,
    #[allow(dead_code)]
    Completed,
    Failed(String),
}

#[derive(Debug, Clone)]
pub struct QueueItem {
    pub replay_path: String,
    pub source: String, // "auto", "lazer", "stable"
    pub display_name: String,
    pub mode_name: String,
    pub beatmap_label: String,
    pub output_filename: String,
    pub status: QueueItemStatus,
    pub output_path: Option<String>,
    pub summary: Option<ReplaySummary>,
    pub progress_fraction: f32,
    pub current_fps: f64,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
#[serde(default)]
pub struct PersistedSettings {
    pub config: RenderConfig,
    pub ui_settings: UiSettings,
    pub compare_settings: CompareSessionSettings,
    pub custom_output_dir: String,
    pub custom_output_filename: String,
    pub output_ext: String,
    pub queue_mode: bool,
    pub queue_replay_paths: Vec<String>,
    pub aspect_ratio_preset: String,
    pub lock_aspect_ratio: bool,
    pub custom_ratio_w: u32,
    pub custom_ratio_h: u32,
}

pub fn default_output_dir() -> String {
    if let Ok(exe) = std::env::current_exe() {
        if let Some(dir) = exe.parent() {
            return dir.join("output").to_string_lossy().to_string();
        }
    }
    "output".to_string()
}

impl Default for PersistedSettings {
    fn default() -> Self {
        Self {
            config: RenderConfig::default(),
            ui_settings: UiSettings::default(),
            compare_settings: CompareSessionSettings::default(),
            custom_output_dir: default_output_dir(),
            custom_output_filename: "osu_replay_output".to_string(),
            output_ext: "mp4".to_string(),
            queue_mode: false,
            queue_replay_paths: Vec::new(),
            aspect_ratio_preset: "16:9".to_string(),
            lock_aspect_ratio: true,
            custom_ratio_w: 16,
            custom_ratio_h: 9,
        }
    }
}

impl PersistedSettings {
    pub fn settings_file_path() -> std::path::PathBuf {
        if let Some(appdata) = std::env::var_os("APPDATA") {
            return std::path::PathBuf::from(appdata)
                .join("OsuReplayStudio")
                .join("settings.json");
        }
        if let Ok(exe) = std::env::current_exe() {
            if let Some(dir) = exe.parent() {
                return dir.join("settings.json");
            }
        }
        std::path::PathBuf::from("settings.json")
    }

    pub fn load_from(path: &std::path::Path) -> Option<Self> {
        let text = std::fs::read_to_string(path).ok()?;
        let clean = text.trim_start_matches('\u{feff}');
        serde_json::from_str::<Self>(clean).ok()
    }

    pub fn save_to(&self, path: &std::path::Path) -> Result<(), String> {
        if let Some(parent) = path.parent() {
            std::fs::create_dir_all(parent)
                .map_err(|e| format!("无法创建配置目录: {e}"))?;
        }
        let json = serde_json::to_string_pretty(self)
            .map_err(|e| format!("序列化配置失败: {e}"))?;
        let tmp = path.with_extension("json.tmp");
        std::fs::write(&tmp, &json).map_err(|e| format!("写入临时配置失败: {e}"))?;
        if let Err(_rename_err) = std::fs::rename(&tmp, path) {
            std::fs::write(path, &json).map_err(|e| format!("保存配置失败: {e}"))?;
            let _ = std::fs::remove_file(&tmp);
        }
        Ok(())
    }
}

pub fn resolve_unique_output_path(
    output_dir: &str,
    base_stem: &str,
    ext: &str,
    used_paths: &mut std::collections::HashSet<String>,
) -> std::path::PathBuf {
    let default_dir = default_output_dir();
    let dir = if output_dir.trim().is_empty() {
        default_dir.as_str()
    } else {
        output_dir.trim()
    };
    let stem = sanitize_filename(if base_stem.trim().is_empty() {
        "osu_replay_output"
    } else {
        base_stem.trim()
    });
    let clean_ext = ext.trim().trim_start_matches('.');
    let mut idx = 1_usize;
    loop {
        let file_name = if idx == 1 {
            format!("{stem}.{clean_ext}")
        } else {
            format!("{stem}_{idx}.{clean_ext}")
        };
        let candidate = std::path::Path::new(dir).join(file_name);
        let key = candidate.to_string_lossy().to_lowercase();
        if used_paths.insert(key) {
            return candidate;
        }
        idx += 1;
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn test_aspect_ratio_tier_dimensions() {
        assert_eq!(compute_dimensions_for_tier(16, 9, 1080), (1920, 1080));
        assert_eq!(compute_dimensions_for_tier(9, 16, 1080), (1080, 1920));
        assert_eq!(compute_dimensions_for_tier(9, 16, 720), (720, 1280));
        assert_eq!(compute_dimensions_for_tier(4, 3, 1080), (1440, 1080));
        assert_eq!(compute_dimensions_for_tier(1, 1, 1080), (1080, 1080));
        assert_eq!(compute_dimensions_for_tier(21, 9, 1080), (2520, 1080));
        assert_eq!(simplified_ratio_label(1920, 1080), "16:9");
        assert_eq!(simplified_ratio_label(1080, 1920), "9:16");
    }

    #[test]
    fn test_compare_legacy_migration_and_max_slots() {
        let mut s = CompareSessionSettings {
            slots: Vec::new(),
            left: CompareSlotState {
                replay_path: "a.osr".into(),
                label: "LeftA".into(),
                ..Default::default()
            },
            right: CompareSlotState {
                replay_path: "b.osr".into(),
                label: "RightB".into(),
                ..Default::default()
            },
            audio_source: "right".into(),
            ..Default::default()
        };
        s.migrate_legacy();
        assert_eq!(s.slots.len(), 2);
        assert_eq!(s.slots[0].label, "LeftA");
        assert_eq!(s.slots[1].label, "RightB");
        assert_eq!(s.audio_source, "slot_1");

        for i in 0..10 {
            s.slots.push(CompareSlotState {
                label: format!("S{i}"),
                ..Default::default()
            });
        }
        s.migrate_legacy();
        assert_eq!(s.slots.len(), MAX_COMPARE_SLOTS);
    }

    #[test]
    fn test_tosu_overlay_config_mania_defaults_and_compat() {
        // Legacy JSON missing the new 4K/NK LN Dan, Pattern Analysis, Sunny SR, and Extended Dan fields
        let legacy_json = r#"{"enabled":true,"theme":"argon_lazer","show_dan_difficulty":true}"#;
        let parsed: TosuOverlayConfig = serde_json::from_str(legacy_json).expect("legacy json should deserialize");
        assert!(parsed.enabled);
        assert!(parsed.show_ln_dan);
        assert!(!parsed.always_show_ln_dan);
        assert!(parsed.show_pattern_analysis);
        assert!(parsed.show_sunny_sr);
        assert!(!parsed.extended_dan_range);
        assert!((parsed.dan_norm_y - 0.22).abs() < 1e-6);
        assert!((parsed.dan_offset_y - 134.0).abs() < 1e-6);
        assert!((parsed.kps_norm_y - 0.22).abs() < 1e-6);
        assert!((parsed.kps_offset_y - 156.0).abs() < 1e-6);

        // Round-trip with custom toggles
        let custom = TosuOverlayConfig {
            enabled: true,
            show_ln_dan: true,
            always_show_ln_dan: true,
            show_pattern_analysis: false,
            show_sunny_sr: true,
            extended_dan_range: true,
            ..Default::default()
        };
        let ser = serde_json::to_string(&custom).expect("serialize");
        let de: TosuOverlayConfig = serde_json::from_str(&ser).expect("deserialize");
        assert!(de.always_show_ln_dan);
        assert!(!de.show_pattern_analysis);
        assert!(de.extended_dan_range);
    }

    #[test]
    fn test_scoring_version_defaults_and_roundtrip() {
        let legacy = r#"{"replay_path":"test.osr"}"#;
        let parsed: RenderConfig = serde_json::from_str(legacy).expect("parse legacy RenderConfig");
        assert_eq!(parsed.scoring_version, "auto");
        assert_eq!(parsed.score_display_mode, "auto");

        let custom = RenderConfig {
            scoring_version: "v1".to_string(),
            score_display_mode: "classic".to_string(),
            use_classic_scoring: true,
            ..Default::default()
        };
        let ser = serde_json::to_string(&custom).expect("serialize");
        let de: RenderConfig = serde_json::from_str(&ser).expect("deserialize");
        assert_eq!(de.scoring_version, "v1");
        assert_eq!(de.score_display_mode, "classic");
        assert!(de.use_classic_scoring);
    }

    #[test]
    fn test_tosu_per_widget_border_opacity_independent_override() {
        let mut cfg = TosuOverlayConfig {
            border_opacity: 0.0,
            dan_border_opacity: None,
            key_overlay_border_opacity: Some(0.75),
            ..Default::default()
        };
        assert!((cfg.effective_border_opacity(cfg.dan_border_opacity) - 0.0).abs() < 1e-6);
        assert!((cfg.effective_border_opacity(cfg.key_overlay_border_opacity) - 0.75).abs() < 1e-6);
        assert!(cfg.has_any_border_override());

        let ser = serde_json::to_string(&cfg).expect("serialize");
        let de: TosuOverlayConfig = serde_json::from_str(&ser).expect("deserialize");
        assert_eq!(de.dan_border_opacity, None);
        assert_eq!(de.key_overlay_border_opacity, Some(0.75));

        cfg.clear_all_border_overrides();
        assert!(!cfg.has_any_border_override());
        assert!((cfg.effective_border_opacity(cfg.key_overlay_border_opacity) - 0.0).abs() < 1e-6);
    }
}
