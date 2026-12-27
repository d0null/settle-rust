mod app_filter;
mod data;
mod http;
mod imgproc;
mod palette;
mod store;
mod sys;
mod time_ve;
mod vetro;

use std::ffi::{CStr, CString};
use std::os::raw::{c_char, c_int};
use std::sync::OnceLock;
use std::time::Instant;

static START: OnceLock<Instant> = OnceLock::new();

fn cstr_to_str<'a>(ptr: *const c_char) -> &'a str {
    if ptr.is_null() {
        return "";
    }
    unsafe { CStr::from_ptr(ptr) }.to_str().unwrap_or("")
}

fn to_c_string(s: String) -> *mut c_char {
    let sanitized = if s.as_bytes().contains(&0) {
        s.replace('\0', "")
    } else {
        s
    };
    match CString::new(sanitized) {
        Ok(cs) => cs.into_raw(),
        Err(_) => std::ptr::null_mut(),
    }
}

fn to_json_c_string<T: serde::Serialize>(val: &T) -> *mut c_char {
    match serde_json::to_string(val) {
        Ok(s) => to_c_string(s),
        Err(_) => std::ptr::null_mut(),
    }
}

fn write_buf(dst: *mut c_char, cap: c_int, text: &str) -> c_int {
    if dst.is_null() || cap <= 0 {
        return 0;
    }
    if cap == 1 {
        unsafe { *(dst as *mut u8) = 0; }
        return 0;
    }
    let bytes = text.as_bytes();
    let mut n = bytes.len().min((cap - 1) as usize);
    while n > 0 && !text.is_char_boundary(n) {
        n -= 1;
    }
    unsafe {
        std::ptr::copy_nonoverlapping(bytes.as_ptr(), dst as *mut u8, n);
        *(dst as *mut u8).add(n) = 0;
    }
    n as c_int
}

/* ======================== LIFECYCLE & MEMORY ======================== */

#[no_mangle]
pub extern "C" fn settle_init() -> c_int {
    let _ = START.get_or_init(Instant::now);
    http::init_tls();
    1
}

#[no_mangle]
pub extern "C" fn settle_free_string(ptr: *mut c_char) {
    if !ptr.is_null() {
        unsafe { drop(CString::from_raw(ptr)); }
    }
}

#[no_mangle]
pub extern "C" fn settle_uptime_ms() -> i64 {
    START.get_or_init(Instant::now).elapsed().as_millis() as i64
}

/* ======================== SYSTEM TELEMETRY & HASHING ======================== */

#[no_mangle]
pub extern "C" fn settle_rss_mb_x10() -> c_int {
    sys::rss_mb_x10()
}

#[no_mangle]
pub extern "C" fn settle_free_mem_mb() -> c_int {
    sys::free_mem_mb()
}

#[no_mangle]
pub extern "C" fn settle_mem_stats(rss_x10_out: *mut c_int, avail_mb_out: *mut c_int) -> c_int {
    let rss = sys::rss_mb_x10();
    let avail = sys::free_mem_mb();
    if !rss_x10_out.is_null() { unsafe { *rss_x10_out = rss; } }
    if !avail_mb_out.is_null() { unsafe { *avail_mb_out = avail; } }
    1
}

#[no_mangle]
pub extern "C" fn settle_sys_stats(
    rss_x10_out: *mut c_int,
    avail_mb_out: *mut c_int,
    soc_temp_x10_out: *mut c_int,
    uptime_mins_out: *mut c_int,
) -> c_int {
    let rss = sys::rss_mb_x10();
    let avail = sys::free_mem_mb();
    let temp = sys::soc_temp_x10();
    let up = sys::uptime_mins();
    if !rss_x10_out.is_null() { unsafe { *rss_x10_out = rss; } }
    if !avail_mb_out.is_null() { unsafe { *avail_mb_out = avail; } }
    if !soc_temp_x10_out.is_null() { unsafe { *soc_temp_x10_out = temp; } }
    if !uptime_mins_out.is_null() { unsafe { *uptime_mins_out = up; } }
    1
}

#[no_mangle]
pub extern "C" fn settle_fnv1a64(ptr: *const u8, len: c_int) -> u64 {
    if ptr.is_null() || len <= 0 {
        return 14695981039346656037;
    }
    let slice = unsafe { std::slice::from_raw_parts(ptr, len as usize) };
    sys::fnv1a64(slice)
}

