use crate::app_filter::{is_safe_id, is_store_id, sanitize_input_label};
use crate::http::{agent, fast_agent, get_text, long_agent, post_text};
use crate::sys::{free_mem_mb, parse_mem_available_mb};
use serde::{Deserialize, Serialize};
use serde_json::Value;
use std::sync::{Mutex, OnceLock};

const AVOC: &str = "busctl --system call org.tizen.tv.avoc /org/tizen/tv/avoc org.tizen.tv.avoc.AvOutputControl ";
const ICON_DIR: &str = "/usr/apps/com.samsung.tv.theme-resource/shared/res/org.tizen.menu/Settings_Popup/device_icon/";
pub const NATIVE_APP_ID: &str = "SettleRs01.Native";
pub const WEB_APP_ID: &str = "SettleTv01.Settle";

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase", default)]
pub struct VetroState {
    pub online: bool,
    pub brightness: i32,
    pub picture_mode: i32,
    pub sound_mode: i32,
    pub free_mem_mb: i32,
    pub home_app_id: String,
    pub you_tube_ad_free: bool,
    pub you_tube_label: String,
}

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase", default)]
pub struct VetroActionResult {
    pub ok: bool,
    pub message: String,
}

struct VetroConfig {
    hint_host: String,
    port: u16,
    active_base: Option<String>,
}

static VETRO: OnceLock<Mutex<VetroConfig>> = OnceLock::new();

fn vetro_cfg() -> &'static Mutex<VetroConfig> {
    VETRO.get_or_init(|| {
        Mutex::new(VetroConfig {
            hint_host: String::new(),
            port: 8099,
            active_base: None,
        })
    })
}

pub fn init_vetro(hint_host: &str, port: u16) {
    if let Ok(mut c) = vetro_cfg().lock() {
        c.hint_host = hint_host.trim().to_string();
        c.port = if port > 0 { port } else { 8099 };
        c.active_base = None;
    }
}

fn ensure_base() -> Option<String> {
    let (hint, port) = {
        let c = vetro_cfg().lock().ok()?;
        if let Some(ref b) = c.active_base {
            return Some(b.clone());
        }
        (c.hint_host.clone(), c.port)
    };

    let mut hosts: Vec<String> = Vec::with_capacity(3);
    if !hint.is_empty() {
        hosts.push(hint);
    }
    if !hosts.iter().any(|h| h == "127.0.0.1") {
        hosts.push("127.0.0.1".to_string());
    }

    let found = std::thread::scope(|s| {
        let handles: Vec<_> = hosts
            .iter()
            .map(|h| {
                let b = format!("http://{}:{}", h, port);
                s.spawn(move || {
                    let url = format!("{}/exec", b);
                    match post_text(fast_agent(), &url, "text/plain", "{\"cmd\":\"true\"}") {
                        Some((200..=299, _)) => Some(b),
                        _ => None,
                    }
                })
            })
            .collect();
        let mut winner = None;
        for h in handles {
            if let Ok(Some(b)) = h.join() {
                if winner.is_none() {
                    winner = Some(b);
                }
            }
        }
        winner
    });

    if let Some(ref b) = found {
        if let Ok(mut c) = vetro_cfg().lock() {
            c.active_base = Some(b.clone());
        }
    }
    found
}

fn clear_active_base() {
    if let Ok(mut c) = vetro_cfg().lock() {
        c.active_base = None;
    }
}

pub fn exec_cmd(cmd: &str, long_timeout: bool) -> VetroActionResult {
    let Some(b) = ensure_base() else {
        return VetroActionResult { ok: false, message: String::new() };
    };
    let ag = if long_timeout { long_agent() } else { agent() };
    let body = serde_json::json!({ "cmd": cmd }).to_string();
    let Some((200..=299, text)) = post_text(ag, &format!("{}/exec", b), "text/plain", &body) else {
        clear_active_base();
        return VetroActionResult { ok: false, message: String::new() };
    };
    if let Ok(doc) = serde_json::from_str::<Value>(&text) {
        let ok = doc.get("ok").and_then(Value::as_bool).unwrap_or(false);
        let out = doc.get("output").and_then(Value::as_str).unwrap_or("").to_string();
        return VetroActionResult { ok, message: out };
    }
    VetroActionResult { ok: false, message: String::new() }
}

