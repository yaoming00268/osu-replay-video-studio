use std::sync::{Arc, Mutex};
use std::thread;
use std::time::{Duration, Instant};

#[cfg(windows)]
use std::os::windows::process::CommandExt;

#[cfg(windows)]
const CREATE_NO_WINDOW: u32 = 0x0800_0000;

#[derive(Debug, Clone, Default)]
pub struct SystemResources {
    pub cpu_logical_cores: u32,
    pub cpu_util_pct: Option<u32>,
    pub total_ram_mb: u64,
    pub free_ram_mb: u64,
    pub ram_load_pct: u32,
    pub gpu_name: Option<String>,
    pub total_vram_mb: Option<u64>,
    pub free_vram_mb: Option<u64>,
    pub gpu_util_pct: Option<u32>,
}

impl SystemResources {
    pub fn short_summary(&self) -> String {
        let ram_free_gb = self.free_ram_mb as f64 / 1024.0;
        let cpu_part = match self.cpu_util_pct {
            Some(pct) => format!("CPU {pct}%"),
            None => format!("{}核", self.cpu_logical_cores),
        };
        if let Some(free_vram) = self.free_vram_mb {
            format!(
                "{cpu_part} · 内存 {ram_free_gb:.1}G · 显存 {:.1}G",
                free_vram as f64 / 1024.0
            )
        } else if let Some(total_vram) = self.total_vram_mb {
            format!(
                "{cpu_part} · 内存 {ram_free_gb:.1}G · 显存上限 {:.1}G",
                total_vram as f64 / 1024.0
            )
        } else {
            format!("{cpu_part} · 内存 {ram_free_gb:.1}G")
        }
    }

    pub fn tooltip_text(&self) -> String {
        let total_ram_gb = self.total_ram_mb as f64 / 1024.0;
        let free_ram_gb = self.free_ram_mb as f64 / 1024.0;
        let cpu_line = match self.cpu_util_pct {
            Some(p) => format!("CPU: {} 逻辑核心 (当前负载 {p}%)", self.cpu_logical_cores),
            None => format!("CPU: {} 逻辑核心", self.cpu_logical_cores),
        };
        let ram_line = format!(
            "内存: 可用 {free_ram_gb:.1} GB / 总计 {total_ram_gb:.1} GB (占用 {}%)",
            self.ram_load_pct
        );
        let gpu_line = match &self.gpu_name {
            Some(name) => {
                let vram = match (self.free_vram_mb, self.total_vram_mb) {
                    (Some(f), Some(t)) => format!(" | 显存 {:.1}/{:.1} GB", f as f64 / 1024.0, t as f64 / 1024.0),
                    (None, Some(t)) => format!(" | 显存总计 {:.1} GB (无实时余量)", t as f64 / 1024.0),
                    _ => String::new(),
                };
                let util = self
                    .gpu_util_pct
                    .map(|u| format!(" | 负载 {u}%"))
                    .unwrap_or_default();
                format!("GPU: {name}{vram}{util}")
            }
            None => "GPU: 未检测到独显遥测（按内存与 CPU 自适应）".to_string(),
        };
        format!("{cpu_line}\n{ram_line}\n{gpu_line}\n并发数根据任意设备实时余量动态调整")
    }
}

/// Returns conservative per-worker `(ram_mb, vram_mb)` budget for the target render resolution.
pub fn per_worker_budget_mb(width: u32, height: u32) -> (u64, u64) {
    let pixels = (width as u64).saturating_mul(height as u64);
    if pixels <= 1280 * 720 {
        (900, 500)
    } else if pixels <= 1920 * 1080 {
        (1200, 700)
    } else {
        (1800, 1100)
    }
}