#[no_mangle]
pub extern "C" fn settle_prune_cache(
    dir_ptr: *const c_char,
    max_files: c_int,
    keep_files: c_int,
    max_bytes: i64,
) -> c_int {
    let dir = cstr_to_str(dir_ptr);
    if dir.is_empty() { return 0; }
    let n = sys::prune_cache_dir(dir, max_files, keep_files, max_bytes);
    if n > 0 {
        data::poster_index_clear(dir);
    }
    n
}

#[no_mangle]
pub extern "C" fn settle_poster_index_invalidate(path_ptr: *const c_char) {
    let p = cstr_to_str(path_ptr);
    if !p.is_empty() {
        data::poster_index_invalidate_path(p);
    }
}

/* ======================== PALETTE & IMAGE MAGIC ======================== */

#[no_mangle]
pub extern "C" fn settle_detect_image_type(path_ptr: *const c_char) -> c_int {
    let p = cstr_to_str(path_ptr);
    if p.is_empty() { return 0; }
    palette::detect_image_file(p)
}

#[no_mangle]
pub extern "C" fn settle_extract_jpeg_palette(
    path_ptr: *const c_char,
    accent_out: *mut u8,
    ambient_out: *mut u8,
) -> c_int {
    let p = cstr_to_str(path_ptr);
    let Some(pal) = palette::extract_jpeg_palette_path(p) else {
        return 0;
    };
    if !accent_out.is_null() {
        unsafe { *accent_out.add(0) = pal.accent.0; *accent_out.add(1) = pal.accent.1; *accent_out.add(2) = pal.accent.2; }
    }
    if !ambient_out.is_null() {
        unsafe { *ambient_out.add(0) = pal.ambient.0; *ambient_out.add(1) = pal.ambient.1; *ambient_out.add(2) = pal.ambient.2; }
    }
    1
}

/* ======================== TIME & GREETING ======================== */

#[no_mangle]
pub extern "C" fn settle_ve_greeting(out_buf: *mut c_char, out_cap: c_int) -> c_int {
    let (bucket, text) = time_ve::ve_greeting_now();
    write_buf(out_buf, out_cap, text);
    bucket
}

#[no_mangle]
pub extern "C" fn settle_ve_time_12h(unix_secs: i64, out_buf: *mut c_char, out_cap: c_int) -> c_int {
    let mut sb = time_ve::StackBuf::<16>::new();
    time_ve::format_ve_time_12h_into(unix_secs, &mut sb);
    write_buf(out_buf, out_cap, sb.as_str())
}

#[no_mangle]
pub extern "C" fn settle_ve_clock(
    clk_buf: *mut c_char, clk_cap: c_int,
    date_buf: *mut c_char, date_cap: c_int,
    short_buf: *mut c_char, short_cap: c_int,
) -> c_int {
    let secs = time_ve::now_secs();
    let mut clk = time_ve::StackBuf::<64>::new();
    let mut dt = time_ve::StackBuf::<64>::new();
    let mut sd = time_ve::StackBuf::<64>::new();
    time_ve::format_ve_clock_into(secs, &mut clk, &mut dt, &mut sd);
    write_buf(clk_buf, clk_cap, clk.as_str());
    write_buf(date_buf, date_cap, dt.as_str());
    write_buf(short_buf, short_cap, sd.as_str());
    1
}

#[no_mangle]
pub extern "C" fn settle_iso_day_es(iso_ptr: *const c_char, out_buf: *mut c_char, out_cap: c_int) -> c_int {
    let iso = cstr_to_str(iso_ptr);
    match time_ve::iso_day_es_str(iso) {
        Some(name) => write_buf(out_buf, out_cap, name),
        None => 0,
    }
}

/* ======================== ZERO-REGEX APP FILTER ======================== */

#[no_mangle]
pub extern "C" fn settle_should_keep_app(id_ptr: *const c_char, label_ptr: *const c_char, is_no_display: c_int) -> c_int {
    if app_filter::should_keep_app(cstr_to_str(id_ptr), cstr_to_str(label_ptr), is_no_display != 0) { 1 } else { 0 }
}

