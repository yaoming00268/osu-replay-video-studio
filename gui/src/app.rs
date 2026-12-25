use std::collections::HashSet;
use std::path::{Path, PathBuf};
use std::time::{Duration, Instant};

use egui::{Color32, ColorImage, RichText, TextureHandle, TextureOptions};

use crate::ipc::{
    find_renderer_exe, run_detect_paths, run_inspect_replay, run_list_skins, spawn_render_job,
    RenderJobHandle,
};
use crate::models::{
    format_duration_ms, resolve_unique_output_path, sanitize_filename, DetectedPaths,
    PersistedSettings, QueueItem, QueueItemStatus, RenderConfig, RendererEvent, ReplaySummary,
    SkinSummary,
};
use crate::system_monitor::{
    can_spawn_another_worker, compute_recommended_concurrency, SystemMonitorHandle,
    SystemResources,
};
use crate::ui::{theme, widgets};

struct ActiveRenderWorker {
    slot_id: usize,
    queue_index: Option<usize>,
    display_name: String,
    job: RenderJobHandle,
    phase: String,
    frame: u32,
    est_total_frames: u32,
    render_fps: f64,
    eta_seconds: f64,
    preview_path: PathBuf,
}

pub struct OsuReplayStudioApp {
    renderer_exe: Option<PathBuf>,
    detected_paths: DetectedPaths,
    config: RenderConfig,

    replay_summary: Option<ReplaySummary>,
    available_skins: Vec<SkinSummary>,
    skin_filter: String,
    custom_output_dir: String,
    custom_output_filename: String,
    output_ext: String,

    queue_mode: bool,
    queue_items: Vec<QueueItem>,
    selected_queue_index: Option<usize>,
    queue_running: bool,
    queue_cancelled: bool,

    active_workers: Vec<ActiveRenderWorker>,
    next_worker_slot: usize,
    last_spawn_instant: Option<Instant>,
    sys_monitor: SystemMonitorHandle,
    sys_resources: SystemResources,
    resource_wait_reason: Option<String>,

    settings_path: PathBuf,
    last_saved_json: String,
    last_save_check: Instant,

    is_rendering: bool,
    render_phase: String,
    render_status_text: String,
    render_frame: u32,
    render_est_total_frames: u32,
    render_video_time_ms: f64,
    render_fps: f64,
    render_eta_sec: f64,
    last_completed_output: Option<String>,
    last_error: Option<String>,
    logs: Vec<String>,

    preview_texture: Option<TextureHandle>,
    last_preview_mtime: Option<std::time::SystemTime>,
    preview_file_path: PathBuf,
}

impl OsuReplayStudioApp {
    pub fn new(cc: &eframe::CreationContext<'_>) -> Self {
        theme::apply_vector_theme(&cc.egui_ctx);

        let renderer_exe = find_renderer_exe();
        let preview_file_path = std::env::temp_dir()
            .join("OsuReplayStudio")
            .join("live_preview.jpg");
        let settings_path = PersistedSettings::settings_file_path();
        let loaded_settings = PersistedSettings::load_from(&settings_path);
        let had_saved = loaded_settings.is_some();
        let saved = loaded_settings.unwrap_or_default();
        let sys_monitor = SystemMonitorHandle::start();
        let sys_resources = sys_monitor.snapshot();

        let mut app = Self {
            renderer_exe,
            detected_paths: DetectedPaths::default(),
            config: saved.config,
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
            selected_queue_index: None,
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
            render_status_text: "就绪 — 拖拽 .osr（支持多选队列）/ .osk / .osu 文件到窗口即可开始".to_string(),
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
            app.push_log("已恢复上次保存的参数设置");
        }
        app.config.preview_output_path = Some(app.preview_file_path.to_string_lossy().to_string());
        app.bootstrap_environment(saved.queue_replay_paths, had_saved);
        app.last_saved_json = app.build_settings_json();
        app
    }

    fn build_persisted_settings(&self) -> PersistedSettings {
        PersistedSettings {
            config: self.config.clone(),
            custom_output_dir: self.custom_output_dir.clone(),
            custom_output_filename: self.custom_output_filename.clone(),
            output_ext: self.output_ext.clone(),
            queue_mode: self.queue_mode,
            queue_replay_paths: self
                .queue_items
                .iter()
                .map(|i| i.replay_path.clone())
                .collect(),
        }
    }

    fn build_settings_json(&self) -> String {
        serde_json::to_string_pretty(&self.build_persisted_settings()).unwrap_or_default()
    }

    fn save_settings(&mut self) {
        self.save_settings_inner(false);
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
        self.save_settings();
    }

    fn bootstrap_environment(&mut self, saved_queue_paths: Vec<String>, had_saved: bool) {
        if let Some(exe) = self.renderer_exe.clone() {
            match run_detect_paths(&exe) {
                Ok(paths) => {
                    self.config.osu_lazer_bin_dir = paths.osu_lazer_bin_dir.clone();
                    self.config.osu_lazer_data_dir = paths.osu_lazer_data_dir.clone();
                    self.config.osu_stable_dir = paths.osu_stable_dir.clone();
                    self.detected_paths = paths;
                    self.push_log("已自动识别 osu!lazer 与 osu!stable 目录");
                }
                Err(e) => {
                    self.push_log(format!("自动识别路径失败: {e}"));
                }
            }

            if let Ok(skins) = run_list_skins(
                &exe,
                self.config.osu_lazer_data_dir.as_deref(),
                self.config.osu_stable_dir.as_deref(),
            ) {
                self.available_skins = skins;
                self.push_log(format!(
                    "扫描到 {} 个皮肤 (lazer/stable/exports)",
                    self.available_skins.len()
                ));
            }
        } else {
            self.last_error = Some(
                "未找到 OsuReplayRenderer.exe，请先在 renderer/OsuReplayRenderer 执行 dotnet build -c Release".to_string(),
            );
        }

        // Preserve restored skin if valid; default to osu!lazer built-in skin if none configured
        let skin_valid = !self.config.skin_path.trim().is_empty()
            && (self.config.skin_path.eq_ignore_ascii_case("default")
                || self.config.skin_path.starts_with("lazer:")
                || Path::new(&self.config.skin_path).exists());
        if !skin_valid {
            self.config.skin_path = "default".to_string();
        }

        // Restore saved replay if still present on disk
        if !self.config.replay_path.trim().is_empty()
            && Path::new(&self.config.replay_path).exists()
        {
            let prev_name = self.custom_output_filename.clone();
            let rp = self.config.replay_path.clone();
            self.load_replay_path(rp);
            if had_saved && !prev_name.trim().is_empty() && prev_name != "osu_replay_output" {
                self.custom_output_filename = prev_name;
            }
        }

        // Restore any still-existing queued replays
        let existing_queue: Vec<PathBuf> = saved_queue_paths
            .into_iter()
            .map(PathBuf::from)
            .filter(|p| p.exists())
            .collect();
        if !existing_queue.is_empty() {
            self.enqueue_replay_paths(existing_queue);
        }

        self.sync_output_path();
    }

    fn push_log(&mut self, msg: impl Into<String>) {
        self.logs.push(msg.into());
        if self.logs.len() > 200 {
            self.logs.remove(0);
        }
    }

    fn sync_output_path(&mut self) {
        let dir = if self.custom_output_dir.trim().is_empty() {
            "output"
        } else {
            self.custom_output_dir.trim()
        };
        let fname = sanitize_filename(if self.custom_output_filename.trim().is_empty() {
            "osu_replay_output"
        } else {
            self.custom_output_filename.trim()
        });
        let ext = self.output_ext.trim().trim_start_matches('.');
        let full = Path::new(dir).join(format!("{fname}.{ext}"));
        self.config.output_path = full.to_string_lossy().to_string();
    }

    fn load_replay_path(&mut self, path: String) {
        self.config.replay_path = path.clone();
        self.last_error = None;

        let Some(exe) = self.renderer_exe.clone() else {
            return;
        };

        match run_inspect_replay(
            &exe,
            &path,
            self.config.beatmap_path.as_deref(),
            &self.config.preferred_beatmap_source,
            self.config.osu_lazer_data_dir.as_deref(),
            self.config.osu_stable_dir.as_deref(),
        ) {
            Ok(summary) => {
                if let Some(ref bm) = summary.beatmap {
                    let base = format!(
                        "{} - {} [{}] ({})",
                        bm.artist, bm.title, bm.version, summary.player_name
                    );
                    self.custom_output_filename = sanitize_filename(&base);
                    self.sync_output_path();
                    self.push_log(format!(
                        "已解析回放: {} | {} - {} [{}] (来源: {})",
                        summary.mode_name, bm.artist, bm.title, bm.version, bm.source
                    ));
                } else {
                    self.push_log(format!(
                        "已解析回放 ({})，但未在 lazer/stable 找到谱面 MD5: {}",
                        summary.mode_name, summary.beatmap_md5
                    ));
                }
                self.replay_summary = Some(summary);
            }
            Err(e) => {
                self.last_error = Some(format!("解析回放失败: {e}"));
                self.push_log(format!("解析回放失败: {e}"));
            }
        }
    }

