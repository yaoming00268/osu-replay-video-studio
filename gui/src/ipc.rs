use std::io::{BufRead, BufReader};
use std::path::{Path, PathBuf};
use std::process::{Child, Command, Stdio};
use std::sync::{
    atomic::{AtomicBool, AtomicU64, Ordering},
    mpsc::{self, Receiver},
    Arc, Mutex,
};

static RENDER_CFG_SEQ: AtomicU64 = AtomicU64::new(1);
use std::thread;

#[cfg(windows)]
use std::os::windows::process::CommandExt;

use crate::models::{
    CompareRenderConfig, DetectedPaths, LibrarySnapshot, RenderConfig, RendererEvent,
    ReplaySummary, SkinSummary,
};

#[cfg(windows)]
const CREATE_NO_WINDOW: u32 = 0x0800_0000;

pub fn find_renderer_exe() -> Option<PathBuf> {
    let mut candidates = Vec::new();

    if let Ok(exe) = std::env::current_exe() {
        if let Some(dir) = exe.parent() {
            candidates.push(dir.join("OsuReplayRenderer.exe"));
            candidates.push(dir.join("..\\..\\..\\renderer\\OsuReplayRenderer\\bin\\Release\\net10.0\\OsuReplayRenderer.exe"));
            candidates.push(dir.join("..\\..\\..\\renderer\\OsuReplayRenderer\\bin\\Debug\\net10.0\\OsuReplayRenderer.exe"));
            candidates.push(dir.join("..\\renderer\\OsuReplayRenderer\\bin\\Release\\net10.0\\OsuReplayRenderer.exe"));
        }
    }

    if let Ok(cwd) = std::env::current_dir() {
        candidates.push(cwd.join("renderer\\OsuReplayRenderer\\bin\\Release\\net10.0\\OsuReplayRenderer.exe"));
        candidates.push(cwd.join("renderer\\OsuReplayRenderer\\bin\\Debug\\net10.0\\OsuReplayRenderer.exe"));
        candidates.push(cwd.join("..\\renderer\\OsuReplayRenderer\\bin\\Release\\net10.0\\OsuReplayRenderer.exe"));
        candidates.push(cwd.join("..\\renderer\\OsuReplayRenderer\\bin\\Debug\\net10.0\\OsuReplayRenderer.exe"));
    }

    candidates.into_iter().find(|p| p.exists())
}

fn new_hidden_command(exe: &Path) -> Command {
    let mut cmd = Command::new(exe);
    #[cfg(windows)]
    cmd.creation_flags(CREATE_NO_WINDOW);
    cmd
}

pub fn run_detect_paths(exe: &Path) -> Result<DetectedPaths, String> {
    let out = new_hidden_command(exe)
        .arg("detect-paths")
        .stdout(Stdio::piped())
        .stderr(Stdio::piped())
        .output()
        .map_err(|e| format!("Failed to execute renderer: {e}"))?;

    let stdout = String::from_utf8_lossy(&out.stdout);
    for line in stdout.lines() {
        if let Ok(v) = serde_json::from_str::<serde_json::Value>(line) {
            if v.get("type").and_then(|t| t.as_str()) == Some("paths") {
                return Ok(DetectedPaths {
                    osu_lazer_bin_dir: v.get("osu_lazer_bin_dir").and_then(|x| x.as_str()).map(String::from),
                    osu_lazer_data_dir: v.get("osu_lazer_data_dir").and_then(|x| x.as_str()).map(String::from),
                    osu_stable_dir: v.get("osu_stable_dir").and_then(|x| x.as_str()).map(String::from),
                });
            }
        }
    }
    Err(format!(
        "Could not parse detect-paths output: {}",
        String::from_utf8_lossy(&out.stderr)
    ))
}