#[no_mangle]
pub extern "C" fn settle_is_store_id(id_ptr: *const c_char) -> c_int {
    if app_filter::is_store_id(cstr_to_str(id_ptr)) { 1 } else { 0 }
}

#[no_mangle]
pub extern "C" fn settle_is_preloaded_app(id_ptr: *const c_char) -> c_int {
    if app_filter::is_preloaded(cstr_to_str(id_ptr)) { 1 } else { 0 }
}

#[no_mangle]
pub extern "C" fn settle_clean_app_label(raw_ptr: *const c_char, out_buf: *mut c_char, out_cap: c_int) -> c_int {
    let cleaned = app_filter::clean_app_label(cstr_to_str(raw_ptr));
    write_buf(out_buf, out_cap, &cleaned)
}

/* ======================== DATA, VELVET, TMDB, SEARCH & GALLERY ======================== */

#[no_mangle]
pub extern "C" fn settle_fetch_weather(
    data_dir: *const c_char, lat: f64, lon: f64, place: *const c_char, tz: *const c_char, force: c_int,
) -> *mut c_char {
    match data::fetch_weather(cstr_to_str(data_dir), lat, lon, cstr_to_str(place), cstr_to_str(tz), force != 0) {
        Some(w) => to_json_c_string(&w),
        None => std::ptr::null_mut(),
    }
}

#[no_mangle]
pub extern "C" fn settle_fetch_eth(data_dir: *const c_char, force: c_int) -> *mut c_char {
    match data::fetch_eth(cstr_to_str(data_dir), force != 0) {
        Some(e) => to_json_c_string(&e),
        None => std::ptr::null_mut(),
    }
}

#[no_mangle]
pub extern "C" fn settle_fetch_bcv(data_dir: *const c_char, force: c_int) -> *mut c_char {
    match data::fetch_bcv(cstr_to_str(data_dir), force != 0) {
        Some(b) => to_json_c_string(&b),
        None => std::ptr::null_mut(),
    }
}

#[no_mangle]
pub extern "C" fn settle_probe_lan(pc_url: *const c_char, velvet_base: *const c_char) -> c_int {
    data::probe_lan(cstr_to_str(pc_url), cstr_to_str(velvet_base))
}

#[no_mangle]
pub extern "C" fn settle_fetch_velvet_home(data_dir: *const c_char, velvet_base: *const c_char) -> *mut c_char {
    to_json_c_string(&data::fetch_velvet_home(cstr_to_str(data_dir), cstr_to_str(velvet_base)))
}

#[no_mangle]
pub extern "C" fn settle_fetch_live_sports(data_dir: *const c_char, velvet_base: *const c_char) -> *mut c_char {
    to_json_c_string(&data::fetch_live_sports(cstr_to_str(data_dir), cstr_to_str(velvet_base)))
}

#[no_mangle]
pub extern "C" fn settle_fetch_tmdb_trending(
    data_dir: *const c_char, tmdb_key: *const c_char, kind: *const c_char, force: c_int,
) -> *mut c_char {
    to_json_c_string(&data::fetch_tmdb_trending(
        cstr_to_str(data_dir), cstr_to_str(tmdb_key), cstr_to_str(kind), force != 0,
    ))
}

#[no_mangle]
pub extern "C" fn settle_roll_surprise(data_dir: *const c_char, tmdb_key: *const c_char) -> *mut c_char {
    match data::roll_surprise(cstr_to_str(data_dir), cstr_to_str(tmdb_key)) {
        Some(item) => to_json_c_string(&item),
        None => std::ptr::null_mut(),
    }
}

#[no_mangle]
pub extern "C" fn settle_fetch_watch_providers(
    data_dir: *const c_char, tmdb_key: *const c_char, region: *const c_char, media_type: *const c_char, tmdb_id: c_int,
) -> *mut c_char {
    match data::fetch_watch_providers(
        cstr_to_str(data_dir), cstr_to_str(tmdb_key), cstr_to_str(region), cstr_to_str(media_type), tmdb_id,
    ) {
        Some(e) => to_json_c_string(&e),
        None => std::ptr::null_mut(),
    }
}

#[no_mangle]
pub extern "C" fn settle_flush_providers(data_dir: *const c_char, force: c_int) {
    data::flush_providers(cstr_to_str(data_dir), force != 0);
}

