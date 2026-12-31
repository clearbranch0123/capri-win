//! Lazy PNG sprite-sheet loader & premultiplied Pixmap cache for `capri-avatar-win`.
//!
//! Preloads only `idle` and `blink` at startup to keep startup latency and RAM minimal;
//! all remaining poses/animations decode lazily on first transition.

use std::collections::HashMap;
use std::env;
use std::fs::File;
use std::io::BufReader;
use std::path::{Path, PathBuf};

use serde::Deserialize;
use tiny_skia::{FilterQuality, Pixmap, PixmapPaint, PremultipliedColorU8, Transform};

pub const DEFAULT_TARGET_W: u32 = 190;
pub const DEFAULT_TARGET_H: u32 = 304;

#[derive(Debug, Clone, Deserialize)]
struct PoseManifestEntry {
    file: Option<String>,
    frames: Option<u32>,
    cell_w: Option<u32>,
    fps: Option<f32>,
    #[serde(skip)]
    base_dir: Option<PathBuf>,
}

const CORE_SPECS: &[(&str, &str, u32, u32)] = &[
    ("idle", "idle.png", 24, 240),
    ("blink", "blink.png", 4, 240),
    ("blink_glitch", "blink_glitch.png", 4, 240),
    ("mouth", "mouth.png", 5, 240),
    ("glitch", "glitch.png", 10, 240),
    ("sleep", "sleep.png", 16, 240),
    ("wake", "wake.png", 13, 240),
    ("perch", "perch.png", 60, 240),
    ("perch_music", "perch_music.png", 60, 240),
];

const OPTIONAL_SLOTS: &[(&str, &str)] = &[
    ("drag", "drag.png"),
    ("fall", "fall.png"),
    ("splat", "splat.png"),
    ("lounge", "lounge.png"),
    ("walk", "walk.png"),
];

pub fn default_user_skins_dir() -> PathBuf {
    if let Ok(cfg_dir) = env::var("CAPRI_CONFIG_DIR") {
        let trimmed = cfg_dir.trim();
        if !trimmed.is_empty() {
            return PathBuf::from(trimmed).join("skins");
        }
    }
    if let Ok(appdata) = env::var("APPDATA") {
        let trimmed = appdata.trim();
        if !trimmed.is_empty() {
            return PathBuf::from(trimmed).join("Capri").join("skins");
        }
    }
    PathBuf::from("skins")
}

pub fn default_user_sprites_dir() -> PathBuf {
    if let Ok(cfg_dir) = env::var("CAPRI_CONFIG_DIR") {
        let trimmed = cfg_dir.trim();
        if !trimmed.is_empty() {
            return PathBuf::from(trimmed).join("sprites");
        }
    }
    if let Ok(appdata) = env::var("APPDATA") {
        let trimmed = appdata.trim();
        if !trimmed.is_empty() {
            return PathBuf::from(trimmed).join("Capri").join("sprites");
        }
    }
    PathBuf::from("sprites")
}

pub fn resolve_bundled_sprites_dir(cli_override: Option<&Path>) -> PathBuf {
    if let Some(p) = cli_override {
        if p.is_dir() {
            return p.to_path_buf();
        }
    }
    if let Ok(exe) = env::current_exe() {
        if let Some(dir) = exe.parent() {
            for rel in [
                "capri/assets/sprites_v2",
                "_internal/capri/assets/sprites_v2",
                "assets/sprites_v2",
                "../../../capri/assets/sprites_v2",
                "../../../../capri/assets/sprites_v2",
            ] {
                let cand = dir.join(rel);
                if cand.is_dir() {
                    return cand;
                }
            }
        }
    }
    PathBuf::from("capri/assets/sprites_v2")
}

pub struct SpriteStore {
    bundled_dir: PathBuf,
    user_dir: PathBuf,
    target_w: u32,
    target_h: u32,
    cache: HashMap<String, Vec<Pixmap>>,
    manifest: HashMap<String, PoseManifestEntry>,
    slot_tick_divs: HashMap<String, u64>,
}