    fn enqueue_replay_paths(&mut self, paths: Vec<PathBuf>) {
        let mut added = 0_usize;
        let existing: HashSet<String> = self
            .queue_items
            .iter()
            .map(|i| i.replay_path.to_lowercase())
            .collect();
        let mut seen = existing;

        for p in paths {
            let s = p.to_string_lossy().to_string();
            if !p.exists() || !seen.insert(s.to_lowercase()) {
                continue;
            }

            let fallback_stem = p
                .file_stem()
                .map(|x| x.to_string_lossy().to_string())
                .unwrap_or_else(|| "osu_replay".to_string());

            let (display_name, mode_name, beatmap_label, output_filename, summary) =
                if let Some(ref exe) = self.renderer_exe {
                    match run_inspect_replay(
                        exe,
                        &s,
                        None,
                        &self.config.preferred_beatmap_source,
                        self.config.osu_lazer_data_dir.as_deref(),
                        self.config.osu_stable_dir.as_deref(),
                    ) {
                        Ok(rep) => {
                            if let Some(ref bm) = rep.beatmap {
                                let label = format!("{} - {} [{}]", bm.artist, bm.title, bm.version);
                                let fname = sanitize_filename(&format!(
                                    "{} - {} [{}] ({})",
                                    bm.artist, bm.title, bm.version, rep.player_name
                                ));
                                (label.clone(), rep.mode_name.clone(), label, fname, Some(rep))
                            } else {
                                let label = format!("未找到谱面 MD5: {}", rep.beatmap_md5);
                                (
                                    fallback_stem.clone(),
                                    rep.mode_name.clone(),
                                    label,
                                    sanitize_filename(&fallback_stem),
                                    Some(rep),
                                )
                            }
                        }
                        Err(e) => {
                            self.push_log(format!("队列预解析失败 ({fallback_stem}): {e}"));
                            (
                                fallback_stem.clone(),
                                "未知".to_string(),
                                "待渲染时解析".to_string(),
                                sanitize_filename(&fallback_stem),
                                None,
                            )
                        }
                    }
                } else {
                    (
                        fallback_stem.clone(),
                        "未知".to_string(),
                        "待渲染时解析".to_string(),
                        sanitize_filename(&fallback_stem),
                        None,
                    )
                };

            self.queue_items.push(QueueItem {
                replay_path: s,
                display_name,
                mode_name,
                beatmap_label,
                output_filename,
                status: QueueItemStatus::Pending,
                output_path: None,
                summary,
                progress_fraction: 0.0,
                current_fps: 0.0,
            });
            added += 1;
        }

        if added > 0 {
            self.push_log(format!("已加入 {added} 个回放到导出队列（当前共 {} 个）", self.queue_items.len()));
            if self.selected_queue_index.is_none() {
                self.selected_queue_index = Some(0);
            }
            if self.replay_summary.is_none() {
                self.replay_summary = self.queue_items.first().and_then(|i| i.summary.clone());
            }
            self.save_settings();
        }
    }

    fn handle_dropped_files(&mut self, ctx: &egui::Context) {
        let dropped = ctx.input(|i| i.raw.dropped_files.clone());
        if dropped.is_empty() {
            return;
        }
        let mut osr_paths = Vec::new();
        let mut other_paths = Vec::new();
        for file in dropped {
            if let Some(path) = file.path {
                let is_osr = !path.is_dir()
                    && path
                        .extension()
                        .and_then(|e| e.to_str())
                        .map(|e| e.eq_ignore_ascii_case("osr"))
                        .unwrap_or(false);
                if is_osr {
                    osr_paths.push(path);
                } else {
                    other_paths.push(path);
                }
            }
        }

        if osr_paths.len() > 1 || (osr_paths.len() == 1 && self.queue_mode) {
            self.queue_mode = true;
            self.enqueue_replay_paths(osr_paths);
        } else if let Some(single) = osr_paths.into_iter().next() {
            self.load_replay_path(single.to_string_lossy().to_string());
        }

        for path in other_paths {
            self.ingest_path(path);
        }
    }

    fn ingest_path(&mut self, path: PathBuf) {
        let s = path.to_string_lossy().to_string();
        if path.is_dir() {
            if path.join("skin.ini").exists() {
                self.config.skin_path = s.clone();
                self.push_log(format!("拖拽载入皮肤目录: {s}"));
            } else {
                self.custom_output_dir = s.clone();
                self.sync_output_path();
                self.push_log(format!("拖拽设置输出目录: {s}"));
            }
            return;
        }

        let ext = path
            .extension()
            .and_then(|e| e.to_str())
            .unwrap_or("")
            .to_lowercase();

        match ext.as_str() {
            "osr" => {
                if self.queue_mode {
                    self.enqueue_replay_paths(vec![path]);
                } else {
                    self.load_replay_path(s);
                }
            }
            "osk" => {
                self.config.skin_path = s.clone();
                self.push_log(format!("拖拽载入皮肤: {s}"));
            }
            "osu" | "osz" => {
                self.config.beatmap_path = Some(s.clone());
                self.push_log(format!("拖拽指定谱面: {s}"));
                if !self.config.replay_path.is_empty() {
                    let rp = self.config.replay_path.clone();
                    self.load_replay_path(rp);
                }
            }
            _ => {
                self.push_log(format!("未识别的拖拽文件类型: {s}"));
            }
        }
    }

    fn effective_target_concurrency(&self) -> u32 {
        if self.config.render_speed_mode != "turbo" {
            return 1;
        }
        if self.config.turbo_max_concurrent == 0 {
            compute_recommended_concurrency(
                &self.sys_resources,
                self.config.width,
                self.config.height,
                &self.config.turbo_backend,
            )
        } else {
            self.config.turbo_max_concurrent.clamp(1, 8)
        }
    }

    fn slot_preview_path(&self, slot_id: usize) -> PathBuf {
        std::env::temp_dir()
            .join("OsuReplayStudio")
            .join(format!("live_preview_slot_{slot_id}.jpg"))
    }

    fn start_render(&mut self) {
        if self.is_rendering {
            return;
        }
        self.sync_output_path();
        self.save_settings();
        self.last_error = None;
        self.last_completed_output = None;
        self.queue_running = false;
        self.queue_cancelled = false;
        self.resource_wait_reason = None;

        if self.config.replay_path.trim().is_empty() || !Path::new(&self.config.replay_path).exists() {
            self.last_error = Some("请先选择或拖入有效的 .osr 回放文件".to_string());
            return;
        }

        let Some(exe) = self.renderer_exe.clone() else {
            self.last_error = Some("找不到 OsuReplayRenderer.exe 渲染引擎".to_string());
            return;
        };

        let mut job_cfg = self.config.clone();
        job_cfg.encoder_threads = 0;
        job_cfg.preview_output_path = Some(self.preview_file_path.to_string_lossy().to_string());

        match spawn_render_job(&exe, &job_cfg) {
            Ok(handle) => {
                let slot_id = self.next_worker_slot;
                self.next_worker_slot += 1;
                self.active_workers.push(ActiveRenderWorker {
                    slot_id,
                    queue_index: None,
                    display_name: Path::new(&job_cfg.replay_path)
                        .file_stem()
                        .map(|s| s.to_string_lossy().to_string())
                        .unwrap_or_else(|| "single".to_string()),
                    job: handle,
                    phase: "init".to_string(),
                    frame: 0,
                    est_total_frames: 1,
                    render_fps: 0.0,
                    eta_seconds: 0.0,
                    preview_path: self.preview_file_path.clone(),
                });
                self.is_rendering = true;
                self.render_phase = "init".to_string();
                self.render_status_text = "正在启动 osu!lazer 渲染引擎...".to_string();
                self.render_frame = 0;
                self.render_est_total_frames = 1;
                self.render_fps = 0.0;
                self.render_eta_sec = 0.0;
                self.push_log(format!("开始渲染 -> {}", self.config.output_path));
            }
            Err(e) => {
                self.last_error = Some(e.clone());
                self.push_log(format!("启动渲染失败: {e}"));
            }
        }
    }

    fn start_queue_render(&mut self) {
        if self.is_rendering {
            return;
        }
        if self.queue_items.is_empty() {
            self.last_error = Some("队列为空，请先批量导入或拖入 .osr 文件".to_string());
            return;
        }
        let has_pending = self
            .queue_items
            .iter()
            .any(|i| matches!(i.status, QueueItemStatus::Pending));
        if !has_pending {
            self.last_error = Some("队列中没有待渲染项目（可点“重置失败”或重新导入）".to_string());
            return;
        }
        self.sys_monitor.force_refresh();
        self.sys_resources = self.sys_monitor.snapshot();
        self.save_settings();
        self.last_error = None;
        self.last_completed_output = None;
        self.queue_running = true;
        self.queue_cancelled = false;
        self.resource_wait_reason = None;
        self.last_spawn_instant = None;

        let target = self.effective_target_concurrency();
        self.push_log(format!(
            "开始批量队列导出（档位: {} | 自适应目标并发: {} | {}）",
            self.config.render_speed_mode,
            target,
            self.sys_resources.short_summary()
        ));
        self.pump_queue_workers();
    }