#[no_mangle]
pub extern "C" fn settle_apply_enrichment(data_dir: *const c_char, items_json: *const c_char) -> *mut c_char {
    let raw = cstr_to_str(items_json);
    let Ok(mut items) = serde_json::from_str::<Vec<data::MediaItem>>(raw) else {
        return std::ptr::null_mut();
    };
    let dir = cstr_to_str(data_dir);
    data::apply_enrichment_and_providers(dir, &mut items);
    let posters_dir = std::path::Path::new(dir).join("posters");
    data::populate_derived_fields(&posters_dir.to_string_lossy(), &mut items);
    to_json_c_string(&items)
}

#[no_mangle]
pub extern "C" fn settle_search_all(
    data_dir: *const c_char, velvet_base: *const c_char, tmdb_key: *const c_char, query: *const c_char,
) -> *mut c_char {
    to_json_c_string(&data::search_all(
        cstr_to_str(data_dir), cstr_to_str(velvet_base), cstr_to_str(tmdb_key), cstr_to_str(query),
    ))
}

#[no_mangle]
pub extern "C" fn settle_ensure_image(
    url: *const c_char,
    base_path: *const c_char,
    posters_dir: *const c_char,
    target_w: c_int,
    target_h: c_int,
    extract_accent: c_int,
) -> *mut c_char {
    match data::ensure_image(
        cstr_to_str(url),
        cstr_to_str(base_path),
        cstr_to_str(posters_dir),
        target_w.max(0) as usize,
        target_h.max(0) as usize,
        extract_accent != 0,
    ) {
        Some(res) => to_json_c_string(&res),
        None => std::ptr::null_mut(),
    }
}

#[no_mangle]
pub extern "C" fn settle_gallery_current(data_dir: *const c_char) -> *mut c_char {
    to_json_c_string(&data::gallery_current(cstr_to_str(data_dir)))
}

#[no_mangle]
pub extern "C" fn settle_gallery_step(data_dir: *const c_char, delta: c_int) -> *mut c_char {
    to_json_c_string(&data::gallery_step(cstr_to_str(data_dir), delta))
}

#[no_mangle]
pub extern "C" fn settle_gallery_fetch(
    data_dir: *const c_char, unsplash_key: *const c_char, queries_json: *const c_char, w: c_int, h: c_int, force: c_int,
) -> *mut c_char {
    to_json_c_string(&data::gallery_fetch(
        cstr_to_str(data_dir), cstr_to_str(unsplash_key), cstr_to_str(queries_json), w, h, force != 0,
    ))
}

#[no_mangle]
pub extern "C" fn settle_velvet_deeplink(
    velvet_base: *const c_char, media_id: *const c_char, title: *const c_char, media_type: *const c_char, tmdb: c_int,
) -> c_int {
    if data::post_velvet_deeplink(
        cstr_to_str(velvet_base), cstr_to_str(media_id), cstr_to_str(title), cstr_to_str(media_type), tmdb,
    ) { 1 } else { 0 }
}

/* ======================== BOOT SNAPSHOT, SYNC ALL, DETAILS, FUZZY SEARCH & BATCH PREFETCH ======================== */

#[no_mangle]
pub extern "C" fn settle_load_boot_snapshot(data_dir: *const c_char, posters_dir: *const c_char) -> *mut c_char {
    to_json_c_string(&store::load_boot_snapshot(cstr_to_str(data_dir), cstr_to_str(posters_dir)))
}

#[no_mangle]
pub extern "C" fn settle_sync_all_boot(
    data_dir: *const c_char,
    posters_dir: *const c_char,
    pc_url: *const c_char,
    velvet_base: *const c_char,
    tmdb_key: *const c_char,
    unsplash_key: *const c_char,
    queries_json: *const c_char,
    lat: f64,
    lon: f64,
    place: *const c_char,
    tz: *const c_char,
    wall_w: c_int,
    wall_h: c_int,
) -> *mut c_char {
    to_json_c_string(&data::sync_all_boot(
        cstr_to_str(data_dir),
        cstr_to_str(posters_dir),
        cstr_to_str(pc_url),
        cstr_to_str(velvet_base),
        cstr_to_str(tmdb_key),
        cstr_to_str(unsplash_key),
        cstr_to_str(queries_json),
        lat,
        lon,
        cstr_to_str(place),
        cstr_to_str(tz),
        wall_w,
        wall_h,
    ))
}