impl SpriteStore {
    pub fn new(bundled_dir: PathBuf, user_dir: Option<PathBuf>) -> Self {
        let resolved_user = user_dir.unwrap_or_else(default_user_sprites_dir);
        let mut store = Self {
            bundled_dir,
            user_dir: resolved_user,
            target_w: DEFAULT_TARGET_W,
            target_h: DEFAULT_TARGET_H,
            cache: HashMap::new(),
            manifest: HashMap::new(),
            slot_tick_divs: HashMap::new(),
        };
        store.reload();
        store
    }

    pub fn reload(&mut self) {
        self.cache.clear();
        self.slot_tick_divs.clear();
        self.manifest = self.load_manifest();
        // Preload ONLY always-visible startup sheets (`idle` + `blink`)
        let _ = self.get_slot("idle");
        let _ = self.get_slot("blink");
    }

    pub fn set_skin(&mut self, skin_id: &str) {
        let clean = skin_id.trim();
        let next_dir = if clean.is_empty() || clean.eq_ignore_ascii_case("default") {
            default_user_sprites_dir()
        } else if clean.len() <= 64
            && clean
                .bytes()
                .all(|b| b.is_ascii_alphanumeric() || b == b'-' || b == b'_')
        {
            default_user_skins_dir().join(clean)
        } else {
            return;
        };
        if next_dir == self.user_dir {
            return;
        }
        self.user_dir = next_dir;
        self.reload();
    }

    pub fn set_target_scale(&mut self, scale: f32) {
        let s = scale.clamp(0.65, 1.35);
        let nw = ((DEFAULT_TARGET_W as f32) * s).round().max(96.0) as u32;
        let nh = ((DEFAULT_TARGET_H as f32) * s).round().max(152.0) as u32;
        if nw == self.target_w && nh == self.target_h {
            return;
        }
        self.target_w = nw;
        self.target_h = nh;
        self.reload();
    }

    #[cfg(test)]
    pub fn cached_slot_count(&self) -> usize {
        self.cache.len()
    }

    pub fn slot_tick_div(&self, slot: &str, default_div: u64) -> u64 {
        self.slot_tick_divs
            .get(slot)
            .copied()
            .unwrap_or(default_div)
            .max(1)
    }

    pub fn get_slot(&mut self, slot: &str) -> &[Pixmap] {
        if !self.cache.contains_key(slot) {
            let frames = self.load_slot_uncached(slot);
            self.cache.insert(slot.to_string(), frames);
        }
        self.cache.get(slot).map(Vec::as_slice).unwrap_or(&[])
    }

    fn load_manifest(&self) -> HashMap<String, PoseManifestEntry> {
        let mut out = HashMap::new();
        for base in [&self.bundled_dir, &self.user_dir] {
            // Support both flat `poses.json` and skin-template `manifest.json` (`{ "poses": { ... } }`)
            for (fname, nested) in [("poses.json", false), ("manifest.json", true)] {
                let path = base.join(fname);
                let Ok(raw) = std::fs::read_to_string(&path) else {
                    continue;
                };
                if nested {
                    let Ok(val) = serde_json::from_str::<serde_json::Value>(&raw) else {
                        continue;
                    };
                    let Some(poses_val) = val.get("poses") else {
                        continue;
                    };
                    let Ok(parsed) =
                        serde_json::from_value::<HashMap<String, PoseManifestEntry>>(poses_val.clone())
                    else {
                        continue;
                    };
                    for (k, mut entry) in parsed {
                        entry.base_dir = Some(base.clone());
                        out.insert(k.trim().to_ascii_lowercase(), entry);
                    }
                } else {
                    let Ok(parsed) = serde_json::from_str::<HashMap<String, PoseManifestEntry>>(&raw)
                    else {
                        continue;
                    };
                    for (k, mut entry) in parsed {
                        entry.base_dir = Some(base.clone());
                        out.insert(k.trim().to_ascii_lowercase(), entry);
                    }
                }
            }
        }
        out
    }