pub fn parse_avoc(text: &str, tag: &str) -> i32 {
    for raw_line in text.lines() {
        let line = raw_line.trim();
        let Some(rest) = line.strip_prefix(tag) else {
            continue;
        };
        if !rest.starts_with(char::is_whitespace) {
            continue;
        }
        let mut parts = rest.split_whitespace();
        let _sig = match parts.next() {
            Some(s) => s,
            None => continue,
        };
        let val_str = match parts.next() {
            Some(s) => s,
            None => continue,
        };
        let trailing = match parts.next() {
            Some(s) => s,
            None => continue,
        };
        if trailing == "0" {
            if let Ok(v) = val_str.parse::<i32>() {
                return v;
            }
        }
    }
    -1
}

/// Zero-Regex extraction of Tizen running app IDs from `app_launcher -S`.
pub fn parse_running_apps(text: &str) -> Vec<String> {
    let mut out = Vec::new();
    for tok in text.split(|c: char| !(c.is_ascii_alphanumeric() || matches!(c, '.' | '_' | '-'))) {
        if tok.is_empty() {
            continue;
        }
        let is_org_tizen = tok.starts_with("org.tizen.") && tok.len() > 10;
        if !is_store_id(tok) && !is_org_tizen {
            continue;
        }
        let lower = tok.to_ascii_lowercase();
        if tok == NATIVE_APP_ID || lower.contains("vetro") || lower.contains("tv-viewer") {
            continue;
        }
        if !out.iter().any(|x| x == tok) {
            out.push(tok.to_string());
        }
    }
    out
}

fn get_home_target(b: &str) -> String {
    if let Some((200..=299, text)) = get_text(fast_agent(), &format!("{}/dock", b)) {
        if let Ok(doc) = serde_json::from_str::<Value>(&text) {
            if let Some(ca) = doc.get("customApp").and_then(Value::as_str) {
                if !ca.is_empty() {
                    return ca.to_string();
                }
            }
        }
    }
    if let Some((200..=299, raw)) = get_text(fast_agent(), &format!("{}/remap", b)) {
        if raw.contains(NATIVE_APP_ID) {
            return NATIVE_APP_ID.to_string();
        }
        if raw.contains(WEB_APP_ID) {
            return WEB_APP_ID.to_string();
        }
    }
    String::new()
}

fn get_youtube_status(b: &str) -> (bool, String) {
    let Some((200..=299, text)) = get_text(fast_agent(), &format!("{}/plugins/youtube/api/status", b)) else {
        return (false, "Shard off".to_string());
    };
    let Ok(root) = serde_json::from_str::<Value>(&text) else {
        return (false, "Not active".to_string());
    };
    let proxy_up = root.get("proxy").and_then(Value::as_str) == Some("up");
    let script_ok = root.get("script").and_then(Value::as_str) == Some("ready");
    let ver = root.get("scriptVersion").and_then(Value::as_str).unwrap_or("");
    let pages = root.get("pages").and_then(Value::as_i64).unwrap_or(0);
    if proxy_up && script_ok {
        let lbl = if pages > 0 {
            format!("Blocked ✓ ({}p)", pages)
        } else if !ver.is_empty() {
            format!("Blocked · v{}", ver)
        } else {
            "Blocked ✓".to_string()
        };
        return (true, lbl);
    }
    if proxy_up {
        return (true, "Proxy up".to_string());
    }
    (false, "Standby · OK Open".to_string())
}

pub fn read_control_state() -> VetroState {
    let mut st = VetroState {
        brightness: -1,
        picture_mode: -1,
        sound_mode: -1,
        free_mem_mb: free_mem_mb(),
        you_tube_label: "Vetro offline".to_string(),
        ..VetroState::default()
    };
    let Some(b) = ensure_base() else {
        return st;
    };
    let cmd = if st.free_mem_mb >= 0 {
        format!(
            "echo BRI $({}GetBacklight i 0 2>/dev/null); echo PMD $({}GetPictureMode i 0 2>/dev/null); echo SMD $({}GetSoundMode u 0 2>/dev/null)",
            AVOC, AVOC, AVOC
        )
    } else {
        format!(
            "echo BRI $({}GetBacklight i 0 2>/dev/null); echo PMD $({}GetPictureMode i 0 2>/dev/null); echo SMD $({}GetSoundMode u 0 2>/dev/null); grep MemAvailable /proc/meminfo 2>/dev/null",
            AVOC, AVOC, AVOC
        )
    };

    let (exec_res, home_id, (yt_on, yt_lbl)) = std::thread::scope(|s| {
        let t1 = s.spawn(|| exec_cmd(&cmd, false));
        let t2 = s.spawn(|| get_home_target(&b));
        let t3 = s.spawn(|| get_youtube_status(&b));
        (
            t1.join().unwrap_or_default(),
            t2.join().unwrap_or_default(),
            t3.join().unwrap_or((false, "Not active".to_string())),
        )
    });

    st.online = exec_res.ok;
    st.home_app_id = home_id;
    st.you_tube_ad_free = yt_on;
    st.you_tube_label = yt_lbl;
    if exec_res.ok {
        st.brightness = parse_avoc(&exec_res.message, "BRI");
        st.picture_mode = parse_avoc(&exec_res.message, "PMD");
        st.sound_mode = parse_avoc(&exec_res.message, "SMD");
        if st.free_mem_mb < 0 {
            st.free_mem_mb = parse_mem_available_mb(exec_res.message.as_bytes()).unwrap_or(-1);
        }
    }
    st
}