#[no_mangle]
pub extern "C" fn settle_fetch_item_details(tmdb_key: *const c_char, media_type: *const c_char, tmdb_id: c_int) -> *mut c_char {
    match data::fetch_item_details(cstr_to_str(tmdb_key), cstr_to_str(media_type), tmdb_id) {
        Some(d) => to_json_c_string(&d),
        None => std::ptr::null_mut(),
    }
}

#[no_mangle]
pub extern "C" fn settle_local_fuzzy_search(data_dir: *const c_char, posters_dir: *const c_char, query: *const c_char) -> *mut c_char {
    to_json_c_string(&store::local_fuzzy_search(cstr_to_str(data_dir), cstr_to_str(posters_dir), cstr_to_str(query)))
}

#[no_mangle]
pub extern "C" fn settle_quick_picks(data_dir: *const c_char, posters_dir: *const c_char) -> *mut c_char {
    to_json_c_string(&store::quick_picks(cstr_to_str(data_dir), cstr_to_str(posters_dir)))
}

#[no_mangle]
pub extern "C" fn settle_watchlist_toggle(data_dir: *const c_char, posters_dir: *const c_char, item_json: *const c_char) -> *mut c_char {
    let Ok(item) = serde_json::from_str::<data::MediaItem>(cstr_to_str(item_json)) else {
        return std::ptr::null_mut();
    };
    to_json_c_string(&store::watchlist_toggle(cstr_to_str(data_dir), cstr_to_str(posters_dir), item))
}

#[no_mangle]
pub extern "C" fn settle_watchlist_toggle_delta(data_dir: *const c_char, posters_dir: *const c_char, item_json: *const c_char) -> *mut c_char {
    let Ok(item) = serde_json::from_str::<data::MediaItem>(cstr_to_str(item_json)) else {
        return std::ptr::null_mut();
    };
    to_json_c_string(&store::watchlist_toggle_delta(cstr_to_str(data_dir), cstr_to_str(posters_dir), item))
}

#[no_mangle]
pub extern "C" fn settle_record_search_history(data_dir: *const c_char, query: *const c_char) -> *mut c_char {
    to_json_c_string(&store::record_search_history(cstr_to_str(data_dir), cstr_to_str(query)))
}

#[no_mangle]
pub extern "C" fn settle_prefetch_batch(reqs_json: *const c_char, posters_dir: *const c_char) -> *mut c_char {
    let raw = cstr_to_str(reqs_json);
    let Ok(reqs) = serde_json::from_str::<Vec<data::PrefetchReq>>(raw) else {
        return std::ptr::null_mut();
    };
    to_json_c_string(&data::prefetch_images_batch(&reqs, cstr_to_str(posters_dir)))
}

#[no_mangle]
pub extern "C" fn settle_poster_cache_stats(posters_dir: *const c_char) -> *mut c_char {
    to_json_c_string(&store::poster_cache_stats(cstr_to_str(posters_dir)))
}

#[no_mangle]
pub extern "C" fn settle_optimize_poster_cache(posters_dir: *const c_char) -> c_int {
    imgproc::optimize_existing_cache(cstr_to_str(posters_dir))
}

/* ======================== VETRO HARDWARE CONTROLLER ======================== */

#[no_mangle]
pub extern "C" fn settle_vetro_init(hint_host: *const c_char, port: c_int) {
    vetro::init_vetro(cstr_to_str(hint_host), port.clamp(1, 65535) as u16);
}

#[no_mangle]
pub extern "C" fn settle_vetro_exec(cmd: *const c_char) -> *mut c_char {
    to_json_c_string(&vetro::exec_cmd(cstr_to_str(cmd), false))
}

#[no_mangle]
pub extern "C" fn settle_vetro_read_state() -> *mut c_char {
    to_json_c_string(&vetro::read_control_state())
}

#[no_mangle]
pub extern "C" fn settle_vetro_set_home(target_app_id: *const c_char) -> *mut c_char {
    to_json_c_string(&vetro::set_default_home(cstr_to_str(target_app_id)))
}