    fn resolve_sprite_path(&self, filename: &str, base_dir: Option<&Path>) -> Option<PathBuf> {
        // Strictly allow single-component relative filenames (blocks `..\`, absolute, and UNC escapes)
        let mut comps = Path::new(filename).components();
        match (comps.next(), comps.next()) {
            (Some(std::path::Component::Normal(_)), None) => {}
            _ => return None,
        }
        if let Some(base) = base_dir {
            let cand = base.join(filename);
            if cand.is_file() {
                return Some(cand);
            }
        }
        let user_cand = self.user_dir.join(filename);
        if user_cand.is_file() {
            return Some(user_cand);
        }
        let bundled_cand = self.bundled_dir.join(filename);
        if bundled_cand.is_file() {
            return Some(bundled_cand);
        }
        None
    }

    fn load_slot_uncached(&mut self, slot: &str) -> Vec<Pixmap> {
        let manifest_entry = self.manifest.get(slot).cloned();
        let entry_is_user = manifest_entry
            .as_ref()
            .and_then(|e| e.base_dir.as_deref())
            .is_some_and(|d| d == self.user_dir.as_path());

        // Zero-config user drop-in PNG takes precedence over bundled poses.json entries
        if !entry_is_user {
            let user_dropin = self.user_dir.join(format!("{slot}.png"));
            if user_dropin.is_file() {
                let frames = slice_auto_sheet(&user_dropin, self.target_w, self.target_h);
                if !frames.is_empty() {
                    return frames;
                }
            }
        }

        if let Some(entry) = manifest_entry {
            if let Some(fname) = entry.file.as_deref() {
                // If the manifest entry came from a user skin pack, only apply it when the referenced
                // file actually exists in user_dir; otherwise fall through cleanly to bundled defaults
                // so leftover template entries in manifest.json never corrupt bundled sprite slicing.
                let resolved_path = if entry_is_user {
                    let mut comps = Path::new(fname).components();
                    match (comps.next(), comps.next()) {
                        (Some(std::path::Component::Normal(_)), None) => {
                            let cand = self.user_dir.join(fname);
                            if cand.is_file() { Some(cand) } else { None }
                        }
                        _ => None,
                    }
                } else {
                    self.resolve_sprite_path(fname, entry.base_dir.as_deref())
                };
                if let Some(path) = resolved_path {
                    let count = entry.frames.unwrap_or(1).max(1);
                    let cw = entry.cell_w.unwrap_or(240);
                    let frames = slice_fixed_sheet(&path, count, cw, self.target_w, self.target_h);
                    if !frames.is_empty() {
                        if let Some(fps) = entry.fps {
                            if fps > 0.1 {
                                let div = (60.0 / fps).round().max(1.0) as u64;
                                self.slot_tick_divs.insert(slot.to_string(), div);
                            }
                        }
                        return frames;
                    }
                }
            }
        }

        if let Some(&(_, fname, count, cw)) = CORE_SPECS.iter().find(|&&(k, _, _, _)| k == slot) {
            if let Some(path) = self.resolve_sprite_path(fname, None) {
                let frames = slice_fixed_sheet(&path, count, cw, self.target_w, self.target_h);
                if !frames.is_empty() {
                    return frames;
                }
            }
            // Explicit bundled fallback if a corrupt user PNG shadowed the bundled default
            let bundled_path = self.bundled_dir.join(fname);
            if bundled_path.is_file() {
                return slice_fixed_sheet(&bundled_path, count, cw, self.target_w, self.target_h);
            }
        }

        if let Some(&(_, fname)) = OPTIONAL_SLOTS.iter().find(|&&(k, _)| k == slot) {
            if let Some(path) = self.resolve_sprite_path(fname, None) {
                let frames = slice_auto_sheet(&path, self.target_w, self.target_h);
                if !frames.is_empty() {
                    return frames;
                }
            }
            let bundled_path = self.bundled_dir.join(fname);
            if bundled_path.is_file() {
                return slice_auto_sheet(&bundled_path, self.target_w, self.target_h);
            }
        }

        Vec::new()
    }
}

