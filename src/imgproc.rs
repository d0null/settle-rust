use crate::http::write_atomic;
use crate::palette::{detect_image_magic, inject_stlp_com_marker, score_rgb_samples, PaletteInfo};
use crate::time_ve::now_ms;
use jpeg_encoder::{ColorType, Encoder};
use std::borrow::Cow;
use std::fs::File;
use std::io::{Read, Seek, SeekFrom};
use std::path::Path;
use std::sync::{Mutex, OnceLock};

/// Serializes full-resolution decodes of >1 MP images (e.g., 1080p/4K backdrops) so 4 concurrent
/// prefetch workers NEVER spike +200 MB RAM on a 1 GB Tizen TV!
static LARGE_DECODE_LOCK: OnceLock<Mutex<()>> = OnceLock::new();

const LARGE_IMAGE_PIXEL_THRESHOLD: usize = 1_000_000;
const MAX_SAFE_DECODE_PIXELS: usize = 40_000_000;

fn large_decode_lock() -> &'static Mutex<()> {
    LARGE_DECODE_LOCK.get_or_init(|| Mutex::new(()))
}

fn has_jpeg_eoi(tail: &[u8]) -> bool {
    tail.windows(2).any(|w| w == [0xFF, 0xD9])
}

fn has_png_iend(tail: &[u8]) -> bool {
    tail.windows(4).any(|w| w == b"IEND")
}

/// Validates downloaded/encoded image bytes before caching on disk (rejects truncated/corrupt payloads).
pub fn is_valid_image_bytes(bytes: &[u8]) -> bool {
    if bytes.len() < 128 {
        return false;
    }
    let magic = detect_image_magic(bytes);
    let tail = &bytes[bytes.len().saturating_sub(64)..];
    match magic {
        1 => {
            if !has_jpeg_eoi(tail) {
                return false;
            }
            let mut dec = zune_jpeg::JpegDecoder::new(bytes);
            dec.decode_headers().is_ok()
                && dec
                    .info()
                    .map(|i| {
                        i.width > 0
                            && i.height > 0
                            && (i.width as usize).saturating_mul(i.height as usize) <= MAX_SAFE_DECODE_PIXELS
                    })
                    .unwrap_or(false)
        }
        2 => has_png_iend(tail),
        3 => {
            if bytes.len() < 20 {
                return false;
            }
            let riff_sz = u32::from_le_bytes([bytes[4], bytes[5], bytes[6], bytes[7]]) as usize;
            riff_sz >= 12 && bytes.len() >= riff_sz.min(bytes.len())
        }
        4 => bytes.ends_with(&[0x3B]),
        _ => false,
    }
}

/// Fast O(1) head+tail integrity probe (~0.02 ms) for cached image files on disk.
pub fn is_valid_cached_file(path: &Path) -> bool {
    let Ok(mut f) = File::open(path) else {
        return false;
    };
    let Ok(meta) = f.metadata() else {
        return false;
    };
    let len = meta.len();
    if !meta.is_file() || len < 128 {
        return false;
    }
    let mut head = [0u8; 16];
    if f.read_exact(&mut head).is_err() {
        return false;
    }
    let magic = detect_image_magic(&head);
    if magic == 0 {
        return false;
    }
    let tail_len = (len.min(64)) as usize;
    let mut tail = [0u8; 64];
    if f.seek(SeekFrom::End(-(tail_len as i64))).is_err() {
        return false;
    }
    if f.read_exact(&mut tail[..tail_len]).is_err() {
        return false;
    }
    let t = &tail[..tail_len];
    match magic {
        1 => has_jpeg_eoi(t),
        2 => has_png_iend(t),
        3 => true,
        4 => t.ends_with(&[0x3B]),
        _ => false,
    }
}

/// Result of pre-baking an incoming JPEG into an exact GPU-ready size in native Rust.
pub struct BakedJpeg {
    pub bytes: Vec<u8>,
    pub palette: Option<PaletteInfo>,
    pub was_resized: bool,
    /// True if full JPEG scan decode failed despite valid SOI/SOF/EOI headers (corrupt body!).
    pub corrupt: bool,
}