pub fn run_inspect_replay(
    exe: &Path,
    replay_path: &str,
    beatmap_path: Option<&str>,
    source: &str,
    lazer_data: Option<&str>,
    stable_dir: Option<&str>,
) -> Result<ReplaySummary, String> {
    let mut cmd = new_hidden_command(exe);
    cmd.arg("inspect-replay").arg("--replay").arg(replay_path).arg("--source").arg(source);
    if let Some(bm) = beatmap_path {
        if !bm.trim().is_empty() {
            cmd.arg("--beatmap").arg(bm);
        }
    }
    if let Some(ld) = lazer_data {
        if !ld.trim().is_empty() {
            cmd.arg("--lazer-data").arg(ld);
        }
    }
    if let Some(sd) = stable_dir {
        if !sd.trim().is_empty() {
            cmd.arg("--stable-dir").arg(sd);
        }
    }

    let out = cmd
        .stdout(Stdio::piped())
        .stderr(Stdio::piped())
        .output()
        .map_err(|e| format!("Failed to inspect replay: {e}"))?;

    let stdout = String::from_utf8_lossy(&out.stdout);
    for line in stdout.lines() {
        if let Ok(v) = serde_json::from_str::<serde_json::Value>(line) {
            match v.get("type").and_then(|t| t.as_str()) {
                Some("replay_info") => {
                    if let Some(data) = v.get("data") {
                        return serde_json::from_value::<ReplaySummary>(data.clone())
                            .map_err(|e| format!("JSON decode error: {e}"));
                    }
                }
                Some("error") => {
                    let msg = v.get("message").and_then(|m| m.as_str()).unwrap_or("Unknown error");
                    return Err(msg.to_string());
                }
                _ => {}
            }
        }
    }
    Err(format!(
        "Replay inspection failed: {}",
        String::from_utf8_lossy(&out.stderr)
    ))
}

pub fn run_list_skins(
    exe: &Path,
    lazer_data: Option<&str>,
    stable_dir: Option<&str>,
) -> Result<Vec<SkinSummary>, String> {
    let mut cmd = new_hidden_command(exe);
    cmd.arg("list-skins");
    if let Some(ld) = lazer_data {
        if !ld.trim().is_empty() {
            cmd.arg("--lazer-data").arg(ld);
        }
    }
    if let Some(sd) = stable_dir {
        if !sd.trim().is_empty() {
            cmd.arg("--stable-dir").arg(sd);
        }
    }

    let out = cmd
        .stdout(Stdio::piped())
        .stderr(Stdio::piped())
        .output()
        .map_err(|e| format!("Failed to list skins: {e}"))?;

    let stdout = String::from_utf8_lossy(&out.stdout);
    for line in stdout.lines() {
        if let Ok(v) = serde_json::from_str::<serde_json::Value>(line) {
            if v.get("type").and_then(|t| t.as_str()) == Some("skins") {
                if let Some(data) = v.get("data") {
                    return serde_json::from_value::<Vec<SkinSummary>>(data.clone())
                        .map_err(|e| format!("Skin JSON decode error: {e}"));
                }
            }
        }
    }
    Ok(Vec::new())
}

pub struct RenderJobHandle {
    pub rx: Receiver<RendererEvent>,
    child: Arc<Mutex<Option<Child>>>,
    cancelled: Arc<AtomicBool>,
    temp_config_path: PathBuf,
}

impl RenderJobHandle {
    pub fn cancel(&self) {
        self.cancelled.store(true, Ordering::SeqCst);
        if let Ok(mut guard) = self.child.lock() {
            if let Some(ref mut c) = *guard {
                #[cfg(windows)]
                {
                    let pid = c.id().to_string();
                    let _ = Command::new("taskkill")
                        .args(["/F", "/T", "/PID", &pid])
                        .creation_flags(CREATE_NO_WINDOW)
                        .stdout(Stdio::null())
                        .stderr(Stdio::null())
                        .status();
                }
                let _ = c.kill();
            }
        }
    }
}

impl Drop for RenderJobHandle {
    fn drop(&mut self) {
        let _ = std::fs::remove_file(&self.temp_config_path);
    }
}