fn decode_png_pixmap(path: &Path) -> Option<Pixmap> {
    const MAX_PNG_W: u32 = 32768;
    const MAX_PNG_H: u32 = 2048;
    const MAX_PNG_PIXELS: u64 = 33_554_432; // 32M pixels (~128 MB RGBA cap, allows up to 60x240x384 sheets)

    let file = File::open(path).ok()?;
    let mut decoder = png::Decoder::new(BufReader::new(file));
    decoder.set_transformations(png::Transformations::EXPAND | png::Transformations::STRIP_16);
    let mut reader = decoder.read_info().ok()?;
    let header = reader.info();
    if header.width == 0
        || header.height == 0
        || header.width > MAX_PNG_W
        || header.height > MAX_PNG_H
        || (header.width as u64).saturating_mul(header.height as u64) > MAX_PNG_PIXELS
    {
        return None;
    }
    let mut buf = vec![0u8; reader.output_buffer_size()];
    let info = reader.next_frame(&mut buf).ok()?;
    let raw = &buf[..info.buffer_size()];
    let w = info.width;
    let h = info.height;
    if w == 0 || h == 0 {
        return None;
    }

    let mut pm = Pixmap::new(w, h)?;
    let dst = pm.pixels_mut();
    match info.color_type {
        png::ColorType::Rgba => {
            for (i, px) in raw.as_chunks::<4>().0.iter().enumerate() {
                dst[i] = premul_rgba(px[0], px[1], px[2], px[3]);
            }
        }
        png::ColorType::Rgb => {
            for (i, px) in raw.as_chunks::<3>().0.iter().enumerate() {
                dst[i] = PremultipliedColorU8::from_rgba(px[0], px[1], px[2], 255)?;
            }
        }
        png::ColorType::GrayscaleAlpha => {
            for (i, px) in raw.as_chunks::<2>().0.iter().enumerate() {
                dst[i] = premul_rgba(px[0], px[0], px[0], px[1]);
            }
        }
        png::ColorType::Grayscale => {
            for (i, &g) in raw.iter().enumerate() {
                dst[i] = PremultipliedColorU8::from_rgba(g, g, g, 255)?;
            }
        }
        _ => return None,
    }
    Some(pm)
}

#[inline]
fn premul_rgba(r: u8, g: u8, b: u8, a: u8) -> PremultipliedColorU8 {
    let af = a as u16;
    let pr = ((r as u16 * af + 127) / 255) as u8;
    let pg = ((g as u16 * af + 127) / 255) as u8;
    let pb = ((b as u16 * af + 127) / 255) as u8;
    PremultipliedColorU8::from_rgba(pr, pg, pb, a).unwrap_or(PremultipliedColorU8::TRANSPARENT)
}

fn crop_and_scale(sheet: &Pixmap, src_x: u32, src_w: u32, target_w: u32, target_h: u32) -> Option<Pixmap> {
    let src_h = sheet.height();
    let crop_w = src_w.min(sheet.width().saturating_sub(src_x));
    if crop_w == 0 || src_h == 0 {
        return None;
    }
    let mut cell = Pixmap::new(crop_w, src_h)?;
    let sheet_w = sheet.width() as usize;
    let src_pixels = sheet.pixels();
    let dst_pixels = cell.pixels_mut();
    for y in 0..src_h as usize {
        let src_start = y * sheet_w + src_x as usize;
        let dst_start = y * crop_w as usize;
        dst_pixels[dst_start..dst_start + crop_w as usize]
            .copy_from_slice(&src_pixels[src_start..src_start + crop_w as usize]);
    }

    let mut out = Pixmap::new(target_w, target_h)?;
    let scale = (target_w as f32 / crop_w as f32).min(target_h as f32 / src_h as f32);
    let draw_w = crop_w as f32 * scale;
    let draw_h = src_h as f32 * scale;
    let off_x = (target_w as f32 - draw_w) * 0.5;
    let off_y = target_h as f32 - draw_h;

    let paint = PixmapPaint {
        opacity: 1.0,
        blend_mode: tiny_skia::BlendMode::SourceOver,
        quality: FilterQuality::Bilinear,
    };
    let ts = Transform::from_scale(scale, scale).post_translate(off_x, off_y);
    out.draw_pixmap(0, 0, cell.as_ref(), &paint, ts, None);
    Some(out)
}

