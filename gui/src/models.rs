use serde::{Deserialize, Serialize};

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
            turbo_backend: "gpu".to_string(),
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
            use_skinned_results_v2: true,
            results_duration_seconds: 6.0,

            preview_output_path: None,
            preview_every_n_frames: 20,
            max_gameplay_seconds: None,
            jump_to_results_after_seconds: None,
        }
    }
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
    Completed,
    Failed(String),
}

#[derive(Debug, Clone)]
pub struct QueueItem {
    pub replay_path: String,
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
    pub custom_output_dir: String,
    pub custom_output_filename: String,
    pub output_ext: String,
    pub queue_mode: bool,
    pub queue_replay_paths: Vec<String>,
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
            custom_output_dir: default_output_dir(),
            custom_output_filename: "osu_replay_output".to_string(),
            output_ext: "mp4".to_string(),
            queue_mode: false,
            queue_replay_paths: Vec::new(),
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
