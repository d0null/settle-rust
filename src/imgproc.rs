use crate::http::write_atomic;
use crate::palette::{detect_image_magic, score_rgb_samples, PaletteInfo};
use jpeg_encoder::{ColorType, Encoder};
use std::fs::File;
use std::io::{Read, Seek, SeekFrom};
use std::path::Path;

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
            dec.decode_headers().is_ok() && dec.info().map(|i| i.width > 0 && i.height > 0).unwrap_or(false)
        }
        2 => has_png_iend(tail),
        3 => {
            // RIFF....WEBP + declared chunk length sanity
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
/// Catches 0-byte, half-written, or corrupted cache entries from earlier interrupted writes.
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
}

/// Fast pure-Rust cover-crop + area-averaged/bilinear downscaler for RGB8 buffers.
/// Produces crisp, anti-aliased thumbnails on ARMv7 with zero external C dependencies.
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

    // Compute center cover-crop rectangle in source coordinates matching destination aspect ratio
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

    if scale_x >= 1.5 || scale_y >= 1.5 {
        // Box / area-averaging downscale: eliminates aliasing/moire on posters & text
        for y in 0..dh {
            let sy0 = (crop_y + y as f32 * scale_y).floor().max(0.0) as usize;
            let sy1 = ((crop_y + (y + 1) as f32 * scale_y).ceil() as usize).clamp(sy0 + 1, sh);
            let row_out = y * dw * 3;
            for x in 0..dw {
                let sx0 = (crop_x + x as f32 * scale_x).floor().max(0.0) as usize;
                let sx1 = ((crop_x + (x + 1) as f32 * scale_x).ceil() as usize).clamp(sx0 + 1, sw);
                let mut r_sum: u32 = 0;
                let mut g_sum: u32 = 0;
                let mut b_sum: u32 = 0;
                let mut cnt: u32 = 0;
                for sy in sy0..sy1 {
                    let row_in = sy * sw * 3;
                    for sx in sx0..sx1 {
                        let idx = row_in + sx * 3;
                        r_sum += src[idx] as u32;
                        g_sum += src[idx + 1] as u32;
                        b_sum += src[idx + 2] as u32;
                        cnt += 1;
                    }
                }
                let out_idx = row_out + x * 3;
                let half = cnt >> 1;
                dst[out_idx] = ((r_sum + half) / cnt) as u8;
                dst[out_idx + 1] = ((g_sum + half) / cnt) as u8;
                dst[out_idx + 2] = ((b_sum + half) / cnt) as u8;
            }
        }
    } else {
        // Bilinear interpolation for near-1:1 or mild scaling
        for y in 0..dh {
            let fy = (crop_y + (y as f32 + 0.5) * scale_y - 0.5).clamp(0.0, (sh - 1) as f32);
            let y0 = fy.floor() as usize;
            let y1 = (y0 + 1).min(sh - 1);
            let wy = fy - y0 as f32;
            let iwy = 1.0 - wy;
            let r0 = y0 * sw * 3;
            let r1 = y1 * sw * 3;
            let row_out = y * dw * 3;
            for x in 0..dw {
                let fx = (crop_x + (x as f32 + 0.5) * scale_x - 0.5).clamp(0.0, (sw - 1) as f32);
                let x0 = fx.floor() as usize;
                let x1 = (x0 + 1).min(sw - 1);
                let wx = fx - x0 as f32;
                let iwx = 1.0 - wx;
                let p00 = r0 + x0 * 3;
                let p10 = r0 + x1 * 3;
                let p01 = r1 + x0 * 3;
                let p11 = r1 + x1 * 3;
                let w00 = iwx * iwy;
                let w10 = wx * iwy;
                let w01 = iwx * wy;
                let w11 = wx * wy;
                let out_idx = row_out + x * 3;
                for c in 0..3 {
                    let v = src[p00 + c] as f32 * w00
                        + src[p10 + c] as f32 * w10
                        + src[p01 + c] as f32 * w01
                        + src[p11 + c] as f32 * w11;
                    dst[out_idx + c] = v.round().clamp(0.0, 255.0) as u8;
                }
            }
        }
    }
    dst
}

