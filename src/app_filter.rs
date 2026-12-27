/// Zero-Regex Tizen app filtering, ID validation, and label cleanup.

const PRELOADED: [&str; 5] = [
    "org.tizen.netflix-app",
    "org.tizen.primevideo",
    "org.tizen.apple.apple-music",
    "org.tizen.browser",
    "com.samsung.tv.aria-video",
];

const NOISE_TOKENS: [&str; 16] = [
    "service",
    "worker",
    "preview",
    "promotion",
    "plugin",
    "sdk",
    "daemon",
    "agent",
    "dummy",
    "factory",
    "emanual",
    "e-manual",
    "adplayer",
    "account",
    "privacy",
    "security",
];

pub fn is_safe_id(s: &str) -> bool {
    !s.is_empty()
        && s.bytes()
            .all(|b| b.is_ascii_alphanumeric() || matches!(b, b'.' | b'_' | b'-'))
}

pub fn sanitize_input_label(s: &str) -> String {
    s.chars()
        .filter(|c| c.is_ascii_alphanumeric() || matches!(*c, ' ' | '+' | '-'))
        .collect()
}

/// Matches `^[A-Za-z0-9]{10}\.[A-Za-z0-9_-]+$` without Regex.
pub fn is_store_id(id: &str) -> bool {
    let bytes = id.as_bytes();
    if bytes.len() < 12 || bytes[10] != b'.' {
        return false;
    }
    if !bytes[..10].iter().all(|b| b.is_ascii_alphanumeric()) {
        return false;
    }
    bytes[11..]
        .iter()
        .all(|b| b.is_ascii_alphanumeric() || matches!(*b, b'_' | b'-'))
}

pub fn should_keep_app(id: &str, label: &str, is_no_display: bool) -> bool {
    if id.is_empty() || id == "SettleRs01.Native" {
        return false;
    }
    if PRELOADED.contains(&id) {
        return true;
    }
    if is_no_display || !is_store_id(id) {
        return false;
    }
    let combined = format!("{} {}", id, label).to_ascii_lowercase();
    if combined.starts_with("ep ") || combined.starts_with("ep-") || combined.contains("cmswebapp") {
        return false;
    }
    !NOISE_TOKENS.iter().any(|tok| combined.contains(tok))
}

pub fn clean_app_label(raw: &str) -> String {
    let mut best = raw;
    for sep in [" - ", " : ", " | "] {
        if let Some(idx) = best.find(sep) {
            best = &best[..idx];
        }
    }
    best.trim().to_string()
}

pub fn is_preloaded(id: &str) -> bool {
    PRELOADED.contains(&id)
}
