use std::os::raw::c_int;
use std::time::{SystemTime, UNIX_EPOCH};

pub fn now_secs() -> i64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_secs() as i64)
        .unwrap_or(0)
}

pub fn now_ms() -> i64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map(|d| d.as_millis() as i64)
        .unwrap_or(0)
}

pub fn today_key_ve() -> String {
    let ve = now_secs() - 4 * 3600;
    let z = ve.div_euclid(86400) + 719468;
    let era = if z >= 0 { z } else { z - 146096 } / 146097;
    let doe = (z - era * 146097) as u32;
    let yoe = (doe - doe / 1460 + doe / 36524 - doe / 146096) / 365;
    let y = (yoe as i64) + era * 400;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let d = doy - (153 * mp + 2) / 5 + 1;
    let m = if mp < 10 { mp + 3 } else { mp - 9 };
    let yr = if m <= 2 { y + 1 } else { y };
    format!("{}-{}-{}", yr, m, d)
}

pub fn greeting_for_hour(h24: u32) -> (c_int, &'static str) {
    match h24 {
        5..=11 => (1, "BUENOS DÍAS"),
        12..=18 => (2, "BUENAS TARDES"),
        19..=23 => (3, "BUENAS NOCHES"),
        _ => (0, "BUENAS NOCHES"),
    }
}

pub fn ve_greeting_now() -> (c_int, &'static str) {
    let ve = now_secs() - 4 * 3600;
    let h24 = ((ve.rem_euclid(86400)) / 3600) as u32;
    greeting_for_hour(h24)
}

pub struct StackBuf<const N: usize> {
    buf: [u8; N],
    len: usize,
}

impl<const N: usize> StackBuf<N> {
    #[inline]
    pub const fn new() -> Self {
        Self { buf: [0u8; N], len: 0 }
    }

    #[inline]
    pub fn push_str(&mut self, s: &str) {
        let avail = N - self.len;
        if avail == 0 {
            return;
        }
        let mut take = s.len().min(avail);
        while take > 0 && !s.is_char_boundary(take) {
            take -= 1;
        }
        self.buf[self.len..self.len + take].copy_from_slice(&s.as_bytes()[..take]);
        self.len += take;
    }

    #[inline]
    pub fn push_byte(&mut self, b: u8) {
        if self.len < N {
            self.buf[self.len] = b;
            self.len += 1;
        }
    }

    #[inline]
    pub fn push_u32(&mut self, mut v: u32) {
        let mut tmp = [0u8; 10];
        let mut i = 0usize;
        if v == 0 {
            self.push_byte(b'0');
            return;
        }
        while v > 0 {
            tmp[i] = b'0' + (v % 10) as u8;
            v /= 10;
            i += 1;
        }
        while i > 0 {
            i -= 1;
            self.push_byte(tmp[i]);
        }
    }

    #[inline]
    pub fn push_2d(&mut self, v: u32) {
        self.push_byte(b'0' + ((v / 10) % 10) as u8);
        self.push_byte(b'0' + (v % 10) as u8);
    }

    #[inline]
    pub fn as_str(&self) -> &str {
        unsafe { std::str::from_utf8_unchecked(&self.buf[..self.len]) }
    }
}

pub fn ve_time_12h_str(unix_secs: i64) -> String {
    let mut sb = StackBuf::<16>::new();
    format_ve_time_12h_into(unix_secs, &mut sb);
    sb.as_str().to_string()
}

pub fn format_ve_time_12h_into(unix_secs: i64, sb: &mut StackBuf<16>) {
    let ve = unix_secs - 4 * 3600;
    let day_secs = ve.rem_euclid(86400);
    let h24 = (day_secs / 3600) as u32;
    let min = ((day_secs % 3600) / 60) as u32;
    let h12 = if h24 % 12 == 0 { 12 } else { h24 % 12 };
    let ampm = if h24 >= 12 { "PM" } else { "AM" };

    sb.push_u32(h12);
    sb.push_byte(b':');
    sb.push_2d(min);
    sb.push_byte(b' ');
    sb.push_str(ampm);
}