    fn pump_queue_workers(&mut self) {
        if !self.queue_running || self.queue_cancelled {
            return;
        }
        let Some(exe) = self.renderer_exe.clone() else {
            self.queue_running = false;
            self.is_rendering = !self.active_workers.is_empty();
            self.last_error = Some("找不到 OsuReplayRenderer.exe 渲染引擎".to_string());
            return;
        };

        let target = self.effective_target_concurrency();
        self.resource_wait_reason = None;

        while let Some(next_idx) = self
            .queue_items
            .iter()
            .position(|i| matches!(i.status, QueueItemStatus::Pending))
        {

            if !self.active_workers.is_empty() {
                // Stagger spawns by 1.5s so prior worker's real RAM/VRAM/CPU load registers first.
                if let Some(last) = self.last_spawn_instant {
                    if last.elapsed() < Duration::from_millis(1500) {
                        self.resource_wait_reason = Some("错峰启动中…".to_string());
                        break;
                    }
                }
                self.sys_resources = self.sys_monitor.snapshot();
                if let Err(reason) = can_spawn_another_worker(
                    &self.sys_resources,
                    self.active_workers.len(),
                    target,
                    self.config.width,
                    self.config.height,
                    &self.config.turbo_backend,
                ) {
                    if self.active_workers.len() < target as usize {
                        self.resource_wait_reason = Some(reason);
                    }
                    break;
                }
            }

            let mut used_paths: HashSet<String> = self
                .queue_items
                .iter()
                .filter_map(|i| i.output_path.as_ref().map(|p| p.to_lowercase()))
                .collect();

            let item_stem = self.queue_items[next_idx].output_filename.clone();
            let out_path = resolve_unique_output_path(
                &self.custom_output_dir,
                &item_stem,
                &self.output_ext,
                &mut used_paths,
            );
            let out_str = out_path.to_string_lossy().to_string();

            let slot_id = self.next_worker_slot;
            self.next_worker_slot += 1;
            let preview_path = self.slot_preview_path(slot_id);

            let mut job_cfg = self.config.clone();
            job_cfg.replay_path = self.queue_items[next_idx].replay_path.clone();
            job_cfg.beatmap_path = None; // Auto-resolve per replay from lazer / stable
            job_cfg.output_path = out_str.clone();
            job_cfg.preview_output_path = Some(preview_path.to_string_lossy().to_string());
            if target > 1 && job_cfg.turbo_backend.eq_ignore_ascii_case("cpu_multi") {
                job_cfg.encoder_threads = (self.sys_resources.cpu_logical_cores / target).max(2);
            } else {
                job_cfg.encoder_threads = 0;
            }

            let total = self.queue_items.len();
            let disp = self.queue_items[next_idx].display_name.clone();
            self.queue_items[next_idx].status = QueueItemStatus::Rendering;
            self.queue_items[next_idx].output_path = Some(out_str.clone());
            self.queue_items[next_idx].progress_fraction = 0.0;
            self.queue_items[next_idx].current_fps = 0.0;

            match spawn_render_job(&exe, &job_cfg) {
                Ok(handle) => {
                    self.active_workers.push(ActiveRenderWorker {
                        slot_id,
                        queue_index: Some(next_idx),
                        display_name: disp.clone(),
                        job: handle,
                        phase: "init".to_string(),
                        frame: 0,
                        est_total_frames: 1,
                        render_fps: 0.0,
                        eta_seconds: 0.0,
                        preview_path,
                    });
                    self.last_spawn_instant = Some(Instant::now());
                    self.is_rendering = true;
                    self.render_phase = "init".to_string();
                    self.push_log(format!(
                        "[并发 {}/{target} | 队列 #{}/{total}] 开始渲染: {disp} -> {out_str}",
                        self.active_workers.len(),
                        next_idx + 1,
                    ));
                }
                Err(e) => {
                    self.queue_items[next_idx].status = QueueItemStatus::Failed(e.clone());
                    self.push_log(format!("[队列] 启动失败 ({disp}): {e}"));
                    continue;
                }
            }
        }

        if self.active_workers.is_empty() {
            let has_pending = self
                .queue_items
                .iter()
                .any(|i| matches!(i.status, QueueItemStatus::Pending));
            if !has_pending {
                let completed = self
                    .queue_items
                    .iter()
                    .filter(|i| matches!(i.status, QueueItemStatus::Completed))
                    .count();
                let failed = self
                    .queue_items
                    .iter()
                    .filter(|i| matches!(i.status, QueueItemStatus::Failed(_)))
                    .count();
                self.queue_running = false;
                self.is_rendering = false;
                self.resource_wait_reason = None;
                self.render_phase = if failed > 0 && completed == 0 {
                    "error".to_string()
                } else {
                    "completed".to_string()
                };
                self.render_status_text = format!("队列导出完成！成功 {completed} 个，失败 {failed} 个");
                self.push_log(self.render_status_text.clone());
            }
        }
    }

    fn poll_render_events(&mut self, ctx: &egui::Context) {
        let refresh_interval = if self.queue_running {
            Duration::from_millis(1500)
        } else {
            Duration::from_millis(4000)
        };
        self.sys_monitor.request_refresh_if_due(refresh_interval);
        self.sys_resources = self.sys_monitor.snapshot();

        let mut finished_slots: Vec<usize> = Vec::new();
        let mut preview_to_load: Option<PathBuf> = None;

        for w_idx in 0..self.active_workers.len() {
            let mut events = Vec::new();
            while let Ok(ev) = self.active_workers[w_idx].job.rx.try_recv() {
                events.push(ev);
            }

            let slot_id = self.active_workers[w_idx].slot_id;
            let q_idx = self.active_workers[w_idx].queue_index;
            let w_name = self.active_workers[w_idx].display_name.clone();
            let w_preview = self.active_workers[w_idx].preview_path.clone();

            for ev in events {
                match ev {
                    RendererEvent::Status { phase, message } => {
                        self.active_workers[w_idx].phase = phase.clone();
                        if !self.queue_running {
                            self.render_phase = phase;
                            self.render_status_text = message.clone();
                        }
                        if self.active_workers.len() > 1 {
                            self.push_log(format!("[#{slot_id}] {message}"));
                        } else {
                            self.push_log(message);
                        }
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
                        let est = estimated_total_frames.max(1);
                        self.active_workers[w_idx].phase = phase.clone();
                        self.active_workers[w_idx].frame = frame;
                        self.active_workers[w_idx].est_total_frames = est;
                        self.active_workers[w_idx].render_fps = render_fps;
                        self.active_workers[w_idx].eta_seconds = eta_seconds;

                        if let Some(qi) = q_idx {
                            if let Some(item) = self.queue_items.get_mut(qi) {
                                item.progress_fraction = (frame as f32 / est as f32).clamp(0.0, 0.99);
                                item.current_fps = render_fps;
                            }
                        }

                        if !self.queue_running {
                            self.render_phase = phase;
                            self.render_frame = frame;
                            self.render_est_total_frames = est;
                            self.render_video_time_ms = video_time_ms;
                            self.render_fps = render_fps;
                            self.render_eta_sec = eta_seconds;
                            self.render_status_text = format!(
                                "帧 {} / ~{} | 速度 {:.1} fps | 预计剩余 {:.0}s",
                                frame, est, render_fps, eta_seconds
                            );
                        }

                        if preview_path.is_some() {
                            let is_preferred = self.selected_queue_index == q_idx || w_idx == 0;
                            if is_preferred || preview_to_load.is_none() {
                                preview_to_load = Some(w_preview.clone());
                            }
                        }
                    }
                    RendererEvent::Completed {
                        output_path,
                        total_frames,
                        duration_seconds,
                        captured_samples,
                    } => {
                        self.last_completed_output = Some(output_path.clone());
                        if let Some(qi) = q_idx {
                            if let Some(item) = self.queue_items.get_mut(qi) {
                                item.status = QueueItemStatus::Completed;
                                item.output_path = Some(output_path.clone());
                                item.progress_fraction = 1.0;
                                item.current_fps = 0.0;
                            }
                        }
                        if !self.queue_running {
                            self.render_phase = "completed".to_string();
                            self.render_frame = total_frames;
                            self.render_est_total_frames = total_frames.max(1);
                            self.render_status_text = format!(
                                "渲染完成！共 {total_frames} 帧 ({duration_seconds:.2}s)，捕获 {captured_samples} 个音效事件"
                            );
                        }
                        self.push_log(format!(
                            "渲染成功 ({w_name}): {output_path} ({total_frames}帧, {captured_samples}音效)"
                        ));
                        finished_slots.push(slot_id);
                    }
                    RendererEvent::Error { message } => {
                        self.last_error = Some(message.clone());
                        if let Some(qi) = q_idx {
                            if let Some(item) = self.queue_items.get_mut(qi) {
                                item.current_fps = 0.0;
                                if self.queue_cancelled {
                                    item.status = QueueItemStatus::Pending;
                                    item.progress_fraction = 0.0;
                                } else {
                                    item.status = QueueItemStatus::Failed(message.clone());
                                }
                            }
                        }
                        if !self.queue_running {
                            self.render_phase = "error".to_string();
                            self.render_status_text = format!("渲染失败: {message}");
                        }
                        self.push_log(format!("错误 ({w_name}): {message}"));
                        finished_slots.push(slot_id);
                    }
                    RendererEvent::LogLine(line) => {
                        self.push_log(line);
                    }
                }
            }
        }

        if let Some(p) = preview_to_load {
            self.try_reload_preview(ctx, &p);
        }

        if !finished_slots.is_empty() {
            for slot_id in finished_slots {
                if let Some(pos) = self.active_workers.iter().position(|w| w.slot_id == slot_id) {
                    let removed = self.active_workers.remove(pos);
                    if removed.queue_index.is_some() {
                        let _ = std::fs::remove_file(&removed.preview_path);
                    }
                }
            }
            if self.queue_running {
                if self.queue_cancelled && self.active_workers.is_empty() {
                    self.queue_running = false;
                    self.is_rendering = false;
                    self.resource_wait_reason = None;
                    self.render_phase = "error".to_string();
                    self.render_status_text = "队列已取消".to_string();
                } else if !self.queue_cancelled {
                    self.pump_queue_workers();
                }
            } else if self.active_workers.is_empty() {
                self.is_rendering = false;
            }
        } else if self.queue_running && !self.queue_cancelled {
            // Re-check adaptive admission gate when waiting for RAM/VRAM/CPU/GPU headroom
            let has_pending = self
                .queue_items
                .iter()
                .any(|i| matches!(i.status, QueueItemStatus::Pending));
            if has_pending && self.active_workers.len() < self.effective_target_concurrency() as usize {
                self.pump_queue_workers();
            }
        }

        // Update aggregate progress bar during queue runs
        if self.queue_running && !self.active_workers.is_empty() {
            let total = self.queue_items.len().max(1);
            let done = self
                .queue_items
                .iter()
                .filter(|i| matches!(i.status, QueueItemStatus::Completed | QueueItemStatus::Failed(_)))
                .count();
            let active_sum_frac: f32 = self
                .active_workers
                .iter()
                .map(|w| (w.frame as f32 / w.est_total_frames.max(1) as f32).clamp(0.0, 0.99))
                .sum();
            let combined_fps: f64 = self.active_workers.iter().map(|w| w.render_fps).sum();
            let agg_frac = ((done as f32 + active_sum_frac) / total as f32).clamp(0.0, 0.99);
            self.render_frame = (agg_frac * 1000.0).round() as u32;
            self.render_est_total_frames = 1000;
            self.render_fps = combined_fps;
            let wait_suffix = self
                .resource_wait_reason
                .as_deref()
                .map(|r| format!(" | {r}"))
                .unwrap_or_default();
            self.render_phase = self
                .active_workers
                .first()
                .map(|w| w.phase.clone())
                .unwrap_or_else(|| "playing".to_string());
            self.render_status_text = format!(
                "[并发 {} | 完成 {done}/{total}] 合计 {:.1} fps | {}{wait_suffix}",
                self.active_workers.len(),
                combined_fps,
                self.sys_resources.short_summary(),
            );
        }

        if self.is_rendering {
            ctx.request_repaint_after(std::time::Duration::from_millis(80));
        }
    }

