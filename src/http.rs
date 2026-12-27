use std::fs;
use std::io::{self, Read};
use std::path::Path;
use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::OnceLock;
use std::time::Duration;

static TMP_SEQ: AtomicU64 = AtomicU64::new(1);

/// Single unified HTTP connection pool shared across all timeout profiles
/// (LAN/Vetro/Velvet/TMDB/Unsplash/Open-Meteo). Per-request timeout overrides
/// preserve `Config::can_share_pool_with` so sockets are reused across profiles
/// instead of being fragmented across separate agents.
static SHARED_AGENT: OnceLock<ureq::Agent> = OnceLock::new();

const MAX_DRAIN_BYTES: u64 = 4096;
const MAX_TEXT_BYTES: usize = 10 * 1024 * 1024;
const INPUT_BUF_SIZE: usize = 16 * 1024;
const OUTPUT_BUF_SIZE: usize = 8 * 1024;
const MAX_IDLE_CONNS: usize = 12;
const MAX_IDLE_PER_HOST: usize = 6;
const MAX_IDLE_AGE_SECS: u64 = 60;

/// Phase-aware timeout profiles applied per request on the single shared agent.
///
/// Separating connect / response-header / per-read / global budgets ensures:
/// - Dead/blackholed hosts fail fast at `connect` (1.2s–2.5s instead of 9s)
/// - Stalled mid-body connections fail at `per_read` (2s–4s instead of 9s)
/// - Large responses over slow networks (e.g. 777 KB @ 50 KB/s = ~15.5s) succeed
///   under `Std` (`global = 20s`, `per_read = 4s`) instead of falsely timing out.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum TimeoutProfile {
    LanProbe,
    Lan,
    VetroProbe,
    VetroCmd,
    VetroYt,
    VetroUninstall,
    Fast,
    Std,
    Long,
}

impl TimeoutProfile {
    pub const fn connect(self) -> Duration {
        match self {
            TimeoutProfile::LanProbe => Duration::from_millis(1200),
            TimeoutProfile::Lan => Duration::from_millis(1200),
            TimeoutProfile::VetroProbe => Duration::from_millis(1500),
            TimeoutProfile::VetroCmd => Duration::from_millis(2000),
            TimeoutProfile::VetroYt => Duration::from_millis(2000),
            TimeoutProfile::VetroUninstall => Duration::from_millis(2000),
            TimeoutProfile::Fast => Duration::from_millis(1200),
            TimeoutProfile::Std => Duration::from_millis(2500),
            TimeoutProfile::Long => Duration::from_millis(2000),
        }
    }

    pub const fn recv_response(self) -> Duration {
        match self {
            TimeoutProfile::LanProbe => Duration::from_millis(1500),
            TimeoutProfile::Lan => Duration::from_millis(3000),
            TimeoutProfile::VetroProbe => Duration::from_millis(1800),
            TimeoutProfile::VetroCmd => Duration::from_millis(3000),
            TimeoutProfile::VetroYt => Duration::from_millis(8000),
            TimeoutProfile::VetroUninstall => Duration::from_millis(10000),
            TimeoutProfile::Fast => Duration::from_millis(2000),
            TimeoutProfile::Std => Duration::from_millis(6000),
            TimeoutProfile::Long => Duration::from_millis(15000),
        }
    }

    pub const fn per_read(self) -> Duration {
        match self {
            TimeoutProfile::LanProbe => Duration::from_millis(1500),
            TimeoutProfile::Lan => Duration::from_millis(3000),
            TimeoutProfile::VetroProbe => Duration::from_millis(1800),
            TimeoutProfile::VetroCmd => Duration::from_millis(3000),
            TimeoutProfile::VetroYt => Duration::from_millis(8000),
            TimeoutProfile::VetroUninstall => Duration::from_millis(10000),
            TimeoutProfile::Fast => Duration::from_millis(2000),
            TimeoutProfile::Std => Duration::from_millis(4000),
            TimeoutProfile::Long => Duration::from_millis(10000),
        }
    }

    pub const fn global(self) -> Duration {
        match self {
            TimeoutProfile::LanProbe => Duration::from_millis(1500),
            TimeoutProfile::Lan => Duration::from_millis(4000),
            TimeoutProfile::VetroProbe => Duration::from_millis(1800),
            TimeoutProfile::VetroCmd => Duration::from_millis(3000),
            TimeoutProfile::VetroYt => Duration::from_millis(8000),
            TimeoutProfile::VetroUninstall => Duration::from_millis(10000),
            TimeoutProfile::Fast => Duration::from_millis(2500),
            TimeoutProfile::Std => Duration::from_millis(20000),
            TimeoutProfile::Long => Duration::from_millis(30000),
        }
    }