/// Dynamically computes the safe recommended concurrency for ANY PC's hardware profile.
pub fn compute_recommended_concurrency(
    res: &SystemResources,
    width: u32,
    height: u32,
    turbo_backend: &str,
) -> u32 {
    let (ram_per_worker, vram_per_worker) = per_worker_budget_mb(width, height);
    let ram_reserve = (res.total_ram_mb * 15 / 100).clamp(2048, 8192);
    let ram_cap = ((res.free_ram_mb.saturating_sub(ram_reserve)) / ram_per_worker).max(1) as u32;

    let vram_cap = match (res.total_vram_mb, res.free_vram_mb) {
        (Some(total_v), Some(free_v)) => {
            let vram_reserve = (total_v * 15 / 100).clamp(768, 2048);
            ((free_v.saturating_sub(vram_reserve)) / vram_per_worker).max(1) as u32
        }
        (Some(total_v), None) => {
            let vram_reserve = (total_v * 15 / 100).clamp(768, 2048);
            ((total_v.saturating_sub(vram_reserve)) / vram_per_worker).max(1) as u32
        }
        _ => u32::MAX,
    };

    let cores = res.cpu_logical_cores.max(1);
    let is_gpu = turbo_backend.eq_ignore_ascii_case("gpu");
    let cpu_cap = if is_gpu {
        (cores.saturating_sub(2) / 2).max(1)
    } else {
        (cores.saturating_sub(2) / 4).max(1)
    };

    let max_auto = if is_gpu { 4 } else { 8 };
    ram_cap.min(vram_cap).min(cpu_cap).clamp(1, max_auto)
}

/// Live admission gate checked before spawning each additional concurrent worker.
pub fn can_spawn_another_worker(
    res: &SystemResources,
    active_count: usize,
    target_concurrency: u32,
    width: u32,
    height: u32,
    turbo_backend: &str,
) -> Result<(), String> {
    // Never deadlock the queue: always allow the first worker to start.
    if active_count == 0 {
        return Ok(());
    }
    if active_count >= target_concurrency.max(1) as usize {
        return Err("已达并发上限".to_string());
    }

    let (ram_per_worker, vram_per_worker) = per_worker_budget_mb(width, height);
    if res.free_ram_mb < ram_per_worker + 2048 || res.ram_load_pct >= 88 {
        return Err("内存占用较高，等待释放".to_string());
    }

    if res.cpu_util_pct.unwrap_or(0) >= 88 {
        return Err("CPU 负载较高，等待空闲".to_string());
    }

    if let Some(free_vram) = res.free_vram_mb {
        if free_vram < vram_per_worker + 768 {
            return Err("显存不足，等待释放".to_string());
        }
    }

    if turbo_backend.eq_ignore_ascii_case("gpu") {
        if let Some(gpu_util) = res.gpu_util_pct {
            if gpu_util >= 90 {
                return Err("GPU 负载较高，等待空闲".to_string());
            }
        }
    }

    Ok(())
}

/// Non-blocking background monitor that keeps live CPU / RAM / GPU telemetry fresh without stalling egui.
pub struct SystemMonitorHandle {
    latest: Arc<Mutex<SystemResources>>,
    last_refresh_trigger: Instant,
    wake: Arc<Mutex<bool>>,
}

impl SystemMonitorHandle {
    pub fn start() -> Self {
        let initial = query_fast_cpu_ram(None).0;
        let latest = Arc::new(Mutex::new(initial));
        let wake = Arc::new(Mutex::new(true));

        let latest_bg = Arc::clone(&latest);
        let wake_bg = Arc::clone(&wake);
        thread::spawn(move || {
            let mut cpu_sampler = CpuTimesSampler::new();
            let mut static_gpu: Option<(Option<String>, Option<u64>)> = None;
            let mut has_nvidia = true;

            loop {
                let should_poll = {
                    if let Ok(mut w) = wake_bg.lock() {
                        if *w {
                            *w = false;
                            true
                        } else {
                            false
                        }
                    } else {
                        false
                    }
                };

                if should_poll {
                    let (mut res, next_sampler) = query_fast_cpu_ram(cpu_sampler.take());
                    cpu_sampler = next_sampler;

                    if has_nvidia {
                        if let Some(nv) = query_nvidia_gpu() {
                            res.gpu_name = nv.0;
                            res.total_vram_mb = nv.1;
                            res.free_vram_mb = nv.2;
                            res.gpu_util_pct = nv.3;
                        } else {
                            has_nvidia = false;
                        }
                    }

                    if !has_nvidia {
                        if static_gpu.is_none() {
                            static_gpu = Some(query_wmi_gpu_fallback());
                        }
                        if let Some((ref name, total)) = static_gpu {
                            res.gpu_name = name.clone();
                            res.total_vram_mb = total;
                            res.free_vram_mb = None;
                            res.gpu_util_pct = None;
                        }
                    }

                    if let Ok(mut guard) = latest_bg.lock() {
                        *guard = res;
                    }
                }

                thread::sleep(Duration::from_millis(250));
            }
        });

        Self {
            latest,
            last_refresh_trigger: Instant::now(),
            wake,
        }
    }

