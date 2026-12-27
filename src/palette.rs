use std::fs::File;
use std::io::Read;
use std::os::raw::c_int;

#[derive(Clone, Copy, Debug, Default)]
pub struct PaletteInfo {
    pub accent: (u8, u8, u8),
    pub ambient: (u8, u8, u8),
    /// Average perceived luminance 0..255 (used to auto-tune cinema scrim opacity per wallpaper).
    pub avg_luma: u8,
}

pub fn detect_image_magic(hdr: &[u8]) -> c_int {
    if hdr.len() < 4 {
        return 0;
    }
    if hdr[0] == 0xFF && hdr[1] == 0xD8 && hdr[2] == 0xFF {
        return 1; // JPEG
    }
    if hdr[0] == 0x89 && hdr[1] == 0x50 && hdr[2] == 0x4E && hdr[3] == 0x47 {
        return 2; // PNG
    }
    if hdr.len() >= 12
        && hdr[0] == 0x52
        && hdr[1] == 0x49
        && hdr[2] == 0x46
        && hdr[3] == 0x46
        && hdr[8] == 0x57
        && hdr[9] == 0x45
        && hdr[10] == 0x42
        && hdr[11] == 0x50
    {
        return 3; // WebP
    }
    if hdr[0] == 0x47 && hdr[1] == 0x49 && hdr[2] == 0x46 && hdr[3] == 0x38 {
        return 4; // GIF
    }
    0
}

pub fn image_ext_for_magic(code: c_int) -> Option<&'static str> {
    match code {
        1 => Some(".jpg"),
        2 => Some(".png"),
        3 => Some(".webp"),
        4 => Some(".gif"),
        _ => None,
    }
}

pub fn detect_image_file(path: &str) -> c_int {
    let mut file = match File::open(path) {
        Ok(f) => f,
        Err(_) => return 0,
    };
    let mut hdr = [0u8; 12];
    let n = match file.read(&mut hdr) {
        Ok(n) => n,
        Err(_) => return 0,
    };
    detect_image_magic(&hdr[..n])
}

fn rgb_to_hsv(r: u8, g: u8, b: u8) -> (f32, f32, f32) {
    let rf = r as f32 / 255.0;
    let gf = g as f32 / 255.0;
    let bf = b as f32 / 255.0;
    let max = rf.max(gf).max(bf);
    let min = rf.min(gf).min(bf);
    let d = max - min;
    let s = if max <= 1e-5 { 0.0 } else { d / max };
    let h = if d <= 1e-5 {
        0.0
    } else if (max - rf).abs() < 1e-5 {
        60.0 * (((gf - bf) / d).rem_euclid(6.0))
    } else if (max - gf).abs() < 1e-5 {
        60.0 * (((bf - rf) / d) + 2.0)
    } else {
        60.0 * (((rf - gf) / d) + 4.0)
    };
    (h, s, max)
}

fn hsv_to_rgb(h: f32, s: f32, v: f32) -> (u8, u8, u8) {
    let c = v * s;
    let x = c * (1.0 - (((h / 60.0) % 2.0) - 1.0).abs());
    let m = v - c;
    let (r1, g1, b1) = if h < 60.0 {
        (c, x, 0.0)
    } else if h < 120.0 {
        (x, c, 0.0)
    } else if h < 180.0 {
        (0.0, c, x)
    } else if h < 240.0 {
        (0.0, x, c)
    } else if h < 300.0 {
        (x, 0.0, c)
    } else {
        (c, 0.0, x)
    };
    (
        ((r1 + m).clamp(0.0, 1.0) * 255.0).round() as u8,
        ((g1 + m).clamp(0.0, 1.0) * 255.0).round() as u8,
        ((b1 + m).clamp(0.0, 1.0) * 255.0).round() as u8,
    )
}

pub fn score_rgb_samples(pixels: &[u8], channels: usize) -> PaletteInfo {
    let mut weight = [0.0f32; 24];
    let mut sum_r = [0.0f32; 24];
    let mut sum_g = [0.0f32; 24];
    let mut sum_b = [0.0f32; 24];

    let total_px = pixels.len() / channels.max(1);
    let stride = (total_px / 1600).max(1);
    let mut luma_sum: u64 = 0;
    let mut luma_cnt: u64 = 0;

    let mut i = 0usize;
    while i < total_px {
        let base = i * channels;
        let (r, g, b) = if channels >= 3 {
            (pixels[base], pixels[base + 1], pixels[base + 2])
        } else {
            let l = pixels[base];
            (l, l, l)
        };
        // Rec.709 fast integer luminance
        luma_sum += (r as u64 * 54 + g as u64 * 183 + b as u64 * 19) >> 8;
        luma_cnt += 1;

        let (h, s, v) = rgb_to_hsv(r, g, b);
        if s > 0.18 && v > 0.16 && v < 0.96 {
            let bin = ((h / 15.0) as usize) % 24;
            let w = (s * s) * (0.4 + 0.6 * (1.0 - (v - 0.68).abs()));
            weight[bin] += w;
            sum_r[bin] += r as f32 * w;
            sum_g[bin] += g as f32 * w;
            sum_b[bin] += b as f32 * w;
        }
        i += stride;
    }

    let avg_luma = if luma_cnt > 0 {
        (luma_sum / luma_cnt).min(255) as u8
    } else {
        80
    };

    let mut best_bin = 0usize;
    let mut best_w = 0.0f32;
    for b in 0..24 {
        if weight[b] > best_w {
            best_w = weight[b];
            best_bin = b;
        }
    }

    if best_w <= 0.01 {
        return PaletteInfo {
            accent: (255, 178, 63),
            ambient: (26, 22, 16),
            avg_luma,
        };
    }

    let avg_r = (sum_r[best_bin] / best_w).clamp(0.0, 255.0) as u8;
    let avg_g = (sum_g[best_bin] / best_w).clamp(0.0, 255.0) as u8;
    let avg_b = (sum_b[best_bin] / best_w).clamp(0.0, 255.0) as u8;
    let (h, s, v) = rgb_to_hsv(avg_r, avg_g, avg_b);

    // High-contrast vibrant UI accent that pops crisply on dark glass & cinema scrims
    let acc_s = s.clamp(0.46, 0.80);
    let acc_v = v.clamp(0.86, 0.99);
    let accent = hsv_to_rgb(h, acc_s, acc_v);

    let amb_s = s.clamp(0.28, 0.62);
    let amb_v = 0.16;
    let ambient = hsv_to_rgb(h, amb_s, amb_v);

    PaletteInfo {
        accent,
        ambient,
        avg_luma,
    }
}

pub fn extract_jpeg_palette_bytes(bytes: &[u8]) -> Option<PaletteInfo> {
    if bytes.len() <= 16 || bytes[0] != 0xFF || bytes[1] != 0xD8 {
        return None;
    }
    let mut decoder = zune_jpeg::JpegDecoder::new(bytes);
    let pixels = decoder.decode().ok()?;
    if pixels.is_empty() {
        return None;
    }
    let ch = match decoder.info() {
        Some(info) if info.components == 1 => 1usize,
        _ => 3usize,
    };
    Some(score_rgb_samples(&pixels, ch))
}

pub fn extract_jpeg_palette_path(path: &str) -> Option<PaletteInfo> {
    let bytes = std::fs::read(path).ok()?;
    extract_jpeg_palette_bytes(&bytes)
}