pub fn format_ve_clock_into(
    unix_secs: i64,
    clk: &mut StackBuf<64>,
    dt: &mut StackBuf<64>,
    sd: &mut StackBuf<64>,
) {
    const DAYS: [&str; 7] = [
        "Domingo", "Lunes", "Martes", "Miércoles", "Jueves", "Viernes", "Sábado",
    ];
    const D_SHORT: [&str; 7] = ["Dom", "Lun", "Mar", "Mié", "Jue", "Vie", "Sáb"];
    const MONTHS: [&str; 13] = [
        "", "enero", "febrero", "marzo", "abril", "mayo", "junio",
        "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre",
    ];
    const M_SHORT: [&str; 13] = [
        "", "ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sep", "oct", "nov", "dic",
    ];

    let ve = unix_secs - 4 * 3600;
    let day_secs = ve.rem_euclid(86400);
    let h24 = (day_secs / 3600) as u32;
    let min = ((day_secs % 3600) / 60) as u32;
    let h12 = if h24 % 12 == 0 { 12 } else { h24 % 12 };
    let ampm = if h24 >= 12 { "PM" } else { "AM" };

    let z = ve.div_euclid(86400) + 719468;
    let era = if z >= 0 { z } else { z - 146096 } / 146097;
    let doe = (z - era * 146097) as u32;
    let yoe = (doe - doe / 1460 + doe / 36524 - doe / 146096) / 365;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let day = doy - (153 * mp + 2) / 5 + 1;
    let month = if mp < 10 { mp + 3 } else { mp - 9 } as usize;
    let dow = (ve.div_euclid(86400) + 4).rem_euclid(7) as usize;

    clk.push_u32(h12);
    clk.push_byte(b':');
    clk.push_2d(min);
    clk.push_byte(b' ');
    clk.push_str(ampm);

    dt.push_str(DAYS[dow]);
    dt.push_str(", ");
    dt.push_u32(day);
    dt.push_str(" de ");
    dt.push_str(MONTHS[month]);

    sd.push_str(D_SHORT[dow]);
    sd.push_byte(b' ');
    sd.push_u32(day);
    sd.push_byte(b' ');
    sd.push_str(M_SHORT[month]);
}

#[inline]
fn parse_i64_ascii(bytes: &[u8]) -> Option<i64> {
    if bytes.is_empty() {
        return None;
    }
    let mut idx = 0usize;
    let neg = bytes[0] == b'-';
    if neg {
        idx = 1;
        if idx >= bytes.len() {
            return None;
        }
    }
    let mut val: i64 = 0;
    for &b in &bytes[idx..] {
        if !b.is_ascii_digit() {
            return None;
        }
        val = val.checked_mul(10)?.checked_add((b - b'0') as i64)?;
    }
    Some(if neg { -val } else { val })
}

pub fn iso_day_es_str(iso: &str) -> Option<&'static str> {
    let bytes = iso.as_bytes();
    let mut parts = bytes.split(|&b| b == b'-');
    let y = parts.next().and_then(parse_i64_ascii)?;
    let m = parts.next().and_then(parse_i64_ascii).filter(|v| (1..=12).contains(v))?;
    let d = parts.next().and_then(parse_i64_ascii).filter(|v| (1..=31).contains(v))?;

    let y_adj = if m <= 2 { y - 1 } else { y };
    let era = if y_adj >= 0 { y_adj } else { y_adj - 399 } / 400;
    let yoe = y_adj - era * 400;
    let mp = if m > 2 { m - 3 } else { m + 9 };
    let doy = (153 * mp + 2) / 5 + d - 1;
    let doe = yoe * 365 + yoe / 4 - yoe / 100 + doy;
    let days_since_epoch = era * 146097 + doe - 719468;
    let dow = (days_since_epoch + 4).rem_euclid(7) as usize;
    const NAMES: [&str; 7] = ["DOM", "LUN", "MAR", "MIÉ", "JUE", "VIE", "SÁB"];
    Some(NAMES[dow])
}
