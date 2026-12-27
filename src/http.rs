use std::fs;
use std::io::Read;
use std::path::Path;
use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::OnceLock;
use std::time::Duration;

static TMP_SEQ: AtomicU64 = AtomicU64::new(1);

static AGENT_STD: OnceLock<ureq::Agent> = OnceLock::new();
static AGENT_FAST: OnceLock<ureq::Agent> = OnceLock::new();
static AGENT_LONG: OnceLock<ureq::Agent> = OnceLock::new();

pub fn init_tls() {
    let _ = rustls::crypto::CryptoProvider::install_default(rustls_rustcrypto::provider());
}

fn build_agent(timeout_secs: u64) -> ureq::Agent {
    init_tls();
    let cfg = ureq::Agent::config_builder()
        .tls_config(
            ureq::tls::TlsConfig::builder()
                .provider(ureq::tls::TlsProvider::Rustls)
                .root_certs(ureq::tls::RootCerts::WebPki)
                .build(),
        )
        .timeout_global(Some(Duration::from_secs(timeout_secs)))
        .http_status_as_error(false)
        .user_agent("SettleRust/1.4")
        .build();
    ureq::Agent::new_with_config(cfg)
}

pub fn agent() -> &'static ureq::Agent {
    AGENT_STD.get_or_init(|| build_agent(9))
}

pub fn fast_agent() -> &'static ureq::Agent {
    AGENT_FAST.get_or_init(|| build_agent(2))
}

pub fn long_agent() -> &'static ureq::Agent {
    AGENT_LONG.get_or_init(|| build_agent(45))
}

pub fn get_text(ag: &ureq::Agent, url: &str) -> Option<(u16, String)> {
    let mut resp = ag.get(url).call().ok()?;
    let code = resp.status().as_u16();
    let text = resp.body_mut().read_to_string().ok()?;
    Some((code, text))
}

pub fn get_text_headers(ag: &ureq::Agent, url: &str, headers: &[(&str, &str)]) -> Option<(u16, String)> {
    let mut req = ag.get(url);
    for &(k, v) in headers {
        req = req.header(k, v);
    }
    let mut resp = req.call().ok()?;
    let code = resp.status().as_u16();
    let text = resp.body_mut().read_to_string().ok()?;
    Some((code, text))
}

pub fn get_bytes(ag: &ureq::Agent, url: &str, max_bytes: usize) -> Option<(u16, Vec<u8>)> {
    let mut resp = ag.get(url).call().ok()?;
    let code = resp.status().as_u16();
    if !(200..300).contains(&code) {
        return Some((code, Vec::new()));
    }
    let mut buf = Vec::with_capacity(32 * 1024);
    let mut reader = resp.body_mut().as_reader().take((max_bytes as u64) + 1);
    reader.read_to_end(&mut buf).ok()?;
    if buf.len() > max_bytes {
        return None;
    }
    Some((code, buf))
}

pub fn post_text(ag: &ureq::Agent, url: &str, content_type: &str, body: &str) -> Option<(u16, String)> {
    let mut resp = ag
        .post(url)
        .header("Content-Type", content_type)
        .send(body)
        .ok()?;
    let code = resp.status().as_u16();
    let text = resp.body_mut().read_to_string().unwrap_or_default();
    Some((code, text))
}

pub fn probe_url(url: &str) -> bool {
    if url.trim().is_empty() {
        return false;
    }
    match fast_agent().get(url).call() {
        Ok(resp) => resp.status().as_u16() < 500,
        Err(_) => false,
    }
}

pub fn url_encode(input: &str) -> String {
    let mut out = String::with_capacity(input.len() + 12);
    const HEX: &[u8; 16] = b"0123456789ABCDEF";
    for b in input.bytes() {
        if b.is_ascii_alphanumeric() || matches!(b, b'-' | b'_' | b'.' | b'~') {
            out.push(b as char);
        } else {
            out.push('%');
            out.push(HEX[(b >> 4) as usize] as char);
            out.push(HEX[(b & 0x0F) as usize] as char);
        }
    }
    out
}

pub fn write_atomic(path: &Path, data: &[u8]) -> bool {
    if let Some(parent) = path.parent() {
        let _ = fs::create_dir_all(parent);
    }
    let seq = TMP_SEQ.fetch_add(1, Ordering::Relaxed);
    let pid = std::process::id();
    let mut tmp = path.as_os_str().to_os_string();
    tmp.push(format!(".tmp.{}.{}", pid, seq));
    let tmp_path = std::path::PathBuf::from(tmp);
    if fs::write(&tmp_path, data).is_err() {
        let _ = fs::remove_file(&tmp_path);
        return false;
    }
    if fs::rename(&tmp_path, path).is_err() {
        // Windows fallback when destination exists
        let _ = fs::remove_file(path);
        if fs::rename(&tmp_path, path).is_err() {
            let _ = fs::remove_file(&tmp_path);
            return false;
        }
    }
    true
}

pub fn read_json_file<T: serde::de::DeserializeOwned>(path: &Path) -> Option<T> {
    let text = fs::read_to_string(path).ok()?;
    serde_json::from_str(&text).ok()
}

pub fn write_json_file<T: serde::Serialize>(path: &Path, val: &T) -> bool {
    match serde_json::to_vec(val) {
        Ok(bytes) => write_atomic(path, &bytes),
        Err(_) => false,
    }
}
