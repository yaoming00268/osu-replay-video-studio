use std::collections::{HashMap, HashSet, VecDeque};
use std::path::{Path, PathBuf};
use std::sync::mpsc::{self, Receiver, Sender};
use std::thread;

use egui::{ColorImage, Context, TextureHandle, TextureOptions};
use image::imageops::FilterType;

const MAX_CACHE_ENTRIES: usize = 160;
const MAX_UPLOADS_PER_FRAME: usize = 6;
const MAX_PENDING_QUEUE: usize = 64;

struct CoverRequest {
    key: String,
    background_path: String,
    osu_file_path: String,
    max_dim: u32,
}

struct CoverDecoded {
    key: String,
    image: Option<ColorImage>,
}

/// Non-blocking async beatmap cover-art loader with bounded LRU GPU texture cache.
pub struct CoverArtCache {
    tx: Sender<CoverRequest>,
    rx: Receiver<CoverDecoded>,
    textures: HashMap<String, Option<TextureHandle>>,
    lru_order: VecDeque<String>,
    pending: HashSet<String>,
}

impl Default for CoverArtCache {
    fn default() -> Self {
        Self::new()
    }
}

impl CoverArtCache {
    pub fn new() -> Self {
        let (req_tx, req_rx) = mpsc::channel::<CoverRequest>();
        let (res_tx, res_rx) = mpsc::channel::<CoverDecoded>();

        thread::Builder::new()
            .name("osu-cover-loader".to_string())
            .spawn(move || {
                while let Ok(req) = req_rx.recv() {
                    let color_img = resolve_cover_image_path(&req.background_path, &req.osu_file_path)
                        .and_then(|p| decode_preserving_aspect(&p, req.max_dim));
                    let _ = res_tx.send(CoverDecoded {
                        key: req.key,
                        image: color_img,
                    });
                }
            })
            .ok();

        Self {
            tx: req_tx,
            rx: res_rx,
            textures: HashMap::new(),
            lru_order: VecDeque::new(),
            pending: HashSet::new(),
        }
    }

    /// Upload up to MAX_UPLOADS_PER_FRAME decoded cover images into GPU textures without stalling UI.
    pub fn poll_uploads(&mut self, ctx: &Context) {
        let mut uploaded = 0usize;
        let mut any_new = false;
        while uploaded < MAX_UPLOADS_PER_FRAME {
            match self.rx.try_recv() {
                Ok(decoded) => {
                    self.pending.remove(&decoded.key);
                    let handle = decoded.image.map(|img| {
                        ctx.load_texture(
                            format!("cover_{}", decoded.key),
                            img,
                            TextureOptions::LINEAR,
                        )
                    });
                    self.insert_lru(decoded.key, handle);
                    uploaded += 1;
                    any_new = true;
                }
                Err(_) => break,
            }
        }
        if any_new {
            ctx.request_repaint();
        }
    }

    /// Request a natural-aspect cover art texture for a beatmap/set.
    /// Pair with `compute_cover_uv(tex.size_vec2(), rect.size())` when drawing so images are NEVER squashed.
    pub fn request_cover(
        &mut self,
        key: &str,
        background_path: &str,
        osu_file_path: &str,
        max_dim: u32,
    ) -> Option<&TextureHandle> {
        if self.textures.contains_key(key) {
            return self.textures.get(key).and_then(|opt| opt.as_ref());
        }

        if !self.pending.contains(key) && self.pending.len() < MAX_PENDING_QUEUE {
            self.pending.insert(key.to_string());
            let _ = self.tx.send(CoverRequest {
                key: key.to_string(),
                background_path: background_path.to_string(),
                osu_file_path: osu_file_path.to_string(),
                max_dim: max_dim.clamp(128, 960),
            });
        }
        None
    }

    fn insert_lru(&mut self, key: String, handle: Option<TextureHandle>) {
        if let Some(pos) = self.lru_order.iter().position(|k| k == &key) {
            self.lru_order.remove(pos);
        }
        self.lru_order.push_back(key.clone());
        self.textures.insert(key, handle);

        while self.lru_order.len() > MAX_CACHE_ENTRIES {
            if let Some(evicted) = self.lru_order.pop_front() {
                self.textures.remove(&evicted);
            }
        }
    }
}