    fn try_reload_preview(&mut self, ctx: &egui::Context, path: &Path) {
        let Ok(meta) = std::fs::metadata(path) else {
            return;
        };
        let Ok(mtime) = meta.modified() else {
            return;
        };
        if self.last_preview_mtime == Some(mtime) {
            return;
        }
        if let Ok(bytes) = std::fs::read(path) {
            if let Ok(dyn_img) = image::load_from_memory(&bytes) {
                let rgba = dyn_img.to_rgba8();
                let size = [rgba.width() as usize, rgba.height() as usize];
                let color_img = ColorImage::from_rgba_unmultiplied(size, rgba.as_raw());
                self.preview_texture = Some(ctx.load_texture(
                    "live_render_preview",
                    color_img,
                    TextureOptions::LINEAR,
                ));
                self.last_preview_mtime = Some(mtime);
            }
        }
    }
}

impl eframe::App for OsuReplayStudioApp {
    fn on_exit(&mut self, _gl: Option<&eframe::glow::Context>) {
        self.save_settings_inner(true);
    }

    fn update(&mut self, ctx: &egui::Context, _frame: &mut eframe::Frame) {
        self.handle_dropped_files(ctx);
        self.poll_render_events(ctx);
        self.maybe_autosave_settings();

        // Top Header Bar
        egui::TopBottomPanel::top("header_bar")
            .frame(
                egui::Frame::none()
                    .fill(theme::BG_PANEL)
                    .inner_margin(egui::Margin::symmetric(16.0, 7.0))
                    .stroke(egui::Stroke::new(1.0_f32, theme::BORDER_SUBTLE)),
            )
            .show(ctx, |ui| {
                ui.horizontal(|ui| {
                    let active_mode = self.replay_summary.as_ref().map(|r| r.mode).unwrap_or(3);
                    widgets::draw_mode_icon(ui, active_mode, 30.0, true);
                    ui.vertical(|ui| {
                        ui.label(
                            RichText::new("osu!lazer Replay Video Studio")
                                .size(17.0)
                                .strong()
                                .color(theme::TEXT_PRIMARY),
                        );
                        ui.label(
                            RichText::new("直接调用 osu!lazer 渲染核 · 4模式全支持 · 皮肤/Key音/背景暗度/带皮肤结算画面")
                                .size(11.5)
                                .color(theme::TEXT_MUTED),
                        );
                    });

                    ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                        for m in (0..4).rev() {
                            let is_active = self.replay_summary.as_ref().map(|r| r.mode == m).unwrap_or(false);
                            widgets::draw_mode_icon(ui, m, 22.0, is_active);
                        }
                        ui.label(RichText::new("支持模式:").size(11.5).color(theme::TEXT_MUTED));
                    });
                });
            });

        // Bottom Render Action & Progress Bar
        egui::TopBottomPanel::bottom("footer_render_bar")
            .frame(
                egui::Frame::none()
                    .fill(theme::BG_PANEL)
                    .inner_margin(egui::Margin::symmetric(16.0, 8.0))
                    .stroke(egui::Stroke::new(1.0_f32, theme::BORDER_SUBTLE)),
            )
            .show(ctx, |ui| {
                ui.horizontal(|ui| {
                    if !self.is_rendering {
                        let pending_count = self
                            .queue_items
                            .iter()
                            .filter(|i| matches!(i.status, QueueItemStatus::Pending))
                            .count();
                        let btn_label = if self.queue_mode {
                            format!("▶  开始队列导出 ({pending_count}个)")
                        } else {
                            "▶  开始导出视频".to_string()
                        };
                        let start_btn = egui::Button::new(
                            RichText::new(btn_label).size(15.0).strong().color(Color32::WHITE),
                        )
                        .fill(theme::ACCENT_PINK)
                        .rounding(egui::Rounding::same(10.0))
                        .min_size(egui::vec2(190.0, 36.0));
                        if ui.add(start_btn).clicked() {
                            if self.queue_mode {
                                self.start_queue_render();
                            } else {
                                self.start_render();
                            }
                        }
                    } else {
                        let stop_btn = egui::Button::new(
                            RichText::new("■  取消渲染").size(14.0).strong().color(Color32::WHITE),
                        )
                        .fill(theme::ACCENT_RED)
                        .rounding(egui::Rounding::same(10.0))
                        .min_size(egui::vec2(130.0, 36.0));
                        if ui.add(stop_btn).clicked() {
                            self.queue_cancelled = true;
                            for worker in &self.active_workers {
                                worker.job.cancel();
                            }
                        }
                    }

                    if let Some(ref out_path) = self.last_completed_output {
                        if ui.button("📂 打开输出目录").clicked() {
                            if let Some(parent) = Path::new(out_path).parent() {
                                let _ = std::process::Command::new("explorer").arg(parent).spawn();
                            }
                        }
                        if ui.button("🎬 播放视频").clicked() {
                            let _ = std::process::Command::new("cmd")
                                .args(["/C", "start", "", out_path])
                                .spawn();
                        }
                    }

                    ui.add_space(8.0);
                    let frac = if self.render_phase == "completed" {
                        1.0
                    } else if self.is_rendering {
                        (self.render_frame as f32 / self.render_est_total_frames.max(1) as f32).clamp(0.0, 0.99)
                    } else {
                        0.0
                    };
                    let bar_color = match self.render_phase.as_str() {
                        "completed" => theme::ACCENT_GREEN,
                        "error" => theme::ACCENT_RED,
                        "showingresults" | "results" => theme::ACCENT_VIOLET,
                        "audio_mix" | "muxing" => theme::ACCENT_AMBER,
                        _ => theme::ACCENT_CYAN,
                    };
                    widgets::draw_vector_progress_bar(ui, frac, &self.render_status_text, bar_color);
                });

                if let Some(ref err) = self.last_error {
                    ui.add_space(4.0);
                    ui.label(RichText::new(format!("⚠ {err}")).color(theme::ACCENT_RED).size(12.0));
                }
            });

        // Main Workspace Columns
        egui::CentralPanel::default()
            .frame(
                egui::Frame::none()
                    .fill(theme::BG_DEEP)
                    .inner_margin(egui::Margin::same(12.0)),
            )
            .show(ctx, |ui| {
                ui.spacing_mut().item_spacing.x = 12.0;
                ui.columns(2, |cols| {
                    // LEFT COLUMN: Replay / Skin / Beatmap / Output Path
                    let left_w = cols[0].available_width();
                    egui::ScrollArea::vertical()
                        .id_salt("left_col_scroll")
                        .auto_shrink([false, false])
                        .show(&mut cols[0], |ui| {
                            egui::Frame::none()
                                .inner_margin(egui::Margin {
                                    left: 0.0,
                                    right: 6.0,
                                    top: 0.0,
                                    bottom: 0.0,
                                })
                                .show(ui, |ui| {
                                    ui.set_max_width((left_w - 6.0).max(200.0));
                                    self.render_files_and_beatmap_card(ui);
                                    ui.add_space(8.0);
                                    self.render_skin_card(ui);
                                    ui.add_space(8.0);
                                    self.render_output_and_video_card(ui);
                                });
                        });

                    // RIGHT COLUMN: Gameplay & Background / Audio & Keysound / Results / Live Preview
                    let right_w = cols[1].available_width();
                    egui::ScrollArea::vertical()
                        .id_salt("right_col_scroll")
                        .auto_shrink([false, false])
                        .show(&mut cols[1], |ui| {
                            egui::Frame::none()
                                .inner_margin(egui::Margin {
                                    left: 0.0,
                                    right: 6.0,
                                    top: 0.0,
                                    bottom: 0.0,
                                })
                                .show(ui, |ui| {
                                    ui.set_max_width((right_w - 6.0).max(200.0));
                                    self.render_gameplay_and_bg_card(ui);
                                    ui.add_space(8.0);
                                    self.render_audio_keysound_card(ui);
                                    ui.add_space(8.0);
                                    self.render_results_and_preview_card(ui);
                                });
                        });
                });
            });

        // Vector Drag-and-Drop Overlay
        let hovered_count = ctx.input(|i| i.raw.hovered_files.len());
        if hovered_count > 0 {
            widgets::draw_drag_drop_overlay(ctx, hovered_count);
        }
    }
}