fn replace_app_id_walk(v: &mut Value, other_id: &str, target_id: &str) -> bool {
    match v {
        Value::String(s) => {
            if s == other_id {
                *s = target_id.to_string();
                true
            } else if s.contains(other_id) {
                *s = s.replace(other_id, target_id);
                true
            } else {
                false
            }
        }
        Value::Array(arr) => {
            let mut changed = false;
            for item in arr.iter_mut() {
                if replace_app_id_walk(item, other_id, target_id) {
                    changed = true;
                }
            }
            changed
        }
        Value::Object(map) => {
            let mut changed = false;
            for (_, val) in map.iter_mut() {
                if replace_app_id_walk(val, other_id, target_id) {
                    changed = true;
                }
            }
            changed
        }
        _ => false,
    }
}

pub fn set_default_home(target_app_id: &str) -> VetroActionResult {
    let Some(b) = ensure_base() else {
        return VetroActionResult { ok: false, message: "Vetro unreachable".to_string() };
    };
    let mut dock_ok = false;
    let mut dock_msg = String::new();
    let payload = serde_json::json!({ "action": "enableCustom", "appId": target_app_id }).to_string();
    if let Some((code, body)) = post_text(agent(), &format!("{}/dock", b), "application/json", &payload) {
        if (200..300).contains(&code) {
            dock_ok = true;
            dock_msg = format!(
                "Botón Home → {}",
                if target_app_id == NATIVE_APP_ID { "Settle Rust" } else { "Settle Web" }
            );
        } else if let Ok(doc) = serde_json::from_str::<Value>(&body) {
            dock_msg = doc
                .get("error")
                .and_then(Value::as_str)
                .map(|s| s.to_string())
                .unwrap_or_else(|| format!("HTTP {}", code));
        } else {
            dock_msg = format!("dock HTTP {}", code);
        }
    }

    let mut remap_changed = false;
    if let Some((200..=299, raw)) = get_text(agent(), &format!("{}/remap", b)) {
        if let Ok(mut root) = serde_json::from_str::<Value>(&raw) {
            let other_id = if target_app_id == NATIVE_APP_ID { WEB_APP_ID } else { NATIVE_APP_ID };
            if replace_app_id_walk(&mut root, other_id, target_app_id) {
                remap_changed = true;
                let _ = post_text(agent(), &format!("{}/remap", b), "application/json", &root.to_string());
            }
        }
    }

    if dock_ok {
        return VetroActionResult { ok: true, message: dock_msg };
    }
    if remap_changed {
        return VetroActionResult { ok: true, message: format!("Remap → {}", target_app_id) };
    }
    VetroActionResult {
        ok: false,
        message: if dock_msg.is_empty() { "Vetro no cambió el launcher".to_string() } else { dock_msg },
    }
}

pub fn set_backlight(val: i32) -> VetroActionResult {
    exec_cmd(&format!("{}SetBacklight ii {} 1 2>&1", AVOC, val.clamp(0, 50)), false)
}

pub fn set_picture_mode(code: i32) -> VetroActionResult {
    exec_cmd(&format!("{}SetPictureMode ii {} 1 2>&1", AVOC, code), false)
}

pub fn set_sound_mode(code: i32) -> VetroActionResult {
    exec_cmd(&format!("{}SetSoundMode uu -- {} 1 2>&1", AVOC, code), false)
}

pub fn apply_cinema_scene(backlight: i32, pic_mode: i32, snd_mode: i32) -> VetroActionResult {
    let bl = backlight.clamp(0, 50);
    let cmd = format!(
        "{}SetPictureMode ii {} 1 2>&1; sleep 0.25; {}SetBacklight ii {} 1 2>&1; {}SetSoundMode uu -- {} 1 2>&1",
        AVOC, pic_mode, AVOC, bl, AVOC, snd_mode
    );
    exec_cmd(&cmd, false)
}