    pub fn snapshot(&self) -> SystemResources {
        self.latest.lock().map(|g| g.clone()).unwrap_or_default()
    }

    pub fn request_refresh_if_due(&mut self, min_interval: Duration) {
        if self.last_refresh_trigger.elapsed() >= min_interval {
            self.last_refresh_trigger = Instant::now();
            if let Ok(mut w) = self.wake.lock() {
                *w = true;
            }
        }
    }

    #[allow(dead_code)]
    pub fn force_refresh(&mut self) {
        self.last_refresh_trigger = Instant::now();
        if let Ok(mut w) = self.wake.lock() {
            *w = true;
        }
    }
}

#[derive(Default)]
struct CpuTimesSampler {
    prev_idle: u64,
    prev_kernel: u64,
    prev_user: u64,
    initialized: bool,
}

impl CpuTimesSampler {
    fn new() -> Self {
        Self::default()
    }

    fn take(&mut self) -> Option<(u64, u64, u64)> {
        if self.initialized {
            Some((self.prev_idle, self.prev_kernel, self.prev_user))
        } else {
            None
        }
    }
}

fn query_fast_cpu_ram(prev_cpu: Option<(u64, u64, u64)>) -> (SystemResources, CpuTimesSampler) {
    let cores = std::thread::available_parallelism()
        .map(|n| n.get() as u32)
        .unwrap_or(4);
    let mut res = SystemResources {
        cpu_logical_cores: cores,
        ..Default::default()
    };

    let (total_mb, free_mb, load_pct) = query_memory_mb();
    res.total_ram_mb = total_mb;
    res.free_ram_mb = free_mb;
    res.ram_load_pct = load_pct;

    let mut sampler = CpuTimesSampler::new();
    if let Some((idle, kernel, user)) = query_system_cpu_ticks() {
        sampler.prev_idle = idle;
        sampler.prev_kernel = kernel;
        sampler.prev_user = user;
        sampler.initialized = true;
        if let Some((pi, pk, pu)) = prev_cpu {
            let d_idle = idle.saturating_sub(pi);
            let d_total = kernel.saturating_sub(pk).saturating_add(user.saturating_sub(pu));
            if d_total > 0 {
                let busy = d_total.saturating_sub(d_idle);
                let pct = ((busy as f64 / d_total as f64) * 100.0).round() as u32;
                res.cpu_util_pct = Some(pct.min(100));
            }
        }
    }

    (res, sampler)
}

#[cfg(windows)]
fn query_memory_mb() -> (u64, u64, u32) {
    #[repr(C)]
    struct MemoryStatusEx {
        dw_length: u32,
        dw_memory_load: u32,
        ull_total_phys: u64,
        ull_avail_phys: u64,
        ull_total_page_file: u64,
        ull_avail_page_file: u64,
        ull_total_virtual: u64,
        ull_avail_virtual: u64,
        ull_avail_extended_virtual: u64,
    }

    extern "system" {
        fn GlobalMemoryStatusEx(lp_buffer: *mut MemoryStatusEx) -> i32;
    }

    let mut status = MemoryStatusEx {
        dw_length: std::mem::size_of::<MemoryStatusEx>() as u32,
        dw_memory_load: 0,
        ull_total_phys: 0,
        ull_avail_phys: 0,
        ull_total_page_file: 0,
        ull_avail_page_file: 0,
        ull_total_virtual: 0,
        ull_avail_virtual: 0,
        ull_avail_extended_virtual: 0,
    };

    // SAFETY: Properly initialized struct with exact dw_length set.
    let ok = unsafe { GlobalMemoryStatusEx(&mut status) };
    if ok != 0 {
        (
            status.ull_total_phys / (1024 * 1024),
            status.ull_avail_phys / (1024 * 1024),
            status.dw_memory_load.min(100),
        )
    } else {
        (16384, 8192, 50)
    }
}

