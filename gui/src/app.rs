use std::collections::HashSet;
use std::path::{Path, PathBuf};
use std::sync::mpsc::{self, Receiver};
use std::thread;
use std::time::{Duration, Instant};

use egui::{Color32, ColorImage, RichText, TextureHandle, TextureOptions};

use crate::cover_cache::CoverArtCache;
use crate::ipc::{
    find_renderer_exe, run_detect_paths, run_inspect_replay, run_list_skins, run_load_library,
    spawn_compare_render_job, spawn_render_job, RenderJobHandle,
};
use crate::models::{
    resolve_unique_output_path, sanitize_filename, CompareRenderConfig, CompareSessionSettings,
    DetectedPaths, LibraryScoreItem, LibrarySnapshot, NavPage, PersistedSettings, QueueItem,
    QueueItemStatus, RenderConfig, RendererEvent, ReplaySummary, SidebarMode, SkinSummary,
    UiSettings,
};
use crate::search::{
    filter_and_sort_beatmaps, filter_scores, group_filtered_beatmaps, BeatmapSetGroup,
    LibraryFilterState,
};
use crate::system_monitor::{
    can_spawn_another_worker, compute_recommended_concurrency, SystemMonitorHandle,
    SystemResources,
};
use crate::ui::{pages, theme, widgets};

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum LibrarySourceTab {
    Lazer,
    Stable,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum LibraryViewMode {
    Beatmaps,
    AllScores,
}

pub(crate) struct ActiveRenderWorker {
    pub slot_id: usize,
    pub queue_index: Option<usize>,
    pub display_name: String,
    pub job: RenderJobHandle,
    pub phase: String,
    pub frame: u32,
    pub est_total_frames: u32,
    pub render_fps: f64,
    pub eta_seconds: f64,
    #[allow(dead_code)]
    pub preview_path: PathBuf,
}

pub struct OsuReplayStudioApp {
    pub(crate) active_page: NavPage,
    pub(crate) renderer_exe: Option<PathBuf>,
    pub(crate) detected_paths: DetectedPaths,
    pub(crate) config: RenderConfig,
    pub(crate) ui_settings: UiSettings,
    pub(crate) compare_settings: CompareSessionSettings,

    // Separated Lazer & Stable local libraries
    pub(crate) library_source: LibrarySourceTab,
    pub(crate) library_view_mode: LibraryViewMode,
    pub(crate) lazer_library: LibrarySnapshot,
    pub(crate) stable_library: LibrarySnapshot,
    pub(crate) lazer_filter: LibraryFilterState,
    pub(crate) stable_filter: LibraryFilterState,
    pub(crate) lazer_library_loading: bool,
    pub(crate) stable_library_loading: bool,
    pub(crate) lazer_library_error: Option<String>,
    pub(crate) stable_library_error: Option<String>,
    lazer_lib_rx: Option<Receiver<Result<LibrarySnapshot, String>>>,
    stable_lib_rx: Option<Receiver<Result<LibrarySnapshot, String>>>,
    pub(crate) library_cache_dirty: bool,
    pub(crate) cached_filtered_beatmaps: Vec<usize>,
    pub(crate) cached_beatmap_sets: Vec<BeatmapSetGroup>,
    pub(crate) cached_filtered_scores: Vec<usize>,
    pub(crate) selected_beatmap_set_key: Option<String>,
    pub(crate) selected_beatmap_md5: Option<String>,
    pub(crate) selected_library_score_ids: HashSet<String>,
    pub(crate) cover_cache: CoverArtCache,
    pub(crate) selected_tosu_widget: Option<usize>,
    pub(crate) aspect_ratio_preset: String,
    pub(crate) lock_aspect_ratio: bool,
    pub(crate) custom_ratio_w: u32,
    pub(crate) custom_ratio_h: u32,

    // Studio & skins
    pub(crate) replay_summary: Option<ReplaySummary>,
    pub(crate) available_skins: Vec<SkinSummary>,
    pub(crate) skin_filter: String,
    pub(crate) custom_output_dir: String,
    pub(crate) custom_output_filename: String,
    pub(crate) output_ext: String,

    // Batch Queue & Workers
    pub(crate) queue_mode: bool,
    pub(crate) queue_items: Vec<QueueItem>,
    pub(crate) queue_running: bool,
    pub(crate) queue_cancelled: bool,
    pub(crate) active_workers: Vec<ActiveRenderWorker>,
    next_worker_slot: usize,
    last_spawn_instant: Option<Instant>,
    sys_monitor: SystemMonitorHandle,
    pub(crate) sys_resources: SystemResources,
    pub(crate) resource_wait_reason: Option<String>,

    // Settings persistence
    settings_path: PathBuf,
    last_saved_json: String,
    last_save_check: Instant,

    // Render status & preview
    pub(crate) is_rendering: bool,
    pub(crate) render_phase: String,
    pub(crate) render_status_text: String,
    pub(crate) render_frame: u32,
    pub(crate) render_est_total_frames: u32,
    pub(crate) render_video_time_ms: f64,
    pub(crate) render_fps: f64,
    pub(crate) render_eta_sec: f64,
    pub(crate) last_completed_output: Option<String>,
    pub(crate) last_error: Option<String>,
    pub(crate) logs: Vec<String>,
    pub(crate) preview_texture: Option<TextureHandle>,
    last_preview_mtime: Option<std::time::SystemTime>,
    preview_file_path: PathBuf,
}

impl OsuReplayStudioApp {
    pub fn new(cc: &eframe::CreationContext<'_>) -> Self {
        let renderer_exe = find_renderer_exe();
        let preview_file_path = std::env::temp_dir()
            .join("OsuReplayStudio")
            .join("live_preview.jpg");
        let settings_path = PersistedSettings::settings_file_path();
        let loaded_settings = PersistedSettings::load_from(&settings_path);
        let had_saved = loaded_settings.is_some();
        let saved = loaded_settings.unwrap_or_default();
        let mut compare_settings = saved.compare_settings;
        compare_settings.migrate_legacy();

        theme::apply_glass_theme(&cc.egui_ctx, &saved.ui_settings);

        let sys_monitor = SystemMonitorHandle::start();
        let sys_resources = sys_monitor.snapshot();

        let mut app = Self {
            active_page: NavPage::Library,
            renderer_exe,
            detected_paths: DetectedPaths::default(),
            config: saved.config,
            ui_settings: saved.ui_settings,
            compare_settings,

            library_source: LibrarySourceTab::Lazer,
            library_view_mode: LibraryViewMode::Beatmaps,
            lazer_library: LibrarySnapshot {
                source: "lazer".to_string(),
                ..Default::default()
            },
            stable_library: LibrarySnapshot {
                source: "stable".to_string(),
                ..Default::default()
            },
            lazer_filter: LibraryFilterState::default(),
            stable_filter: LibraryFilterState::default(),
            lazer_library_loading: false,
            stable_library_loading: false,
            lazer_library_error: None,
            stable_library_error: None,
            lazer_lib_rx: None,
            stable_lib_rx: None,
            library_cache_dirty: true,
            cached_filtered_beatmaps: Vec::new(),
            cached_beatmap_sets: Vec::new(),
            cached_filtered_scores: Vec::new(),
            selected_beatmap_set_key: None,
            selected_beatmap_md5: None,
            selected_library_score_ids: HashSet::new(),
            cover_cache: CoverArtCache::new(),
            selected_tosu_widget: None,
            aspect_ratio_preset: if saved.aspect_ratio_preset.trim().is_empty() {
                "16:9".to_string()
            } else {
                saved.aspect_ratio_preset
            },
            lock_aspect_ratio: saved.lock_aspect_ratio,
            custom_ratio_w: saved.custom_ratio_w.max(1),
            custom_ratio_h: saved.custom_ratio_h.max(1),

            replay_summary: None,
            available_skins: Vec::new(),
            skin_filter: String::new(),
            custom_output_dir: saved.custom_output_dir,
            custom_output_filename: saved.custom_output_filename,
            output_ext: if saved.output_ext.trim().is_empty() {
                "mp4".to_string()
            } else {
                saved.output_ext
            },

            queue_mode: saved.queue_mode,
            queue_items: Vec::new(),
            queue_running: false,
            queue_cancelled: false,
            active_workers: Vec::new(),
            next_worker_slot: 1,
            last_spawn_instant: None,
            sys_monitor,
            sys_resources,
            resource_wait_reason: None,

            settings_path,
            last_saved_json: String::new(),
            last_save_check: Instant::now(),

            is_rendering: false,
            render_phase: "idle".to_string(),
            render_status_text: "就绪 — 可从本地谱面库直接选择成绩，或拖入 .osr / .osk / .osu".to_string(),
            render_frame: 0,
            render_est_total_frames: 1,
            render_video_time_ms: 0.0,
            render_fps: 0.0,
            render_eta_sec: 0.0,
            last_completed_output: None,
            last_error: None,
            logs: Vec::new(),
            preview_texture: None,
            last_preview_mtime: None,
            preview_file_path,
        };

        if had_saved {
            app.push_log("已恢复上次保存的渲染与玻璃 UI 外观设置");
        }
        app.config.preview_output_path = Some(app.preview_file_path.to_string_lossy().to_string());
        app.bootstrap_environment(saved.queue_replay_paths);
        app.last_saved_json = app.build_settings_json();
        app
    }

    pub fn active_library(&self) -> &LibrarySnapshot {
        match self.library_source {
            LibrarySourceTab::Lazer => &self.lazer_library,
            LibrarySourceTab::Stable => &self.stable_library,
        }
    }

    #[allow(dead_code)]
    pub fn active_library_filter(&self) -> &LibraryFilterState {
        match self.library_source {
            LibrarySourceTab::Lazer => &self.lazer_filter,
            LibrarySourceTab::Stable => &self.stable_filter,
        }
    }

    pub fn active_library_filter_mut(&mut self) -> &mut LibraryFilterState {
        match self.library_source {
            LibrarySourceTab::Lazer => &mut self.lazer_filter,
            LibrarySourceTab::Stable => &mut self.stable_filter,
        }
    }

    pub fn ensure_library_filter_cache(&mut self) {
        if !self.library_cache_dirty {
            return;
        }
        self.library_cache_dirty = false;

        let (lib, filter) = match self.library_source {
            LibrarySourceTab::Lazer => (&self.lazer_library, &self.lazer_filter),
            LibrarySourceTab::Stable => (&self.stable_library, &self.stable_filter),
        };

        let col_set: Option<HashSet<String>> = filter.selected_collection.as_deref().and_then(|name| {
            lib.collections
                .iter()
                .find(|c| c.name == name)
                .map(|c| c.beatmap_md5s.iter().map(|m| m.to_lowercase()).collect())
        });

        self.cached_filtered_beatmaps =
            filter_and_sort_beatmaps(&lib.beatmaps, filter, col_set.as_ref());
        self.cached_beatmap_sets =
            group_filtered_beatmaps(&lib.beatmaps, &self.cached_filtered_beatmaps);
        self.cached_filtered_scores = filter_scores(
            &lib.scores,
            &lib.beatmaps,
            filter,
            col_set.as_ref(),
        );

        let keep_set = self.selected_beatmap_set_key.as_deref().is_some_and(|k| {
            self.cached_beatmap_sets.iter().any(|g| g.set_key == k)
        });
        if !keep_set {
            self.selected_beatmap_set_key = self
                .cached_beatmap_sets
                .first()
                .map(|g| g.set_key.clone());
        }
        if let Some(sel_key) = self.selected_beatmap_set_key.as_deref() {
            if let Some(group) = self.cached_beatmap_sets.iter().find(|g| g.set_key == sel_key) {
                let keep_diff = self.selected_beatmap_md5.as_deref().is_some_and(|md5| {
                    group
                        .difficulty_indices
                        .iter()
                        .any(|&idx| lib.beatmaps[idx].md5.eq_ignore_ascii_case(md5))
                });
                if !keep_diff {
                    let best_idx = group
                        .difficulty_indices
                        .iter()
                        .copied()
                        .max_by_key(|&idx| (lib.beatmaps[idx].replay_count, lib.beatmaps[idx].score_count))
                        .or_else(|| group.difficulty_indices.first().copied());
                    self.selected_beatmap_md5 = best_idx.map(|idx| lib.beatmaps[idx].md5.clone());
                }
            }
        }
    }

    pub fn trigger_load_library(&mut self, tab: LibrarySourceTab) {
        let Some(exe) = self.renderer_exe.clone() else {
            let msg = "未找到 OsuReplayRenderer.exe，请先编译渲染后端".to_string();
            match tab {
                LibrarySourceTab::Lazer => self.lazer_library_error = Some(msg),
                LibrarySourceTab::Stable => self.stable_library_error = Some(msg),
            }
            return;
        };

        let lazer_data = self.config.osu_lazer_data_dir.clone();
        let stable_dir = self.config.osu_stable_dir.clone();
        let source_str = match tab {
            LibrarySourceTab::Lazer => "lazer",
            LibrarySourceTab::Stable => "stable",
        };

        let (tx, rx) = mpsc::channel();
        match tab {
            LibrarySourceTab::Lazer => {
                self.lazer_library_loading = true;
                self.lazer_library_error = None;
                self.lazer_lib_rx = Some(rx);
            }
            LibrarySourceTab::Stable => {
                self.stable_library_loading = true;
                self.stable_library_error = None;
                self.stable_lib_rx = Some(rx);
            }
        }

        thread::spawn(move || {
            let res = run_load_library(
                &exe,
                source_str,
                lazer_data.as_deref(),
                stable_dir.as_deref(),
            );
            let _ = tx.send(res);
        });
    }

    fn poll_library_loaders(&mut self) {
        if let Some(rx) = &self.lazer_lib_rx {
            if let Ok(res) = rx.try_recv() {
                self.lazer_library_loading = false;
                self.lazer_lib_rx = None;
                match res {
                    Ok(snap) => {
                        self.push_log(&format!(
                            "已加载 osu!lazer 本地库: {} 谱面 · {} 成绩 · {} 收藏夹",
                            snap.beatmaps.len(),
                            snap.scores.len(),
                            snap.collections.len()
                        ));
                        self.lazer_library = snap;
                        self.library_cache_dirty = true;
                    }
                    Err(e) => {
                        self.lazer_library_error = Some(e.clone());
                        self.push_log(&format!("加载 osu!lazer 库失败: {e}"));
                    }
                }
            }
        }

        if let Some(rx) = &self.stable_lib_rx {
            if let Ok(res) = rx.try_recv() {
                self.stable_library_loading = false;
                self.stable_lib_rx = None;
                match res {
                    Ok(snap) => {
                        self.push_log(&format!(
                            "已加载 osu!stable 本地库: {} 谱面 · {} 成绩 · {} 收藏夹",
                            snap.beatmaps.len(),
                            snap.scores.len(),
                            snap.collections.len()
                        ));
                        self.stable_library = snap;
                        self.library_cache_dirty = true;
                    }
                    Err(e) => {
                        self.stable_library_error = Some(e.clone());
                        self.push_log(&format!("加载 osu!stable 库失败: {e}"));
                    }
                }
            }
        }
    }

    fn bootstrap_environment(&mut self, saved_queue_paths: Vec<String>) {
        self.redetect_paths();
        self.refresh_skins();
        self.trigger_load_library(LibrarySourceTab::Lazer);
        self.trigger_load_library(LibrarySourceTab::Stable);

        for p in saved_queue_paths {
            if Path::new(&p).exists() {
                self.add_file_to_queue(p, "auto".to_string());
            }
        }
    }

    pub fn redetect_paths(&mut self) {
        let Some(exe) = self.renderer_exe.clone() else {
            self.last_error = Some("未找到 OsuReplayRenderer.exe 后端程序".to_string());
            return;
        };
        match run_detect_paths(&exe) {
            Ok(paths) => {
                if self.config.osu_lazer_bin_dir.is_none() {
                    self.config.osu_lazer_bin_dir = paths.osu_lazer_bin_dir.clone();
                }
                if self.config.osu_lazer_data_dir.is_none() {
                    self.config.osu_lazer_data_dir = paths.osu_lazer_data_dir.clone();
                }
                if self.config.osu_stable_dir.is_none() {
                    self.config.osu_stable_dir = paths.osu_stable_dir.clone();
                }
                self.detected_paths = paths;
                self.push_log("已自动检测本机 osu!lazer 与 osu!stable 路径");
            }
            Err(e) => {
                self.push_log(&format!("路径检测失败: {e}"));
            }
        }
    }

    pub fn refresh_skins(&mut self) {
        let Some(exe) = self.renderer_exe.clone() else {
            return;
        };
        match run_list_skins(
            &exe,
            self.config.osu_lazer_data_dir.as_deref(),
            self.config.osu_stable_dir.as_deref(),
        ) {
            Ok(skins) => {
                self.push_log(&format!("已扫描 {} 套本地皮肤 (Lazer + Stable)", skins.len()));
                self.available_skins = skins;
            }
            Err(e) => self.push_log(&format!("扫描皮肤失败: {e}")),
        }
    }

    pub fn push_log(&mut self, msg: &str) {
        self.logs.push(msg.to_string());
        if self.logs.len() > 250 {
            self.logs.drain(0..50);
        }
    }

    pub fn load_replay_path(&mut self, replay_path: String, source_override: Option<&str>) {
        self.config.replay_path = replay_path.clone();
        if let Some(src) = source_override {
            self.config.client_mode = src.to_string();
            self.config.preferred_beatmap_source = src.to_string();
            if self.config.scoring_version == "auto" {
                self.config.use_classic_scoring = false;
            }
        }
        let Some(exe) = self.renderer_exe.clone() else {
            return;
        };
        let src = source_override.unwrap_or(&self.config.preferred_beatmap_source);
        match run_inspect_replay(
            &exe,
            &replay_path,
            self.config.beatmap_path.as_deref(),
            src,
            self.config.osu_lazer_data_dir.as_deref(),
            self.config.osu_stable_dir.as_deref(),
        ) {
            Ok(summary) => {
                if let Some(bm) = &summary.beatmap {
                    self.custom_output_filename = sanitize_filename(&format!(
                        "{} - {} [{}] ({})",
                        bm.artist, bm.title, bm.version, summary.player_name
                    ));
                } else {
                    let stem = Path::new(&replay_path)
                        .file_stem()
                        .map(|s| s.to_string_lossy().to_string())
                        .unwrap_or_else(|| "osu_replay_output".to_string());
                    self.custom_output_filename = sanitize_filename(&stem);
                }
                self.replay_summary = Some(summary);
                self.last_error = None;
            }
            Err(e) => {
                self.last_error = Some(format!("解析回放失败: {e}"));
                self.push_log(&format!("解析回放失败: {e}"));
            }
        }
    }

    pub fn export_library_score_immediately(&mut self, sc: &LibraryScoreItem) {
        if !sc.has_replay || sc.replay_path.is_empty() {
            self.last_error = Some("该成绩没有本地 .osr 回放文件".to_string());
            return;
        }
        self.config.beatmap_path = None;
        self.load_replay_path(sc.replay_path.clone(), Some(&sc.source));
        self.custom_output_filename = sanitize_filename(&format!(
            "{} - {} [{}] ({})",
            sc.beatmap_artist, sc.beatmap_title, sc.beatmap_version, sc.player_name
        ));
        self.active_page = NavPage::Studio;
        if !self.is_rendering {
            self.start_single_render();
        }
    }

    pub fn enqueue_library_score(&mut self, sc: &LibraryScoreItem) {
        if !sc.has_replay || sc.replay_path.is_empty() {
            return;
        }
        if self.queue_items.iter().any(|q| {
            q.replay_path.eq_ignore_ascii_case(&sc.replay_path)
                && matches!(q.status, QueueItemStatus::Pending | QueueItemStatus::Rendering)
        }) {
            return;
        }
        let stem = sanitize_filename(&format!(
            "{} - {} [{}] ({})",
            sc.beatmap_artist, sc.beatmap_title, sc.beatmap_version, sc.player_name
        ));
        let item = QueueItem {
            replay_path: sc.replay_path.clone(),
            source: sc.source.clone(),
            display_name: format!("{} · {:.2}% ({})", sc.player_name, sc.accuracy, sc.grade),
            mode_name: sc.mode_name.clone(),
            beatmap_label: format!(
                "{} - {} [{}]",
                sc.beatmap_artist, sc.beatmap_title, sc.beatmap_version
            ),
            output_filename: stem,
            status: QueueItemStatus::Pending,
            output_path: None,
            summary: None,
            progress_fraction: 0.0,
            current_fps: 0.0,
        };
        self.queue_items.push(item);
        self.push_log(&format!(
            "已加入导出队列 [{}]: {} - {}",
            sc.source, sc.beatmap_title, sc.player_name
        ));
    }

    pub fn add_selected_library_scores_to_queue(&mut self) {
        let selected_ids = self.selected_library_score_ids.clone();
        if selected_ids.is_empty() {
            return;
        }
        let matching: Vec<LibraryScoreItem> = self
            .lazer_library
            .scores
            .iter()
            .chain(self.stable_library.scores.iter())
            .filter(|s| s.has_replay && selected_ids.contains(&s.score_id))
            .cloned()
            .collect();
        let count = matching.len();
        for sc in &matching {
            self.enqueue_library_score(sc);
        }
        self.selected_library_score_ids.clear();
        if count > 0 {
            self.active_page = NavPage::Queue;
        }
    }

    pub fn assign_library_score_to_compare(
        &mut self,
        sc: &LibraryScoreItem,
        slot_idx: Option<usize>,
    ) {
        if !sc.has_replay || sc.replay_path.is_empty() {
            return;
        }
        self.compare_settings.migrate_legacy();
        let target_idx = match slot_idx {
            Some(i) => i.min(crate::models::MAX_COMPARE_SLOTS - 1),
            None => {
                if let Some(empty) = self
                    .compare_settings
                    .slots
                    .iter()
                    .position(|s| s.replay_path.trim().is_empty())
                {
                    empty
                } else if self.compare_settings.slots.len() < crate::models::MAX_COMPARE_SLOTS {
                    self.compare_settings
                        .slots
                        .push(crate::models::CompareSlotState::default());
                    self.compare_settings.slots.len() - 1
                } else {
                    crate::models::MAX_COMPARE_SLOTS - 1
                }
            }
        };

        while self.compare_settings.slots.len() <= target_idx {
            self.compare_settings
                .slots
                .push(crate::models::CompareSlotState::default());
        }

        let slot = &mut self.compare_settings.slots[target_idx];
        slot.replay_path = sc.replay_path.clone();
        slot.beatmap_path = None;
        slot.source = sc.source.clone();
        if slot.scoring_version == "auto" {
            slot.use_classic_scoring = false;
        }
        slot.label = format!("{} ({} · {:.2}%)", sc.player_name, sc.grade, sc.accuracy);
        self.compare_settings.selected_slot_idx = target_idx;
        self.compare_settings.sync_legacy_mirrors();
        self.compare_settings.output_filename =
            sanitize_filename(&format!("VS_{}_{}", sc.beatmap_title, sc.beatmap_version));
        self.push_log(&format!(
            "已将 {} 的成绩加入同屏对比槽位 #{}",
            sc.player_name,
            target_idx + 1
        ));
    }

    pub fn add_file_to_queue(&mut self, replay_path: String, source: String) {
        if self.queue_items.iter().any(|q| q.replay_path == replay_path) {
            return;
        }
        let stem = Path::new(&replay_path)
            .file_stem()
            .map(|s| s.to_string_lossy().to_string())
            .unwrap_or_else(|| "replay".to_string());
        let mut item = QueueItem {
            replay_path: replay_path.clone(),
            source: source.clone(),
            display_name: stem.clone(),
            mode_name: String::new(),
            beatmap_label: String::new(),
            output_filename: sanitize_filename(&stem),
            status: QueueItemStatus::Pending,
            output_path: None,
            summary: None,
            progress_fraction: 0.0,
            current_fps: 0.0,
        };
        if let Some(exe) = &self.renderer_exe {
            if let Ok(rs) = run_inspect_replay(
                exe,
                &replay_path,
                None,
                &source,
                self.config.osu_lazer_data_dir.as_deref(),
                self.config.osu_stable_dir.as_deref(),
            ) {
                item.mode_name = rs.mode_name.clone();
                if let Some(bm) = &rs.beatmap {
                    item.beatmap_label = format!("{} - {} [{}]", bm.artist, bm.title, bm.version);
                    item.output_filename = sanitize_filename(&format!(
                        "{} - {} [{}] ({})",
                        bm.artist, bm.title, bm.version, rs.player_name
                    ));
                }
                item.display_name = format!("{} · {:.2}%", rs.player_name, rs.accuracy);
                item.summary = Some(rs);
            }
        }
        self.queue_items.push(item);
    }

    pub fn start_single_render(&mut self) {
        let Some(exe) = self.renderer_exe.clone() else {
            self.last_error = Some("未找到 OsuReplayRenderer.exe".to_string());
            return;
        };
        if self.config.replay_path.trim().is_empty() {
            self.last_error = Some("请先选择一个回放文件".to_string());
            return;
        }

        let mut used = HashSet::new();
        let out_path = resolve_unique_output_path(
            &self.custom_output_dir,
            &self.custom_output_filename,
            &self.output_ext,
            &mut used,
        );

        let mut cfg = self.config.clone();
        cfg.output_path = out_path.to_string_lossy().to_string();
        cfg.preview_output_path = Some(self.preview_file_path.to_string_lossy().to_string());

        match spawn_render_job(&exe, &cfg) {
            Ok(job) => {
                let slot_id = self.next_worker_slot;
                self.next_worker_slot += 1;
                self.active_workers.push(ActiveRenderWorker {
                    slot_id,
                    queue_index: None,
                    display_name: self.custom_output_filename.clone(),
                    job,
                    phase: "init".to_string(),
                    frame: 0,
                    est_total_frames: 1,
                    render_fps: 0.0,
                    eta_seconds: 0.0,
                    preview_path: self.preview_file_path.clone(),
                });
                self.is_rendering = true;
                self.queue_running = false;
                self.last_error = None;
                self.render_frame = 0;
                self.render_est_total_frames = 1;
                self.render_status_text = "正在启动渲染引擎...".to_string();
                self.push_log(&format!("开始单任务渲染 -> {}", cfg.output_path));
            }
            Err(e) => {
                self.last_error = Some(e.clone());
                self.push_log(&format!("启动渲染失败: {e}"));
            }
        }
    }

    pub fn start_compare_render(&mut self) {
        let Some(exe) = self.renderer_exe.clone() else {
            self.last_error = Some("未找到 OsuReplayRenderer.exe".to_string());
            return;
        };
        self.compare_settings.migrate_legacy();
        if self.compare_settings.slots.len() < 2 {
            self.last_error = Some("同屏对比至少需要 2 个槽位".to_string());
            return;
        }
        for (i, s) in self.compare_settings.slots.iter().enumerate() {
            if s.replay_path.trim().is_empty() {
                self.last_error = Some(format!("对比槽位 #{} 尚未选择回放文件", i + 1));
                return;
            }
        }

        let mut used = HashSet::new();
        let out_path = resolve_unique_output_path(
            &self.custom_output_dir,
            &self.compare_settings.output_filename,
            &self.output_ext,
            &mut used,
        );

        let make_slot_cfg = |slot: &crate::models::CompareSlotState, idx: usize, base: &RenderConfig| -> RenderConfig {
            let mut c = base.clone();
            c.replay_path = slot.replay_path.clone();
            c.beatmap_path = slot.beatmap_path.clone().filter(|s| !s.trim().is_empty());
            c.skin_path = slot.skin_path.clone();
            c.client_mode = slot.source.clone();
            c.preferred_beatmap_source = slot.source.clone();
            c.background_dim = slot.background_dim;
            c.background_blur = slot.background_blur;
            c.show_storyboard_and_video = slot.show_storyboard_and_video;
            c.lighten_during_breaks = slot.lighten_during_breaks;
            c.use_beatmap_skins = slot.use_beatmap_skins;
            c.use_beatmap_colours = slot.use_beatmap_colours;
            c.mania_scroll_speed = slot.mania_scroll_speed;
            c.mania_scroll_direction = slot.mania_scroll_direction.clone();
            c.show_hud = slot.show_hud;
            c.show_key_overlay = slot.show_key_overlay;
            c.show_leaderboard = slot.show_leaderboard;
            c.auto_skip_intro = slot.auto_skip_intro;
            c.show_results_screen = slot.show_results_screen;
            c.results_screen_style = slot.results_screen_style.clone();
            c.use_skinned_results_v2 = slot.use_skinned_results_v2;
            c.use_classic_scoring = slot.use_classic_scoring;
            c.scoring_version = slot.scoring_version.clone();
            c.score_display_mode = slot.score_display_mode.clone();
            c.master_volume = slot.master_volume;
            c.music_volume = slot.music_volume;
            c.keysound_volume = slot.keysound_volume;
            c.use_beatmap_hitsounds = slot.use_beatmap_hitsounds;
            c.audio_offset_ms = slot.audio_offset_ms;
            c.comparison_label = if slot.label.trim().is_empty() {
                Some(format!("#{}", idx + 1))
            } else {
                Some(slot.label.clone())
            };
            let mut tosu = base.tosu_overlay.clone().unwrap_or_default();
            tosu.enabled = slot.enable_tosu_overlay;
            if !slot.tosu_theme_override.trim().is_empty() {
                tosu.theme = slot.tosu_theme_override.clone();
            }
            c.tosu_overlay = Some(tosu);
            c
        };

        let slot_configs: Vec<RenderConfig> = self
            .compare_settings
            .slots
            .iter()
            .enumerate()
            .map(|(i, s)| make_slot_cfg(s, i, &self.config))
            .collect();

        let left_cfg = slot_configs[0].clone();
        let right_cfg = slot_configs[1].clone();

        let cmp = CompareRenderConfig {
            left_config: left_cfg,
            right_config: right_cfg,
            slots: slot_configs,
            output_path: out_path.to_string_lossy().to_string(),
            ffmpeg_path: self.config.ffmpeg_path.clone(),
            width: crate::models::make_even_clamped(self.config.width),
            height: crate::models::make_even_clamped(self.config.height),
            fps: self.config.fps,
            video_codec: self.config.video_codec.clone(),
            crf: self.config.crf,
            encoder_preset: self.config.encoder_preset.clone(),
            audio_bitrate: self.config.audio_bitrate.clone(),
            layout: self.compare_settings.layout.clone(),
            cell_fit_mode: self.compare_settings.cell_fit_mode.clone(),
            audio_source: self.compare_settings.audio_source.clone(),
            show_divider: self.compare_settings.show_divider,
            max_parallel: self.compare_settings.max_parallel,
            left_label: self.compare_settings.slots.first().map(|s| s.label.clone()).filter(|s| !s.trim().is_empty()),
            right_label: self.compare_settings.slots.get(1).map(|s| s.label.clone()).filter(|s| !s.trim().is_empty()),
            render_parallel: self.compare_settings.render_parallel,
            preview_output_path: Some(self.preview_file_path.to_string_lossy().to_string()),
        };

        match spawn_compare_render_job(&exe, &cmp) {
            Ok(job) => {
                let slot_id = self.next_worker_slot;
                self.next_worker_slot += 1;
                self.active_workers.push(ActiveRenderWorker {
                    slot_id,
                    queue_index: None,
                    display_name: format!("同屏对比: {}", self.compare_settings.output_filename),
                    job,
                    phase: "compare".to_string(),
                    frame: 0,
                    est_total_frames: 1000,
                    render_fps: 0.0,
                    eta_seconds: 0.0,
                    preview_path: self.preview_file_path.clone(),
                });
                self.is_rendering = true;
                self.queue_running = false;
                self.last_error = None;
                self.render_frame = 0;
                self.render_est_total_frames = 1000;
                self.render_status_text = "正在启动同屏对比渲染...".to_string();
                self.push_log(&format!("开始同屏对比渲染 -> {}", cmp.output_path));
            }
            Err(e) => {
                self.last_error = Some(e.clone());
                self.push_log(&format!("启动同屏对比渲染失败: {e}"));
            }
        }
    }

    pub fn start_queue_render(&mut self) {
        if self.renderer_exe.is_none() {
            self.last_error = Some("未找到 OsuReplayRenderer.exe".to_string());
            return;
        }
        for item in &mut self.queue_items {
            if matches!(item.status, QueueItemStatus::Failed(_)) {
                item.status = QueueItemStatus::Pending;
                item.progress_fraction = 0.0;
            }
        }
        self.queue_running = true;
        self.queue_cancelled = false;
        self.is_rendering = true;
        self.last_error = None;
        self.try_schedule_queue_workers();
    }

    fn try_schedule_queue_workers(&mut self) {
        if !self.queue_running || self.queue_cancelled {
            return;
        }
        let Some(exe) = self.renderer_exe.clone() else {
            return;
        };

        let target_conc = if self.config.render_speed_mode == "turbo" {
            if self.config.turbo_max_concurrent > 0 {
                self.config.turbo_max_concurrent
            } else {
                compute_recommended_concurrency(
                    &self.sys_resources,
                    self.config.width,
                    self.config.height,
                    &self.config.turbo_backend,
                )
            }
        } else {
            1
        };

        let mut used_paths: HashSet<String> = self
            .queue_items
            .iter()
            .filter_map(|i| i.output_path.as_ref().map(|p| p.to_lowercase()))
            .collect();

        loop {
            let next_idx = self
                .queue_items
                .iter()
                .position(|i| matches!(i.status, QueueItemStatus::Pending));
            let Some(idx) = next_idx else {
                self.resource_wait_reason = None;
                break;
            };

            if let Some(last) = self.last_spawn_instant {
                if !self.active_workers.is_empty() && last.elapsed() < Duration::from_millis(900) {
                    break;
                }
            }

            if let Err(reason) = can_spawn_another_worker(
                &self.sys_resources,
                self.active_workers.len(),
                target_conc,
                self.config.width,
                self.config.height,
                &self.config.turbo_backend,
            ) {
                self.resource_wait_reason = Some(reason);
                break;
            }
            self.resource_wait_reason = None;

            let item_clone = self.queue_items[idx].clone();
            let out_path = resolve_unique_output_path(
                &self.custom_output_dir,
                &item_clone.output_filename,
                &self.output_ext,
                &mut used_paths,
            );

            let slot_id = self.next_worker_slot;
            self.next_worker_slot += 1;
            let worker_preview = std::env::temp_dir()
                .join("OsuReplayStudio")
                .join(format!("live_preview_{slot_id}.jpg"));

            let mut cfg = self.config.clone();
            cfg.replay_path = item_clone.replay_path.clone();
            cfg.output_path = out_path.to_string_lossy().to_string();
            cfg.client_mode = item_clone.source.clone();
            cfg.preferred_beatmap_source = item_clone.source.clone();
            if cfg.scoring_version == "auto" {
                cfg.use_classic_scoring = false;
            }
            cfg.beatmap_path = None;
            cfg.preview_output_path = Some(worker_preview.to_string_lossy().to_string());
            if target_conc > 1 && self.config.turbo_backend == "cpu_multi" {
                let per_t = (self.sys_resources.cpu_logical_cores / target_conc).max(2);
                cfg.encoder_threads = per_t;
            }

            match spawn_render_job(&exe, &cfg) {
                Ok(job) => {
                    self.queue_items[idx].status = QueueItemStatus::Rendering;
                    self.queue_items[idx].output_path = Some(cfg.output_path.clone());
                    self.active_workers.push(ActiveRenderWorker {
                        slot_id,
                        queue_index: Some(idx),
                        display_name: item_clone.display_name,
                        job,
                        phase: "init".to_string(),
                        frame: 0,
                        est_total_frames: 1,
                        render_fps: 0.0,
                        eta_seconds: 0.0,
                        preview_path: worker_preview,
                    });
                    self.last_spawn_instant = Some(Instant::now());
                    self.push_log(&format!("队列任务 #{} 开始 -> {}", idx + 1, cfg.output_path));
                }
                Err(e) => {
                    self.queue_items[idx].status = QueueItemStatus::Failed(e.clone());
                    self.push_log(&format!("队列任务 #{} 启动失败: {e}", idx + 1));
                }
            }
        }

        if self.active_workers.is_empty() {
            self.queue_running = false;
            self.is_rendering = false;
        }
    }

    pub fn cancel_all_renders(&mut self) {
        self.queue_cancelled = true;
        self.queue_running = false;
        for w in &self.active_workers {
            w.job.cancel();
        }
        self.active_workers.clear();
        for item in &mut self.queue_items {
            if matches!(item.status, QueueItemStatus::Rendering) {
                item.status = QueueItemStatus::Pending;
                item.progress_fraction = 0.0;
            }
        }
        self.is_rendering = false;
        self.render_status_text = "已取消渲染".to_string();
        self.push_log("已取消所有活动渲染任务");
    }

    pub fn open_output_folder(&self) {
        let dir = if self.custom_output_dir.trim().is_empty() {
            crate::models::default_output_dir()
        } else {
            self.custom_output_dir.clone()
        };
        let _ = std::fs::create_dir_all(&dir);
        #[cfg(windows)]
        {
            let _ = std::process::Command::new("explorer").arg(&dir).spawn();
        }
    }

    fn poll_workers(&mut self, ctx: &egui::Context) {
        if self.active_workers.is_empty() {
            return;
        }

        let mut finished_indices = Vec::new();
        let mut completed_queue_indices = Vec::new();
        let mut preview_to_load: Option<PathBuf> = None;

        for (w_idx, w) in self.active_workers.iter_mut().enumerate() {
            while let Ok(ev) = w.job.rx.try_recv() {
                match ev {
                    RendererEvent::Status { phase, message } => {
                        w.phase = phase.clone();
                        self.render_phase = phase;
                        self.render_status_text = message.clone();
                        self.logs.push(format!("[#{}] {message}", w.slot_id));
                    }
                    RendererEvent::Progress {
                        phase,
                        frame,
                        estimated_total_frames,
                        video_time_ms,
                        render_fps,
                        eta_seconds,
                        preview_path,
                    } => {
                        w.phase = phase.clone();
                        w.frame = frame;
                        w.est_total_frames = estimated_total_frames.max(1);
                        w.render_fps = render_fps;
                        w.eta_seconds = eta_seconds;

                        let frac = (frame as f32 / w.est_total_frames as f32).clamp(0.0, 1.0);
                        if let Some(q_idx) = w.queue_index {
                            if let Some(item) = self.queue_items.get_mut(q_idx) {
                                item.progress_fraction = frac;
                                item.current_fps = render_fps;
                            }
                        }
                        self.render_phase = phase;
                        self.render_frame = frame;
                        self.render_est_total_frames = w.est_total_frames;
                        self.render_video_time_ms = video_time_ms;
                        self.render_fps = render_fps;
                        self.render_eta_sec = eta_seconds;

                        if let Some(p) = preview_path {
                            preview_to_load = Some(PathBuf::from(p));
                        }
                    }
                    RendererEvent::Completed {
                        output_path,
                        total_frames,
                        duration_seconds,
                        ..
                    } => {
                        if let Some(q_idx) = w.queue_index {
                            completed_queue_indices.push(q_idx);
                        }
                        let final_frames = total_frames.max(1);
                        self.render_frame = final_frames;
                        self.render_est_total_frames = final_frames;
                        self.render_phase = "completed".to_string();
                        self.last_completed_output = Some(output_path.clone());
                        self.render_status_text = format!(
                            "完成 ({total_frames} 帧, {duration_seconds:.1}s)"
                        );
                        self.logs.push(format!("[OK] 导出完成并已从队列移除: {output_path}"));
                        finished_indices.push(w_idx);
                        break;
                    }
                    RendererEvent::Error { message } => {
                        if let Some(q_idx) = w.queue_index {
                            if let Some(item) = self.queue_items.get_mut(q_idx) {
                                item.status = QueueItemStatus::Failed(message.clone());
                            }
                        }
                        self.last_error = Some(message.clone());
                        self.logs.push(format!("[ERR] 错误: {message}"));
                        finished_indices.push(w_idx);
                        break;
                    }
                    RendererEvent::LogLine(line) => {
                        self.logs.push(line);
                    }
                }
            }
        }

        if let Some(pp) = preview_to_load {
            self.maybe_reload_preview_texture(ctx, &pp);
        }

        finished_indices.sort_unstable();
        finished_indices.dedup();
        for idx in finished_indices.into_iter().rev() {
            if idx < self.active_workers.len() {
                self.active_workers.remove(idx);
            }
        }

        // Auto-remove completed items from the batch queue and shift remaining active worker indices cleanly
        if !completed_queue_indices.is_empty() {
            completed_queue_indices.sort_unstable();
            completed_queue_indices.dedup();
            for q_idx in completed_queue_indices.into_iter().rev() {
                if q_idx < self.queue_items.len() {
                    self.queue_items.remove(q_idx);
                    for aw in &mut self.active_workers {
                        if let Some(ref mut qi) = aw.queue_index {
                            if *qi > q_idx {
                                *qi -= 1;
                            } else if *qi == q_idx {
                                aw.queue_index = None;
                            }
                        }
                    }
                }
            }
            self.save_settings_inner(true);
        }

        if self.queue_running {
            self.try_schedule_queue_workers();
        } else if self.active_workers.is_empty() {
            self.is_rendering = false;
        }
    }

    fn maybe_reload_preview_texture(&mut self, ctx: &egui::Context, path: &Path) {
        let Ok(meta) = std::fs::metadata(path) else {
            return;
        };
        let Ok(mtime) = meta.modified() else {
            return;
        };
        if self.last_preview_mtime == Some(mtime) {
            return;
        }
        let Ok(bytes) = std::fs::read(path) else {
            return;
        };
        let Ok(img) = image::load_from_memory(&bytes) else {
            return;
        };
        let rgba = img.to_rgba8();
        let size = [rgba.width() as usize, rgba.height() as usize];
        let color_image = ColorImage::from_rgba_unmultiplied(size, rgba.as_raw());
        self.preview_texture = Some(ctx.load_texture(
            "live_preview_frame",
            color_image,
            TextureOptions::LINEAR,
        ));
        self.last_preview_mtime = Some(mtime);
    }

    fn handle_dropped_files(&mut self, ctx: &egui::Context) {
        let dropped = ctx.input(|i| i.raw.dropped_files.clone());
        if dropped.is_empty() {
            return;
        }
        let mut osr_paths = Vec::new();
        for f in dropped {
            let Some(path) = f.path else { continue };
            let s = path.to_string_lossy().to_string();
            let ext = path
                .extension()
                .and_then(|e| e.to_str())
                .unwrap_or("")
                .to_lowercase();
            if ext == "osr" {
                osr_paths.push(s);
            } else if ext == "osk" || path.is_dir() {
                self.config.skin_path = s.clone();
                self.push_log(&format!("已拖入皮肤: {s}"));
            } else if ext == "osu" || ext == "osz" {
                self.config.beatmap_path = Some(s.clone());
                self.push_log(&format!("已拖入谱面: {s}"));
            }
        }

        if osr_paths.len() > 1 {
            for p in osr_paths {
                self.add_file_to_queue(p, "auto".to_string());
            }
            self.active_page = NavPage::Queue;
        } else if let Some(single) = osr_paths.into_iter().next() {
            self.load_replay_path(single, None);
            self.active_page = NavPage::Studio;
        }
    }

    fn build_persisted_settings(&self) -> PersistedSettings {
        PersistedSettings {
            config: self.config.clone(),
            ui_settings: self.ui_settings.clone(),
            compare_settings: self.compare_settings.clone(),
            custom_output_dir: self.custom_output_dir.clone(),
            custom_output_filename: self.custom_output_filename.clone(),
            output_ext: self.output_ext.clone(),
            queue_mode: self.queue_mode,
            queue_replay_paths: self
                .queue_items
                .iter()
                .filter(|i| !matches!(i.status, QueueItemStatus::Completed))
                .map(|i| i.replay_path.clone())
                .collect(),
            aspect_ratio_preset: self.aspect_ratio_preset.clone(),
            lock_aspect_ratio: self.lock_aspect_ratio,
            custom_ratio_w: self.custom_ratio_w,
            custom_ratio_h: self.custom_ratio_h,
        }
    }

    fn build_settings_json(&self) -> String {
        serde_json::to_string_pretty(&self.build_persisted_settings()).unwrap_or_default()
    }

    fn save_settings_inner(&mut self, force: bool) {
        let settings = self.build_persisted_settings();
        if let Ok(json) = serde_json::to_string_pretty(&settings) {
            if !force && json == self.last_saved_json && self.settings_path.exists() {
                return;
            }
            if settings.save_to(&self.settings_path).is_ok() {
                self.last_saved_json = json;
            }
        }
    }

    fn maybe_autosave_settings(&mut self) {
        if self.last_save_check.elapsed() < Duration::from_millis(1500) {
            return;
        }
        self.last_save_check = Instant::now();
        self.save_settings_inner(false);
    }
}

impl eframe::App for OsuReplayStudioApp {
    fn update(&mut self, ctx: &egui::Context, _frame: &mut eframe::Frame) {
        let pal = theme::apply_glass_theme(ctx, &self.ui_settings);
        widgets::paint_ambient_glass_backdrop(ctx, &pal, self.ui_settings.ambient_glow);

        self.sys_monitor.request_refresh_if_due(Duration::from_secs(2));
        self.sys_resources = self.sys_monitor.snapshot();
        self.cover_cache.poll_uploads(ctx);
        self.poll_library_loaders();
        self.poll_workers(ctx);
        self.handle_dropped_files(ctx);
        self.maybe_autosave_settings();

        if self.is_rendering || self.lazer_library_loading || self.stable_library_loading {
            ctx.request_repaint_after(Duration::from_millis(100));
        }

        let viewport_w = ctx.screen_rect().width();
        let compact_sidebar = match self.ui_settings.sidebar_mode {
            SidebarMode::Compact => true,
            SidebarMode::Expanded => false,
            SidebarMode::Auto => viewport_w < 1120.0,
        };
        let sidebar_w = if compact_sidebar { 64.0 } else { 206.0 };

        // Top Frosted Glass Header Bar
        egui::TopBottomPanel::top("glass_top_bar")
            .exact_height(50.0)
            .frame(
                egui::Frame::none()
                    .fill(pal.glass_header)
                    .stroke(egui::Stroke::new(1.0_f32, pal.border_glass))
                    .inner_margin(egui::Margin::symmetric(14.0, 8.0)),
            )
            .show(ctx, |ui| {
                ui.horizontal_centered(|ui| {
                    let page_title = match self.active_page {
                        NavPage::Library => "本地谱面与成绩库",
                        NavPage::Studio => "快速渲染工作室",
                        NavPage::Compare => "同屏对比工作室",
                        NavPage::Plugins => "Tosu 实时插件配置",
                        NavPage::Queue => "批量导出队列",
                        NavPage::Settings => "系统路径与玻璃外观设置",
                    };
                    ui.label(
                        RichText::new("osu! Replay Video Studio")
                            .strong()
                            .size(15.5)
                            .color(theme::legible_color(pal.accent, pal.is_light)),
                    );
                    ui.label(RichText::new("/").color(pal.text_muted));
                    ui.label(
                        RichText::new(page_title)
                            .strong()
                            .size(14.0)
                            .color(pal.text_primary),
                    );

                    ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                        if self.ui_settings.show_header_telemetry && viewport_w >= 920.0 {
                            ui.label(
                                RichText::new(self.sys_resources.short_summary())
                                    .size(11.5)
                                    .color(pal.text_muted),
                            )
                            .on_hover_text(self.sys_resources.tooltip_text());
                            ui.separator();
                        }

                        if self.is_rendering {
                            let frac = (self.render_frame as f32
                                / self.render_est_total_frames.max(1) as f32)
                                .clamp(0.0, 1.0);
                            if ui
                                .button(
                                    RichText::new(format!(
                                        "● 渲染中 {:.0}% ({:.1}fps)",
                                        frac * 100.0,
                                        self.render_fps
                                    ))
                                    .color(theme::legible_color(theme::ACCENT_GREEN, pal.is_light))
                                    .strong(),
                                )
                                .clicked()
                            {
                                self.active_page = if self.queue_running {
                                    NavPage::Queue
                                } else {
                                    NavPage::Studio
                                };
                            }
                        }

                        if viewport_w >= 780.0 {
                            let stable_ok = self.config.osu_stable_dir.is_some();
                            let lazer_ok = self.config.osu_lazer_data_dir.is_some();
                            widgets::badge_pill(
                                ui,
                                if stable_ok { "● Stable" } else { "○ Stable" },
                                Color32::from_rgba_unmultiplied(76, 214, 255, if stable_ok { 44 } else { 18 }),
                                if stable_ok { if pal.is_light { Color32::from_rgb(12, 120, 190) } else { theme::ACCENT_CYAN } } else { pal.text_muted },
                            );
                            widgets::badge_pill(
                                ui,
                                if lazer_ok { "● Lazer" } else { "○ Lazer" },
                                Color32::from_rgba_unmultiplied(255, 102, 171, if lazer_ok { 44 } else { 18 }),
                                if lazer_ok { if pal.is_light { Color32::from_rgb(196, 36, 112) } else { theme::ACCENT_PINK } } else { pal.text_muted },
                            );
                        }
                    });
                });
            });

        // Left Frosted Glass Navigation Rail (Adaptive Expanded / Compact)
        egui::SidePanel::left("glass_nav_rail")
            .exact_width(sidebar_w)
            .resizable(false)
            .frame(
                egui::Frame::none()
                    .fill(pal.glass_rail)
                    .stroke(egui::Stroke::new(1.0_f32, pal.border_glass))
                    .inner_margin(egui::Margin::symmetric(8.0, 12.0)),
            )
            .show(ctx, |ui| {
                let q_badge = if self.queue_items.is_empty() {
                    None
                } else {
                    Some(self.queue_items.len().to_string())
                };
                let tosu_badge = if self
                    .config
                    .tosu_overlay
                    .as_ref()
                    .map(|t| t.enabled)
                    .unwrap_or(false)
                {
                    Some("ON".to_string())
                } else {
                    None
                };

                let items: [(NavPage, &str, Option<String>); 6] = [
                    (NavPage::Library, "谱面与成绩库", None),
                    (NavPage::Studio, "快速渲染室", None),
                    (NavPage::Compare, "同屏对比", None),
                    (NavPage::Plugins, "Tosu 插件", tosu_badge),
                    (NavPage::Queue, "批量队列", q_badge),
                    (NavPage::Settings, "外观与设置", None),
                ];

                for (page, label, badge) in items {
                    if widgets::nav_rail_item(
                        ui,
                        &pal,
                        page,
                        label,
                        self.active_page == page,
                        compact_sidebar,
                        badge,
                    )
                    .clicked()
                    {
                        self.active_page = page;
                    }
                    ui.add_space(4.0);
                }

                ui.with_layout(egui::Layout::bottom_up(egui::Align::Center), |ui| {
                    let toggle_lbl = if compact_sidebar { "»" } else { "« 折叠导航" };
                    if ui.small_button(toggle_lbl).clicked() {
                        self.ui_settings.sidebar_mode = if compact_sidebar {
                            SidebarMode::Expanded
                        } else {
                            SidebarMode::Compact
                        };
                    }
                });
            });

        // Main Glass Content Area
        egui::CentralPanel::default()
            .frame(egui::Frame::none().inner_margin(egui::Margin::same(12.0)))
            .show(ctx, |ui| match self.active_page {
                NavPage::Library => pages::library::render_library_page(self, ui, &pal),
                NavPage::Studio => pages::studio::render_studio_page(self, ui, &pal),
                NavPage::Compare => pages::compare::render_compare_page(self, ui, &pal),
                NavPage::Plugins => pages::plugins::render_plugins_page(self, ui, &pal),
                NavPage::Queue => pages::queue::render_queue_page(self, ui, &pal),
                NavPage::Settings => pages::settings::render_settings_page(self, ui, &pal),
            });

        // Drag-and-drop translucent overlay
        let hovered_count = ctx.input(|i| i.raw.hovered_files.len());
        if hovered_count > 0 {
            widgets::draw_drag_drop_overlay(ctx, &pal, hovered_count);
        }
    }

    fn on_exit(&mut self, _gl: Option<&eframe::glow::Context>) {
        self.save_settings_inner(true);
        for w in &self.active_workers {
            w.job.cancel();
        }
    }
}