/// Parse the background image filename from an `.osu` file's `[Events]` section.
pub fn parse_osu_events_background(content: &str) -> Option<String> {
    let mut in_events = false;
    for raw_line in content.lines() {
        let line = raw_line.trim();
        if line.is_empty() || line.starts_with("//") {
            continue;
        }
        if line.starts_with('[') && line.ends_with(']') {
            in_events = line.eq_ignore_ascii_case("[Events]");
            continue;
        }
        if !in_events {
            continue;
        }
        // Standard osu! background event: 0,0,"filename.jpg",0,0 (quotes optional)
        let mut parts = line.splitn(3, ',');
        let p0 = parts.next()?.trim();
        let p1 = parts.next()?.trim();
        if p0 != "0" || p1 != "0" {
            continue;
        }
        let rest = parts.next()?.trim();
        if let Some(stripped) = rest.strip_prefix('"') {
            let end_q = stripped.find('"')?;
            let name = stripped[..end_q].trim();
            if !name.is_empty() && is_image_ext(name) {
                return Some(name.to_string());
            }
        } else {
            let name = rest.split(',').next()?.trim();
            if !name.is_empty() && is_image_ext(name) {
                return Some(name.to_string());
            }
        }
    }
    None
}

/// Resolve the actual cover image path on disk for either osu!lazer or osu!stable beatmaps.
pub fn resolve_cover_image_path(background_path: &str, osu_file_path: &str) -> Option<PathBuf> {
    let bg_trimmed = background_path.trim();
    if !bg_trimmed.is_empty() {
        let p = PathBuf::from(bg_trimmed);
        if p.is_file() {
            return Some(p);
        }
    }

    let osu_trimmed = osu_file_path.trim();
    if osu_trimmed.is_empty() {
        return None;
    }
    let osu_path = Path::new(osu_trimmed);
    let parent_dir = osu_path.parent()?;

    // 1. Parse [Events] section from .osu (covers osu!stable)
    if osu_path.is_file() {
        if let Ok(content) = std::fs::read_to_string(osu_path) {
            if let Some(fname) = parse_osu_events_background(&content) {
                let candidate = parent_dir.join(fname);
                if candidate.is_file() {
                    return Some(candidate);
                }
            }
        }
    }

    // 2. Fallback: largest image file in the beatmap folder (ignore hashed lazer files dir!)
    if parent_dir.is_dir() && !parent_dir.to_string_lossy().contains("\\files\\") {
        let mut best: Option<(u64, PathBuf)> = None;
        if let Ok(entries) = std::fs::read_dir(parent_dir) {
            for entry in entries.flatten() {
                let path = entry.path();
                if !path.is_file() {
                    continue;
                }
                let name = path.file_name().and_then(|n| n.to_str()).unwrap_or("");
                if !is_image_ext(name) {
                    continue;
                }
                if let Ok(meta) = entry.metadata() {
                    let size = meta.len();
                    if size > best.as_ref().map(|b| b.0).unwrap_or(0) {
                        best = Some((size, path));
                    }
                }
            }
        }
        return best.map(|b| b.1);
    }

    None
}

fn is_image_ext(filename: &str) -> bool {
    let lower = filename.to_ascii_lowercase();
    lower.ends_with(".jpg")
        || lower.ends_with(".jpeg")
        || lower.ends_with(".png")
        || lower.ends_with(".webp")
        || lower.ends_with(".bmp")
}