    fn apply<B>(self, req: ureq::RequestBuilder<B>) -> ureq::RequestBuilder<B> {
        if self == TimeoutProfile::Std {
            // The shared agent's baseline config already matches TimeoutProfile::Std.
            // Avoiding a request-level Config clone here keeps `details.request_level == false`
            // so `RustlsConnector` initializes and reuses its cached `ClientConfig` (and
            // TLS session cache) on the hot path.
            return req;
        }
        req.config()
            .timeout_connect(Some(self.connect()))
            .timeout_recv_response(Some(self.recv_response()))
            .timeout_per_read(Some(self.per_read()))
            .timeout_global(Some(self.global()))
            .build()
    }
}

#[cfg(any(target_arch = "arm", test))]
#[allow(dead_code)]
fn prioritize_chacha20_suites(suites: &mut Vec<rustls::SupportedCipherSuite>) {
    use rustls::CipherSuite;
    suites.sort_by_key(|s| match s.suite() {
        CipherSuite::TLS13_CHACHA20_POLY1305_SHA256 => 0u8,
        CipherSuite::TLS13_AES_128_GCM_SHA256 => 1,
        CipherSuite::TLS13_AES_256_GCM_SHA384 => 2,
        CipherSuite::TLS_ECDHE_ECDSA_WITH_CHACHA20_POLY1305_SHA256 => 3,
        CipherSuite::TLS_ECDHE_RSA_WITH_CHACHA20_POLY1305_SHA256 => 4,
        _ => 5,
    });
}

fn build_crypto_provider() -> rustls::crypto::CryptoProvider {
    #[allow(unused_mut)]
    let mut provider = rustls_rustcrypto::provider();
    #[cfg(target_arch = "arm")]
    prioritize_chacha20_suites(&mut provider.cipher_suites);
    provider
}

pub fn init_tls() {
    let _ = rustls::crypto::CryptoProvider::install_default(build_crypto_provider());
}

fn build_shared_agent() -> ureq::Agent {
    init_tls();
    let std = TimeoutProfile::Std;
    let cfg = ureq::Agent::config_builder()
        .tls_config(
            ureq::tls::TlsConfig::builder()
                .provider(ureq::tls::TlsProvider::Rustls)
                .root_certs(ureq::tls::RootCerts::WebPki)
                .build(),
        )
        .ip_family(ureq::config::IpFamily::Ipv4Only)
        .input_buffer_size(INPUT_BUF_SIZE)
        .output_buffer_size(OUTPUT_BUF_SIZE)
        .max_idle_connections(MAX_IDLE_CONNS)
        .max_idle_connections_per_host(MAX_IDLE_PER_HOST)
        .max_idle_age(Duration::from_secs(MAX_IDLE_AGE_SECS))
        .timeout_connect(Some(std.connect()))
        .timeout_recv_response(Some(std.recv_response()))
        .timeout_per_read(Some(std.per_read()))
        .timeout_global(Some(std.global()))
        .http_status_as_error(false)
        .user_agent("SettleRust/1.7")
        .build();
    ureq::Agent::new_with_config(cfg)
}

pub fn shared_agent() -> &'static ureq::Agent {
    SHARED_AGENT.get_or_init(build_shared_agent)
}

pub fn agent() -> TimeoutProfile {
    TimeoutProfile::Std
}

pub fn fast_agent() -> TimeoutProfile {
    TimeoutProfile::Fast
}

#[allow(dead_code)]
pub fn long_agent() -> TimeoutProfile {
    TimeoutProfile::Long
}

#[allow(dead_code)]
pub fn lan_probe_agent() -> TimeoutProfile {
    TimeoutProfile::LanProbe
}

pub fn lan_agent() -> TimeoutProfile {
    TimeoutProfile::Lan
}

pub fn vetro_probe_agent() -> TimeoutProfile {
    TimeoutProfile::VetroProbe
}

pub fn vetro_cmd_agent() -> TimeoutProfile {
    TimeoutProfile::VetroCmd
}

pub fn vetro_yt_agent() -> TimeoutProfile {
    TimeoutProfile::VetroYt
}

pub fn vetro_uninstall_agent() -> TimeoutProfile {
    TimeoutProfile::VetroUninstall
}

fn is_retryable_get_error(err: &ureq::Error) -> bool {
    match err {
        ureq::Error::Io(e) => !matches!(
            e.kind(),
            io::ErrorKind::TimedOut
                | io::ErrorKind::WouldBlock
                | io::ErrorKind::ConnectionRefused
        ),
        ureq::Error::ConnectionFailed | ureq::Error::Protocol(_) => true,
        ureq::Error::Rustls(rustls::Error::AlertReceived(
            rustls::AlertDescription::CloseNotify,
        )) => true,
        _ => false,
    }
}

