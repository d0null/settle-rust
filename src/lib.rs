use std::ffi::CStr;
use std::fs;
use std::os::raw::{c_char, c_int};
use std::sync::OnceLock;
use std::time::{Instant, SystemTime, UNIX_EPOCH};

static START: OnceLock<Instant> = OnceLock::new();

#[no_mangle]
pub extern "C" fn settle_init() -> c_int {
    let _ = START.get_or_init(Instant::now);
    1
}

#[no_mangle]
pub extern "C" fn settle_uptime_ms() -> i64 {
    let t0 = START.get_or_init(Instant::now);
    t0.elapsed().as_millis() as i64
}

/// Returns resident memory (RSS) in tenths of MB (e.g. 413 = 41.3 MB).
#[no_mangle]
pub extern "C" fn settle_rss_mb_x10() -> c_int {
    if let Ok(s) = fs::read_to_string("/proc/self/statm") {
        let mut parts = s.split_whitespace();
        let _size = parts.next();
        if let Some(res_pages) = parts.next().and_then(|v| v.parse::<u64>().ok()) {
            let mb10 = (res_pages * 4096 * 10) / (1024 * 1024);
            return mb10 as c_int;
        }
    }
    0
}

fn write_buf(dst: *mut c_char, cap: c_int, text: &str) -> c_int {
    if dst.is_null() || cap <= 1 {
        return 0;
    }
    let bytes = text.as_bytes();
    let n = bytes.len().min((cap - 1) as usize);
    unsafe {
        std::ptr::copy_nonoverlapping(bytes.as_ptr(), dst as *mut u8, n);
        *(dst as *mut u8).add(n) = 0;
    }
    n as c_int
}

/// Formats Venezuela (UTC-4) 12h clock, full Spanish date, and short date into UTF-8 buffers.
#[no_mangle]
pub extern "C" fn settle_ve_clock(
    clk_buf: *mut c_char,
    clk_cap: c_int,
    date_buf: *mut c_char,
    date_cap: c_int,
    short_buf: *mut c_char,
    short_cap: c_int,
) -> c_int {
    let secs = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_secs() as i64)
        .unwrap_or(0);
    let ve = secs - 4 * 3600;
    let day_secs = ve.rem_euclid(86400);
    let h24 = (day_secs / 3600) as u32;
    let min = ((day_secs % 3600) / 60) as u32;
    let h12 = if h24 % 12 == 0 { 12 } else { h24 % 12 };
    let ampm = if h24 >= 12 { "PM" } else { "AM" };

    // Civil date (Howard Hinnant)
    let z = ve.div_euclid(86400) + 719468;
    let era = if z >= 0 { z } else { z - 146096 } / 146097;
    let doe = (z - era * 146097) as u32;
    let yoe = (doe - doe / 1460 + doe / 36524 - doe / 146096) / 365;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let day = doy - (153 * mp + 2) / 5 + 1;
    let month = if mp < 10 { mp + 3 } else { mp - 9 } as usize;
    let dow = (ve.div_euclid(86400) + 4).rem_euclid(7) as usize;

    let days = ["Domingo", "Lunes", "Martes", "Miércoles", "Jueves", "Viernes", "Sábado"];
    let d_short = ["Dom", "Lun", "Mar", "Mié", "Jue", "Vie", "Sáb"];
    let months = [
        "", "enero", "febrero", "marzo", "abril", "mayo", "junio",
        "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre",
    ];
    let m_short = ["", "ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sep", "oct", "nov", "dic"];

    let clk = format!("{}:{:02} {}", h12, min, ampm);
    let dt = format!("{}, {} de {}", days[dow], day, months[month]);
    let sd = format!("{} {} {}", d_short[dow], day, m_short[month]);
    write_buf(clk_buf, clk_cap, &clk);
    write_buf(date_buf, date_cap, &dt);
    write_buf(short_buf, short_cap, &sd);
    1
}

/// Converts ISO date "YYYY-MM-DD" to Spanish 3-letter weekday ("DOM", "LUN", ...).
#[no_mangle]
pub extern "C" fn settle_iso_day_es(iso_ptr: *const c_char, out_buf: *mut c_char, out_cap: c_int) -> c_int {
    if iso_ptr.is_null() {
        return 0;
    }
    let iso = unsafe { CStr::from_ptr(iso_ptr) }.to_string_lossy();
    let mut parts = iso.split('-');
    let y: i64 = match parts.next().and_then(|s| s.parse().ok()) { Some(v) => v, None => return 0 };
    let m: i64 = match parts.next().and_then(|s| s.parse().ok()) { Some(v) => v, None => return 0 };
    let d: i64 = match parts.next().and_then(|s| s.parse().ok()) { Some(v) => v, None => return 0 };

    // Days since 1970-01-01 (Howard Hinnant inverse)
    let y_adj = if m <= 2 { y - 1 } else { y };
    let era = if y_adj >= 0 { y_adj } else { y_adj - 399 } / 400;
    let yoe = y_adj - era * 400;
    let mp = if m > 2 { m - 3 } else { m + 9 };
    let doy = (153 * mp + 2) / 5 + d - 1;
    let doe = yoe * 365 + yoe / 4 - yoe / 100 + doy;
    let days_since_epoch = era * 146097 + doe - 719468;
    let dow = (days_since_epoch + 4).rem_euclid(7) as usize;
    let names = ["DOM", "LUN", "MAR", "MIÉ", "JUE", "VIE", "SÁB"];
    write_buf(out_buf, out_cap, names[dow])
}