#[cfg(not(windows))]
fn query_memory_mb() -> (u64, u64, u32) {
    (16384, 8192, 50)
}

#[cfg(windows)]
fn query_system_cpu_ticks() -> Option<(u64, u64, u64)> {
    #[repr(C)]
    #[derive(Copy, Clone, Default)]
    struct FileTime {
        dw_low_date_time: u32,
        dw_high_date_time: u32,
    }

    impl FileTime {
        fn to_u64(self) -> u64 {
            ((self.dw_high_date_time as u64) << 32) | (self.dw_low_date_time as u64)
        }
    }

    extern "system" {
        fn GetSystemTimes(
            lp_idle_time: *mut FileTime,
            lp_kernel_time: *mut FileTime,
            lp_user_time: *mut FileTime,
        ) -> i32;
    }

    let mut idle = FileTime::default();
    let mut kernel = FileTime::default();
    let mut user = FileTime::default();
    // SAFETY: Valid stack pointers passed to Win32 GetSystemTimes.
    let ok = unsafe { GetSystemTimes(&mut idle, &mut kernel, &mut user) };
    if ok != 0 {
        Some((idle.to_u64(), kernel.to_u64(), user.to_u64()))
    } else {
        None
    }
}

#[cfg(not(windows))]
fn query_system_cpu_ticks() -> Option<(u64, u64, u64)> {
    None
}

type GpuTelemetry = (Option<String>, Option<u64>, Option<u64>, Option<u32>);

fn query_nvidia_gpu() -> Option<GpuTelemetry> {
    let mut cmd = std::process::Command::new("nvidia-smi");
    cmd.args([
        "--query-gpu=name,memory.total,memory.free,utilization.gpu",
        "--format=csv,noheader,nounits",
    ]);
    #[cfg(windows)]
    cmd.creation_flags(CREATE_NO_WINDOW);

    let out = cmd.output().ok()?;
    if !out.status.success() {
        return None;
    }
    let text = String::from_utf8_lossy(&out.stdout);
    let mut best: Option<GpuTelemetry> = None;
    let mut best_total: u64 = 0;

    for line in text.lines() {
        let parts: Vec<&str> = line.split(',').map(|s| s.trim()).collect();
        if parts.len() < 4 {
            continue;
        }
        let name = parts[0].to_string();
        let total = parts[1].parse::<u64>().ok();
        let free = parts[2].parse::<u64>().ok();
        let util = parts[3].parse::<u32>().ok();
        let t_val = total.unwrap_or(0);
        if best.is_none() || t_val > best_total {
            best_total = t_val;
            best = Some((Some(name), total, free, util));
        }
    }
    best
}