fn call_get_with_retry_on(
    ag: &ureq::Agent,
    profile: TimeoutProfile,
    url: &str,
    headers: &[(&str, &str)],
) -> Result<ureq::http::Response<ureq::Body>, ureq::Error> {
    for attempt in 0..2 {
        let mut req = profile.apply(ag.get(url));
        for &(k, v) in headers {
            req = req.header(k, v);
        }
        match req.call() {
            Ok(resp) => return Ok(resp),
            Err(err) if attempt == 0 && is_retryable_get_error(&err) => continue,
            Err(err) => return Err(err),
        }
    }
    unreachable!()
}

fn drain_small_body(resp: &mut ureq::http::Response<ureq::Body>) {
    if resp
        .body()
        .content_length()
        .is_some_and(|n| n > MAX_DRAIN_BYTES)
    {
        return;
    }
    let _ = io::copy(
        &mut resp.body_mut().as_reader().take(MAX_DRAIN_BYTES + 1),
        &mut io::sink(),
    );
}

fn read_body_to_string(resp: &mut ureq::http::Response<ureq::Body>) -> io::Result<String> {
    let cap = resp
        .body()
        .content_length()
        .map(|n| (n as usize).min(MAX_TEXT_BYTES).saturating_add(32))
        .unwrap_or(4096);
    let mut text = String::with_capacity(cap);
    resp.body_mut()
        .with_config()
        .limit(MAX_TEXT_BYTES as u64)
        .lossy_utf8(true)
        .reader()
        .read_to_string(&mut text)?;
    Ok(text)
}

fn presized_bytes_capacity(content_len: Option<u64>, max_bytes: usize) -> usize {
    match content_len {
        Some(0) => 0,
        Some(cl) => (cl as usize).min(max_bytes).saturating_add(32),
        None => (32 * 1024).min(max_bytes.saturating_add(1)),
    }
}

fn get_bytes_on(
    ag: &ureq::Agent,
    profile: TimeoutProfile,
    url: &str,
    max_bytes: usize,
) -> Option<(u16, Vec<u8>)> {
    let mut resp = call_get_with_retry_on(ag, profile, url, &[]).ok()?;
    let code = resp.status().as_u16();
    if !(200..300).contains(&code) {
        drain_small_body(&mut resp);
        return Some((code, Vec::new()));
    }
    let content_len = resp.body().content_length().or_else(|| {
        resp.headers()
            .get("content-length")
            .and_then(|v| v.to_str().ok())
            .and_then(|s| s.trim().parse::<u64>().ok())
    });
    if let Some(cl) = content_len {
        if cl > max_bytes as u64 {
            return None;
        }
    }
    let mut buf = Vec::with_capacity(presized_bytes_capacity(content_len, max_bytes));
    let mut reader = resp
        .body_mut()
        .as_reader()
        .take((max_bytes as u64).saturating_add(1));
    reader.read_to_end(&mut buf).ok()?;
    if buf.len() > max_bytes {
        return None;
    }
    Some((code, buf))
}

fn probe_url_on(ag: &ureq::Agent, url: &str) -> bool {
    if url.trim().is_empty() {
        return false;
    }
    match call_get_with_retry_on(ag, TimeoutProfile::LanProbe, url, &[]) {
        Ok(mut resp) => {
            let ok = resp.status().as_u16() < 500;
            drain_small_body(&mut resp);
            ok
        }
        Err(_) => false,
    }
}

pub fn get_text(profile: TimeoutProfile, url: &str) -> Option<(u16, String)> {
    get_text_headers(profile, url, &[])
}

pub fn get_text_headers(
    profile: TimeoutProfile,
    url: &str,
    headers: &[(&str, &str)],
) -> Option<(u16, String)> {
    let mut resp = call_get_with_retry_on(shared_agent(), profile, url, headers).ok()?;
    let code = resp.status().as_u16();
    let text = read_body_to_string(&mut resp).ok()?;
    Some((code, text))
}

pub fn get_bytes(profile: TimeoutProfile, url: &str, max_bytes: usize) -> Option<(u16, Vec<u8>)> {
    get_bytes_on(shared_agent(), profile, url, max_bytes)
}

pub fn post_text(
    profile: TimeoutProfile,
    url: &str,
    content_type: &str,
    body: &str,
) -> Option<(u16, String)> {
    let mut resp = profile
        .apply(shared_agent().post(url))
        .header("Content-Type", content_type)
        .send(body)
        .ok()?;
    let code = resp.status().as_u16();
    let text = read_body_to_string(&mut resp).unwrap_or_default();
    Some((code, text))
}