pub fn switch_input(inp_type: i32, label: &str) -> VetroActionResult {
    let safe = sanitize_input_label(if label.is_empty() { "HDMI" } else { label });
    let icon_name = if (13..=16).contains(&inp_type) {
        format!("r_icon_device_s_hdmi{}.webp", inp_type - 12)
    } else {
        "r_icon_device_s_tv.webp".to_string()
    };
    let cmd = format!(
        "app_launcher -s org.tizen.tv-viewer change_source '{}' sourceType '{}' sourceName '{}' sourceIcon '{}{}' __K_EX_LAUNCH_REQUESTOR 'user' 2>&1",
        inp_type, inp_type, safe, ICON_DIR, icon_name
    );
    exec_cmd(&cmd, false)
}

pub fn sleep_tv(mins: i32) -> VetroActionResult {
    if mins <= 0 {
        exec_cmd("/usr/bin/input_keyevent XF86PowerOff 2>&1", false)
    } else {
        let secs = mins.clamp(1, 240) * 60;
        exec_cmd(
            &format!("(sleep {}; /usr/bin/input_keyevent XF86PowerOff) > /dev/null 2>&1 < /dev/null & echo OK", secs),
            false,
        )
    }
}

pub fn launch_ad_free_youtube() -> VetroActionResult {
    let Some(b) = ensure_base() else {
        return VetroActionResult { ok: false, message: "vetro unreachable".to_string() };
    };
    let Some((code, text)) = post_text(long_agent(), &format!("{}/plugins/youtube/api/open", b), "text/plain", "{}") else {
        return VetroActionResult { ok: false, message: "request failed".to_string() };
    };
    if !(200..300).contains(&code) {
        return VetroActionResult { ok: false, message: format!("HTTP {}", code) };
    }
    if let Ok(doc) = serde_json::from_str::<Value>(&text) {
        if doc.get("ok").and_then(Value::as_bool).unwrap_or(false) {
            let warn = doc.get("warning").and_then(Value::as_str).unwrap_or("").to_string();
            return VetroActionResult { ok: true, message: warn };
        }
        let err = doc.get("error").and_then(Value::as_str).unwrap_or("shard error").to_string();
        return VetroActionResult { ok: false, message: err };
    }
    VetroActionResult { ok: false, message: "invalid response".to_string() }
}

pub fn launch_app(app_id: &str) -> VetroActionResult {
    if !is_safe_id(app_id) {
        return VetroActionResult { ok: false, message: "bad id".to_string() };
    }
    exec_cmd(&format!("app_launcher -s {} 2>&1", app_id), false)
}

pub fn kill_app(app_id: &str) -> VetroActionResult {
    if !is_safe_id(app_id) {
        return VetroActionResult { ok: false, message: "bad id".to_string() };
    }
    exec_cmd(&format!("app_launcher -k {} 2>&1", app_id), false)
}

pub fn uninstall_app(pkg_id: &str, app_id: &str) -> VetroActionResult {
    if !is_safe_id(pkg_id) || !is_safe_id(app_id) {
        return VetroActionResult { ok: false, message: "bad package id".to_string() };
    }
    if let Some(b) = ensure_base() {
        let payload = serde_json::json!({ "appId": app_id, "action": "uninstall" }).to_string();
        if let Some((200..=299, text)) = post_text(long_agent(), &format!("{}/components/action", b), "application/json", &payload) {
            if let Ok(doc) = serde_json::from_str::<Value>(&text) {
                if doc.get("ok").and_then(Value::as_bool).unwrap_or(false) {
                    return VetroActionResult { ok: true, message: "uninstalled via Vetro".to_string() };
                }
            }
        }
    }
    let cmd = format!(
        "pkgcmd -u -n {} 2>&1; r=$?; echo pkgcmd_exit_$r; if [ $r -ne 0 ] && command -v vd_appuninstall >/dev/null 2>&1; then vd_appuninstall {} 2>&1; echo vd_exit_$?; fi",
        pkg_id, app_id
    );
    exec_cmd(&cmd, true)
}

pub fn get_running_apps() -> Vec<String> {
    let res = exec_cmd("app_launcher -S 2>&1", false);
    if !res.ok {
        return Vec::new();
    }
    parse_running_apps(&res.message)
}
