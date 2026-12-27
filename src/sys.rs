use std::fs::File;
use std::io::Read;
use std::os::raw::c_int;
use std::time::UNIX_EPOCH;

pub fn fnv1a64(bytes: &[u8]) -> u64 {
    let mut h: u64 = 14695981039346656037;
    for &b in bytes {
        h ^= b as u64;
        h = h.wrapping_mul(1099511628211);
    }
    h
}

pub fn rss_mb_x10() -> c_int {
    let mut file = match File::open("/proc/self/statm") {
        Ok(f) => f,
        Err(_) => return 0,
    };
    let mut buf = [0u8; 128];
    let n = match file.read(&mut buf) {
        Ok(n) if n > 0 => n,
        _ => return 0,
    };
    let s = match std::str::from_utf8(&buf[..n]) {
        Ok(s) => s,
        Err(_) => return 0,
    };
    let mut parts = s.split_whitespace();
    let _size = parts.next();
    if let Some(res_pages) = parts.next().and_then(|v| v.parse::<u64>().ok()) {
        let mb10 = (res_pages * 4096 * 10) / (1024 * 1024);
        return mb10 as c_int;
    }
    0
}

pub fn parse_mem_available_mb(data: &[u8]) -> Option<c_int> {
    const PREFIX: &[u8] = b"MemAvailable:";
    for line in data.split(|&b| b == b'\n') {
        if let Some(rest) = line.strip_prefix(PREFIX) {
            let mut kb: u64 = 0;
            let mut seen_digit = false;
            for &b in rest {
                if b.is_ascii_digit() {
                    seen_digit = true;
                    kb = kb.saturating_mul(10).saturating_add((b - b'0') as u64);
                } else if seen_digit {
                    break;
                }
            }
            if seen_digit {
                return Some((kb / 1024) as c_int);
            }
        }
    }
    None
}

pub fn free_mem_mb() -> c_int {
    let mut file = match File::open("/proc/meminfo") {
        Ok(f) => f,
        Err(_) => return -1,
    };
    let mut buf = [0u8; 512];
    let n = match file.read(&mut buf) {
        Ok(n) if n > 0 => n,
        _ => return -1,
    };
    parse_mem_available_mb(&buf[..n]).unwrap_or(-1)
}

pub fn soc_temp_x10() -> c_int {
    const PATHS: [&str; 3] = [
        "/sys/class/thermal/thermal_zone0/temp",
        "/sys/class/thermal/thermal_zone1/temp",
        "/sys/devices/virtual/thermal/thermal_zone0/temp",
    ];
    for p in PATHS {
        if let Ok(mut f) = File::open(p) {
            let mut buf = [0u8; 32];
            if let Ok(n) = f.read(&mut buf) {
                let s = std::str::from_utf8(&buf[..n]).unwrap_or("").trim();
                if let Ok(raw) = s.parse::<i64>() {
                    let x10 = if raw > 1000 { (raw / 100) as c_int } else { (raw * 10) as c_int };
                    if (100..=1200).contains(&x10) {
                        return x10;
                    }
                }
            }
        }
    }
    -1
}

pub fn uptime_mins() -> c_int {
    let mut f = match File::open("/proc/uptime") {
        Ok(f) => f,
        Err(_) => return -1,
    };
    let mut buf = [0u8; 64];
    let n = match f.read(&mut buf) {
        Ok(n) if n > 0 => n,
        _ => return -1,
    };
    let mut secs: u64 = 0;
    let mut seen = false;
    for &b in &buf[..n] {
        if b.is_ascii_digit() {
            seen = true;
            secs = secs.saturating_mul(10).saturating_add((b - b'0') as u64);
        } else {
            break;
        }
    }
    if seen { (secs / 60) as c_int } else { -1 }
}

pub fn prune_cache_dir(dir_str: &str, max_files: c_int, keep_files: c_int, max_bytes: i64) -> c_int {
    let rd = match std::fs::read_dir(dir_str) {
        Ok(r) => r,
        Err(_) => return 0,
    };
    let now_secs = std::time::SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_secs())
        .unwrap_or(0);
    let mut deleted: c_int = 0;
    let mut entries: Vec<(std::path::PathBuf, bool, u64, u64)> = Vec::new();
    let mut total_bytes: u64 = 0;

    for ent in rd.flatten() {
        let path = ent.path();
        let name = ent.file_name();
        let ns = name.to_string_lossy();
        let meta = match ent.metadata() {
            Ok(m) if m.is_file() => m,
            _ => continue,
        };
        let sz = meta.len();
        let mt = meta
            .modified()
            .ok()
            .and_then(|t| t.duration_since(UNIX_EPOCH).ok())
            .map(|d| d.as_secs())
            .unwrap_or(0);
        // Only remove stale .tmp* remnants (>60s old) so we never kill an active atomic write!
        if ns.contains(".tmp") {
            if now_secs.saturating_sub(mt) > 60 && std::fs::remove_file(&path).is_ok() {
                deleted += 1;
            }
            continue;
        }
        if ns.starts_with("ext_") && ns.ends_with(".webp") {
            if std::fs::remove_file(&path).is_ok() {
                deleted += 1;
            }
            continue;
        }
        if !(ns.ends_with(".jpg") || ns.ends_with(".webp") || ns.ends_with(".png") || ns.ends_with(".gif")) {
            continue;
        }
        // Purge 0-byte / severely truncated files immediately
        if sz < 128 {
            if std::fs::remove_file(&path).is_ok() {
                deleted += 1;
            }
            continue;
        }
        let is_art = ns.starts_with("art_");
        total_bytes = total_bytes.saturating_add(sz);
        entries.push((path, is_art, mt, sz));
    }

    let max_f = if max_files > 0 { max_files as usize } else { usize::MAX };
    let keep_f = if keep_files > 0 { (keep_files as usize).min(max_f) } else { max_f };
    let max_b = if max_bytes > 0 { max_bytes as u64 } else { u64::MAX };

    if entries.len() <= max_f && total_bytes <= max_b {
        return deleted;
    }

    // Evict older non-Continue-Watching files first; keep active art_* posters last
    entries.sort_unstable_by_key(|e| (e.1, e.2));
    let need_count_prune = entries.len() > max_f;
    let mut rem_count = entries.len();
    let mut rem_bytes = total_bytes;
    for (path, _, _, sz) in entries {
        let over_count = need_count_prune && rem_count > keep_f;
        let over_bytes = rem_bytes > max_b;
        if !over_count && !over_bytes {
            break;
        }
        if std::fs::remove_file(&path).is_ok() {
            deleted += 1;
            rem_count = rem_count.saturating_sub(1);
            rem_bytes = rem_bytes.saturating_sub(sz);
        }
    }
    deleted
}