pub fn parse_ipc_line(line: &str) -> RendererEvent {
    if let Ok(v) = serde_json::from_str::<serde_json::Value>(line) {
        match v.get("type").and_then(|t| t.as_str()) {
            Some("status") => {
                return RendererEvent::Status {
                    phase: v.get("phase").and_then(|x| x.as_str()).unwrap_or("").to_string(),
                    message: v.get("message").and_then(|x| x.as_str()).unwrap_or("").to_string(),
                };
            }
            Some("progress") => {
                return RendererEvent::Progress {
                    phase: v.get("phase").and_then(|x| x.as_str()).unwrap_or("playing").to_string(),
                    frame: v.get("frame").and_then(|x| x.as_u64()).unwrap_or(0) as u32,
                    estimated_total_frames: v
                        .get("estimated_total_frames")
                        .and_then(|x| x.as_u64())
                        .unwrap_or(1) as u32,
                    video_time_ms: v.get("video_time_ms").and_then(|x| x.as_f64()).unwrap_or(0.0),
                    render_fps: v.get("render_fps").and_then(|x| x.as_f64()).unwrap_or(0.0),
                    eta_seconds: v.get("eta_seconds").and_then(|x| x.as_f64()).unwrap_or(0.0),
                    preview_path: v
                        .get("preview_path")
                        .and_then(|x| x.as_str())
                        .map(String::from),
                };
            }
            Some("completed") => {
                return RendererEvent::Completed {
                    output_path: v
                        .get("output_path")
                        .and_then(|x| x.as_str())
                        .unwrap_or("")
                        .to_string(),
                    total_frames: v.get("total_frames").and_then(|x| x.as_u64()).unwrap_or(0) as u32,
                    duration_seconds: v
                        .get("duration_seconds")
                        .and_then(|x| x.as_f64())
                        .unwrap_or(0.0),
                    captured_samples: v
                        .get("captured_samples")
                        .and_then(|x| x.as_u64())
                        .unwrap_or(0) as u32,
                };
            }
            Some("error") => {
                return RendererEvent::Error {
                    message: v
                        .get("message")
                        .and_then(|x| x.as_str())
                        .unwrap_or("Unknown render error")
                        .to_string(),
                };
            }
            _ => {}
        }
    }
    RendererEvent::LogLine(line.to_string())
}