fn query_wmi_gpu_fallback() -> (Option<String>, Option<u64>) {
    #[cfg(windows)]
    {
        let mut cmd = std::process::Command::new("powershell");
        cmd.args([
            "-NoProfile",
            "-Command",
            "Get-CimInstance Win32_VideoController | Where-Object { $_.Name -notmatch 'Virtual|Mobile Monitor' } | Sort-Object AdapterRAM -Descending | Select-Object -First 1 Name,AdapterRAM | ForEach-Object { \"$($_.Name)|$($_.AdapterRAM)\" }",
        ]);
        cmd.creation_flags(CREATE_NO_WINDOW);
        if let Ok(out) = cmd.output() {
            if out.status.success() {
                let text = String::from_utf8_lossy(&out.stdout);
                if let Some(line) = text.lines().find(|l| l.contains('|')) {
                    let mut it = line.splitn(2, '|');
                    let name = it.next().map(|s| s.trim().to_string()).filter(|s| !s.is_empty());
                    let ram_mb = it
                        .next()
                        .and_then(|s| s.trim().parse::<u64>().ok())
                        .filter(|&b| b > 0)
                        .map(|b| b / (1024 * 1024));
                    return (name, ram_mb);
                }
            }
        }
    }
    (None, None)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn test_adaptive_concurrency_diverse_hardware() {
        // Low-end laptop: 4 cores, 8GB RAM, 4GB free, no GPU telemetry
        let low = SystemResources {
            cpu_logical_cores: 4,
            total_ram_mb: 8192,
            free_ram_mb: 4096,
            ram_load_pct: 50,
            ..Default::default()
        };
        assert_eq!(compute_recommended_concurrency(&low, 1920, 1080, "gpu"), 1);
        assert_eq!(compute_recommended_concurrency(&low, 1920, 1080, "cpu_multi"), 1);

        // Mid-range AMD/Intel PC: 8 cores, 16GB RAM, 10GB free, no live VRAM free counter
        let mid = SystemResources {
            cpu_logical_cores: 8,
            cpu_util_pct: Some(25),
            total_ram_mb: 16384,
            free_ram_mb: 10240,
            ram_load_pct: 37,
            gpu_name: Some("Radeon RX 6600".into()),
            total_vram_mb: Some(8192),
            free_vram_mb: None,
            gpu_util_pct: None,
        };
        assert_eq!(compute_recommended_concurrency(&mid, 1920, 1080, "gpu"), 3);
        assert_eq!(compute_recommended_concurrency(&mid, 1920, 1080, "cpu_multi"), 1);

        // High-end workstation: 24 cores, 64GB RAM, 48GB free, 16GB VRAM (14GB free)
        let high = SystemResources {
            cpu_logical_cores: 24,
            cpu_util_pct: Some(20),
            total_ram_mb: 65536,
            free_ram_mb: 49152,
            ram_load_pct: 25,
            gpu_name: Some("RTX 4090".into()),
            total_vram_mb: Some(16384),
            free_vram_mb: Some(14336),
            gpu_util_pct: Some(15),
        };
        assert_eq!(compute_recommended_concurrency(&high, 1920, 1080, "gpu"), 4);
        assert!(compute_recommended_concurrency(&high, 1920, 1080, "cpu_multi") >= 5);
    }

    #[test]
    fn test_admission_guard_blocks_under_pressure() {
        let base = SystemResources {
            cpu_logical_cores: 16,
            cpu_util_pct: Some(35),
            total_ram_mb: 32768,
            free_ram_mb: 16384,
            ram_load_pct: 50,
            gpu_name: Some("Test GPU".into()),
            total_vram_mb: Some(8192),
            free_vram_mb: Some(4096),
            gpu_util_pct: Some(40),
        };

        // First worker always allowed even under heavy load
        let starved = SystemResources {
            free_ram_mb: 512,
            ram_load_pct: 95,
            cpu_util_pct: Some(99),
            free_vram_mb: Some(200),
            gpu_util_pct: Some(99),
            ..base.clone()
        };
        assert!(can_spawn_another_worker(&starved, 0, 3, 1920, 1080, "gpu").is_ok());

        // Normal headroom allows worker #2
        assert!(can_spawn_another_worker(&base, 1, 3, 1920, 1080, "gpu").is_ok());

        // RAM pressure blocks worker #2
        let low_ram = SystemResources { free_ram_mb: 2500, ..base.clone() };
        assert!(can_spawn_another_worker(&low_ram, 1, 3, 1920, 1080, "gpu").is_err());

        // CPU >= 88% blocks worker #2
        let high_cpu = SystemResources { cpu_util_pct: Some(90), ..base.clone() };
        assert!(can_spawn_another_worker(&high_cpu, 1, 3, 1920, 1080, "gpu").is_err());

        // VRAM pressure blocks worker #2
        let low_vram = SystemResources { free_vram_mb: Some(900), ..base.clone() };
        assert!(can_spawn_another_worker(&low_vram, 1, 3, 1920, 1080, "gpu").is_err());

        // GPU >= 90% blocks worker #2 on gpu backend, allows on cpu_multi
        let high_gpu = SystemResources { gpu_util_pct: Some(94), ..base.clone() };
        assert!(can_spawn_another_worker(&high_gpu, 1, 3, 1920, 1080, "gpu").is_err());
        assert!(can_spawn_another_worker(&high_gpu, 1, 3, 1920, 1080, "cpu_multi").is_ok());
    }
}