#[no_mangle]
pub extern "C" fn settle_vetro_set_backlight(val: c_int) -> *mut c_char {
    to_json_c_string(&vetro::set_backlight(val))
}

#[no_mangle]
pub extern "C" fn settle_vetro_set_picture_mode(code: c_int) -> *mut c_char {
    to_json_c_string(&vetro::set_picture_mode(code))
}

#[no_mangle]
pub extern "C" fn settle_vetro_set_sound_mode(code: c_int) -> *mut c_char {
    to_json_c_string(&vetro::set_sound_mode(code))
}

#[no_mangle]
pub extern "C" fn settle_vetro_apply_scene(bl: c_int, pic_mode: c_int, snd_mode: c_int) -> *mut c_char {
    to_json_c_string(&vetro::apply_cinema_scene(bl, pic_mode, snd_mode))
}

#[no_mangle]
pub extern "C" fn settle_vetro_switch_input(inp_type: c_int, label: *const c_char) -> *mut c_char {
    to_json_c_string(&vetro::switch_input(inp_type, cstr_to_str(label)))
}

#[no_mangle]
pub extern "C" fn settle_vetro_sleep(mins: c_int) -> *mut c_char {
    to_json_c_string(&vetro::sleep_tv(mins))
}

#[no_mangle]
pub extern "C" fn settle_vetro_launch_youtube() -> *mut c_char {
    to_json_c_string(&vetro::launch_ad_free_youtube())
}

#[no_mangle]
pub extern "C" fn settle_vetro_launch_app(app_id: *const c_char) -> *mut c_char {
    to_json_c_string(&vetro::launch_app(cstr_to_str(app_id)))
}

#[no_mangle]
pub extern "C" fn settle_vetro_kill_app(app_id: *const c_char) -> *mut c_char {
    to_json_c_string(&vetro::kill_app(cstr_to_str(app_id)))
}

#[no_mangle]
pub extern "C" fn settle_vetro_uninstall_app(pkg_id: *const c_char, app_id: *const c_char) -> *mut c_char {
    to_json_c_string(&vetro::uninstall_app(cstr_to_str(pkg_id), cstr_to_str(app_id)))
}

#[no_mangle]
pub extern "C" fn settle_vetro_running_apps() -> *mut c_char {
    to_json_c_string(&vetro::get_running_apps())
}