pub fn spawn_render_job(exe: &Path, config: &RenderConfig) -> Result<RenderJobHandle, String> {
    let temp_dir = std::env::temp_dir().join("OsuReplayStudio");
    std::fs::create_dir_all(&temp_dir).map_err(|e| format!("Failed creating temp dir: {e}"))?;
    let seq = RENDER_CFG_SEQ.fetch_add(1, Ordering::Relaxed);
    let cfg_path = temp_dir.join(format!("render_cfg_{}_{}.json", std::process::id(), seq));
    let json = serde_json::to_string_pretty(config).map_err(|e| format!("Serialize config failed: {e}"))?;
    std::fs::write(&cfg_path, json).map_err(|e| format!("Write config failed: {e}"))?;

    let mut cmd = new_hidden_command(exe);
    cmd.arg("render")
        .arg("--config")
        .arg(&cfg_path)
        .stdout(Stdio::piped())
        .stderr(Stdio::piped());

    let mut child = cmd
        .spawn()
        .map_err(|e| format!("Failed to spawn OsuReplayRenderer: {e}"))?;

    let stdout = child.stdout.take().ok_or("Missing child stdout")?;
    let stderr = child.stderr.take().ok_or("Missing child stderr")?;
    let child_arc = Arc::new(Mutex::new(Some(child)));
    let cancelled = Arc::new(AtomicBool::new(false));
    let (tx, rx) = mpsc::channel();

    // Continuously drain child stderr on a dedicated thread so the OS pipe buffer can NEVER deadlock,
    // while retaining the last 20 lines for crash diagnostics if the process exits abnormally.
    let stderr_tail = Arc::new(Mutex::new(Vec::<String>::new()));
    let stderr_tail_writer = Arc::clone(&stderr_tail);
    let stderr_join = thread::spawn(move || {
        let reader = BufReader::new(stderr);
        for line in reader.lines().map_while(Result::ok) {
            if !line.trim().is_empty() {
                if let Ok(mut buf) = stderr_tail_writer.lock() {
                    buf.push(line);
                    if buf.len() > 20 {
                        buf.remove(0);
                    }
                }
            }
        }
    });

    let child_wait = Arc::clone(&child_arc);
    let cancel_flag = Arc::clone(&cancelled);
    thread::spawn(move || {
        let reader = BufReader::new(stdout);
        let mut saw_terminal = false;
        for line in reader.lines().map_while(Result::ok) {
            if line.trim().is_empty() {
                continue;
            }
            let ev = parse_ipc_line(&line);
            if matches!(ev, RendererEvent::Completed { .. } | RendererEvent::Error { .. }) {
                saw_terminal = true;
            }
            if tx.send(ev).is_err() {
                break;
            }
        }

        let status = child_wait
            .lock()
            .ok()
            .and_then(|mut g| g.as_mut().and_then(|c| c.wait().ok()));
        let _ = stderr_join.join();

        if !saw_terminal {
            if cancel_flag.load(Ordering::SeqCst) {
                let _ = tx.send(RendererEvent::Error {
                    message: "渲染已取消 (Cancelled by user)".to_string(),
                });
            } else if let Some(st) = status {
                if !st.success() {
                    let diag = stderr_tail
                        .lock()
                        .ok()
                        .map(|b| b.join(" | "))
                        .unwrap_or_default();
                    let msg = if diag.is_empty() {
                        format!("渲染进程异常退出 (exit code: {:?})", st.code())
                    } else {
                        format!("渲染进程异常退出 (exit code: {:?}): {diag}", st.code())
                    };
                    let _ = tx.send(RendererEvent::Error { message: msg });
                }
            }
        }
    });

    Ok(RenderJobHandle {
        rx,
        child: child_arc,
        cancelled,
        temp_config_path: cfg_path,
    })
}

pub fn run_load_library(
    exe: &Path,
    source: &str,
    lazer_data: Option<&str>,
    stable_dir: Option<&str>,
) -> Result<LibrarySnapshot, String> {
    let temp_dir = std::env::temp_dir().join("OsuReplayStudio");
    std::fs::create_dir_all(&temp_dir).map_err(|e| format!("Failed creating temp dir: {e}"))?;
    let seq = RENDER_CFG_SEQ.fetch_add(1, Ordering::Relaxed);
    let out_path = temp_dir.join(format!("lib_{}_{}_{}.json", source, std::process::id(), seq));

    let mut cmd = new_hidden_command(exe);
    cmd.arg("load-library")
        .arg("--source")
        .arg(source)
        .arg("--out")
        .arg(&out_path);
    if let Some(ld) = lazer_data {
        if !ld.trim().is_empty() {
            cmd.arg("--lazer-data").arg(ld);
        }
    }
    if let Some(sd) = stable_dir {
        if !sd.trim().is_empty() {
            cmd.arg("--stable-dir").arg(sd);
        }
    }

    let out = cmd
        .stdout(Stdio::piped())
        .stderr(Stdio::piped())
        .output()
        .map_err(|e| format!("Failed to load {source} library: {e}"))?;

    if !out.status.success() {
        let _ = std::fs::remove_file(&out_path);
        return Err(format!(
            "load-library({source}) failed: {}",
            String::from_utf8_lossy(&out.stderr)
        ));
    }

    let bytes = std::fs::read(&out_path).map_err(|e| format!("Failed reading library JSON: {e}"))?;
    let _ = std::fs::remove_file(&out_path);
    serde_json::from_slice::<LibrarySnapshot>(&bytes)
        .map_err(|e| format!("Failed decoding library snapshot JSON: {e}"))
}