pub fn probe_url(url: &str) -> bool {
    probe_url_on(shared_agent(), url)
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

#[cfg(test)]
mod tests {
    use super::*;
    use std::io::{Read, Write};
    use std::net::TcpListener;
    use std::sync::atomic::AtomicUsize;
    use std::sync::Arc;

    #[test]
    fn test_presized_bytes_capacity_bounds() {
        assert_eq!(presized_bytes_capacity(Some(0), 1024), 0);
        assert_eq!(presized_bytes_capacity(Some(500), 1024), 532);
        assert_eq!(presized_bytes_capacity(Some(5000), 1024), 1056);
        assert_eq!(presized_bytes_capacity(None, 1024), 1025);
    }

    #[test]
    fn test_chacha20_prioritized_first() {
        let mut suites = rustls_rustcrypto::provider().cipher_suites;
        prioritize_chacha20_suites(&mut suites);
        assert_eq!(
            suites[0].suite(),
            rustls::CipherSuite::TLS13_CHACHA20_POLY1305_SHA256
        );
    }

    #[test]
    fn test_probe_and_404_keepalive_reuse() {
        let listener = TcpListener::bind("127.0.0.1:0").unwrap();
        let addr = listener.local_addr().unwrap();
        let accepts = Arc::new(AtomicUsize::new(0));
        let accepts_srv = accepts.clone();
        let handle = std::thread::spawn(move || {
            let mut served = 0usize;
            while served < 10 {
                let (mut stream, _) = match listener.accept() {
                    Ok(s) => s,
                    Err(_) => break,
                };
                accepts_srv.fetch_add(1, Ordering::Relaxed);
                let _ = stream.set_read_timeout(Some(Duration::from_secs(2)));
                let mut buf = [0u8; 1024];
                while served < 10 {
                    let n = match stream.read(&mut buf) {
                        Ok(0) | Err(_) => break,
                        Ok(n) => n,
                    };
                    let req = String::from_utf8_lossy(&buf[..n]);
                    let resp = if req.contains("GET /404 ") {
                        "HTTP/1.1 404 Not Found\r\nContent-Length: 9\r\nConnection: keep-alive\r\n\r\nnot found"
                    } else {
                        "HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: keep-alive\r\n\r\nok"
                    };
                    if stream.write_all(resp.as_bytes()).is_err() {
                        break;
                    }
                    served += 1;
                }
            }
        });
        let ag = build_shared_agent();
        for _ in 0..5 {
            assert!(probe_url_on(&ag, &format!("http://{}/health", addr)));
        }
        for _ in 0..5 {
            let res = get_bytes_on(&ag, TimeoutProfile::Fast, &format!("http://{}/404", addr), 1024);
            assert_eq!(res, Some((404, Vec::new())));
        }
        drop(ag);
        let _ = handle.join();
        assert!(
            accepts.load(Ordering::Relaxed) <= 2,
            "expected keep-alive reuse, got {} accepts",
            accepts.load(Ordering::Relaxed)
        );
    }

    #[test]
    fn test_retry_on_stale_keepalive_drop() {
        let listener = TcpListener::bind("127.0.0.1:0").unwrap();
        let addr = listener.local_addr().unwrap();
        let handle = std::thread::spawn(move || {
            // Conn 1: answer req1, then abruptly close after reading req2 (simulating stale pool drop)
            if let Ok((mut s1, _)) = listener.accept() {
                let mut buf = [0u8; 512];
                if s1.read(&mut buf).is_ok() {
                    let _ = s1.write_all(b"HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: keep-alive\r\n\r\nr1");
                }
                let _ = s1.read(&mut buf);
                drop(s1);
            }
            // Conn 2: retry succeeds cleanly
            if let Ok((mut s2, _)) = listener.accept() {
                let mut buf = [0u8; 512];
                if s2.read(&mut buf).is_ok() {
                    let _ = s2.write_all(b"HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nr2");
                }
            }
        });
        let ag = build_shared_agent();
        let url = format!("http://{}/item", addr);
        let r1 = call_get_with_retry_on(&ag, TimeoutProfile::Fast, &url, &[]).ok().map(|mut r| read_body_to_string(&mut r).unwrap_or_default());
        assert_eq!(r1.as_deref(), Some("r1"));
        let r2 = call_get_with_retry_on(&ag, TimeoutProfile::Fast, &url, &[]).ok().map(|mut r| read_body_to_string(&mut r).unwrap_or_default());
        assert_eq!(r2.as_deref(), Some("r2"));
        let _ = handle.join();
    }
}