/// Fast pure-Rust fixed-point cover-crop + area-averaged/bilinear downscaler for RGB8 buffers.
/// Eliminates per-pixel floating-point math and ARMv7 software `__aeabi_uidiv` calls!
pub fn cover_resize_rgb(
    src: &[u8],
    sw: usize,
    sh: usize,
    dw: usize,
    dh: usize,
) -> Vec<u8> {
    let mut dst = vec![0u8; dw * dh * 3];
    if sw == 0 || sh == 0 || dw == 0 || dh == 0 || src.len() < sw * sh * 3 {
        return dst;
    }

    let src_aspect = sw as f32 / sh as f32;
    let dst_aspect = dw as f32 / dh as f32;
    let (crop_x, crop_y, crop_w, crop_h) = if src_aspect > dst_aspect {
        let cw = (sh as f32 * dst_aspect).round().clamp(1.0, sw as f32);
        (((sw as f32 - cw) * 0.5).max(0.0), 0.0f32, cw, sh as f32)
    } else {
        let ch = (sw as f32 / dst_aspect).round().clamp(1.0, sh as f32);
        (0.0f32, ((sh as f32 - ch) * 0.5).max(0.0), sw as f32, ch)
    };

    let scale_x = crop_w / dw as f32;
    let scale_y = crop_h / dh as f32;
    let src_stride = sw * 3;
    let dst_stride = dw * 3;

    if scale_x >= 1.5 || scale_y >= 1.5 {
        // Precompute horizontal source byte ranges once (zero float ops inside y*x loop!)
        let mut x_ranges: Vec<(usize, usize)> = Vec::with_capacity(dw);
        for x in 0..dw {
            let sx0 = (crop_x + x as f32 * scale_x).floor().max(0.0) as usize;
            let sx1 = ((crop_x + (x + 1) as f32 * scale_x).ceil() as usize).clamp(sx0 + 1, sw);
            x_ranges.push((sx0 * 3, sx1 * 3));
        }

        // Box / area-averaging downscale with hoisted fixed-point reciprocal (1 div vs 3 per pixel)
        for y in 0..dh {
            let sy0 = (crop_y + y as f32 * scale_y).floor().max(0.0) as usize;
            let sy1 = ((crop_y + (y + 1) as f32 * scale_y).ceil() as usize).clamp(sy0 + 1, sh);
            let y_cnt = (sy1 - sy0) as u32;
            let row_out = &mut dst[y * dst_stride..(y + 1) * dst_stride];

            for (x, &(bx0, bx1)) in x_ranges.iter().enumerate() {
                let x_cnt = ((bx1 - bx0) / 3) as u32;
                let cnt = y_cnt * x_cnt;
                let mut r_sum: u32 = 0;
                let mut g_sum: u32 = 0;
                let mut b_sum: u32 = 0;

                for sy in sy0..sy1 {
                    let row_in = &src[sy * src_stride + bx0..sy * src_stride + bx1];
                    let mut p = 0usize;
                    while p + 3 <= row_in.len() {
                        r_sum += row_in[p] as u32;
                        g_sum += row_in[p + 1] as u32;
                        b_sum += row_in[p + 2] as u32;
                        p += 3;
                    }
                }

                // Exact reciprocal multiply-shift: avoids 3x software __aeabi_uidiv on ARMv7
                let inv = (((1u64 << 24) + (cnt as u64 - 1)) / cnt as u64) as u64;
                let out_idx = x * 3;
                row_out[out_idx] = (((r_sum as u64 * inv) + (1u64 << 23)) >> 24).min(255) as u8;
                row_out[out_idx + 1] = (((g_sum as u64 * inv) + (1u64 << 23)) >> 24).min(255) as u8;
                row_out[out_idx + 2] = (((b_sum as u64 * inv) + (1u64 << 23)) >> 24).min(255) as u8;
            }
        }
    } else {
        // Pure integer Q8 fixed-point bilinear interpolation (zero float/floor/round in inner loop!)
        let mut x_tabs: Vec<(usize, usize, u32, u32)> = Vec::with_capacity(dw);
        let max_x = (sw - 1) as f32;
        for x in 0..dw {
            let fx = (crop_x + (x as f32 + 0.5) * scale_x - 0.5).clamp(0.0, max_x);
            let x0 = fx.floor() as usize;
            let x1 = (x0 + 1).min(sw - 1);
            let wx = ((fx - x0 as f32) * 256.0 + 0.5) as u32;
            let wx = wx.min(256);
            x_tabs.push((x0 * 3, x1 * 3, 256 - wx, wx));
        }

        let max_y = (sh - 1) as f32;
        for y in 0..dh {
            let fy = (crop_y + (y as f32 + 0.5) * scale_y - 0.5).clamp(0.0, max_y);
            let y0 = fy.floor() as usize;
            let y1 = (y0 + 1).min(sh - 1);
            let wy = (((fy - y0 as f32) * 256.0 + 0.5) as u32).min(256);
            let iwy = 256 - wy;
            let r0 = &src[y0 * src_stride..(y0 + 1) * src_stride];
            let r1 = &src[y1 * src_stride..(y1 + 1) * src_stride];
            let row_out = &mut dst[y * dst_stride..(y + 1) * dst_stride];

            for (x, &(bx0, bx1, iwx, wx)) in x_tabs.iter().enumerate() {
                let w00 = iwx * iwy;
                let w10 = wx * iwy;
                let w01 = iwx * wy;
                let w11 = wx * wy;
                let out_idx = x * 3;
                for c in 0..3 {
                    let v = r0[bx0 + c] as u32 * w00
                        + r0[bx1 + c] as u32 * w10
                        + r1[bx0 + c] as u32 * w01
                        + r1[bx1 + c] as u32 * w11;
                    row_out[out_idx + c] = ((v + 32768) >> 16).min(255) as u8;
                }
            }
        }
    }
    dst
}