impl OsuReplayStudioApp {
    fn render_files_and_beatmap_card(&mut self, ui: &mut egui::Ui) {
        widgets::vector_card(ui, "1. 回放与谱面信息 (支持多选拖拽 .osr 队列)", theme::ACCENT_PINK, |ui| {
            // Mode toggle bar: Single vs Batch Queue
            ui.horizontal_wrapped(|ui| {
                if ui.selectable_label(!self.queue_mode, "单文件").clicked() {
                    self.queue_mode = false;
                }
                let q_lbl = format!("批量队列 ({})", self.queue_items.len());
                if ui.selectable_label(self.queue_mode, q_lbl).clicked() {
                    self.queue_mode = true;
                }
                if ui.button("+ 批量导入 .osr").clicked() {
                    if let Some(files) = rfd::FileDialog::new()
                        .add_filter("osu! Replay", &["osr"])
                        .pick_files()
                    {
                        self.queue_mode = true;
                        self.enqueue_replay_paths(files);
                    }
                }
                if !self.queue_mode
                    && !self.config.replay_path.trim().is_empty()
                    && Path::new(&self.config.replay_path).exists()
                    && ui.button("+ 加入队列").clicked()
                {
                    let p = PathBuf::from(&self.config.replay_path);
                    self.enqueue_replay_paths(vec![p]);
                }
            });

            if self.queue_mode {
                ui.horizontal_wrapped(|ui| {
                    let can_edit = !self.is_rendering;
                    if ui.add_enabled(can_edit, egui::Button::new("重置失败")).clicked() {
                        for item in &mut self.queue_items {
                            if matches!(item.status, QueueItemStatus::Failed(_)) {
                                item.status = QueueItemStatus::Pending;
                            }
                        }
                    }
                    if ui.add_enabled(can_edit, egui::Button::new("清空已完成")).clicked() {
                        self.queue_items
                            .retain(|i| !matches!(i.status, QueueItemStatus::Completed));
                        self.selected_queue_index = None;
                        self.save_settings();
                    }
                    if ui.add_enabled(can_edit, egui::Button::new("清空队列")).clicked() {
                        self.queue_items.clear();
                        self.selected_queue_index = None;
                        self.save_settings();
                    }
                    let target_conc = self.effective_target_concurrency();
                    let status_note = if self.config.render_speed_mode == "turbo" {
                        format!(
                            "自适应并发: {target_conc} · {}",
                            self.sys_resources.short_summary()
                        )
                    } else {
                        "顺序导出 (1) · 共享下方参数".to_string()
                    };
                    ui.label(
                        RichText::new(status_note)
                            .size(11.0)
                            .color(theme::TEXT_MUTED),
                    )
                    .on_hover_text(self.sys_resources.tooltip_text());
                });

                egui::Frame::none()
                    .fill(theme::BG_PANEL)
                    .rounding(egui::Rounding::same(8.0))
                    .inner_margin(egui::Margin::same(6.0))
                    .show(ui, |ui| {
                        let box_w = ui.available_width();
                        ui.set_min_width(box_w);
                        if self.queue_items.is_empty() {
                            ui.label(
                                RichText::new("队列为空 — 点击「+ 批量导入 .osr」或一次拖入多个 .osr 文件")
                                    .size(11.5)
                                    .color(theme::TEXT_MUTED),
                            );
                        } else {
                            let mut move_op: Option<(usize, isize)> = None;
                            let mut remove_idx: Option<usize> = None;
                            let can_edit = !self.is_rendering;
                            let len = self.queue_items.len();

                            egui::ScrollArea::vertical()
                                .id_salt("queue_items_scroll")
                                .max_height(132.0)
                                .show(ui, |ui| {
                                    for idx in 0..len {
                                        let item = &self.queue_items[idx];
                                        let (icon, color) = match &item.status {
                                            QueueItemStatus::Pending => ("⏳", theme::TEXT_MUTED),
                                            QueueItemStatus::Rendering => ("▶", theme::ACCENT_CYAN),
                                            QueueItemStatus::Completed => ("✅", theme::ACCENT_GREEN),
                                            QueueItemStatus::Failed(_) => ("❌", theme::ACCENT_RED),
                                        };
                                        let selected = self.selected_queue_index == Some(idx);
                                        let row_lbl = match &item.status {
                                            QueueItemStatus::Rendering if item.current_fps > 0.1 => {
                                                format!(
                                                    "{icon} [{:.0}% · {:.0}fps] {}",
                                                    item.progress_fraction * 100.0,
                                                    item.current_fps,
                                                    item.display_name
                                                )
                                            }
                                            _ => format!("{icon} [{}] {}", item.mode_name, item.display_name),
                                        };
                                        ui.horizontal(|ui| {
                                            ui.with_layout(
                                                egui::Layout::right_to_left(egui::Align::Center),
                                                |ui| {
                                                    if ui
                                                        .add_enabled(can_edit, egui::Button::new("×").small())
                                                        .clicked()
                                                    {
                                                        remove_idx = Some(idx);
                                                    }
                                                    if ui
                                                        .add_enabled(
                                                            can_edit && idx + 1 < len,
                                                            egui::Button::new("↓").small(),
                                                        )
                                                        .clicked()
                                                    {
                                                        move_op = Some((idx, 1));
                                                    }
                                                    if ui
                                                        .add_enabled(
                                                            can_edit && idx > 0,
                                                            egui::Button::new("↑").small(),
                                                        )
                                                        .clicked()
                                                    {
                                                        move_op = Some((idx, -1));
                                                    }
                                                    let avail = (ui.available_width() - 6.0).max(80.0);
                                                    ui.with_layout(
                                                        egui::Layout::left_to_right(egui::Align::Center),
                                                        |ui| {
                                                            ui.set_max_width(avail);
                                                            let display_lbl = if row_lbl.chars().count() > 46 {
                                                                let s: String = row_lbl.chars().take(45).collect();
                                                                format!("{s}…")
                                                            } else {
                                                                row_lbl
                                                            };
                                                            let resp = ui.add_sized(
                                                                [avail, 20.0],
                                                                egui::SelectableLabel::new(
                                                                    selected,
                                                                    RichText::new(display_lbl)
                                                                        .size(11.5)
                                                                        .color(color),
                                                                ),
                                                            );
                                                            if let QueueItemStatus::Failed(ref err) = item.status {
                                                                resp.clone().on_hover_text(format!("{}\n错误: {err}", item.beatmap_label));
                                                            } else {
                                                                resp.clone().on_hover_text(&item.beatmap_label);
                                                            }
                                                            if resp.clicked() {
                                                                self.selected_queue_index = Some(idx);
                                                                if let Some(ref s) = item.summary {
                                                                    self.replay_summary = Some(s.clone());
                                                                }
                                                            }
                                                        },
                                                    );
                                                },
                                            );
                                        });
                                    }
                                });

                            if let Some((idx, delta)) = move_op {
                                let new_idx = (idx as isize + delta) as usize;
                                self.queue_items.swap(idx, new_idx);
                                if self.selected_queue_index == Some(idx) {
                                    self.selected_queue_index = Some(new_idx);
                                }
                                self.save_settings();
                            }
                            if let Some(idx) = remove_idx {
                                self.queue_items.remove(idx);
                                if self.queue_items.is_empty() {
                                    self.selected_queue_index = None;
                                } else if self.selected_queue_index.map(|s| s >= self.queue_items.len()).unwrap_or(false) {
                                    self.selected_queue_index = Some(self.queue_items.len() - 1);
                                }
                                self.save_settings();
                            }
                        }
                    });
                return;
            }

            ui.horizontal(|ui| {
                ui.label("回放 (.osr):");
                let (changed, pick_clicked) = ui
                    .with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                        let pick_clicked = ui.button("选择文件").clicked();
                        let remaining = (ui.available_width() - 4.0).max(80.0);
                        let changed = ui
                            .with_layout(egui::Layout::left_to_right(egui::Align::Center), |ui| {
                                ui.add(
                                    egui::TextEdit::singleline(&mut self.config.replay_path)
                                        .desired_width(remaining),
                                )
                                .lost_focus()
                            })
                            .inner;
                        (changed, pick_clicked)
                    })
                    .inner;
                if pick_clicked {
                    if let Some(p) = rfd::FileDialog::new()
                        .add_filter("osu! Replay", &["osr"])
                        .pick_file()
                    {
                        self.load_replay_path(p.to_string_lossy().to_string());
                    }
                }
                if changed && Path::new(&self.config.replay_path).exists() {
                    let p = self.config.replay_path.clone();
                    self.load_replay_path(p);
                }
            });

            ui.horizontal(|ui| {
                ui.label("谱面来源:");
                let prev = self.config.preferred_beatmap_source.clone();
                egui::ComboBox::from_id_salt("bm_source_combo")
                    .selected_text(match self.config.preferred_beatmap_source.as_str() {
                        "lazer" => "优先 osu!lazer (client.realm)",
                        "stable" => "优先 osu!stable (osu!.db)",
                        _ => "自动 (lazer + stable)",
                    })
                    .show_ui(ui, |ui| {
                        ui.selectable_value(&mut self.config.preferred_beatmap_source, "auto".into(), "自动 (lazer + stable)");
                        ui.selectable_value(&mut self.config.preferred_beatmap_source, "lazer".into(), "优先 osu!lazer (client.realm)");
                        ui.selectable_value(&mut self.config.preferred_beatmap_source, "stable".into(), "优先 osu!stable (osu!.db)");
                    });
                if prev != self.config.preferred_beatmap_source && !self.config.replay_path.is_empty() {
                    let rp = self.config.replay_path.clone();
                    self.load_replay_path(rp);
                }

                if ui.button("手动选谱 (.osu/.osz)").clicked() {
                    if let Some(p) = rfd::FileDialog::new()
                        .add_filter("osu! Beatmap", &["osu", "osz"])
                        .pick_file()
                    {
                        self.config.beatmap_path = Some(p.to_string_lossy().to_string());
                        if !self.config.replay_path.is_empty() {
                            let rp = self.config.replay_path.clone();
                            self.load_replay_path(rp);
                        }
                    }
                }
                if self.config.beatmap_path.is_some() && ui.button("清除").clicked() {
                    self.config.beatmap_path = None;
                    if !self.config.replay_path.is_empty() {
                        let rp = self.config.replay_path.clone();
                        self.load_replay_path(rp);
                    }
                }
            });

            // Database detection badges
            ui.horizontal_wrapped(|ui| {
                let lazer_ok = self.detected_paths.osu_lazer_data_dir.is_some();
                let stable_ok = self.detected_paths.osu_stable_dir.is_some();
                ui.label(
                    RichText::new(if lazer_ok {
                        format!("● lazer: {}", self.detected_paths.osu_lazer_data_dir.as_deref().unwrap_or(""))
                    } else {
                        "○ lazer: 未检测到".to_string()
                    })
                    .size(11.0)
                    .color(if lazer_ok { theme::ACCENT_GREEN } else { theme::TEXT_MUTED }),
                );
                ui.label(
                    RichText::new(if stable_ok {
                        format!("● stable: {}", self.detected_paths.osu_stable_dir.as_deref().unwrap_or(""))
                    } else {
                        "○ stable: 未检测到".to_string()
                    })
                    .size(11.0)
                    .color(if stable_ok { theme::ACCENT_CYAN } else { theme::TEXT_MUTED }),
                );
            });

            // Parsed Replay + Beatmap Details Box
            if let Some(ref rep) = self.replay_summary {
                ui.add_space(4.0);
                egui::Frame::none()
                    .fill(theme::BG_PANEL)
                    .rounding(egui::Rounding::same(8.0))
                    .inner_margin(egui::Margin::same(8.0))
                    .show(ui, |ui| {
                        let box_w = ui.available_width();
                        ui.set_min_width(box_w);
                        ui.horizontal(|ui| {
                            widgets::draw_mode_icon(ui, rep.mode, 24.0, true);
                            ui.vertical(|ui| {
                                if let Some(ref bm) = rep.beatmap {
                                    ui.add(
                                        egui::Label::new(
                                            RichText::new(format!("{} - {} [{}]", bm.artist, bm.title, bm.version))
                                                .strong()
                                                .color(theme::TEXT_PRIMARY),
                                        )
                                        .wrap(),
                                    );
                                    ui.add(
                                        egui::Label::new(
                                            RichText::new(format!(
                                                "谱师: {} | ★{:.2} | BPM {:.0} | CS {:.1} OD {:.1} HP {:.1} | 时长 {} | 来源: [{}]{}{}",
                                                bm.creator,
                                                bm.star_rating,
                                                bm.bpm,
                                                bm.cs,
                                                bm.od,
                                                bm.hp,
                                                format_duration_ms(bm.length_ms),
                                                bm.source,
                                                if bm.has_video { " | 含视频" } else { "" },
                                                if bm.has_storyboard { " | 含SB" } else { "" },
                                            ))
                                            .size(11.5)
                                            .color(theme::TEXT_MUTED),
                                        )
                                        .wrap(),
                                    );
                                } else {
                                    ui.add(
                                        egui::Label::new(
                                            RichText::new(format!("未匹配到谱面 MD5: {}", rep.beatmap_md5))
                                                .color(theme::ACCENT_AMBER),
                                        )
                                        .wrap(),
                                    );
                                }

                                let mods_str = if rep.mods.is_empty() {
                                    "NM".to_string()
                                } else {
                                    rep.mods.join("+")
                                };
                                ui.add(
                                    egui::Label::new(
                                        RichText::new(format!(
                                            "玩家: {} | 模式: {} | Mod: {} | 评级: {} | 分数: {} | Acc: {:.2}% | Combo: {}x",
                                            rep.player_name,
                                            rep.mode_name,
                                            mods_str,
                                            rep.grade,
                                            rep.total_score,
                                            rep.accuracy,
                                            rep.max_combo
                                        ))
                                        .size(11.5)
                                        .color(theme::ACCENT_CYAN),
                                    )
                                    .wrap(),
                                );
                            });
                        });
                    });
            }
        });
    }

    fn render_skin_card(&mut self, ui: &mut egui::Ui) {
        widgets::vector_card(ui, "2. 皮肤选择 (.osk / 皮肤文件夹 / lazer & stable 皮肤库)", theme::ACCENT_VIOLET, |ui| {
            ui.horizontal(|ui| {
                ui.label("当前皮肤:");
                let (pick_dir, pick_osk) = ui
                    .with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                        let pick_dir = ui.button("选目录").clicked();
                        let pick_osk = ui.button("选 .osk").clicked();
                        let remaining = (ui.available_width() - 4.0).max(80.0);
                        ui.with_layout(egui::Layout::left_to_right(egui::Align::Center), |ui| {
                            ui.add(
                                egui::TextEdit::singleline(&mut self.config.skin_path)
                                    .desired_width(remaining),
                            );
                        });
                        (pick_dir, pick_osk)
                    })
                    .inner;
                if pick_osk {
                    if let Some(p) = rfd::FileDialog::new()
                        .add_filter("osu! Skin", &["osk"])
                        .pick_file()
                    {
                        self.config.skin_path = p.to_string_lossy().to_string();
                    }
                }
                if pick_dir {
                    if let Some(p) = rfd::FileDialog::new().pick_folder() {
                        self.config.skin_path = p.to_string_lossy().to_string();
                    }
                }
            });

            if !self.available_skins.is_empty() {
                ui.horizontal(|ui| {
                    ui.label("快速切换:");
                    ui.add(
                        egui::TextEdit::singleline(&mut self.skin_filter)
                            .hint_text("筛选皮肤名称...")
                            .desired_width(110.0),
                    );
                    let filter_lc = self.skin_filter.to_lowercase();
                    let selected_skin_label = if self.config.skin_path.eq_ignore_ascii_case("default")
                        || self.config.skin_path.trim().is_empty()
                    {
                        "[默认] osu!lazer 默认皮肤".to_string()
                    } else if let Some(found) = self
                        .available_skins
                        .iter()
                        .find(|s| s.path_or_id == self.config.skin_path)
                    {
                        format!("[{}] {}", found.source, found.name)
                    } else {
                        Path::new(&self.config.skin_path)
                            .file_name()
                            .map(|s| s.to_string_lossy().to_string())
                            .unwrap_or_else(|| self.config.skin_path.clone())
                    };
                    egui::ComboBox::from_id_salt("skin_picker_combo")
                        .width((ui.available_width() - 4.0).max(120.0))
                        .truncate()
                        .selected_text(selected_skin_label)
                        .show_ui(ui, |ui| {
                            ui.selectable_value(&mut self.config.skin_path, "default".to_string(), "[默认] osu!lazer 默认皮肤");
                            for sk in &self.available_skins {
                                if !filter_lc.is_empty() && !sk.name.to_lowercase().contains(&filter_lc) {
                                    continue;
                                }
                                let lbl = format!("[{}] {}", sk.source, sk.name);
                                ui.selectable_value(&mut self.config.skin_path, sk.path_or_id.clone(), lbl);
                            }
                        });
                });
            }

            ui.horizontal(|ui| {
                ui.checkbox(&mut self.config.use_beatmap_skins, "允许谱面自带皮肤");
                ui.checkbox(&mut self.config.use_beatmap_colours, "使用谱面连击色");
            });
        });
    }

    fn render_output_and_video_card(&mut self, ui: &mut egui::Ui) {
        widgets::vector_card(ui, "3. 输出文件、路径与视频编码", theme::ACCENT_CYAN, |ui| {
            let mut dir_changed = false;
            ui.horizontal(|ui| {
                ui.label("输出目录:");
                let (changed, browse_clicked) = ui
                    .with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                        let browse_clicked = ui.button("浏览目录").clicked();
                        let remaining = (ui.available_width() - 4.0).max(80.0);
                        let changed = ui
                            .with_layout(egui::Layout::left_to_right(egui::Align::Center), |ui| {
                                ui.add(
                                    egui::TextEdit::singleline(&mut self.custom_output_dir)
                                        .desired_width(remaining),
                                )
                                .changed()
                            })
                            .inner;
                        (changed, browse_clicked)
                    })
                    .inner;
                dir_changed |= changed;
                if browse_clicked {
                    if let Some(p) = rfd::FileDialog::new().pick_folder() {
                        self.custom_output_dir = p.to_string_lossy().to_string();
                        dir_changed = true;
                    }
                }
            });

            ui.horizontal(|ui| {
                ui.label("文件名称:");
                let (name_changed, ext_changed, save_as_clicked) = ui
                    .with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                        let save_as_clicked = ui.button("另存为...").clicked();
                        let prev_ext = self.output_ext.clone();
                        egui::ComboBox::from_id_salt("ext_combo")
                            .width(66.0)
                            .selected_text(format!(".{}", self.output_ext))
                            .show_ui(ui, |ui| {
                                ui.selectable_value(&mut self.output_ext, "mp4".into(), ".mp4");
                                ui.selectable_value(&mut self.output_ext, "mkv".into(), ".mkv");
                                ui.selectable_value(&mut self.output_ext, "webm".into(), ".webm");
                            });
                        let ext_changed = prev_ext != self.output_ext;
                        let remaining = (ui.available_width() - 4.0).max(80.0);
                        let name_changed = ui
                            .with_layout(egui::Layout::left_to_right(egui::Align::Center), |ui| {
                                ui.add(
                                    egui::TextEdit::singleline(&mut self.custom_output_filename)
                                        .desired_width(remaining),
                                )
                                .changed()
                            })
                            .inner;
                        (name_changed, ext_changed, save_as_clicked)
                    })
                    .inner;
                dir_changed |= name_changed;
                if ext_changed {
                    if self.output_ext == "webm" && self.config.video_codec != "libvpx-vp9" {
                        self.config.video_codec = "libvpx-vp9".into();
                    } else if self.output_ext != "webm" && self.config.video_codec == "libvpx-vp9" {
                        self.config.video_codec = "libx264".into();
                    }
                    dir_changed = true;
                }
                if save_as_clicked {
                    if let Some(p) = rfd::FileDialog::new()
                        .add_filter("Video", &["mp4", "mkv", "webm"])
                        .set_file_name(format!("{}.{}", self.custom_output_filename, self.output_ext))
                        .save_file()
                    {
                        if let Some(parent) = p.parent() {
                            self.custom_output_dir = parent.to_string_lossy().to_string();
                        }
                        if let Some(stem) = p.file_stem() {
                            self.custom_output_filename = stem.to_string_lossy().to_string();
                        }
                        if let Some(ext) = p.extension() {
                            self.output_ext = ext.to_string_lossy().to_lowercase();
                        }
                        dir_changed = true;
                    }
                }
            });

            if dir_changed {
                self.sync_output_path();
            }

            ui.add(
                egui::Label::new(
                    RichText::new(format!("完整输出路径: {}", self.config.output_path))
                        .size(11.0)
                        .color(theme::TEXT_MUTED),
                )
                .truncate(),
            )
            .on_hover_text(&self.config.output_path);

            ui.add_space(2.0);
            ui.horizontal_wrapped(|ui| {
                ui.label("分辨率:");
                if ui.selectable_label(self.config.width == 1280 && self.config.height == 720, "720p").clicked() {
                    self.config.width = 1280;
                    self.config.height = 720;
                }
                if ui.selectable_label(self.config.width == 1920 && self.config.height == 1080, "1080p").clicked() {
                    self.config.width = 1920;
                    self.config.height = 1080;
                }
                if ui.selectable_label(self.config.width == 2560 && self.config.height == 1440, "1440p").clicked() {
                    self.config.width = 2560;
                    self.config.height = 1440;
                }
                ui.add(egui::DragValue::new(&mut self.config.width).range(640..=3840).prefix("W:"));
                ui.add(egui::DragValue::new(&mut self.config.height).range(360..=2160).prefix("H:"));
            });

            ui.horizontal_wrapped(|ui| {
                ui.label("帧率:");
                for f in [30_u32, 60, 120] {
                    if ui.selectable_label(self.config.fps == f, format!("{f} fps")).clicked() {
                        self.config.fps = f;
                    }
                }
                ui.label("编码器:");
                let prev_codec = self.config.video_codec.clone();
                egui::ComboBox::from_id_salt("codec_combo")
                    .width(115.0)
                    .truncate()
                    .selected_text(&self.config.video_codec)
                    .show_ui(ui, |ui| {
                        ui.selectable_value(&mut self.config.video_codec, "libx264".into(), "libx264 (CPU 兼容性最佳)");
                        ui.selectable_value(&mut self.config.video_codec, "h264_nvenc".into(), "h264_nvenc (NVIDIA 硬件加速)");
                        ui.selectable_value(&mut self.config.video_codec, "libx265".into(), "libx265 (HEVC 高压缩)");
                        ui.selectable_value(&mut self.config.video_codec, "libvpx-vp9".into(), "libvpx-vp9 (WebM)");
                    });
                if prev_codec != self.config.video_codec {
                    if self.config.video_codec == "libvpx-vp9" && self.output_ext != "webm" {
                        self.output_ext = "webm".into();
                        self.sync_output_path();
                    } else if self.config.video_codec != "libvpx-vp9" && self.output_ext == "webm" {
                        self.output_ext = "mp4".into();
                        self.sync_output_path();
                    }
                }
            });

            ui.horizontal_wrapped(|ui| {
                ui.label("性能档位:");
                if ui
                    .selectable_label(self.config.render_speed_mode == "turbo", "⚡ 急速")
                    .on_hover_text("允许调用 GPU 硬件编码或 CPU 全核多线程 + 异步管道加速渲染")
                    .clicked()
                {
                    self.config.render_speed_mode = "turbo".into();
                }
                if ui
                    .selectable_label(self.config.render_speed_mode == "balanced", "⚖ 均衡")
                    .on_hover_text("默认均衡速度与资源占用")
                    .clicked()
                {
                    self.config.render_speed_mode = "balanced".into();
                }
                if ui
                    .selectable_label(self.config.render_speed_mode == "low", "🍃 低速")
                    .on_hover_text("低优先级(BelowNormal) + 限制线程 + 帧间休眠，尽量少占用 CPU/GPU")
                    .clicked()
                {
                    self.config.render_speed_mode = "low".into();
                }

                if self.config.render_speed_mode == "turbo" {
                    ui.separator();
                    ui.selectable_value(&mut self.config.turbo_backend, "gpu".into(), "GPU 硬件")
                        .on_hover_text("优先使用 NVENC / QSV / AMF 硬件编码器（失败自动回退 CPU 多核）");
                    ui.selectable_value(&mut self.config.turbo_backend, "cpu_multi".into(), "CPU 多核")
                        .on_hover_text("使用 FFmpeg 多核多线程加速编码（并发时自动均分线程）");
                    let auto_n = compute_recommended_concurrency(
                        &self.sys_resources,
                        self.config.width,
                        self.config.height,
                        &self.config.turbo_backend,
                    );
                    let conc_text = if self.config.turbo_max_concurrent == 0 {
                        format!("自适应({auto_n})")
                    } else {
                        format!("并发 {}", self.config.turbo_max_concurrent)
                    };
                    egui::ComboBox::from_id_salt("turbo_conc_combo")
                        .width(84.0)
                        .selected_text(conc_text)
                        .show_ui(ui, |ui| {
                            ui.selectable_value(
                                &mut self.config.turbo_max_concurrent,
                                0,
                                format!("自适应 (推荐 {auto_n})"),
                            );
                            for n in [1_u32, 2, 3, 4, 5, 6, 8] {
                                ui.selectable_value(
                                    &mut self.config.turbo_max_concurrent,
                                    n,
                                    format!("并发上限 {n}"),
                                );
                            }
                        })
                        .response
                        .on_hover_text(self.sys_resources.tooltip_text());
                } else if self.config.render_speed_mode == "low" {
                    ui.label(
                        RichText::new("(低优先 / 限线程 / 降载)")
                            .size(11.0)
                            .color(theme::TEXT_MUTED),
                    );
                }
            });

            ui.horizontal_wrapped(|ui| {
                ui.label("画质 CRF:");
                ui.scope(|ui| {
                    ui.spacing_mut().slider_width = 108.0;
                    ui.add(egui::Slider::new(&mut self.config.crf, 10..=30));
                });
                ui.label("音频质量:");
                let audio_label = match self.config.audio_bitrate.as_str() {
                    "original" => "原曲直出/无损",
                    "flac" => "无损 FLAC",
                    "pcm" => "无损 PCM/ALAC",
                    "512k" => "512k AAC",
                    "320k" => "320k AAC",
                    "256k" => "256k",
                    "192k" => "192k",
                    other => other,
                };
                egui::ComboBox::from_id_salt("abr_combo")
                    .width(124.0)
                    .truncate()
                    .selected_text(audio_label)
                    .show_ui(ui, |ui| {
                        ui.selectable_value(&mut self.config.audio_bitrate, "original".into(), "原曲直出/无损");
                        ui.selectable_value(&mut self.config.audio_bitrate, "flac".into(), "无损 FLAC (24-bit)");
                        ui.selectable_value(&mut self.config.audio_bitrate, "pcm".into(), "无损 PCM/ALAC (24-bit)");
                        ui.selectable_value(&mut self.config.audio_bitrate, "512k".into(), "512k AAC");
                        ui.selectable_value(&mut self.config.audio_bitrate, "320k".into(), "320k AAC");
                        ui.selectable_value(&mut self.config.audio_bitrate, "256k".into(), "256k");
                        ui.selectable_value(&mut self.config.audio_bitrate, "192k".into(), "192k");
                    })
                    .response
                    .on_hover_text("选择「原曲直出/无损」在 1.0x 原速且无 Key 音/音量改动时直接零重编码复制原曲音轨；需要混音或变速时自动升级为 24-bit 无损 FLAC。\n注：WebM 容器最高自动使用 Opus 256k。");
            });
        });
    }

    fn render_gameplay_and_bg_card(&mut self, ui: &mut egui::Ui) {
        widgets::vector_card(ui, "4. 游戏画面、Mania 下落速度与背景板暗度", theme::ACCENT_GREEN, |ui| {
            let is_mania = self.replay_summary.as_ref().map(|r| r.mode == 3).unwrap_or(true);

            ui.horizontal(|ui| {
                ui.add_sized([132.0, 18.0], egui::Label::new("背景板暗度 (图片/视频):"));
                let mut dim_pct = (self.config.background_dim * 100.0).round();
                if ui.add(egui::Slider::new(&mut dim_pct, 0.0..=100.0).suffix("%")).changed() {
                    self.config.background_dim = dim_pct / 100.0;
                }
            });

            ui.horizontal(|ui| {
                ui.add_sized([132.0, 18.0], egui::Label::new("背景模糊度:"));
                let mut blur_pct = (self.config.background_blur * 100.0).round();
                if ui.add(egui::Slider::new(&mut blur_pct, 0.0..=100.0).suffix("%")).changed() {
                    self.config.background_blur = blur_pct / 100.0;
                }
            });

            ui.horizontal_wrapped(|ui| {
                ui.checkbox(&mut self.config.show_storyboard_and_video, "启用背景视频 / Storyboard");
                ui.checkbox(&mut self.config.lighten_during_breaks, "休息段提亮背景");
            });

            ui.separator();

            ui.horizontal_wrapped(|ui| {
                ui.add_sized(
                    [132.0, 18.0],
                    egui::Label::new(RichText::new("Mania 下落速度:").strong().color(theme::ACCENT_CYAN)),
                );
                ui.add(egui::Slider::new(&mut self.config.mania_scroll_speed, 1.0..=40.0).step_by(0.5));
                egui::ComboBox::from_id_salt("scroll_dir_combo")
                    .width(82.0)
                    .selected_text(if self.config.mania_scroll_direction == "Up" { "上落 Up" } else { "下落 Down" })
                    .show_ui(ui, |ui| {
                        ui.selectable_value(&mut self.config.mania_scroll_direction, "Down".into(), "下落 Down");
                        ui.selectable_value(&mut self.config.mania_scroll_direction, "Up".into(), "上落 Up");
                    });
            });

            ui.horizontal_wrapped(|ui| {
                ui.checkbox(&mut self.config.show_hud, "显示 HUD");
                ui.checkbox(&mut self.config.show_key_overlay, "显示按键统计");
                ui.checkbox(&mut self.config.show_leaderboard, "显示左侧排行")
                    .on_hover_text("自动读取本地 osu!lazer (client.realm) 与 osu!stable (scores.db) 成绩并缓存玩家头像");
                ui.checkbox(&mut self.config.auto_skip_intro, "自动跳过前奏");
            });

            ui.add_space(2.0);
            widgets::draw_dim_preview(
                ui,
                self.config.background_dim,
                self.config.show_storyboard_and_video,
                is_mania,
                self.config.mania_scroll_speed,
            );
        });
    }

    fn render_audio_keysound_card(&mut self, ui: &mut egui::Ui) {
        widgets::vector_card(ui, "5. 音频与 Key 音调节", theme::ACCENT_AMBER, |ui| {
            ui.horizontal(|ui| {
                ui.add_sized([132.0, 18.0], egui::Label::new("总音量 (Master):"));
                let mut v = (self.config.master_volume * 100.0).round();
                if ui.add(egui::Slider::new(&mut v, 0.0..=100.0).suffix("%")).changed() {
                    self.config.master_volume = v / 100.0;
                }
            });

            ui.horizontal(|ui| {
                ui.add_sized([132.0, 18.0], egui::Label::new("音乐音量 (Music):"));
                let mut v = (self.config.music_volume * 100.0).round();
                if ui.add(egui::Slider::new(&mut v, 0.0..=100.0).suffix("%")).changed() {
                    self.config.music_volume = v / 100.0;
                }
            });

            ui.horizontal(|ui| {
                ui.add_sized(
                    [132.0, 18.0],
                    egui::Label::new(RichText::new("Key音 / 打击音量:").strong().color(theme::ACCENT_AMBER)),
                );
                let mut v = (self.config.keysound_volume * 100.0).round();
                if ui.add(egui::Slider::new(&mut v, 0.0..=200.0).suffix("%")).changed() {
                    self.config.keysound_volume = v / 100.0;
                }
            });

            ui.horizontal_wrapped(|ui| {
                ui.checkbox(&mut self.config.use_beatmap_hitsounds, "启用谱面 Key 音 / 自定义音效");
                ui.label("音频偏移:");
                ui.add(egui::DragValue::new(&mut self.config.audio_offset_ms).range(-200.0..=200.0).suffix(" ms"));
            });
        });
    }

    fn render_results_and_preview_card(&mut self, ui: &mut egui::Ui) {
        widgets::vector_card(ui, "6. 结算画面（带皮肤）与实时渲染预览", theme::ACCENT_PINK, |ui| {
            ui.horizontal_wrapped(|ui| {
                ui.checkbox(&mut self.config.show_results_screen, "显示结算画面");
                ui.checkbox(&mut self.config.use_skinned_results_v2, "使用带皮肤结算画面 (Results V2)");
            });

            if self.config.show_results_screen {
                ui.horizontal(|ui| {
                    ui.add_sized([132.0, 18.0], egui::Label::new("结算画面停留时长:"));
                    ui.add(egui::Slider::new(&mut self.config.results_duration_seconds, 2.0..=15.0).suffix(" 秒"));
                });
            }

            ui.separator();

            if let Some(ref tex) = self.preview_texture {
                let avail_w = ui.available_width();
                let aspect = tex.size()[0] as f32 / tex.size()[1].max(1) as f32;
                let draw_w = avail_w.min(480.0);
                let draw_h = (draw_w / aspect).min(200.0);
                ui.image((tex.id(), egui::vec2(draw_h * aspect, draw_h)));
            } else {
                ui.label(
                    RichText::new("渲染开始后此处将显示 osu!lazer 实时画面预览...")
                        .size(11.5)
                        .color(theme::TEXT_MUTED),
                );
            }

            ui.add_space(2.0);
            egui::CollapsingHeader::new("渲染日志")
                .default_open(true)
                .show(ui, |ui| {
                    egui::ScrollArea::vertical()
                        .id_salt("log_scroll")
                        .max_height(88.0)
                        .stick_to_bottom(true)
                        .show(ui, |ui| {
                            for line in &self.logs {
                                ui.label(RichText::new(line).size(11.0).color(theme::TEXT_MUTED));
                            }
                        });
                });
        });
    }
}