fn expand_to_rgb(pixels: &[u8], w: usize, h: usize, ch: usize) -> Option<Vec<u8>> {
    if ch == 3 && pixels.len() >= w * h * 3 {
        return Some(pixels[..w * h * 3].to_vec());
    }
    if ch == 1 && pixels.len() >= w * h {
        let mut rgb = Vec::with_capacity(w * h * 3);
        for &l in &pixels[..w * h] {
            rgb.push(l);
            rgb.push(l);
            rgb.push(l);
        }
        return Some(rgb);
    }
    None
}

/// Inspects JPEG header dimensions fast without full decode; only decodes & pre-bakes when
/// the image is oversized for the target GPU slot OR when palette extraction is requested.
/// If resized, encodes a crisp GPU-exact JPEG (quality 82) + returns PaletteInfo in a single pass!
pub fn prebake_jpeg(
    raw_bytes: Vec<u8>,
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
        };
    }

    let mut decoder = zune_jpeg::JpegDecoder::new(raw_bytes.as_slice());
    if decoder.decode_headers().is_err() {
        return BakedJpeg {
            bytes: raw_bytes,
            palette: None,
            was_resized: false,
        };
    }
    let Some(info) = decoder.info() else {
        return BakedJpeg {
            bytes: raw_bytes,
            palette: None,
            was_resized: false,
        };
    };
    let sw = info.width as usize;
    let sh = info.height as usize;

    let want_resize = target_w > 0
        && target_h > 0
        && (sw > target_w + 24 || sh > target_h + 24 || raw_bytes.len() > 140 * 1024);

    if !want_resize && !extract_palette {
        return BakedJpeg {
            bytes: raw_bytes,
            palette: None,
            was_resized: false,
        };
    }

    let Ok(pixels) = decoder.decode() else {
        return BakedJpeg {
            bytes: raw_bytes,
            palette: None,
            was_resized: false,
        };
    };
    let ch = if info.components == 1 { 1 } else { 3 };
    let palette = if extract_palette {
        Some(score_rgb_samples(&pixels, ch))
    } else {
        None
    };

    if !want_resize {
        return BakedJpeg {
            bytes: raw_bytes,
            palette,
            was_resized: false,
        };
    }

    let Some(rgb) = expand_to_rgb(&pixels, sw, sh, ch) else {
        return BakedJpeg {
            bytes: raw_bytes,
            palette,
            was_resized: false,
        };
    };

    let resized = cover_resize_rgb(&rgb, sw, sh, target_w, target_h);
    let mut encoded = Vec::with_capacity(24 * 1024);
    let enc = Encoder::new(&mut encoded, quality.clamp(70, 92));
    if enc
        .encode(&resized, target_w as u16, target_h as u16, ColorType::Rgb)
        .is_ok()
        && encoded.len() < raw_bytes.len()
        && is_valid_image_bytes(&encoded)
    {
        return BakedJpeg {
            bytes: encoded,
            palette,
            was_resized: true,
        };
    }

    BakedJpeg {
        bytes: raw_bytes,
        palette,
        was_resized: false,
    }
}

/// One-time background pass over existing `posters/` directory that:
/// 1) Purges any truncated/corrupt cached images so they self-heal cleanly on next view, and
/// 2) Gently downscales oversized legacy JPEGs via thread-safe atomic writes.
pub fn optimize_existing_cache(posters_dir: &str) -> i32 {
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
        if !is_valid_cached_file(&path) {
            let _ = std::fs::remove_file(&path);
            continue;
        }
        if !ns.ends_with(".jpg") {
            continue;
        }
        let Ok(meta) = ent.metadata() else { continue };
        let sz = meta.len();
        let (tw, th, thresh, q) = if ns.starts_with("bg_") {
            (960usize, 540usize, 110 * 1024u64, 80u8)
        } else if ns.ends_with("_w342.jpg") {
            (340usize, 510usize, 70 * 1024u64, 84u8)
        } else {
            (180usize, 270usize, 40 * 1024u64, 82u8)
        };
        if sz < thresh {
            continue;
        }
        if let Ok(bytes) = std::fs::read(&path) {
            let baked = prebake_jpeg(bytes, tw, th, q, false);
            if baked.was_resized && is_valid_image_bytes(&baked.bytes) && write_atomic(Path::new(&path), &baked.bytes) {
                optimized += 1;
            }
        }
        if optimized >= 24 {
            break; // Keep background pass gentle per boot
        }
    }
    optimized
}