fn slice_fixed_sheet(path: &Path, count: u32, cell_w: u32, target_w: u32, target_h: u32) -> Vec<Pixmap> {
    let Some(sheet) = decode_png_pixmap(path) else {
        return Vec::new();
    };
    let req_count = count.clamp(1, 256).min(sheet.width().max(1));
    let needed_w = cell_w.saturating_mul(req_count);
    let (actual_count, cw) = if cell_w > 0 && needed_w <= sheet.width() {
        (req_count, cell_w)
    } else if cell_w > 0 && sheet.width() < needed_w {
        // Gracefully handle static 1-frame PNGs (e.g. 240x384) even if manifest.json kept a higher frame count
        let fit = (sheet.width() / cell_w).clamp(1, 256);
        (fit, (sheet.width() / fit).max(1))
    } else {
        (req_count, (sheet.width() / req_count).max(1))
    };
    let mut out = Vec::with_capacity(actual_count as usize);
    for i in 0..actual_count {
        if let Some(frame) = crop_and_scale(&sheet, i * cw, cw, target_w, target_h) {
            out.push(frame);
        }
    }
    out
}

fn slice_auto_sheet(path: &Path, target_w: u32, target_h: u32) -> Vec<Pixmap> {
    let Some(sheet) = decode_png_pixmap(path) else {
        return Vec::new();
    };
    let h = sheet.height().max(1);
    let approx_cell = ((h as f32) * (240.0 / 384.0)).round().max(1.0) as u32;
    let count = (sheet.width() / approx_cell).clamp(1, 256);
    let cw = (sheet.width() / count).max(1);
    let mut out = Vec::with_capacity(count as usize);
    for i in 0..count {
        if let Some(frame) = crop_and_scale(&sheet, i * cw, cw, target_w, target_h) {
            out.push(frame);
        }
    }
    out
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn lazy_sprite_store_preloads_only_idle_and_blink() {
        let bundled = PathBuf::from(env!("CARGO_MANIFEST_DIR"))
            .join("..")
            .join("..")
            .join("capri")
            .join("assets")
            .join("sprites_v2");
        if !bundled.is_dir() {
            return;
        }
        let mut store = SpriteStore::new(bundled, Some(PathBuf::from("__nonexistent__")));
        assert_eq!(store.cached_slot_count(), 2);
        assert!(!store.get_slot("idle").is_empty());
        assert!(!store.get_slot("blink").is_empty());
        assert!(!store.get_slot("perch").is_empty());
        assert_eq!(store.cached_slot_count(), 3);

        // Verify all core sheets (including indexed-palette dance/perch/perch_music)
        // decode cleanly with transparent corners and distinct animated frames.
        for (slot, expected_min) in [
            ("idle", 16usize),
            ("blink", 4),
            ("blink_glitch", 4),
            ("mouth", 5),
            ("glitch", 10),
            ("drag", 16),
            ("sleep", 16),
            ("wake", 13),
            ("perch", 60),
            ("perch_music", 60),
        ] {
            let frames = store.get_slot(slot);
            assert!(
                frames.len() >= expected_min,
                "slot {slot} expected >= {expected_min} frames, got {}",
                frames.len()
            );
            assert_eq!(
                frames[0].pixel(0, 0).unwrap().alpha(),
                0,
                "slot {slot} top-left corner should be transparent"
            );
            if slot != "mouth" {
                let mid = frames.len() / 2;
                assert_ne!(
                    frames[0].data(),
                    frames[mid].data(),
                    "slot {slot} frame 0 and frame {mid} must differ"
                );
            }
        }
    }
}