/* ======================== UNIT TESTS ======================== */

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn test_iso_day_and_clock() {
        assert_eq!(time_ve::iso_day_es_str("1970-01-01"), Some("JUE"));
        assert_eq!(time_ve::iso_day_es_str("2024-02-29"), Some("JUE"));
        assert_eq!(time_ve::iso_day_es_str("2026-12-26"), Some("SÁB"));
        assert_eq!(time_ve::iso_day_es_str("bad-date"), None);

        let mut clk = time_ve::StackBuf::<64>::new();
        let mut dt = time_ve::StackBuf::<64>::new();
        let mut sd = time_ve::StackBuf::<64>::new();
        time_ve::format_ve_clock_into(1_797_177_900, &mut clk, &mut dt, &mut sd);
        assert_eq!(clk.as_str(), "12:05 PM");
        assert_eq!(dt.as_str(), "Domingo, 13 de diciembre");
        assert_eq!(sd.as_str(), "Dom 13 dic");
    }

    #[test]
    fn test_meminfo_and_avoc_parsing() {
        let sample = b"MemTotal:        1024000 kB\nMemFree:          120000 kB\nMemAvailable:     327680 kB\n";
        assert_eq!(sys::parse_mem_available_mb(sample), Some(320));

        let avoc = "BRI ii 24 0\nPMD ii 65538 0\nSMD uu 5 0\n";
        assert_eq!(vetro::parse_avoc(avoc, "BRI"), 24);
        assert_eq!(vetro::parse_avoc(avoc, "PMD"), 65538);
        assert_eq!(vetro::parse_avoc(avoc, "SMD"), 5);
        assert_eq!(vetro::parse_avoc(avoc, "MISSING"), -1);
    }

    #[test]
    fn test_zero_regex_filters_and_providers() {
        assert!(app_filter::is_store_id("vFZroxtuNO.NuvioTV"));
        assert!(!app_filter::is_store_id("short.App"));
        assert!(app_filter::should_keep_app("vFZroxtuNO.NuvioTV", "Nuvio", false));
        assert!(!app_filter::should_keep_app("RLG7q8qF4a.dummy", "YouTube Dummy", false));
        assert!(app_filter::should_keep_app("org.tizen.netflix-app", "Netflix", true));
        assert!(!app_filter::should_keep_app("SettleRs01.Native", "Settle Rust", false));
        assert_eq!(app_filter::clean_app_label("YouTube - Official TV"), "YouTube");

        assert_eq!(data::short_provider_name("Amazon Prime Video with Ads"), "Prime Video");
        assert_eq!(data::short_provider_name("HBO Max Amazon Channel"), "Max");
        assert_eq!(data::short_provider_name("Disney Plus"), "Disney+");
        assert_eq!(data::short_provider_name("Apple TV+"), "Apple TV");
    }

    #[test]
    fn test_running_apps_parser() {
        let out = "Running:\n  VelvetTV01.Velvet (pid 1200)\n  SettleRs01.Native\n  org.tizen.netflix-app\n  vetrotvapp.app\n  org.tizen.tv-viewer\n  vFZroxtuNO.NuvioTV\n";
        let apps = vetro::parse_running_apps(out);
        assert_eq!(apps, vec!["VelvetTV01.Velvet", "org.tizen.netflix-app", "vFZroxtuNO.NuvioTV"]);
    }

    #[test]
    fn test_magic_palette_and_hash() {
        assert_eq!(palette::detect_image_magic(&[0xFF, 0xD8, 0xFF, 0xE0]), 1);
        assert_eq!(palette::detect_image_magic(&[0x89, 0x50, 0x4E, 0x47]), 2);
        assert_eq!(palette::detect_image_magic(b"RIFF1234WEBP"), 3);
        assert_eq!(sys::fnv1a64(b"hello"), 0xa430d84680aabd0b);

        let mut teal = Vec::with_capacity(64 * 64 * 3);
        for _ in 0..(64 * 64) {
            teal.extend_from_slice(&[20, 175, 195]);
        }
        let pal = palette::score_rgb_samples(&teal, 3);
        assert!(pal.accent.2 > pal.accent.0 && pal.accent.1 > pal.accent.0);
        assert!(pal.ambient.0 < 60 && pal.ambient.1 < 60 && pal.ambient.2 < 60);
        assert!(pal.avg_luma > 100 && pal.avg_luma < 180);
    }

    #[test]
    fn test_url_encode_safety_and_prebake() {
        assert_eq!(http::url_encode("Dune: Part Two"), "Dune%3A%20Part%20Two");
        assert_eq!(app_filter::sanitize_input_label("HDMI 1; rm"), "HDMI 1 rm");

        // Build a real synthetic 600x900 RGB JPEG, verify Rust cover-downscales to exact 180x270 + extracts palette
        let mut src = Vec::with_capacity(600 * 900 * 3);
        for y in 0..900 {
            for x in 0..600 {
                src.push(((x * 255) / 600) as u8);
                src.push(140);
                src.push(((y * 255) / 900) as u8);
            }
        }
        let mut big_jpg = Vec::new();
        jpeg_encoder::Encoder::new(&mut big_jpg, 92)
            .encode(&src, 600, 900, jpeg_encoder::ColorType::Rgb)
            .unwrap();
        let baked = imgproc::prebake_jpeg(big_jpg.clone(), 180, 270, 82, true);
        assert!(baked.was_resized);
        assert!(baked.bytes.len() < big_jpg.len());
        assert!(baked.palette.is_some());
        let mut dec = zune_jpeg::JpegDecoder::new(baked.bytes.as_slice());
        dec.decode_headers().unwrap();
        let info = dec.info().unwrap();
        assert_eq!((info.width, info.height), (180, 270));
    }

    #[test]
    fn test_display_meta_formatting() {
        let it = data::MediaItem {
            year: "2026".into(),
            certification: "PG-13".into(),
            runtime_mins: 132,
            genres: "Animation · Adventure".into(),
            ..data::MediaItem::default()
        };
        assert_eq!(data::format_display_meta(&it), "2026  ·  PG-13  ·  2h 12m  ·  Animation · Adventure");
    }
}