pub fn spawn_compare_render_job(
    exe: &Path,
    config: &CompareRenderConfig,
) -> Result<RenderJobHandle, String> {
    let temp_dir = std::env::temp_dir().join("OsuReplayStudio");
    std::fs::create_dir_all(&temp_dir).map_err(|e| format!("Failed creating temp dir: {e}"))?;
    let seq = RENDER_CFG_SEQ.fetch_add(1, Ordering::Relaxed);
    let cfg_path = temp_dir.join(format!("compare_cfg_{}_{}.json", std::process::id(), seq));
    let json = serde_json::to_string_pretty(config)
        .map_err(|e| format!("Serialize compare config failed: {e}"))?;
    std::fs::write(&cfg_path, json).map_err(|e| format!("Write compare config failed: {e}"))?;

    let mut cmd = new_hidden_command(exe);
    cmd.arg("render-compare")
        .arg("--config")
        .arg(&cfg_path)
        .stdout(Stdio::piped())
        .stderr(Stdio::piped());

    let mut child = cmd
        .spawn()
        .map_err(|e| format!("Failed to spawn compare renderer: {e}"))?;

    let stdout = child.stdout.take().ok_or("Missing child stdout")?;
    let stderr = child.stderr.take().ok_or("Missing child stderr")?;
    let child_arc = Arc::new(Mutex::new(Some(child)));
    let cancelled = Arc::new(AtomicBool::new(false));
    let (tx, rx) = mpsc::channel();

    let stderr_tail = Arc::new(Mutex::new(Vec::<String>::new()));
    let stderr_tail_writer = Arc::clone(&stderr_tail);
    let stderr_join = thread::spawn(move || {
        let reader = BufReader::new(stderr);
        for line in reader.lines().map_while(Result::ok) {
            if !line.trim().is_empty() {
                if let Ok(mut buf) = stderr_tail_writer.lock() {
                    buf.push(line);
                    if buf.len() > 20 {
                        buf.remove(0);
                    }
                }
            }
        }
    });

    let child_wait = Arc::clone(&child_arc);
    let cancel_flag = Arc::clone(&cancelled);
    thread::spawn(move || {
        let reader = BufReader::new(stdout);
        let mut saw_terminal = false;
        for line in reader.lines().map_while(Result::ok) {
            if line.trim().is_empty() {
                continue;
            }
            let ev = parse_ipc_line(&line);
            if matches!(ev, RendererEvent::Completed { .. } | RendererEvent::Error { .. }) {
                saw_terminal = true;
            }
            if tx.send(ev).is_err() {
                break;
            }
        }

        let status = child_wait
            .lock()
            .ok()
            .and_then(|mut g| g.as_mut().and_then(|c| c.wait().ok()));
        let _ = stderr_join.join();

        if !saw_terminal {
            if cancel_flag.load(Ordering::SeqCst) {
                let _ = tx.send(RendererEvent::Error {
                    message: "同屏对比渲染已取消 (Cancelled by user)".to_string(),
                });
            } else if let Some(st) = status {
                if !st.success() {
                    let diag = stderr_tail
                        .lock()
                        .ok()
                        .map(|b| b.join(" | "))
                        .unwrap_or_default();
                    let msg = if diag.is_empty() {
                        format!("对比渲染异常退出 (exit code: {:?})", st.code())
                    } else {
                        format!("对比渲染异常退出 (exit code: {:?}): {diag}", st.code())
                    };
                    let _ = tx.send(RendererEvent::Error { message: msg });
                }
            }
        }
    });

    Ok(RenderJobHandle {
        rx,
        child: child_arc,
        cancelled,
        temp_config_path: cfg_path,
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::models::{format_duration_ms, sanitize_filename};

    #[test]
    fn test_parse_ipc_progress() {
        let line = r#"{"type":"progress","phase":"playing","frame":120,"estimated_total_frames":600,"video_time_ms":2000.0,"render_fps":61.5,"eta_seconds":7.8}"#;
        match parse_ipc_line(line) {
            RendererEvent::Progress {
                phase,
                frame,
                estimated_total_frames,
                render_fps,
                ..
            } => {
                assert_eq!(phase, "playing");
                assert_eq!(frame, 120);
                assert_eq!(estimated_total_frames, 600);
                assert!((render_fps - 61.5).abs() < 0.01);
            }
            other => panic!("Unexpected event: {other:?}"),
        }
    }

    #[test]
    fn test_parse_ipc_completed() {
        let line = r#"{"type":"completed","output_path":"G:\\OSU\\output\\out.mp4","total_frames":660,"duration_seconds":11.0,"captured_samples":74}"#;
        match parse_ipc_line(line) {
            RendererEvent::Completed {
                output_path,
                total_frames,
                captured_samples,
                ..
            } => {
                assert!(output_path.ends_with("out.mp4"));
                assert_eq!(total_frames, 660);
                assert_eq!(captured_samples, 74);
            }
            other => panic!("Unexpected event: {other:?}"),
        }
    }

    #[test]
    fn test_sanitize_and_duration() {
        assert_eq!(sanitize_filename("a:b/c*d?e"), "a_b_c_d_e");
        assert_eq!(format_duration_ms(154_665.0), "02:35");
        assert_eq!(format_duration_ms(0.0), "00:00");
    }

    #[test]
    fn test_persisted_settings_roundtrip_and_compat() {
        use crate::models::{resolve_unique_output_path, PersistedSettings};
        use std::collections::HashSet;

        let tmp_path = std::env::temp_dir().join(format!(
            "osu_studio_settings_test_{}.json",
            std::process::id()
        ));
        let mut s = PersistedSettings::default();
        s.config.render_speed_mode = "turbo".to_string();
        s.config.turbo_backend = "cpu_multi".to_string();
        s.config.turbo_max_concurrent = 3;
        s.config.mania_scroll_speed = 29.5;
        s.config.background_dim = 0.65;
        s.config.keysound_volume = 1.25;
        s.custom_output_dir = r"D:\Exports".to_string();
        s.output_ext = "mkv".to_string();
        s.queue_mode = true;
        s.queue_replay_paths = vec![r"C:\a.osr".to_string(), r"C:\b.osr".to_string()];

        s.save_to(&tmp_path).expect("save settings");
        let loaded = PersistedSettings::load_from(&tmp_path).expect("load settings");
        assert_eq!(loaded.config.render_speed_mode, "turbo");
        assert_eq!(loaded.config.turbo_backend, "cpu_multi");
        assert_eq!(loaded.config.turbo_max_concurrent, 3);
        assert!((loaded.config.mania_scroll_speed - 29.5).abs() < 0.001);
        assert!((loaded.config.background_dim - 0.65).abs() < 0.001);
        assert!((loaded.config.keysound_volume - 1.25).abs() < 0.001);
        assert_eq!(loaded.custom_output_dir, r"D:\Exports");
        assert_eq!(loaded.output_ext, "mkv");
        assert!(loaded.queue_mode);
        assert_eq!(loaded.queue_replay_paths.len(), 2);

        // Partial legacy JSON should still load cleanly via serde(default)
        std::fs::write(&tmp_path, r#"{"config":{"width":1280},"output_ext":"mp4"}"#).unwrap();
        let partial = PersistedSettings::load_from(&tmp_path).expect("load partial");
        assert_eq!(partial.config.width, 1280);
        assert_eq!(partial.config.render_speed_mode, "balanced");
        assert_eq!(partial.config.turbo_backend, "cpu_multi");
        let _ = std::fs::remove_file(&tmp_path);

        // Unique queue output filename disambiguation
        let mut used = HashSet::new();
        let p1 = resolve_unique_output_path(r"G:\OSU\output", "foo:bar", "mp4", &mut used);
        let p2 = resolve_unique_output_path(r"G:\OSU\output", "foo:bar", "mp4", &mut used);
        assert!(p1.to_string_lossy().ends_with("foo_bar.mp4"));
        assert!(p2.to_string_lossy().ends_with("foo_bar_2.mp4"));
    }
}
