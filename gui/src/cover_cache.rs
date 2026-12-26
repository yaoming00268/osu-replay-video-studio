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
    target_w: u32,
    target_h: u32,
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
                        .and_then(|p| decode_and_crop_banner(&p, req.target_w, req.target_h));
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

    /// Request a cover art texture for a beatmap/set. Returns cached handle immediately if available,
    /// otherwise queues async background loading and returns None.
    pub fn request_cover(
        &mut self,
        key: &str,
        background_path: &str,
        osu_file_path: &str,
        target_w: u32,
        target_h: u32,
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
                target_w: target_w.clamp(64, 960),
                target_h: target_h.clamp(48, 540),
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

fn decode_and_crop_banner(path: &Path, target_w: u32, target_h: u32) -> Option<ColorImage> {
    // osu!lazer hashed files in `files/<h>/<h2/>/<sha256>` have NO extension, so guess format from magic bytes!
    let img = image::ImageReader::open(path)
        .ok()?
        .with_guessed_format()
        .ok()?
        .decode()
        .ok()?;
    let tw = target_w.max(1);
    let th = target_h.max(1);
    let (sw, sh) = (img.width().max(1), img.height().max(1));

    let target_aspect = tw as f64 / th as f64;
    let src_aspect = sw as f64 / sh as f64;

    let (crop_w, crop_h) = if src_aspect > target_aspect {
        let cw = (sh as f64 * target_aspect).round() as u32;
        (cw.clamp(1, sw), sh)
    } else {
        let ch = (sw as f64 / target_aspect).round() as u32;
        (sw, ch.clamp(1, sh))
    };

    let crop_x = (sw.saturating_sub(crop_w)) / 2;
    let crop_y = (sh.saturating_sub(crop_h)) / 2;
    let cropped = img.crop_imm(crop_x, crop_y, crop_w, crop_h);
    let resized = cropped.resize_exact(tw, th, FilterType::Triangle);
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
}