/// Zero-clone RGB borrow for 3-channel decoded buffers (saves an entire 24.9 MB copy on 4K JPEGs!).
fn as_rgb_cow(pixels: &[u8], w: usize, h: usize, ch: usize) -> Option<Cow<'_, [u8]>> {
    if ch == 3 && pixels.len() >= w * h * 3 {
        return Some(Cow::Borrowed(&pixels[..w * h * 3]));
    }
    if ch == 1 && pixels.len() >= w * h {
        let mut rgb = Vec::with_capacity(w * h * 3);
        for &l in &pixels[..w * h] {
            rgb.push(l);
            rgb.push(l);
            rgb.push(l);
        }
        return Some(Cow::Owned(rgb));
    }
    None
}

/// Inspects JPEG header dimensions fast without full decode; only decodes & pre-bakes when
/// the image is oversized for the target GPU slot OR when palette extraction is requested.
/// Embeds a 16-byte `STLP` COM palette marker into baked JPEGs so future palette reads take 0.02 ms!
pub fn prebake_jpeg(
    mut raw_bytes: Vec<u8>,
    target_w: usize,
    target_h: usize,
    quality: u8,
    extract_palette: bool,
) -> BakedJpeg {
    if raw_bytes.len() <= 16 || raw_bytes[0] != 0xFF || raw_bytes[1] != 0xD8 {
        return BakedJpeg {
            bytes: raw_bytes,
            palette: None,
            was_resized: false,
            corrupt: false,
        };
    }

    let mut decoder = zune_jpeg::JpegDecoder::new(raw_bytes.as_slice());
    if decoder.decode_headers().is_err() {
        return BakedJpeg {
            bytes: raw_bytes,
            palette: None,
            was_resized: false,
            corrupt: true,
        };
    }
    let Some(info) = decoder.info() else {
        return BakedJpeg {
            bytes: raw_bytes,
            palette: None,
            was_resized: false,
            corrupt: true,
        };
    };
    let sw = info.width as usize;
    let sh = info.height as usize;
    let total_px = sw.saturating_mul(sh);
    if total_px == 0 || total_px > MAX_SAFE_DECODE_PIXELS {
        return BakedJpeg {
            bytes: raw_bytes,
            palette: None,
            was_resized: false,
            corrupt: total_px == 0,
        };
    }

    // Only resize when pixel dimensions actually exceed target (+24 px slack) — prevents infinite
    // generation-loss re-encoding of already-exact 960x540 JPEGs > 140 KB!
    let dim_oversized = target_w > 0 && target_h > 0 && (sw > target_w + 24 || sh > target_h + 24);
    let bytes_huge = target_w > 0 && target_h > 0 && raw_bytes.len() > 260 * 1024;
    let want_resize = dim_oversized || bytes_huge;

    if !want_resize && !extract_palette {
        return BakedJpeg {
            bytes: raw_bytes,
            palette: None,
            was_resized: false,
            corrupt: false,
        };
    }

    // Fast path: when only palette is requested and image doesn't need resize, use DC-only palette
    // decoder (<16 KB RAM, 5x-118x faster) and inject STLP COM marker directly without full decode!
    if !want_resize && extract_palette {
        if let Some(pal) = crate::palette::extract_jpeg_palette_bytes(&raw_bytes) {
            inject_stlp_com_marker(&mut raw_bytes, pal);
            return BakedJpeg {
                bytes: raw_bytes,
                palette: Some(pal),
                was_resized: false,
                corrupt: false,
            };
        }
    }

    // Gate concurrent >1 MP decodes so 4 parallel prefetch workers never spike +200 MB on a 1 GB TV
    let _large_guard = if total_px > LARGE_IMAGE_PIXEL_THRESHOLD {
        large_decode_lock().lock().ok()
    } else {
        None
    };

    let Ok(pixels) = decoder.decode() else {
        // Corrupt scan body despite valid SOI/SOF/EOI headers: mark corrupt so caller rejects it!
        return BakedJpeg {
            bytes: raw_bytes,
            palette: None,
            was_resized: false,
            corrupt: true,
        };
    };
    let ch = if info.components == 1 { 1 } else { 3 };
    let pal_computed = score_rgb_samples(&pixels, ch);
    let palette = if extract_palette { Some(pal_computed) } else { None };

    if !want_resize {
        drop(pixels);
        inject_stlp_com_marker(&mut raw_bytes, pal_computed);
        return BakedJpeg {
            bytes: raw_bytes,
            palette,
            was_resized: false,
            corrupt: false,
        };
    }

    let Some(rgb) = as_rgb_cow(&pixels, sw, sh, ch) else {
        return BakedJpeg {
            bytes: raw_bytes,
            palette,
            was_resized: false,
            corrupt: false,
        };
    };

    let resized = cover_resize_rgb(&rgb, sw, sh, target_w, target_h);
    // Drop decoded source pixels & release large-decode gate BEFORE JPEG encoding!
    drop(rgb);
    drop(pixels);
    drop(_large_guard);

    let mut encoded = Vec::with_capacity(24 * 1024);
    let enc = Encoder::new(&mut encoded, quality.clamp(70, 92));
    if enc
        .encode(&resized, target_w as u16, target_h as u16, ColorType::Rgb)
        .is_ok()
    {
        inject_stlp_com_marker(&mut encoded, pal_computed);
        // Require >=20% size reduction if pixel dimensions were already within target (stops infinite re-encode!)
        let size_ok = if dim_oversized {
            encoded.len() < raw_bytes.len()
        } else {
            encoded.len().saturating_mul(100) <= raw_bytes.len().saturating_mul(80)
        };
        if size_ok && is_valid_image_bytes(&encoded) {
            return BakedJpeg {
                bytes: encoded,
                palette,
                was_resized: true,
                corrupt: false,
            };
        }
    }

    BakedJpeg {
        bytes: raw_bytes,
        palette,
        was_resized: false,
        corrupt: false,
    }
}