/// Computes centered CSS `object-fit: cover` UV coordinates so a texture with `tex_size`
/// fills `target_size` with 1:1 pixel aspect ratio and ZERO compression/stretching.
pub fn compute_cover_uv(tex_size: egui::Vec2, target_size: egui::Vec2) -> egui::Rect {
    let full = egui::Rect::from_min_max(egui::Pos2::ZERO, egui::Pos2::new(1.0, 1.0));
    if tex_size.x <= 0.0 || tex_size.y <= 0.0 || target_size.x <= 0.0 || target_size.y <= 0.0 {
        return full;
    }
    let tex_aspect = tex_size.x / tex_size.y;
    let target_aspect = target_size.x / target_size.y;
    if (tex_aspect - target_aspect).abs() < 1e-3 {
        return full;
    }
    if target_aspect > tex_aspect {
        // Target is wider than texture -> crop top/bottom symmetrically
        let v_span = (tex_aspect / target_aspect).clamp(0.0, 1.0);
        let v0 = (1.0 - v_span) * 0.5;
        egui::Rect::from_min_max(egui::Pos2::new(0.0, v0), egui::Pos2::new(1.0, v0 + v_span))
    } else {
        // Target is taller than texture -> crop left/right symmetrically
        let u_span = (target_aspect / tex_aspect).clamp(0.0, 1.0);
        let u0 = (1.0 - u_span) * 0.5;
        egui::Rect::from_min_max(egui::Pos2::new(u0, 0.0), egui::Pos2::new(u0 + u_span, 1.0))
    }
}

fn decode_preserving_aspect(path: &Path, max_dim: u32) -> Option<ColorImage> {
    // osu!lazer hashed files in `files/<h>/<h2/>/<sha256>` have NO extension, so guess format from magic bytes!
    let img = image::ImageReader::open(path)
        .ok()?
        .with_guessed_format()
        .ok()?
        .decode()
        .ok()?;
    let (sw, sh) = (img.width().max(1), img.height().max(1));
    let longest = sw.max(sh);
    let resized = if longest > max_dim {
        let scale = max_dim as f64 / longest as f64;
        let tw = ((sw as f64 * scale).round() as u32).max(1);
        let th = ((sh as f64 * scale).round() as u32).max(1);
        img.resize_exact(tw, th, FilterType::Triangle)
    } else {
        img
    };
    let rgba = resized.to_rgba8();
    let size = [rgba.width() as usize, rgba.height() as usize];
    Some(ColorImage::from_rgba_unmultiplied(size, rgba.as_raw()))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn parses_quoted_and_unquoted_osu_events_bg() {
        let osu_quoted = r#"
[General]
AudioFilename: audio.mp3
[Events]
//Background and Video events
0,0,"my cover bg.jpg",0,0
Video,0,"intro.mp4"
"#;
        assert_eq!(
            parse_osu_events_background(osu_quoted).as_deref(),
            Some("my cover bg.jpg")
        );

        let osu_unquoted = "[Events]\n// comment\n0,0,bg_art.PNG,0,0\n";
        assert_eq!(
            parse_osu_events_background(osu_unquoted).as_deref(),
            Some("bg_art.PNG")
        );

        let osu_none = "[Events]\n// no bg\nVideo,0,\"video.avi\"\n";
        assert_eq!(parse_osu_events_background(osu_none), None);
    }

    #[test]
    fn computes_cover_uv_without_stretching() {
        // 16:9 image inside wide 4:1 banner -> crop top/bottom (u = 0..1, v centered)
        let uv_wide = compute_cover_uv(egui::vec2(1600.0, 900.0), egui::vec2(400.0, 100.0));
        assert!((uv_wide.min.x - 0.0).abs() < 1e-4 && (uv_wide.max.x - 1.0).abs() < 1e-4);
        assert!(uv_wide.min.y > 0.2 && uv_wide.max.y < 0.8);
        assert!(((uv_wide.height() * 900.0) / 1600.0 - 0.25).abs() < 1e-3);

        // 16:9 image inside square card -> crop left/right (v = 0..1, u centered)
        let uv_sq = compute_cover_uv(egui::vec2(1600.0, 900.0), egui::vec2(200.0, 200.0));
        assert!((uv_sq.min.y - 0.0).abs() < 1e-4 && (uv_sq.max.y - 1.0).abs() < 1e-4);
        assert!(uv_sq.min.x > 0.2 && uv_sq.max.x < 0.8);

        // Square image inside 16:9 banner -> crop top/bottom
        let uv_banner = compute_cover_uv(egui::vec2(500.0, 500.0), egui::vec2(320.0, 180.0));
        assert!((uv_banner.min.x - 0.0).abs() < 1e-4 && (uv_banner.height() - 180.0 / 320.0).abs() < 1e-3);
    }
}