/// Periodic background pass over `posters/` (gated to once per 24h via `.opt_stamp` so steady boots pay 0 ms):
/// 1) Purges any truncated/corrupt cached files, and
/// 2) Gently downscales legacy oversized JPEGs without ever re-encoding already-sized images.
pub fn optimize_existing_cache(posters_dir: &str) -> i32 {
    if posters_dir.is_empty() {
        return 0;
    }
    let stamp = Path::new(posters_dir).join(".opt_stamp");
    if let Ok(meta) = std::fs::metadata(&stamp) {
        if let Ok(mod_t) = meta.modified() {
            if let Ok(age) = std::time::SystemTime::now().duration_since(mod_t) {
                if age.as_secs() < 24 * 3600 {
                    return 0;
                }
            }
        }
    }

    let Ok(rd) = std::fs::read_dir(posters_dir) else {
        return 0;
    };
    let mut optimized = 0i32;
    for ent in rd.flatten() {
        let path = ent.path();
        let name = ent.file_name();
        let ns = name.to_string_lossy();
        if !(ns.ends_with(".jpg") || ns.ends_with(".png") || ns.ends_with(".webp") || ns.ends_with(".gif")) {
            continue;
        }
        let Ok(meta) = ent.metadata() else { continue };
        let sz = meta.len();
        if sz < 128 {
            let _ = std::fs::remove_file(&path);
            continue;
        }
        if !ns.ends_with(".jpg") {
            continue;
        }
        let (tw, th, thresh, q) = if ns.starts_with("bg_") {
            (960usize, 540usize, 180 * 1024u64, 80u8)
        } else if ns.ends_with("_w342.jpg") {
            (340usize, 510usize, 85 * 1024u64, 84u8)
        } else {
            (180usize, 270usize, 50 * 1024u64, 82u8)
        };
        if sz < thresh {
            continue;
        }
        if !is_valid_cached_file(&path) {
            let _ = std::fs::remove_file(&path);
            continue;
        }
        if let Ok(bytes) = std::fs::read(&path) {
            let baked = prebake_jpeg(bytes, tw, th, q, false);
            if baked.corrupt {
                let _ = std::fs::remove_file(&path);
                continue;
            }
            if baked.was_resized && is_valid_image_bytes(&baked.bytes) && write_atomic(Path::new(&path), &baked.bytes) {
                optimized += 1;
            }
        }
        if optimized >= 24 {
            break;
        }
    }
    let _ = std::fs::write(&stamp, now_ms().to_string());
    optimized
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::palette::{extract_jpeg_palette_bytes, read_stlp_marker};

    fn make_test_jpeg(w: usize, h: usize, quality: u8) -> Vec<u8> {
        let mut rgb = Vec::with_capacity(w * h * 3);
        for y in 0..h {
            for x in 0..w {
                rgb.push(((x * 3 + y * 5 + 40) & 255) as u8);
                rgb.push(((x * 2 + y * 7 + 120) & 255) as u8);
                rgb.push((((x ^ y) * 11 + 20) & 255) as u8);
            }
        }
        let mut out = Vec::new();
        Encoder::new(&mut out, quality)
            .encode(&rgb, w as u16, h as u16, ColorType::Rgb)
            .unwrap();
        out
    }

    #[test]
    fn test_prebake_embeds_stlp_and_is_idempotent() {
        let raw = make_test_jpeg(600, 900, 92);
        let b1 = prebake_jpeg(raw, 180, 270, 82, true);
        assert!(!b1.corrupt);
        assert!(b1.was_resized);
        let embedded = read_stlp_marker(&b1.bytes).expect("STLP marker must be embedded");
        assert_eq!(Some(embedded), b1.palette);
        assert_eq!(extract_jpeg_palette_bytes(&b1.bytes), b1.palette);

        // Second pass on already-exact 180x270 must NOT re-encode!
        let b2 = prebake_jpeg(b1.bytes.clone(), 180, 270, 82, false);
        assert!(!b2.was_resized, "already-sized JPEG must not re-encode!");
        assert_eq!(b2.bytes.len(), b1.bytes.len());
    }

    #[test]
    fn test_corrupt_jpeg_body_is_flagged_corrupt() {
        let mut raw = make_test_jpeg(400, 400, 85);
        // Keep SOI + headers + EOI intact, corrupt middle entropy scan (matches real-world truncated/corrupt CDN body)
        let mid = raw.len() / 2;
        let end = (mid + 4096).min(raw.len().saturating_sub(64));
        for (idx, b) in raw[mid..end].iter_mut().enumerate() {
            *b = if idx % 2 == 0 { 0xFF } else { 0x00 };
        }
        let baked = prebake_jpeg(raw, 180, 270, 82, false);
        assert!(baked.corrupt, "corrupt JPEG scan must be rejected!");
    }

    #[test]
    fn test_bilinear_fixed_point_accuracy() {
        // 1280x720 -> 960x540 (scale 1.333 < 1.5 -> bilinear path)
        let w = 128usize;
        let h = 72usize;
        let mut src = Vec::with_capacity(w * h * 3);
        for y in 0..h {
            for x in 0..w {
                src.push((x * 2) as u8);
                src.push((y * 3) as u8);
                src.push(((x + y) & 255) as u8);
            }
        }
        let dst = cover_resize_rgb(&src, w, h, 96, 54);
        assert_eq!(dst.len(), 96 * 54 * 3);
        assert!(dst.iter().any(|&v| v > 100));
    }
}
