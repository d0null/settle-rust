use crate::http::{
    agent, fast_agent, get_bytes, get_text, get_text_headers, lan_agent, post_text, probe_url,
    read_json_file, url_encode, write_atomic, write_json_file,
};
use crate::imgproc::{is_valid_cached_file, is_valid_image_bytes, optimize_existing_cache, prebake_jpeg};
use crate::palette::{detect_image_magic, extract_jpeg_palette_bytes, image_ext_for_magic};
use crate::store::update_index_all;
use crate::sys::{fnv1a64, prune_cache_dir};
use crate::time_ve::{iso_day_es_str, now_ms, today_key_ve, ve_time_12h_str};
use serde::{Deserialize, Serialize};
use std::borrow::Cow;
use std::collections::{HashMap, HashSet, VecDeque};
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicBool, AtomicU32, AtomicU64, Ordering};
use std::sync::{Arc, Condvar, Mutex, OnceLock};

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase", default)]
pub struct ForecastDay {
    pub day: String,
    pub hi: i32,
    pub lo: i32,
    pub rain: i32,
    pub icon: String,
}

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase", default)]
pub struct WeatherData {
    pub at: i64,
    pub temp: i32,
    pub label: String,
    pub place: String,
    pub is_day: bool,
    pub days: Vec<ForecastDay>,
}

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase", default)]
pub struct EthData {
    pub at: i64,
    pub price: f64,
    pub change: f64,
}

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase", default)]
pub struct BcvData {
    pub at: i64,
    pub rate: f64,
}

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase", default)]
pub struct WallMeta {
    pub day: String,
    pub caption: String,
    pub credit: String,
    pub topic_idx: i32,
    pub accent_r: u8,
    pub accent_g: u8,
    pub accent_b: u8,
    pub has_accent: bool,
    pub avg_luma: u8,
    pub gallery_index: i32,
    pub gallery_total: i32,
}

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase", default)]
pub struct WallGalleryItem {
    pub file: String,
    pub caption: String,
    pub credit: String,
    pub accent_r: u8,
    pub accent_g: u8,
    pub accent_b: u8,
    pub has_accent: bool,
    pub avg_luma: u8,
}

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase", default)]
pub struct WallGallery {
    pub day: String,
    pub index: i32,
    pub topic_idx: i32,
    pub items: Vec<WallGalleryItem>,
}

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase", default)]
pub struct GalleryPhotoResult {
    pub path: String,
    pub meta: Option<WallMeta>,
    pub needs_fetch: bool,
}

fn is_zero_i32(v: &i32) -> bool { *v == 0 }
fn is_zero_u8(v: &u8) -> bool { *v == 0 }
fn is_zero_f64(v: &f64) -> bool { *v == 0.0 }
fn is_false(v: &bool) -> bool { !*v }

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase", default)]
pub struct MediaItem {
    #[serde(skip_serializing_if = "is_zero_i32")]
    pub tmdb: i32,
    #[serde(rename = "Type", skip_serializing_if = "String::is_empty")]
    pub media_type: String,
    #[serde(skip_serializing_if = "String::is_empty")]
    pub velvet_id: String,
    #[serde(skip_serializing_if = "String::is_empty")]
    pub live_id: String,
    #[serde(skip_serializing_if = "String::is_empty")]
    pub poster_url: String,
    #[serde(skip_serializing_if = "String::is_empty")]
    pub title: String,
    #[serde(skip_serializing_if = "String::is_empty")]
    pub year: String,
    #[serde(skip_serializing_if = "is_zero_f64")]
    pub rating: f64,
    #[serde(skip_serializing_if = "String::is_empty")]
    pub overview: String,
    #[serde(skip_serializing_if = "String::is_empty")]
    pub poster_path: String,
    #[serde(skip_serializing_if = "String::is_empty")]
    pub backdrop_path: String,
    #[serde(skip_serializing_if = "String::is_empty")]
    pub backdrop_url: String,
    #[serde(skip_serializing_if = "String::is_empty")]
    pub genres: String,
    #[serde(skip_serializing_if = "String::is_empty")]
    pub certification: String,
    #[serde(skip_serializing_if = "is_zero_i32")]
    pub runtime_mins: i32,
    #[serde(skip_serializing_if = "String::is_empty")]
    pub tagline: String,
    #[serde(skip_serializing_if = "String::is_empty")]
    pub cast: String,
    #[serde(skip_serializing_if = "String::is_empty")]
    pub display_meta: String,
    #[serde(skip_serializing_if = "String::is_empty")]
    pub cached_poster: String,
    #[serde(skip_serializing_if = "String::is_empty")]
    pub cached_backdrop: String,
    #[serde(skip_serializing_if = "is_zero_u8")]
    pub accent_r: u8,
    #[serde(skip_serializing_if = "is_zero_u8")]
    pub accent_g: u8,
    #[serde(skip_serializing_if = "is_zero_u8")]
    pub accent_b: u8,
    #[serde(skip_serializing_if = "is_false")]
    pub has_accent: bool,
    #[serde(skip_serializing_if = "String::is_empty")]
    pub provider_badge: String,
    #[serde(skip_serializing_if = "is_false")]
    pub is_streaming: bool,
    #[serde(skip_serializing_if = "is_false")]
    pub is_rent: bool,
    #[serde(skip_serializing_if = "String::is_empty")]
    pub stream_on: String,
    #[serde(skip_serializing_if = "String::is_empty")]
    pub rent_on: String,
    #[serde(skip_serializing_if = "is_false")]
    pub providers_loaded: bool,
    #[serde(skip_serializing_if = "is_zero_i32")]
    pub progress_pct: i32,
}

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase", default)]
pub struct MediaCache {
    pub day: String,
    pub items: Vec<MediaItem>,
}

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase", default)]
pub struct VelvetHomeResult {
    pub ok: bool,
    pub items: Vec<MediaItem>,
}

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase", default)]
pub struct ProviderCacheEntry {
    pub at: i64,
    pub badge: String,
    pub is_streaming: bool,
    pub is_rent: bool,
    pub stream_on: String,
    pub rent_on: String,
}

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase", default)]
pub struct ImageEnsureResult {
    pub path: String,
    pub r: u8,
    pub g: u8,
    pub b: u8,
    pub has_accent: bool,
}

#[derive(Clone, Debug, Default)]
struct VelvetEnrich {
    cert: String,
    runtime: i32,
    genres: String,
    r: u8,
    g: u8,
    b: u8,
    has_accent: bool,
}

#[derive(Default)]
struct ProviderStore {
    loaded_dir: String,
    map: HashMap<String, ProviderCacheEntry>,
    dirty: bool,
    last_save_ms: i64,
    pending_append: Vec<(String, ProviderCacheEntry)>,
    journal_lines: usize,
}

#[derive(Serialize, Deserialize)]
struct ProviderJournalLine {
    k: String,
    v: ProviderCacheEntry,
}

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase", default)]
pub struct ItemDetails {
    pub tagline: String,
    pub cast: String,
    pub genres: String,
    pub certification: String,
    pub runtime_mins: i32,
}

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase", default)]
pub struct PrefetchReq {
    pub index: i32,
    pub url: String,
    pub base_path: String,
    pub target_w: i32,
    pub target_h: i32,
}

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase", default)]
pub struct PrefetchHit {
    pub index: i32,
    pub path: String,
}

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase", default)]
pub struct SyncAllResult {
    pub weather: Option<WeatherData>,
    pub eth: Option<EthData>,
    pub bcv: Option<BcvData>,
    pub pc_online: bool,
    pub velvet_online: bool,
    pub gallery: GalleryPhotoResult,
    pub velvet_ok: bool,
    pub continue_watching: Vec<MediaItem>,
    pub shows: Vec<MediaItem>,
    pub movies: Vec<MediaItem>,
    pub live_events: Vec<MediaItem>,
}

static VELVET_META: OnceLock<Mutex<HashMap<String, VelvetEnrich>>> = OnceLock::new();
static DETAILS_CACHE: OnceLock<Mutex<HashMap<String, ItemDetails>>> = OnceLock::new();
static LIVE_CACHE: OnceLock<Mutex<Vec<MediaItem>>> = OnceLock::new();
static PROV_STORE: OnceLock<Mutex<ProviderStore>> = OnceLock::new();
static GALLERY_MEM: OnceLock<Mutex<Option<(String, WallGallery)>>> = OnceLock::new();
static IMAGE_DOWNLOADS: AtomicU32 = AtomicU32::new(0);
static PRUNE_RUNNING: AtomicBool = AtomicBool::new(false);

const MAX_VELVET_META: usize = 512;

/* ======================== ZERO-DOM TYPED API WIRE STRUCTS ======================== */

#[derive(Deserialize, Default)]
#[serde(default)]
struct OmCurrent {
    weather_code: Option<i64>,
    temperature_2m: Option<f64>,
    is_day: Option<i64>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct OmDaily<'a> {
    #[serde(borrow)]
    time: Option<Vec<Option<Cow<'a, str>>>>,
    temperature_2m_max: Option<Vec<Option<f64>>>,
    temperature_2m_min: Option<Vec<Option<f64>>>,
    precipitation_probability_max: Option<Vec<Option<f64>>>,
    weather_code: Option<Vec<Option<i64>>>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct OmResp<'a> {
    current: Option<OmCurrent>,
    #[serde(borrow)]
    daily: Option<OmDaily<'a>>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct BinanceTicker<'a> {
    #[serde(rename = "lastPrice", borrow)]
    last_price: Option<Cow<'a, str>>,
    #[serde(rename = "priceChangePercent", borrow)]
    price_change_percent: Option<Cow<'a, str>>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct CgEth {
    usd: Option<f64>,
    usd_24h_change: Option<f64>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct CgResp {
    ethereum: Option<CgEth>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct BcvResp {
    promedio: Option<f64>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct TmdbProvEntry<'a> {
    #[serde(borrow)]
    provider_name: Option<Cow<'a, str>>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct TmdbRegionProvs<'a> {
    #[serde(borrow)]
    flatrate: Option<Vec<TmdbProvEntry<'a>>>,
    #[serde(borrow)]
    free: Option<Vec<TmdbProvEntry<'a>>>,
    #[serde(borrow)]
    ads: Option<Vec<TmdbProvEntry<'a>>>,
    #[serde(borrow)]
    rent: Option<Vec<TmdbProvEntry<'a>>>,
    #[serde(borrow)]
    buy: Option<Vec<TmdbProvEntry<'a>>>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct TmdbProvsResp<'a> {
    #[serde(borrow)]
    results: Option<HashMap<Cow<'a, str>, TmdbRegionProvs<'a>>>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct VelvetIds {
    tmdb: Option<i64>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct VelvetPalette {
    focus_rgb: Option<Vec<Option<i64>>>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct VelvetProgress<'a> {
    #[serde(borrow)]
    last_played: Option<Cow<'a, str>>,
    percent: Option<f64>,
    watched: Option<bool>,
    season: Option<i64>,
    episode: Option<i64>,
    position_secs: Option<f64>,
    duration_secs: Option<f64>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct VelvetUpNext {
    season: Option<i64>,
    episode: Option<i64>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct VelvetItem<'a> {
    #[serde(borrow)]
    id: Option<Cow<'a, str>>,
    #[serde(borrow)]
    title: Option<Cow<'a, str>>,
    #[serde(borrow)]
    kind: Option<Cow<'a, str>>,
    ids: Option<VelvetIds>,
    year: Option<i64>,
    rating: Option<f64>,
    #[serde(borrow)]
    overview: Option<Cow<'a, str>>,
    #[serde(borrow)]
    poster_path: Option<Cow<'a, str>>,
    #[serde(borrow)]
    backdrop_path: Option<Cow<'a, str>>,
    #[serde(borrow)]
    landscape_path: Option<Cow<'a, str>>,
    #[serde(borrow)]
    genres: Option<Vec<Option<Cow<'a, str>>>>,
    #[serde(borrow)]
    certification: Option<Cow<'a, str>>,
    runtime_mins: Option<i64>,
    palette: Option<VelvetPalette>,
    #[serde(borrow)]
    progress: Option<VelvetProgress<'a>>,
    up_next: Option<VelvetUpNext>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct VelvetRail<'a> {
    #[serde(borrow)]
    id: Option<Cow<'a, str>>,
    #[serde(borrow)]
    items: Option<Vec<VelvetItem<'a>>>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct VelvetHomeDoc<'a> {
    #[serde(borrow)]
    rails: Option<Vec<VelvetRail<'a>>>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct LiveSportsItem<'a> {
    #[serde(borrow)]
    category: Option<Cow<'a, str>>,
    #[serde(borrow)]
    id: Option<Cow<'a, str>>,
    #[serde(borrow)]
    name: Option<Cow<'a, str>>,
    #[serde(borrow)]
    league: Option<Cow<'a, str>>,
    #[serde(borrow)]
    poster: Option<Cow<'a, str>>,
    start_ts: Option<i64>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct LiveSportsDoc<'a> {
    #[serde(borrow)]
    items: Option<Vec<LiveSportsItem<'a>>>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct TmdbListItem<'a> {
    id: Option<i64>,
    #[serde(borrow)]
    media_type: Option<Cow<'a, str>>,
    #[serde(borrow)]
    name: Option<Cow<'a, str>>,
    #[serde(borrow)]
    title: Option<Cow<'a, str>>,
    #[serde(borrow)]
    first_air_date: Option<Cow<'a, str>>,
    #[serde(borrow)]
    release_date: Option<Cow<'a, str>>,
    #[serde(borrow)]
    poster_path: Option<Cow<'a, str>>,
    #[serde(borrow)]
    backdrop_path: Option<Cow<'a, str>>,
    #[serde(borrow)]
    overview: Option<Cow<'a, str>>,
    vote_average: Option<f64>,
    genre_ids: Option<Vec<Option<i64>>>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct TmdbListDoc<'a> {
    #[serde(borrow)]
    results: Option<Vec<TmdbListItem<'a>>>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct UnsplashUrls<'a> {
    #[serde(borrow)]
    raw: Option<Cow<'a, str>>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct UnsplashLoc<'a> {
    #[serde(borrow)]
    name: Option<Cow<'a, str>>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct UnsplashUser<'a> {
    #[serde(borrow)]
    name: Option<Cow<'a, str>>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct UnsplashPhoto<'a> {
    #[serde(borrow)]
    urls: Option<UnsplashUrls<'a>>,
    #[serde(borrow)]
    location: Option<UnsplashLoc<'a>>,
    #[serde(borrow)]
    alt_description: Option<Cow<'a, str>>,
    #[serde(borrow)]
    user: Option<UnsplashUser<'a>>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct TmdbNamed<'a> {
    #[serde(borrow)]
    name: Option<Cow<'a, str>>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct TmdbLastEp {
    runtime: Option<i64>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct TmdbCredits<'a> {
    #[serde(borrow)]
    cast: Option<Vec<TmdbNamed<'a>>>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct TmdbContentRatingEntry<'a> {
    #[serde(borrow)]
    iso_3166_1: Option<Cow<'a, str>>,
    #[serde(borrow)]
    rating: Option<Cow<'a, str>>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct TmdbContentRatings<'a> {
    #[serde(borrow)]
    results: Option<Vec<TmdbContentRatingEntry<'a>>>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct TmdbReleaseDateEntry<'a> {
    #[serde(borrow)]
    certification: Option<Cow<'a, str>>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct TmdbReleaseCountry<'a> {
    #[serde(borrow)]
    iso_3166_1: Option<Cow<'a, str>>,
    #[serde(borrow)]
    release_dates: Option<Vec<TmdbReleaseDateEntry<'a>>>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct TmdbReleaseDates<'a> {
    #[serde(borrow)]
    results: Option<Vec<TmdbReleaseCountry<'a>>>,
}

#[derive(Deserialize, Default)]
#[serde(default)]
struct TmdbDetailsDoc<'a> {
    #[serde(borrow)]
    tagline: Option<Cow<'a, str>>,
    #[serde(borrow)]
    genres: Option<Vec<TmdbNamed<'a>>>,
    runtime: Option<i64>,
    episode_run_time: Option<Vec<Option<i64>>>,
    last_episode_to_air: Option<TmdbLastEp>,
    #[serde(borrow)]
    credits: Option<TmdbCredits<'a>>,
    #[serde(borrow)]
    content_ratings: Option<TmdbContentRatings<'a>>,
    #[serde(borrow)]
    release_dates: Option<TmdbReleaseDates<'a>>,
}

#[derive(Serialize)]
struct DeeplinkBody<'a> {
    media_id: &'a str,
    title: &'a str,
    #[serde(rename = "type")]
    media_type: &'a str,
    tmdb: i32,
}

fn details_cache() -> &'static Mutex<HashMap<String, ItemDetails>> {
    DETAILS_CACHE.get_or_init(|| Mutex::new(HashMap::new()))
}

fn velvet_meta() -> &'static Mutex<HashMap<String, VelvetEnrich>> {
    VELVET_META.get_or_init(|| Mutex::new(HashMap::new()))
}

fn live_cache() -> &'static Mutex<Vec<MediaItem>> {
    LIVE_CACHE.get_or_init(|| Mutex::new(Vec::new()))
}

fn prov_store() -> &'static Mutex<ProviderStore> {
    PROV_STORE.get_or_init(|| Mutex::new(ProviderStore::default()))
}

fn gallery_mem() -> &'static Mutex<Option<(String, WallGallery)>> {
    GALLERY_MEM.get_or_init(|| Mutex::new(None))
}

const MAX_PROVIDER_CACHE_ENTRIES: usize = 2000;
const MAX_PROVIDER_JOURNAL_LINES: usize = 256;

fn ensure_providers_loaded(store: &mut ProviderStore, data_dir: &str) {
    if store.loaded_dir == data_dir {
        return;
    }
    let path = Path::new(data_dir).join("cache_providers.json");
    store.map = read_json_file::<HashMap<String, ProviderCacheEntry>>(&path).unwrap_or_default();
    store.journal_lines = 0;
    let jpath = Path::new(data_dir).join("cache_providers.ndjson");
    if let Ok(raw) = std::fs::read_to_string(&jpath) {
        for line in raw.lines() {
            if line.trim().is_empty() {
                continue;
            }
            if let Ok(rec) = serde_json::from_str::<ProviderJournalLine>(line) {
                store.map.insert(rec.k, rec.v);
                store.journal_lines += 1;
            }
        }
    }
    store.pending_append.clear();
    store.loaded_dir = data_dir.to_string();
    store.dirty = false;
}

pub fn flush_providers(data_dir: &str, force: bool) {
    enum FlushWork {
        None,
        Append(Vec<(String, ProviderCacheEntry)>),
        Compact(HashMap<String, ProviderCacheEntry>),
    }
    let work = {
        let mut st = match prov_store().lock() {
            Ok(g) => g,
            Err(_) => return,
        };
        let now = now_ms();
        if !st.dirty {
            return;
        }
        let need_compact = force
            || st.journal_lines + st.pending_append.len() >= MAX_PROVIDER_JOURNAL_LINES
            || st.map.len() > MAX_PROVIDER_CACHE_ENTRIES;
        if !need_compact && now - st.last_save_ms < 4000 && st.pending_append.len() < 8 {
            return;
        }
        if need_compact {
            if st.map.len() > MAX_PROVIDER_CACHE_ENTRIES {
                let mut entries: Vec<(String, i64)> = st.map.iter().map(|(k, v)| (k.clone(), v.at)).collect();
                entries.sort_unstable_by_key(|e| e.1);
                let remove_n = entries.len().saturating_sub(MAX_PROVIDER_CACHE_ENTRIES - 200);
                for (k, _) in entries.into_iter().take(remove_n) {
                    st.map.remove(&k);
                }
            }
            st.pending_append.clear();
            st.journal_lines = 0;
            st.dirty = false;
            st.last_save_ms = now;
            FlushWork::Compact(st.map.clone())
        } else {
            let batch = std::mem::take(&mut st.pending_append);
            st.journal_lines += batch.len();
            st.dirty = false;
            st.last_save_ms = now;
            if batch.is_empty() {
                FlushWork::None
            } else {
                FlushWork::Append(batch)
            }
        }
    };

    match work {
        FlushWork::None => {}
        FlushWork::Append(batch) => {
            use std::io::Write;
            let jpath = Path::new(data_dir).join("cache_providers.ndjson");
            if let Some(p) = jpath.parent() {
                let _ = std::fs::create_dir_all(p);
            }
            if let Ok(mut f) = std::fs::OpenOptions::new().create(true).append(true).open(&jpath) {
                let mut buf = Vec::with_capacity(batch.len() * 140);
                for (k, v) in batch {
                    if let Ok(line) = serde_json::to_vec(&ProviderJournalLine { k, v }) {
                        buf.extend_from_slice(&line);
                        buf.push(b'\n');
                    }
                }
                let _ = f.write_all(&buf);
            }
        }
        FlushWork::Compact(snap) => {
            let path = Path::new(data_dir).join("cache_providers.json");
            if write_json_file(&path, &snap) {
                let _ = std::fs::remove_file(Path::new(data_dir).join("cache_providers.ndjson"));
            }
        }
    }
}

fn wx_label(c: i32) -> &'static str {
    if c <= 1 {
        "Clear"
    } else if c <= 3 {
        "Cloudy"
    } else if c <= 48 {
        "Fog"
    } else if c <= 67 {
        "Rain"
    } else if c <= 84 {
        "Showers"
    } else {
        "Storm"
    }
}

fn wx_icon(c: i32) -> &'static str {
    if c <= 1 {
        "sun"
    } else if c <= 48 {
        "cloud"
    } else {
        "rain"
    }
}

/* ======================== WEATHER, ETH, BCV, LAN PROBE ======================== */

pub fn fetch_weather(
    data_dir: &str,
    lat: f64,
    lon: f64,
    place: &str,
    tz: &str,
    force: bool,
) -> Option<WeatherData> {
    let path = Path::new(data_dir).join("cache_wx.json");
    let cached = read_json_file::<WeatherData>(&path);
    let now = now_ms();
    if !force {
        if let Some(ref c) = cached {
            if now - c.at < 30 * 60_000 {
                return cached;
            }
        }
    }
    let tz_val = if tz.trim().is_empty() { "auto" } else { tz.trim() };
    let url = format!(
        "https://api.open-meteo.com/v1/forecast?latitude={}&longitude={}&current=temperature_2m,weather_code,is_day&daily=temperature_2m_max,temperature_2m_min,precipitation_probability_max,weather_code&forecast_days=4&timezone={}",
        lat, lon, url_encode(tz_val)
    );
    let (code, text) = match get_text(agent(), &url) {
        Some(v) => v,
        None => return cached,
    };
    if !(200..300).contains(&code) {
        return cached;
    }
    let doc: OmResp<'_> = match serde_json::from_str(&text) {
        Ok(v) => v,
        Err(_) => return cached,
    };
    let cur = match doc.current {
        Some(v) => v,
        None => return cached,
    };
    let wcode = cur.weather_code.unwrap_or(0) as i32;
    let temp = cur.temperature_2m.unwrap_or(0.0).round() as i32;
    let is_day = cur.is_day.unwrap_or(1) != 0;

    let mut days = Vec::with_capacity(3);
    if let Some(dl) = doc.daily {
        if let (Some(t), Some(hi), Some(lo), Some(ra), Some(co)) = (
            dl.time,
            dl.temperature_2m_max,
            dl.temperature_2m_min,
            dl.precipitation_probability_max,
            dl.weather_code,
        ) {
            for i in 1..=3 {
                if i >= t.len() || i >= hi.len() || i >= lo.len() || i >= ra.len() || i >= co.len() {
                    break;
                }
                let iso = t[i].as_deref().unwrap_or("");
                let day = iso_day_es_str(iso)
                    .map(|s| s.to_string())
                    .unwrap_or_else(|| iso.get(5..10).unwrap_or(iso).to_string());
                days.push(ForecastDay {
                    day,
                    hi: hi[i].unwrap_or(0.0).round() as i32,
                    lo: lo[i].unwrap_or(0.0).round() as i32,
                    rain: ra[i].unwrap_or(0.0).round() as i32,
                    icon: wx_icon(co[i].unwrap_or(0) as i32).to_string(),
                });
            }
        }
    }

    let w = WeatherData {
        at: now,
        temp,
        label: wx_label(wcode).to_string(),
        place: place.to_string(),
        is_day,
        days,
    };
    write_json_file(&path, &w);
    Some(w)
}

pub fn fetch_eth(data_dir: &str, force: bool) -> Option<EthData> {
    let path = Path::new(data_dir).join("cache_eth.json");
    let cached = read_json_file::<EthData>(&path);
    let now = now_ms();
    if !force {
        if let Some(ref c) = cached {
            if now - c.at < 5 * 60_000 {
                return cached;
            }
        }
    }
    if let Some((200..=299, text)) = get_text(fast_agent(), "https://api.binance.com/api/v3/ticker/24hr?symbol=ETHUSDT") {
        if let Ok(doc) = serde_json::from_str::<BinanceTicker<'_>>(&text) {
            let px = doc.last_price.as_deref().and_then(|s| s.parse::<f64>().ok()).unwrap_or(0.0);
            let chg = doc.price_change_percent.as_deref().and_then(|s| s.parse::<f64>().ok()).unwrap_or(0.0);
            if px > 0.0 {
                let e = EthData { at: now, price: px, change: chg };
                write_json_file(&path, &e);
                return Some(e);
            }
        }
    }
    if let Some((200..=299, text)) = get_text(
        agent(),
        "https://api.coingecko.com/api/v3/simple/price?ids=ethereum&vs_currencies=usd&include_24hr_change=true",
    ) {
        if let Ok(doc) = serde_json::from_str::<CgResp>(&text) {
            if let Some(eth) = doc.ethereum {
                let px = eth.usd.unwrap_or(0.0);
                let chg = eth.usd_24h_change.unwrap_or(0.0);
                if px > 0.0 {
                    let e = EthData { at: now, price: px, change: chg };
                    write_json_file(&path, &e);
                    return Some(e);
                }
            }
        }
    }
    cached
}

pub fn fetch_bcv(data_dir: &str, force: bool) -> Option<BcvData> {
    let path = Path::new(data_dir).join("cache_bcv.json");
    let cached = read_json_file::<BcvData>(&path);
    let now = now_ms();
    if !force {
        if let Some(ref c) = cached {
            if now - c.at < 30 * 60_000 {
                return cached;
            }
        }
    }
    if let Some((200..=299, text)) = get_text(agent(), "https://ve.dolarapi.com/v1/dolares/oficial") {
        if let Ok(doc) = serde_json::from_str::<BcvResp>(&text) {
            let rate = doc.promedio.unwrap_or(0.0);
            if rate > 0.0 {
                let b = BcvData { at: now, rate };
                write_json_file(&path, &b);
                return Some(b);
            }
        }
    }
    cached
}

/// Parallel 2-thread LAN probe: bit 0 = pc_online, bit 1 = velvet_online.
pub fn probe_lan(pc_url: &str, velvet_base: &str) -> i32 {
    let velvet_health = if velvet_base.is_empty() {
        String::new()
    } else {
        format!("{}/health", velvet_base.trim_end_matches('/'))
    };
    std::thread::scope(|s| {
        let t1 = s.spawn(|| probe_url(pc_url));
        let t2 = s.spawn(|| !velvet_health.is_empty() && probe_url(&velvet_health));
        let pc = t1.join().unwrap_or(false);
        let vel = t2.join().unwrap_or(false);
        (if pc { 1 } else { 0 }) | (if vel { 2 } else { 0 })
    })
}

/* ======================== PROVIDER NORMALIZATION (ZERO REGEX) ======================== */

pub fn short_provider_name(raw: &str) -> String {
    let mut s = raw.trim();
    if s.is_empty() {
        return String::new();
    }
    const SUFFIXES: [&str; 5] = [
        " with ads",
        " amazon channel",
        " apple tv channel",
        " roku premium channel",
        " store",
    ];
    let lower = s.to_ascii_lowercase();
    for suf in SUFFIXES {
        if lower.ends_with(suf) && s.len() > suf.len() {
            s = s[..s.len() - suf.len()].trim();
            break;
        }
    }
    match s.to_ascii_lowercase().as_str() {
        "amazon prime video" | "amazon video" => "Prime Video".to_string(),
        "apple tv plus" | "apple tv+" => "Apple TV".to_string(),
        "disney plus" => "Disney+".to_string(),
        "paramount plus" => "Paramount+".to_string(),
        "hbo max" => "Max".to_string(),
        "youtube tv" => "YouTube".to_string(),
        _ => s.to_string(),
    }
}

fn collect_provider_names(list: Option<&[TmdbProvEntry<'_>]>, target: &mut Vec<String>) {
    if let Some(arr) = list {
        for p in arr {
            if let Some(pn) = p.provider_name.as_deref() {
                let name = short_provider_name(pn);
                if !name.is_empty() && !target.contains(&name) {
                    target.push(name);
                }
            }
        }
    }
}

pub fn apply_enrichment_and_providers(data_dir: &str, items: &mut [MediaItem]) {
    let now = now_ms();
    if let Ok(vm) = velvet_meta().lock() {
        if !vm.is_empty() {
            for it in items.iter_mut() {
                if it.tmdb <= 0 || it.media_type == "live" {
                    continue;
                }
                let key = format!("{}:{}", it.media_type, it.tmdb);
                if let Some(m) = vm.get(&key) {
                    if it.certification.is_empty() { it.certification = m.cert.clone(); }
                    if it.runtime_mins <= 0 { it.runtime_mins = m.runtime; }
                    if it.genres.is_empty() { it.genres = m.genres.clone(); }
                    if !it.has_accent && m.has_accent {
                        it.accent_r = m.r;
                        it.accent_g = m.g;
                        it.accent_b = m.b;
                        it.has_accent = true;
                    }
                }
            }
        }
    }
    if let Ok(mut st) = prov_store().lock() {
        ensure_providers_loaded(&mut st, data_dir);
        for it in items.iter_mut() {
            if it.media_type == "live" || it.providers_loaded || it.tmdb <= 0 {
                continue;
            }
            let key = format!("{}:{}", it.media_type, it.tmdb);
            if let Some(hit) = st.map.get(&key) {
                if now - hit.at < 24 * 3600_000 {
                    it.provider_badge = hit.badge.clone();
                    it.is_streaming = hit.is_streaming;
                    it.is_rent = hit.is_rent;
                    it.stream_on = hit.stream_on.clone();
                    it.rent_on = hit.rent_on.clone();
                    it.providers_loaded = true;
                }
            }
        }
    }
}

pub fn fetch_watch_providers(
    data_dir: &str,
    tmdb_key: &str,
    region: &str,
    media_type: &str,
    tmdb_id: i32,
) -> Option<ProviderCacheEntry> {
    if tmdb_id <= 0 {
        return None;
    }
    let key = format!("{}:{}", media_type, tmdb_id);
    let now = now_ms();
    if let Ok(mut st) = prov_store().lock() {
        ensure_providers_loaded(&mut st, data_dir);
        if let Some(hit) = st.map.get(&key) {
            if now - hit.at < 24 * 3600_000 {
                return Some(hit.clone());
            }
        }
    }
    if tmdb_key.trim().is_empty() {
        return None;
    }
    let mp = if media_type == "tv" { "tv" } else { "movie" };
    let url = format!(
        "https://api.themoviedb.org/3/{}/{}/watch/providers?api_key={}",
        mp,
        tmdb_id,
        url_encode(tmdb_key)
    );
    let (code, text) = get_text(agent(), &url)?;
    if !(200..300).contains(&code) {
        return None;
    }
    let doc: TmdbProvsResp<'_> = serde_json::from_str(&text).ok()?;
    let reg = if region.trim().is_empty() {
        "US".to_string()
    } else {
        region.trim().to_ascii_uppercase()
    };
    let mut flat = Vec::new();
    let mut rent = Vec::new();
    if let Some(reg_obj) = doc.results.as_ref().and_then(|r| r.get(reg.as_str())) {
        collect_provider_names(reg_obj.flatrate.as_deref(), &mut flat);
        collect_provider_names(reg_obj.free.as_deref(), &mut flat);
        collect_provider_names(reg_obj.ads.as_deref(), &mut flat);
        collect_provider_names(reg_obj.rent.as_deref(), &mut rent);
        collect_provider_names(reg_obj.buy.as_deref(), &mut rent);
    }

    let (badge, is_streaming, is_rent) = if !flat.is_empty() {
        (flat[0].clone(), true, false)
    } else if !rent.is_empty() {
        (format!("{} · Rent", rent[0]), false, true)
    } else {
        ("Not streaming".to_string(), false, false)
    };
    let stream_on = flat.iter().take(4).cloned().collect::<Vec<_>>().join(", ");
    let rent_on = rent
        .iter()
        .filter(|r| !flat.contains(r))
        .take(4)
        .cloned()
        .collect::<Vec<_>>()
        .join(", ");

    let entry = ProviderCacheEntry {
        at: now,
        badge,
        is_streaming,
        is_rent,
        stream_on,
        rent_on,
    };
    if let Ok(mut st) = prov_store().lock() {
        ensure_providers_loaded(&mut st, data_dir);
        st.map.insert(key.clone(), entry.clone());
        st.pending_append.push((key, entry.clone()));
        st.dirty = true;
    }
    flush_providers(data_dir, false);
    Some(entry)
}

/* ======================== VELVET HOME + WARM ENRICHMENT + LIVE ======================== */

fn join_velvet_genres(genres: Option<&[Option<Cow<'_, str>>]>) -> String {
    let Some(arr) = genres else {
        return String::new();
    };
    let mut out = String::new();
    let mut count = 0usize;
    for g in arr {
        if let Some(s) = g.as_deref() {
            if !s.is_empty() {
                if count > 0 {
                    out.push_str(" · ");
                }
                out.push_str(s);
                count += 1;
                if count >= 3 {
                    break;
                }
            }
        }
    }
    out
}

fn read_velvet_palette_typed(pal: Option<&VelvetPalette>) -> (u8, u8, u8, bool) {
    let Some(rgb) = pal.and_then(|p| p.focus_rgb.as_deref()) else {
        return (0, 0, 0, false);
    };
    if rgb.len() < 3 {
        return (0, 0, 0, false);
    }
    let r = rgb[0].unwrap_or(0).clamp(0, 255) as u8;
    let g = rgb[1].unwrap_or(0).clamp(0, 255) as u8;
    let b = rgb[2].unwrap_or(0).clamp(0, 255) as u8;
    let ok = (r as u16 + g as u16 + b as u16) > 30;
    (r, g, b, ok)
}

fn split_velvet_art(velvet_base: &str, raw: &str) -> (String, String) {
    if raw.is_empty() {
        return (String::new(), String::new());
    }
    if raw.starts_with("http://") || raw.starts_with("https://") {
        (raw.to_string(), String::new())
    } else if raw.starts_with("/api/v1/artwork/") {
        (format!("{}{}", velvet_base.trim_end_matches('/'), raw), String::new())
    } else if raw.starts_with('/') {
        (String::new(), raw.to_string())
    } else {
        (String::new(), String::new())
    }
}

fn insert_velvet_meta_bounded(
    cw_warm: Vec<(String, VelvetEnrich)>,
    other_warm: Vec<(String, VelvetEnrich)>,
) {
    if cw_warm.is_empty() && other_warm.is_empty() {
        return;
    }
    if let Ok(mut vm) = velvet_meta().lock() {
        let incoming = cw_warm.len() + other_warm.len();
        if vm.len() + incoming > MAX_VELVET_META {
            vm.clear();
        }
        for (k, v) in cw_warm.into_iter().chain(other_warm.into_iter()) {
            if vm.len() >= MAX_VELVET_META && !vm.contains_key(&k) {
                break;
            }
            vm.insert(k, v);
        }
    }
}

fn parse_velvet_home_json(
    text: &str,
    velvet_base: &str,
) -> Option<(Vec<MediaItem>, Vec<(String, VelvetEnrich)>, Vec<(String, VelvetEnrich)>)> {
    let doc: VelvetHomeDoc<'_> = serde_json::from_str(text).ok()?;
    let rails = doc.rails?;

    let mut collected: Vec<(String, MediaItem)> = Vec::new();
    let mut seen: HashSet<String> = HashSet::new();
    let mut cw_warm: Vec<(String, VelvetEnrich)> = Vec::new();
    let mut other_warm: Vec<(String, VelvetEnrich)> = Vec::new();

    for rail in rails {
        let rid = rail.id.as_deref().unwrap_or("");
        let is_continue = rid.len() >= 8 && rid[..8].eq_ignore_ascii_case("continue");
        let Some(items) = rail.items else {
            continue;
        };

        if !is_continue {
            for wel in items {
                if other_warm.len() >= MAX_VELVET_META {
                    break;
                }
                let wvid = wel.id.as_deref().unwrap_or("");
                let wkind = wel.kind.as_deref().unwrap_or("");
                let is_tv = matches!(wkind, "series" | "tv" | "anime") || wvid.starts_with("series:");
                let wtmdb = wel.ids.as_ref().and_then(|i| i.tmdb).unwrap_or(0) as i32;
                if wtmdb <= 0 {
                    continue;
                }
                let (r, g, b, has_accent) = read_velvet_palette_typed(wel.palette.as_ref());
                other_warm.push((
                    format!("{}:{}", if is_tv { "tv" } else { "movie" }, wtmdb),
                    VelvetEnrich {
                        cert: wel.certification.as_deref().unwrap_or("").to_string(),
                        runtime: wel.runtime_mins.unwrap_or(0) as i32,
                        genres: join_velvet_genres(wel.genres.as_deref()),
                        r,
                        g,
                        b,
                        has_accent,
                    },
                ));
            }
            continue;
        }

        for el in items {
            let vid = el.id.as_deref().unwrap_or("");
            let title = el.title.as_deref().unwrap_or("");
            if vid.is_empty() || title.is_empty() || !seen.insert(vid.to_string()) {
                continue;
            }
            let kind_raw = el.kind.as_deref().unwrap_or("");
            let is_series = matches!(kind_raw, "series" | "tv" | "anime")
                || vid.starts_with("series:")
                || vid.starts_with("tv:");
            let mut tmdb = el.ids.as_ref().and_then(|i| i.tmdb).unwrap_or(0) as i32;
            if tmdb <= 0 {
                if let Some(colon) = vid.find(':') {
                    tmdb = vid[colon + 1..].parse::<i32>().unwrap_or(0);
                }
                if tmdb <= 0 {
                    tmdb = (fnv1a64(vid.as_bytes()) & 0x7FFF_FFFF) as i32;
                }
            }
            let year = el.year.map(|y| y.to_string()).unwrap_or_default();
            let rating = el.rating.map(|r| (r * 10.0).round() / 10.0).unwrap_or(0.0);
            let overview = el.overview.as_deref().unwrap_or("").to_string();
            let raw_poster = el.poster_path.as_deref().unwrap_or("");
            let raw_backdrop = el
                .backdrop_path
                .as_deref()
                .filter(|s| !s.is_empty())
                .or(el.landscape_path.as_deref())
                .unwrap_or("");

            let (poster_url, poster_path) = split_velvet_art(velvet_base, raw_poster);
            let (backdrop_url, backdrop_path) = split_velvet_art(velvet_base, raw_backdrop);

            let mut last_played = String::new();
            let mut pct: i32 = 0;
            let mut badge = "Velvet".to_string();
            let mut extra_meta = year.clone();

            if let Some(ref prog) = el.progress {
                if let Some(lp) = prog.last_played.as_deref() {
                    last_played = lp.to_string();
                }
                if let Some(pc) = prog.percent {
                    pct = (pc.round() as i32).clamp(0, 100);
                }
                let watched = prog.watched.unwrap_or(false);
                let season = prog.season.unwrap_or(0) as i32;
                let ep = prog.episode.unwrap_or(0) as i32;
                let pos = prog.position_secs.unwrap_or(0.0);
                let dur = prog.duration_secs.unwrap_or(0.0);

                let next_s = el.up_next.as_ref().and_then(|u| u.season).unwrap_or(0) as i32;
                let next_e = el.up_next.as_ref().and_then(|u| u.episode).unwrap_or(0) as i32;

                if watched && next_s > 0 && next_e > 0 {
                    badge = format!("Next S{}·E{}", next_s, next_e);
                    extra_meta = if year.is_empty() {
                        format!("Up Next: S{} E{}", next_s, next_e)
                    } else {
                        format!("{}  ·  Up Next: S{} E{}", year, next_s, next_e)
                    };
                } else if season > 0 && ep > 0 {
                    badge = if pct > 0 {
                        format!("S{}·E{} · {}%", season, ep, pct)
                    } else {
                        format!("S{}·E{}", season, ep)
                    };
                    extra_meta = if year.is_empty() {
                        format!("S{} E{} ({}%)", season, ep, pct)
                    } else {
                        format!("{}  ·  S{} E{} ({}%)", year, season, ep, pct)
                    };
                } else if dur > pos && dur > 60.0 {
                    let left_min = (((dur - pos) / 60.0).round() as i32).max(1);
                    let left_str = if left_min >= 60 {
                        format!("{}h {}m left", left_min / 60, left_min % 60)
                    } else {
                        format!("{}m left", left_min)
                    };
                    badge = if pct > 0 {
                        format!("{}% · {}", pct, left_str)
                    } else {
                        left_str.clone()
                    };
                    extra_meta = if year.is_empty() {
                        left_str
                    } else {
                        format!("{}  ·  {}", year, left_str)
                    };
                } else if pct > 0 {
                    badge = format!("{}% watched", pct);
                }
            }

            let cert = el.certification.as_deref().unwrap_or("").to_string();
            let runtime = el.runtime_mins.unwrap_or(0) as i32;
            let genres = join_velvet_genres(el.genres.as_deref());
            let (acc_r, acc_g, acc_b, has_accent) = read_velvet_palette_typed(el.palette.as_ref());

            let media_type = if is_series { "tv" } else { "movie" }.to_string();
            cw_warm.push((
                format!("{}:{}", media_type, tmdb),
                VelvetEnrich {
                    cert: cert.clone(),
                    runtime,
                    genres: genres.clone(),
                    r: acc_r,
                    g: acc_g,
                    b: acc_b,
                    has_accent,
                },
            ));

            collected.push((
                last_played,
                MediaItem {
                    tmdb,
                    media_type,
                    velvet_id: vid.to_string(),
                    title: title.to_string(),
                    year: extra_meta,
                    rating,
                    overview,
                    poster_path,
                    poster_url,
                    backdrop_path,
                    backdrop_url,
                    genres,
                    certification: cert,
                    runtime_mins: runtime,
                    accent_r: acc_r,
                    accent_g: acc_g,
                    accent_b: acc_b,
                    has_accent,
                    provider_badge: badge,
                    is_streaming: true,
                    providers_loaded: true,
                    progress_pct: pct,
                    ..MediaItem::default()
                },
            ));
        }
    }

    collected.sort_by(|a, b| b.0.cmp(&a.0));
    let out_items: Vec<MediaItem> = collected.into_iter().take(12).map(|x| x.1).collect();
    Some((out_items, cw_warm, other_warm))
}

pub fn fetch_velvet_home(data_dir: &str, velvet_base: &str) -> VelvetHomeResult {
    fetch_velvet_home_inner(data_dir, velvet_base, true)
}

fn fetch_velvet_home_inner(data_dir: &str, velvet_base: &str, update_idx: bool) -> VelvetHomeResult {
    if velvet_base.trim().is_empty() {
        return VelvetHomeResult::default();
    }
    let url = format!("{}/api/v1/home", velvet_base.trim_end_matches('/'));
    let Some((200..=299, text)) = get_text(lan_agent(), &url) else {
        return VelvetHomeResult::default();
    };
    let Some((mut out_items, cw_warm, other_warm)) = parse_velvet_home_json(&text, velvet_base) else {
        return VelvetHomeResult::default();
    };

    insert_velvet_meta_bounded(cw_warm, other_warm);

    let posters_dir = Path::new(data_dir).join("posters");
    populate_derived_fields(&posters_dir.to_string_lossy(), &mut out_items);
    let cache = MediaCache {
        day: now_ms().to_string(),
        items: out_items.clone(),
    };
    write_json_file(&Path::new(data_dir).join("cache_continue.json"), &cache);
    if update_idx {
        update_index_all(data_dir, Some(&out_items), None, None, None, None);
    }
    VelvetHomeResult {
        ok: true,
        items: out_items,
    }
}

fn parse_live_sports_json(text: &str, now: i64) -> Option<Vec<MediaItem>> {
    let doc: LiveSportsDoc<'_> = serde_json::from_str(text).ok()?;
    let items = doc.items?;

    let mut events: Vec<(i64, MediaItem)> = Vec::new();
    for el in items {
        let cat = el.category.as_deref().unwrap_or("");
        if !cat.eq_ignore_ascii_case("events") {
            continue;
        }
        let id = el.id.as_deref().unwrap_or("");
        let name = el.name.as_deref().unwrap_or("");
        if id.is_empty() || name.is_empty() {
            continue;
        }
        let league = el.league.as_deref().unwrap_or("");
        let poster = el.poster.as_deref().unwrap_or("");
        let start_ts = el.start_ts.unwrap_or(0);
        let is_live = start_ts > 0 && start_ts <= now + 5 * 60_000;

        let (badge, meta) = if start_ts > 0 {
            let ts_str = ve_time_12h_str(start_ts / 1000);
            let b = if is_live {
                format!("● LIVE · {}", ts_str)
            } else {
                ts_str.clone()
            };
            let m = if league.is_empty() {
                ts_str
            } else {
                format!("{}  ·  {}", league, ts_str)
            };
            (b, m)
        } else {
            let b = if league.is_empty() {
                "Live Event".to_string()
            } else {
                league.to_string()
            };
            (b.clone(), b)
        };

        events.push((
            start_ts,
            MediaItem {
                tmdb: (fnv1a64(id.as_bytes()) & 0x7FFF_FFFF) as i32,
                media_type: "live".to_string(),
                live_id: id.to_string(),
                title: name.to_string(),
                year: meta,
                overview: if league.is_empty() {
                    "Live event on Velvet".to_string()
                } else {
                    format!("{} — Press OK to watch in Velvet Live Sports.", league)
                },
                poster_url: poster.to_string(),
                backdrop_url: poster.to_string(),
                provider_badge: badge,
                is_streaming: is_live,
                is_rent: !is_live,
                providers_loaded: true,
                ..MediaItem::default()
            },
        ));
    }

    events.sort_by(|a, b| match (a.0 > 0, b.0 > 0) {
        (true, true) => a.0.cmp(&b.0),
        (true, false) => std::cmp::Ordering::Less,
        (false, true) => std::cmp::Ordering::Greater,
        (false, false) => std::cmp::Ordering::Equal,
    });

    Some(events.into_iter().take(16).map(|x| x.1).collect())
}

pub fn fetch_live_sports(data_dir: &str, velvet_base: &str) -> Vec<MediaItem> {
    fetch_live_sports_inner(data_dir, velvet_base, true)
}

fn fetch_live_sports_inner(data_dir: &str, velvet_base: &str, update_idx: bool) -> Vec<MediaItem> {
    if velvet_base.trim().is_empty() {
        return Vec::new();
    }
    let url = format!("{}/live-sports/catalog", velvet_base.trim_end_matches('/'));
    let Some((200..=299, text)) = get_text(lan_agent(), &url) else {
        return Vec::new();
    };
    let now = now_ms();
    let Some(mut out) = parse_live_sports_json(&text, now) else {
        return Vec::new();
    };
    let posters_dir = Path::new(data_dir).join("posters");
    populate_derived_fields(&posters_dir.to_string_lossy(), &mut out);
    if !out.is_empty() {
        let cache = MediaCache {
            day: now.to_string(),
            items: out.clone(),
        };
        write_json_file(&Path::new(data_dir).join("cache_live.json"), &cache);
    }
    if let Ok(mut lc) = live_cache().lock() {
        *lc = out.clone();
    }
    if update_idx {
        update_index_all(data_dir, None, Some(&out), None, None, None);
    }
    out
}

/* ======================== TMDB TRENDING, SURPRISE, TRAILERS ======================== */

const SKIP_TV_GENRES: [i64; 5] = [10762, 10763, 10764, 10766, 10767];

pub fn fetch_tmdb_trending(data_dir: &str, tmdb_key: &str, kind: &str, force: bool) -> Vec<MediaItem> {
    fetch_tmdb_trending_inner(data_dir, tmdb_key, kind, force, true)
}

fn fetch_tmdb_trending_inner(data_dir: &str, tmdb_key: &str, kind: &str, force: bool, update_idx: bool) -> Vec<MediaItem> {
    let fname = if kind == "tv" { "cache_shows.json" } else { "cache_movies.json" };
    let path = Path::new(data_dir).join(fname);
    let cached = read_json_file::<MediaCache>(&path);
    let today = today_key_ve();
    if !force {
        if let Some(ref c) = cached {
            if c.day == today && !c.items.is_empty() {
                let mut items = c.items.clone();
                apply_enrichment_and_providers(data_dir, &mut items);
                return items;
            }
        }
    }
    if tmdb_key.trim().is_empty() {
        let mut items = cached.map(|c| c.items).unwrap_or_default();
        apply_enrichment_and_providers(data_dir, &mut items);
        return items;
    }

    let ep = if kind == "tv" { "/trending/tv/week" } else { "/trending/movie/week" };
    let url = format!(
        "https://api.themoviedb.org/3{}?api_key={}&language=en-US",
        ep,
        url_encode(tmdb_key)
    );
    let Some((200..=299, text)) = get_text(agent(), &url) else {
        let mut items = cached.map(|c| c.items).unwrap_or_default();
        apply_enrichment_and_providers(data_dir, &mut items);
        return items;
    };
    let Ok(doc) = serde_json::from_str::<TmdbListDoc<'_>>(&text) else {
        return cached.map(|c| c.items).unwrap_or_default();
    };
    let mut items = Vec::new();
    if let Some(arr) = doc.results {
        for el in arr {
            let poster = el.poster_path.as_deref().unwrap_or("");
            if poster.is_empty() {
                continue;
            }
            if kind == "tv" {
                if let Some(ref gids) = el.genre_ids {
                    if gids.iter().flatten().any(|g| SKIP_TV_GENRES.contains(g)) {
                        continue;
                    }
                }
            }
            let title = if kind == "tv" {
                el.name.as_deref().unwrap_or("")
            } else {
                el.title.as_deref().unwrap_or("")
            };
            let date = if kind == "tv" {
                el.first_air_date.as_deref().unwrap_or("")
            } else {
                el.release_date.as_deref().unwrap_or("")
            };
            items.push(MediaItem {
                tmdb: el.id.unwrap_or(0) as i32,
                media_type: kind.to_string(),
                title: title.to_string(),
                year: date.get(..4).unwrap_or("").to_string(),
                rating: el.vote_average.map(|v| (v * 10.0).round() / 10.0).unwrap_or(0.0),
                overview: el.overview.as_deref().unwrap_or("").to_string(),
                poster_path: poster.to_string(),
                backdrop_path: el.backdrop_path.as_deref().unwrap_or("").to_string(),
                ..MediaItem::default()
            });
            if items.len() >= 14 {
                break;
            }
        }
    }
    if !items.is_empty() {
        write_json_file(&path, &MediaCache { day: today, items: items.clone() });
    }
    apply_enrichment_and_providers(data_dir, &mut items);
    let posters_dir = Path::new(data_dir).join("posters");
    populate_derived_fields(&posters_dir.to_string_lossy(), &mut items);
    if update_idx {
        if kind == "tv" {
            update_index_all(data_dir, None, None, None, None, Some(&items));
        } else {
            update_index_all(data_dir, None, None, None, Some(&items), None);
        }
    }
    items
}

pub fn roll_surprise(data_dir: &str, tmdb_key: &str) -> Option<MediaItem> {
    if tmdb_key.trim().is_empty() {
        return None;
    }
    let seed = fnv1a64(&now_ms().to_le_bytes());
    let is_tv = (seed & 1) == 0;
    let page = ((seed >> 4) % 7) + 1;
    let path = if is_tv { "/discover/tv" } else { "/discover/movie" };
    let url = format!(
        "https://api.themoviedb.org/3{}?api_key={}&sort_by=popularity.desc&vote_average.gte=7.5&vote_count.gte=400&include_adult=false&language=en-US&page={}",
        path,
        url_encode(tmdb_key),
        page
    );
    let (200..=299, text) = get_text(agent(), &url)? else {
        return None;
    };
    let doc: TmdbListDoc<'_> = serde_json::from_str(&text).ok()?;
    let results = doc.results?;
    let arr: Vec<&TmdbListItem<'_>> = results
        .iter()
        .filter(|e| !e.poster_path.as_deref().unwrap_or("").is_empty())
        .collect();
    if arr.is_empty() {
        return None;
    }
    let el = arr[((seed >> 12) as usize) % arr.len()];
    let date = if is_tv {
        el.first_air_date.as_deref().unwrap_or("")
    } else {
        el.release_date.as_deref().unwrap_or("")
    };
    let mut item = MediaItem {
        tmdb: el.id.unwrap_or(0) as i32,
        media_type: if is_tv { "tv" } else { "movie" }.to_string(),
        title: (if is_tv { el.name.as_deref() } else { el.title.as_deref() })
            .unwrap_or("")
            .to_string(),
        year: date.get(..4).unwrap_or("").to_string(),
        rating: el.vote_average.map(|v| (v * 10.0).round() / 10.0).unwrap_or(0.0),
        overview: el.overview.as_deref().unwrap_or("").to_string(),
        poster_path: el.poster_path.as_deref().unwrap_or("").to_string(),
        backdrop_path: el.backdrop_path.as_deref().unwrap_or("").to_string(),
        ..MediaItem::default()
    };
    apply_enrichment_and_providers(data_dir, std::slice::from_mut(&mut item));
    let posters_dir = Path::new(data_dir).join("posters");
    populate_derived_fields(&posters_dir.to_string_lossy(), std::slice::from_mut(&mut item));
    Some(item)
}

/* ======================== 3-WAY PARALLEL UNIFIED CINEMA SEARCH ======================== */

fn search_velvet(velvet_base: &str, q: &str) -> Vec<MediaItem> {
    let mut out = Vec::new();
    if velvet_base.trim().is_empty() {
        return out;
    }
    let url = format!(
        "{}/api/v1/search?q={}",
        velvet_base.trim_end_matches('/'),
        url_encode(q)
    );
    let Some((200..=299, text)) = get_text(fast_agent(), &url) else {
        return out;
    };
    let Ok(arr) = serde_json::from_str::<Vec<VelvetItem<'_>>>(&text) else {
        return out;
    };
    for el in arr {
        let vid = el.id.as_deref().unwrap_or("");
        let title = el.title.as_deref().unwrap_or("");
        if vid.is_empty() || title.is_empty() {
            continue;
        }
        let kind_raw = el.kind.as_deref().unwrap_or("");
        let is_tv = matches!(kind_raw, "series" | "tv" | "anime") || vid.starts_with("series:");
        let tmdb = el.ids.as_ref().and_then(|i| i.tmdb).unwrap_or(0) as i32;
        if tmdb <= 0 {
            continue;
        }
        let raw_poster = el.poster_path.as_deref().unwrap_or("");
        let raw_bg = el
            .backdrop_path
            .as_deref()
            .filter(|s| !s.is_empty())
            .or(el.landscape_path.as_deref())
            .unwrap_or("");
        let (poster_url, poster_path) = split_velvet_art(velvet_base, raw_poster);
        let (backdrop_url, backdrop_path) = split_velvet_art(velvet_base, raw_bg);
        if poster_url.is_empty() && poster_path.is_empty() {
            continue;
        }
        let (acc_r, acc_g, acc_b, has_accent) = read_velvet_palette_typed(el.palette.as_ref());
        out.push(MediaItem {
            tmdb,
            media_type: if is_tv { "tv" } else { "movie" }.to_string(),
            velvet_id: vid.to_string(),
            title: title.to_string(),
            year: el.year.map(|y| y.to_string()).unwrap_or_default(),
            rating: el.rating.map(|r| (r * 10.0).round() / 10.0).unwrap_or(0.0),
            overview: el.overview.as_deref().unwrap_or("").to_string(),
            poster_url,
            poster_path,
            backdrop_url,
            backdrop_path,
            genres: join_velvet_genres(el.genres.as_deref()),
            certification: el.certification.as_deref().unwrap_or("").to_string(),
            runtime_mins: el.runtime_mins.unwrap_or(0) as i32,
            accent_r: acc_r,
            accent_g: acc_g,
            accent_b: acc_b,
            has_accent,
            ..MediaItem::default()
        });
        if out.len() >= 10 {
            break;
        }
    }
    out
}

fn search_tmdb(tmdb_key: &str, q: &str) -> Vec<MediaItem> {
    let mut out = Vec::new();
    if tmdb_key.trim().is_empty() {
        return out;
    }
    let url = format!(
        "https://api.themoviedb.org/3/search/multi?api_key={}&query={}&include_adult=false&language=en-US",
        url_encode(tmdb_key),
        url_encode(q)
    );
    let Some((200..=299, text)) = get_text(agent(), &url) else {
        return out;
    };
    let Ok(doc) = serde_json::from_str::<TmdbListDoc<'_>>(&text) else {
        return out;
    };
    if let Some(arr) = doc.results {
        for el in arr {
            let mt = el.media_type.as_deref().unwrap_or("");
            if mt != "movie" && mt != "tv" {
                continue;
            }
            let poster = el.poster_path.as_deref().unwrap_or("");
            if poster.is_empty() {
                continue;
            }
            let title = if mt == "tv" {
                el.name.as_deref().unwrap_or("")
            } else {
                el.title.as_deref().unwrap_or("")
            };
            let date = if mt == "tv" {
                el.first_air_date.as_deref().unwrap_or("")
            } else {
                el.release_date.as_deref().unwrap_or("")
            };
            out.push(MediaItem {
                tmdb: el.id.unwrap_or(0) as i32,
                media_type: mt.to_string(),
                title: title.to_string(),
                year: date.get(..4).unwrap_or("").to_string(),
                rating: el.vote_average.map(|r| (r * 10.0).round() / 10.0).unwrap_or(0.0),
                overview: el.overview.as_deref().unwrap_or("").to_string(),
                poster_path: poster.to_string(),
                backdrop_path: el.backdrop_path.as_deref().unwrap_or("").to_string(),
                ..MediaItem::default()
            });
            if out.len() >= 10 {
                break;
            }
        }
    }
    out
}

pub fn search_all(data_dir: &str, velvet_base: &str, tmdb_key: &str, query: &str) -> Vec<MediaItem> {
    let q = query.trim();
    if q.len() < 2 {
        return Vec::new();
    }
    let ql = q.to_ascii_lowercase();
    let mut results = Vec::with_capacity(12);
    let mut seen: HashSet<String> = HashSet::new();

    if let Ok(lc) = live_cache().lock() {
        for lv in lc.iter() {
            if lv.title.to_ascii_lowercase().contains(&ql) || lv.year.to_ascii_lowercase().contains(&ql) {
                if seen.insert(format!("live:{}", lv.live_id)) {
                    results.push(lv.clone());
                }
                if results.len() >= 3 {
                    break;
                }
            }
        }
    }

    let (v_hits, t_hits) = std::thread::scope(|s| {
        let vt = s.spawn(|| search_velvet(velvet_base, q));
        let tt = s.spawn(|| search_tmdb(tmdb_key, q));
        (vt.join().unwrap_or_default(), tt.join().unwrap_or_default())
    });

    for it in v_hits.into_iter().chain(t_hits.into_iter()) {
        let k = format!("{}:{}", it.media_type, it.tmdb);
        if seen.insert(k) {
            results.push(it);
        }
        if results.len() >= 12 {
            break;
        }
    }
    apply_enrichment_and_providers(data_dir, &mut results);
    let posters_dir = Path::new(data_dir).join("posters");
    populate_derived_fields(&posters_dir.to_string_lossy(), &mut results);
    results
}

/* ======================== PRE-BAKED METADATA & IN-RAM POSTER INDEX ======================== */

struct PosterIndex {
    loaded_dir: String,
    loaded: bool,
    /// Maps file stem (e.g. "movie_123_w185" or "art_0123456789abcdef") -> (ext_rank, full_path)
    entries: HashMap<String, (u8, String)>,
}

static POSTER_INDEX: OnceLock<Mutex<PosterIndex>> = OnceLock::new();

fn poster_index() -> &'static Mutex<PosterIndex> {
    POSTER_INDEX.get_or_init(|| {
        Mutex::new(PosterIndex {
            loaded_dir: String::new(),
            loaded: false,
            entries: HashMap::new(),
        })
    })
}

fn image_ext_rank(name: &str) -> Option<(&str, u8)> {
    if let Some(stem) = name.strip_suffix(".jpg") {
        Some((stem, 0))
    } else if let Some(stem) = name.strip_suffix(".webp") {
        Some((stem, 1))
    } else if let Some(stem) = name.strip_suffix(".png") {
        Some((stem, 2))
    } else if let Some(stem) = name.strip_suffix(".gif") {
        Some((stem, 3))
    } else {
        None
    }
}

fn ensure_poster_index_loaded(idx: &mut PosterIndex, posters_dir: &str) {
    if idx.loaded && idx.loaded_dir == posters_dir {
        return;
    }
    idx.entries.clear();
    idx.loaded_dir.clear();
    idx.loaded_dir.push_str(posters_dir);
    idx.loaded = true;
    let Ok(rd) = std::fs::read_dir(posters_dir) else {
        return;
    };
    for ent in rd.flatten() {
        let name = ent.file_name();
        let Some(ns) = name.to_str() else { continue };
        let Some((stem, rank)) = image_ext_rank(ns) else { continue };
        let Ok(meta) = ent.metadata() else { continue };
        if !meta.is_file() || meta.len() < 128 {
            continue;
        }
        let full = ent.path().to_string_lossy().into_owned();
        match idx.entries.get_mut(stem) {
            Some((old_rank, old_path)) => {
                if rank < *old_rank {
                    *old_rank = rank;
                    *old_path = full;
                }
            }
            None => {
                idx.entries.insert(stem.to_string(), (rank, full));
            }
        }
    }
}

pub fn poster_index_record(posters_dir: &str, full_path: &str) {
    if posters_dir.is_empty() || full_path.is_empty() {
        return;
    }
    let Some(fname) = Path::new(full_path).file_name().and_then(|n| n.to_str()) else {
        return;
    };
    let Some((stem, rank)) = image_ext_rank(fname) else {
        return;
    };
    if let Ok(mut idx) = poster_index().lock() {
        if idx.loaded && idx.loaded_dir == posters_dir {
            match idx.entries.get_mut(stem) {
                Some((old_rank, old_path)) => {
                    if rank <= *old_rank {
                        *old_rank = rank;
                        *old_path = full_path.to_string();
                    }
                }
                None => {
                    idx.entries.insert(stem.to_string(), (rank, full_path.to_string()));
                }
            }
        }
    }
}

pub fn poster_index_invalidate_path(path: &str) {
    if path.is_empty() {
        return;
    }
    let Some(fname) = Path::new(path).file_name().and_then(|n| n.to_str()) else {
        return;
    };
    let Some((stem, _)) = image_ext_rank(fname) else {
        return;
    };
    if let Ok(mut idx) = poster_index().lock() {
        if idx.loaded {
            if let Some((_, cur)) = idx.entries.get(stem) {
                if cur == path {
                    idx.entries.remove(stem);
                }
            }
        }
    }
}

pub fn poster_index_clear(posters_dir: &str) {
    if let Ok(mut idx) = poster_index().lock() {
        if posters_dir.is_empty() || idx.loaded_dir == posters_dir {
            idx.entries.clear();
            idx.loaded = false;
        }
    }
}

pub fn format_display_meta(it: &MediaItem) -> String {
    use std::fmt::Write;
    let mut out = String::with_capacity(64);
    if !it.year.is_empty() {
        out.push_str(&it.year);
    }
    if !it.certification.is_empty() {
        if !out.is_empty() {
            out.push_str("  ·  ");
        }
        out.push_str(&it.certification);
    }
    if it.runtime_mins > 0 {
        if !out.is_empty() {
            out.push_str("  ·  ");
        }
        if it.runtime_mins >= 60 {
            let _ = write!(out, "{}h {}m", it.runtime_mins / 60, it.runtime_mins % 60);
        } else {
            let _ = write!(out, "{}m", it.runtime_mins);
        }
    }
    if !it.genres.is_empty() {
        if !out.is_empty() {
            out.push_str("  ·  ");
        }
        out.push_str(&it.genres);
    }
    out
}

pub fn populate_derived_fields(posters_dir: &str, items: &mut [MediaItem]) {
    use std::fmt::Write;
    if posters_dir.is_empty() {
        for it in items.iter_mut() {
            it.display_meta = format_display_meta(it);
        }
        return;
    }
    let Ok(mut idx) = poster_index().lock() else {
        for it in items.iter_mut() {
            it.display_meta = format_display_meta(it);
        }
        return;
    };
    ensure_poster_index_loaded(&mut idx, posters_dir);
    let mut stem = String::with_capacity(40);
    for it in items.iter_mut() {
        it.display_meta = format_display_meta(it);
        stem.clear();
        if !it.poster_url.is_empty() {
            let key = if !it.live_id.is_empty() {
                it.live_id.as_str()
            } else if !it.velvet_id.is_empty() {
                it.velvet_id.as_str()
            } else {
                it.poster_url.as_str()
            };
            let _ = write!(stem, "art_{:016x}", fnv1a64(key.as_bytes()));
            it.cached_poster = idx
                .entries
                .get(stem.as_str())
                .map(|(_, p)| p.clone())
                .unwrap_or_default();
        } else if !it.poster_path.is_empty() {
            let _ = write!(stem, "{}_{}_w185", it.media_type, it.tmdb);
            it.cached_poster = idx
                .entries
                .get(stem.as_str())
                .map(|(_, p)| p.clone())
                .unwrap_or_default();
        }

        stem.clear();
        if !it.backdrop_url.is_empty() {
            if !it.live_id.is_empty() && it.backdrop_url == it.poster_url {
                // Live Events reuse the single cached event banner (art_<hash>) as both card & backdrop!
                it.cached_backdrop = it.cached_poster.clone();
            } else {
                let key = if !it.velvet_id.is_empty() {
                    it.velvet_id.as_str()
                } else {
                    it.backdrop_url.as_str()
                };
                let _ = write!(stem, "bg_{:016x}", fnv1a64(key.as_bytes()));
                it.cached_backdrop = idx
                    .entries
                    .get(stem.as_str())
                    .map(|(_, p)| p.clone())
                    .unwrap_or_default();
            }
        } else if !it.backdrop_path.is_empty() {
            let _ = write!(stem, "bg_{}_{}", it.media_type, it.tmdb);
            it.cached_backdrop = idx
                .entries
                .get(stem.as_str())
                .map(|(_, p)| p.clone())
                .unwrap_or_default();
        }
    }
}

/* ======================== ATOMIC IMAGE DOWNLOAD + RUST GPU PRE-BAKER + PALETTE ======================== */

static IMAGE_KEY_LOCKS: OnceLock<Mutex<HashMap<String, Arc<Mutex<()>>>>> = OnceLock::new();
static FAILED_IMG_URLS: OnceLock<Mutex<HashMap<String, i64>>> = OnceLock::new();
static PREFETCH_GEN: AtomicU64 = AtomicU64::new(0);

const MAX_CONCURRENT_IMG_DOWNLOADS: usize = 4;
const NEGATIVE_IMG_TTL_MS: i64 = 15_000;
const MAX_FAILED_IMG_ENTRIES: usize = 128;

struct GlobalImgSem {
    state: Mutex<usize>,
    cvar: Condvar,
}

struct ImgPermit(&'static GlobalImgSem);

impl Drop for ImgPermit {
    fn drop(&mut self) {
        if let Ok(mut in_flight) = self.0.state.lock() {
            *in_flight = in_flight.saturating_sub(1);
            self.0.cvar.notify_one();
        }
    }
}

static GLOBAL_IMG_SEM: OnceLock<GlobalImgSem> = OnceLock::new();

fn acquire_img_permit() -> ImgPermit {
    let sem = GLOBAL_IMG_SEM.get_or_init(|| GlobalImgSem {
        state: Mutex::new(0),
        cvar: Condvar::new(),
    });
    let mut in_flight = sem.state.lock().unwrap_or_else(|e| e.into_inner());
    while *in_flight >= MAX_CONCURRENT_IMG_DOWNLOADS {
        in_flight = sem.cvar.wait(in_flight).unwrap_or_else(|e| e.into_inner());
    }
    *in_flight += 1;
    ImgPermit(sem)
}

fn is_recently_failed_url(url: &str) -> bool {
    let map = FAILED_IMG_URLS.get_or_init(|| Mutex::new(HashMap::new()));
    let Ok(mut guard) = map.lock() else {
        return false;
    };
    if let Some(&ts) = guard.get(url) {
        if now_ms().saturating_sub(ts) < NEGATIVE_IMG_TTL_MS {
            return true;
        }
        guard.remove(url);
    }
    false
}

fn record_failed_url(url: &str) {
    let map = FAILED_IMG_URLS.get_or_init(|| Mutex::new(HashMap::new()));
    let Ok(mut guard) = map.lock() else {
        return;
    };
    let now = now_ms();
    if guard.len() >= MAX_FAILED_IMG_ENTRIES {
        guard.retain(|_, &mut ts| now.saturating_sub(ts) < NEGATIVE_IMG_TTL_MS);
        if guard.len() >= MAX_FAILED_IMG_ENTRIES {
            guard.clear();
        }
    }
    guard.insert(url.to_string(), now);
}

fn image_key_lock(base_path: &str) -> Arc<Mutex<()>> {
    let map = IMAGE_KEY_LOCKS.get_or_init(|| Mutex::new(HashMap::new()));
    let Ok(mut guard) = map.lock() else {
        return Arc::new(Mutex::new(()));
    };
    if guard.len() > 256 {
        guard.retain(|_, v| Arc::strong_count(v) > 1);
    }
    guard
        .entry(base_path.to_string())
        .or_insert_with(|| Arc::new(Mutex::new(())))
        .clone()
}

fn find_cached_image(base_path: &str) -> Option<String> {
    for ext in [".jpg", ".webp", ".png", ".gif"] {
        let cand = format!("{}{}", base_path, ext);
        let p = Path::new(&cand);
        if p.exists() {
            if is_valid_cached_file(p) {
                return Some(cand);
            }
            // Self-heal: remove truncated/corrupt cached file immediately
            let _ = std::fs::remove_file(p);
            poster_index_invalidate_path(&cand);
        }
    }
    None
}

pub fn ensure_image(
    url: &str,
    base_path: &str,
    posters_dir: &str,
    target_w: usize,
    target_h: usize,
    extract_accent: bool,
) -> Option<ImageEnsureResult> {
    if url.is_empty() || base_path.is_empty() {
        return None;
    }
    // Serialize per base_path across all Rust threads so rapid prefetch storms never duplicate or race writes
    let key_lock = image_key_lock(base_path);
    let _guard = key_lock.lock().ok();

    if let Some(existing) = find_cached_image(base_path) {
        let mut res = ImageEnsureResult {
            path: existing.clone(),
            ..ImageEnsureResult::default()
        };
        if extract_accent && existing.ends_with(".jpg") {
            if let Some(pal) = crate::palette::extract_jpeg_palette_path(&existing) {
                res.r = pal.accent.0;
                res.g = pal.accent.1;
                res.b = pal.accent.2;
                res.has_accent = true;
            }
        }
        return Some(res);
    }

    if is_recently_failed_url(url) {
        return None;
    }

    // Enforce global 4-download concurrency ceiling across ALL ensure_image & prefetch_images_batch
    // callers so overlapping scroll storms cannot spawn 30+ parallel HTTP/JPEG workers or spike RSS.
    let _permit = acquire_img_permit();

    // Re-check disk & negative cache after waiting for permit in case another caller just finished
    if let Some(existing) = find_cached_image(base_path) {
        let mut res = ImageEnsureResult {
            path: existing.clone(),
            ..ImageEnsureResult::default()
        };
        if extract_accent && existing.ends_with(".jpg") {
            if let Some(pal) = crate::palette::extract_jpeg_palette_path(&existing) {
                res.r = pal.accent.0;
                res.g = pal.accent.1;
                res.b = pal.accent.2;
                res.has_accent = true;
            }
        }
        return Some(res);
    }
    if is_recently_failed_url(url) {
        return None;
    }

    let Some((code, bytes)) = get_bytes(agent(), url, 6 * 1024 * 1024) else {
        record_failed_url(url);
        return None;
    };
    if !(200..300).contains(&code) || !is_valid_image_bytes(&bytes) {
        record_failed_url(url);
        return None;
    }
    let magic = detect_image_magic(&bytes);
    let ext = image_ext_for_magic(magic)?;
    let final_path = format!("{}{}", base_path, ext);

    let (save_bytes, pal_opt) = if magic == 1 {
        let quality = if target_w >= 800 { 80 } else if target_w >= 300 { 84 } else { 82 };
        let baked = prebake_jpeg(bytes, target_w, target_h, quality, extract_accent);
        if baked.corrupt {
            record_failed_url(url);
            return None;
        }
        (baked.bytes, baked.palette)
    } else {
        (bytes, None)
    };

    if !is_valid_image_bytes(&save_bytes) || !write_atomic(Path::new(&final_path), &save_bytes) {
        return None;
    }
    poster_index_record(posters_dir, &final_path);

    let mut res = ImageEnsureResult {
        path: final_path,
        ..ImageEnsureResult::default()
    };
    if let Some(pal) = pal_opt {
        res.r = pal.accent.0;
        res.g = pal.accent.1;
        res.b = pal.accent.2;
        res.has_accent = true;
    }

    // Release per-image lock BEFORE scheduling prune, and fire on download #32, #64, ...
    // (NOT download #0 right at cold boot!) asynchronously so ensure_image never stalls on unlinks.
    drop(_guard);
    if !posters_dir.is_empty() && (IMAGE_DOWNLOADS.fetch_add(1, Ordering::Relaxed).wrapping_add(1) & 31) == 0 {
        if PRUNE_RUNNING
            .compare_exchange(false, true, Ordering::AcqRel, Ordering::Relaxed)
            .is_ok()
        {
            let pdir = posters_dir.to_string();
            let _ = std::thread::Builder::new().name("st-prune".into()).spawn(move || {
                if prune_cache_dir(&pdir, 260, 200, 36 * 1024 * 1024) > 0 {
                    poster_index_clear(&pdir);
                }
                PRUNE_RUNNING.store(false, Ordering::Release);
            });
        }
    }
    Some(res)
}

/* ======================== LIVING ART GALLERY (UNSPLASH + ZUNE-JPEG) ======================== */

const MAX_GALLERY_PHOTOS: usize = 5;

fn load_gallery_locked(slot: &mut Option<(String, WallGallery)>, data_dir: &str) -> WallGallery {
    if let Some((ref d, ref g)) = slot {
        if d == data_dir {
            return g.clone();
        }
    }
    let gpath = Path::new(data_dir).join("wall_gallery.json");
    let mut g = read_json_file::<WallGallery>(&gpath).unwrap_or_default();
    g.items.retain(|it| !it.file.is_empty() && Path::new(data_dir).join(&it.file).exists());
    let legacy_wall = Path::new(data_dir).join("wall.jpg");
    if g.items.is_empty() && legacy_wall.exists() {
        let old = read_json_file::<WallMeta>(&Path::new(data_dir).join("wall_meta.json")).unwrap_or_default();
        // Keep Frame 0 instant: never synchronously decode a 1280x720/1080p JPEG here!
        g.day = old.day;
        g.topic_idx = old.topic_idx;
        g.index = 0;
        g.items.push(WallGalleryItem {
            file: "wall.jpg".to_string(),
            caption: old.caption,
            credit: old.credit,
            accent_r: old.accent_r,
            accent_g: old.accent_g,
            accent_b: old.accent_b,
            has_accent: old.has_accent,
            avg_luma: old.avg_luma,
        });
    }
    if !g.items.is_empty() {
        g.index = g.index.clamp(0, (g.items.len() - 1) as i32);
    }
    *slot = Some((data_dir.to_string(), g.clone()));
    g
}

fn to_wall_meta(g: &WallGallery, it: &WallGalleryItem) -> WallMeta {
    WallMeta {
        day: g.day.clone(),
        caption: it.caption.clone(),
        credit: it.credit.clone(),
        topic_idx: g.topic_idx,
        accent_r: it.accent_r,
        accent_g: it.accent_g,
        accent_b: it.accent_b,
        has_accent: it.has_accent,
        avg_luma: it.avg_luma,
        gallery_index: g.index + 1,
        gallery_total: g.items.len() as i32,
    }
}

pub fn gallery_current(data_dir: &str) -> GalleryPhotoResult {
    let mut guard = match gallery_mem().lock() {
        Ok(g) => g,
        Err(_) => return GalleryPhotoResult::default(),
    };
    let g = load_gallery_locked(&mut guard, data_dir);
    if g.items.is_empty() {
        let wall = Path::new(data_dir).join("wall.jpg");
        return GalleryPhotoResult {
            path: if wall.exists() { wall.to_string_lossy().to_string() } else { String::new() },
            meta: read_json_file::<WallMeta>(&Path::new(data_dir).join("wall_meta.json")),
            needs_fetch: false,
        };
    }
    let idx = g.index.clamp(0, (g.items.len() - 1) as i32) as usize;
    let p = Path::new(data_dir).join(&g.items[idx].file);
    // Defer missing wallpaper palette extraction off Frame 0 (UI thread) onto a background thread
    if (!g.items[idx].has_accent || g.items[idx].avg_luma == 0) && p.exists() {
        let p_bg = p.clone();
        let d_bg = data_dir.to_string();
        let file_bg = g.items[idx].file.clone();
        let _ = std::thread::Builder::new()
            .name("wall-pal-bg".into())
            .spawn(move || {
                if let Some(pal) = crate::palette::extract_jpeg_palette_path(&p_bg.to_string_lossy()) {
                    if let Ok(mut guard) = gallery_mem().lock() {
                        let mut g2 = load_gallery_locked(&mut guard, &d_bg);
                        if let Some(slot_it) = g2.items.iter_mut().find(|x| x.file == file_bg) {
                            slot_it.accent_r = pal.accent.0;
                            slot_it.accent_g = pal.accent.1;
                            slot_it.accent_b = pal.accent.2;
                            slot_it.has_accent = true;
                            slot_it.avg_luma = pal.avg_luma;
                            write_json_file(&Path::new(&d_bg).join("wall_gallery.json"), &g2);
                            *guard = Some((d_bg, g2));
                        }
                    }
                }
            });
    }
    GalleryPhotoResult {
        path: p.to_string_lossy().to_string(),
        meta: Some(to_wall_meta(&g, &g.items[idx])),
        needs_fetch: false,
    }
}

pub fn gallery_step(data_dir: &str, delta: i32) -> GalleryPhotoResult {
    let mut guard = match gallery_mem().lock() {
        Ok(g) => g,
        Err(_) => return GalleryPhotoResult { needs_fetch: true, ..GalleryPhotoResult::default() },
    };
    let mut g = load_gallery_locked(&mut guard, data_dir);
    if g.items.is_empty() {
        return GalleryPhotoResult { needs_fetch: true, ..GalleryPhotoResult::default() };
    }
    let mut next = g.index + delta;
    if next >= g.items.len() as i32 {
        if g.items.len() < MAX_GALLERY_PHOTOS {
            return GalleryPhotoResult { needs_fetch: true, ..GalleryPhotoResult::default() };
        }
        next = 0;
    } else if next < 0 {
        next = (g.items.len() - 1) as i32;
    }
    g.index = next;
    write_json_file(&Path::new(data_dir).join("wall_gallery.json"), &g);
    *guard = Some((data_dir.to_string(), g.clone()));
    let cur = &g.items[next as usize];
    GalleryPhotoResult {
        path: Path::new(data_dir).join(&cur.file).to_string_lossy().to_string(),
        meta: Some(to_wall_meta(&g, cur)),
        needs_fetch: false,
    }
}

pub fn gallery_fetch(
    data_dir: &str,
    unsplash_key: &str,
    queries_json: &str,
    width: i32,
    height: i32,
    force: bool,
) -> GalleryPhotoResult {
    let mut g = {
        let mut guard = match gallery_mem().lock() {
            Ok(x) => x,
            Err(_) => return GalleryPhotoResult::default(),
        };
        load_gallery_locked(&mut guard, data_dir)
    };
    let today = today_key_ve();
    if !force && !g.items.is_empty() && g.day == today {
        return gallery_current(data_dir);
    }
    if unsplash_key.trim().is_empty() {
        return gallery_current(data_dir);
    }
    let queries: Vec<String> = serde_json::from_str(queries_json).unwrap_or_else(|_| vec!["dark minimalist architecture".to_string()]);
    if queries.is_empty() {
        return gallery_current(data_dir);
    }
    let idx = ((g.topic_idx + if force { 1 } else { 0 }) as usize) % queries.len();
    let api_url = format!(
        "https://api.unsplash.com/photos/random?orientation=landscape&content_filter=high&query={}",
        url_encode(&queries[idx])
    );
    let auth = format!("Client-ID {}", unsplash_key.trim());
    let Some((200..=299, text)) = get_text_headers(
        agent(),
        &api_url,
        &[("Authorization", &auth), ("Accept-Version", "v1")],
    ) else {
        return gallery_current(data_dir);
    };
    let Ok(root) = serde_json::from_str::<UnsplashPhoto<'_>>(&text) else {
        return gallery_current(data_dir);
    };
    let Some(raw_url) = root.urls.as_ref().and_then(|u| u.raw.as_deref()) else {
        return gallery_current(data_dir);
    };
    let sep = if raw_url.contains('?') { "&" } else { "?" };
    let img_url = format!(
        "{}{}w={}&h={}&fit=crop&q=80&fm=jpg",
        raw_url,
        sep,
        width.clamp(640, 1920),
        height.clamp(360, 1080)
    );
    let Some((200..=299, bytes)) = get_bytes(agent(), &img_url, 8 * 1024 * 1024) else {
        return gallery_current(data_dir);
    };
    if bytes.len() < 16 {
        return gallery_current(data_dir);
    }

    let slot_file = if g.items.len() < MAX_GALLERY_PHOTOS {
        let mut s = 0usize;
        while s < MAX_GALLERY_PHOTOS && g.items.iter().any(|x| x.file == format!("wall_{}.jpg", s)) {
            s += 1;
        }
        format!("wall_{}.jpg", s)
    } else {
        let old = g.items.remove(0).file;
        if old == "wall.jpg" { "wall_0.jpg".to_string() } else { old }
    };
    let target_path: PathBuf = Path::new(data_dir).join(&slot_file);
    if !write_atomic(&target_path, &bytes) {
        return gallery_current(data_dir);
    }

    // Extract HSV palette + average luminance directly from downloaded in-memory JPEG bytes (zero second disk read!)
    let (acc_r, acc_g, acc_b, has_accent, avg_luma) = match extract_jpeg_palette_bytes(&bytes) {
        Some(pal) => (pal.accent.0, pal.accent.1, pal.accent.2, true, pal.avg_luma),
        None => (0, 0, 0, false, 80),
    };

    let mut loc = root
        .location
        .as_ref()
        .and_then(|l| l.name.as_deref())
        .unwrap_or("")
        .to_string();
    if loc.is_empty() {
        loc = root.alt_description.as_deref().unwrap_or("").to_string();
    }
    if loc.chars().count() > 52 {
        loc = format!("{}…", loc.chars().take(51).collect::<String>());
    }
    let user = root.user.as_ref().and_then(|u| u.name.as_deref()).unwrap_or("");
    let credit = if user.is_empty() {
        "Unsplash".to_string()
    } else {
        format!("Photo by {} on Unsplash", user)
    };

    let item = WallGalleryItem {
        file: slot_file,
        caption: loc,
        credit,
        accent_r: acc_r,
        accent_g: acc_g,
        accent_b: acc_b,
        has_accent,
        avg_luma,
    };
    g.items.push(item.clone());
    g.index = (g.items.len() - 1) as i32;
    g.day = today;
    g.topic_idx = ((idx + 1) % queries.len()) as i32;

    write_json_file(&Path::new(data_dir).join("wall_gallery.json"), &g);
    let next_meta = to_wall_meta(&g, &item);
    write_json_file(&Path::new(data_dir).join("wall_meta.json"), &next_meta);

    if let Ok(mut guard) = gallery_mem().lock() {
        *guard = Some((data_dir.to_string(), g));
    }
    GalleryPhotoResult {
        path: target_path.to_string_lossy().to_string(),
        meta: Some(next_meta),
        needs_fetch: false,
    }
}

pub fn post_velvet_deeplink(
    velvet_base: &str,
    media_id: &str,
    title: &str,
    media_type: &str,
    tmdb: i32,
) -> bool {
    if velvet_base.trim().is_empty() {
        return false;
    }
    let url = format!("{}/api/v1/deeplink", velvet_base.trim_end_matches('/'));
    let body = serde_json::to_string(&DeeplinkBody {
        media_id,
        title,
        media_type,
        tmdb,
    })
    .unwrap_or_default();
    matches!(post_text(fast_agent(), &url, "application/json", &body), Some((200..=299, _)))
}

/* ======================== RICH TMDB ITEM DETAILS (TAGLINE + CAST + META, NO VIDEOS BLOAT) ======================== */

fn parse_item_details_json(text: &str, media_type: &str) -> Option<ItemDetails> {
    let doc: TmdbDetailsDoc<'_> = serde_json::from_str(text).ok()?;

    let tagline = doc.tagline.as_deref().unwrap_or("").trim().to_string();
    let genres = doc
        .genres
        .as_deref()
        .map(|arr| {
            arr.iter()
                .filter_map(|g| g.name.as_deref())
                .take(3)
                .collect::<Vec<_>>()
                .join(" · ")
        })
        .unwrap_or_default();

    let runtime_mins = if media_type == "tv" {
        doc.episode_run_time
            .as_deref()
            .and_then(|a| a.first().and_then(|x| *x))
            .or_else(|| doc.last_episode_to_air.as_ref().and_then(|e| e.runtime))
            .unwrap_or(0) as i32
    } else {
        doc.runtime.unwrap_or(0) as i32
    };

    let cast = doc
        .credits
        .as_ref()
        .and_then(|c| c.cast.as_deref())
        .map(|arr| {
            arr.iter()
                .filter_map(|p| p.name.as_deref())
                .take(4)
                .collect::<Vec<_>>()
                .join(" · ")
        })
        .unwrap_or_default();

    let mut certification = String::new();
    if media_type == "tv" {
        if let Some(arr) = doc.content_ratings.as_ref().and_then(|c| c.results.as_deref()) {
            for r in arr {
                if r.iso_3166_1.as_deref() == Some("US") {
                    certification = r.rating.as_deref().unwrap_or("").to_string();
                    break;
                }
            }
        }
    } else if let Some(arr) = doc.release_dates.as_ref().and_then(|c| c.results.as_deref()) {
        for r in arr {
            if r.iso_3166_1.as_deref() == Some("US") {
                if let Some(dates) = r.release_dates.as_deref() {
                    for d in dates {
                        let c = d.certification.as_deref().unwrap_or("").trim();
                        if !c.is_empty() {
                            certification = c.to_string();
                            break;
                        }
                    }
                }
                break;
            }
        }
    }

    Some(ItemDetails {
        tagline,
        cast,
        genres,
        certification,
        runtime_mins,
    })
}

pub fn fetch_item_details(tmdb_key: &str, media_type: &str, tmdb_id: i32) -> Option<ItemDetails> {
    if media_type == "live" || tmdb_id <= 0 {
        return None;
    }
    let cache_key = format!("{}:{}", media_type, tmdb_id);
    if let Ok(dc) = details_cache().lock() {
        if let Some(hit) = dc.get(&cache_key) {
            return Some(hit.clone());
        }
    }
    if tmdb_key.trim().is_empty() {
        return None;
    }
    let kind = if media_type == "tv" { "tv" } else { "movie" };
    let append = if media_type == "tv" {
        "credits,content_ratings"
    } else {
        "credits,release_dates"
    };
    let url = format!(
        "https://api.themoviedb.org/3/{}/{}?api_key={}&language=en-US&append_to_response={}",
        kind,
        tmdb_id,
        url_encode(tmdb_key),
        append
    );
    let (200..=299, text) = get_text(agent(), &url)? else {
        return None;
    };
    let det = parse_item_details_json(&text, media_type)?;
    if let Ok(mut dc) = details_cache().lock() {
        if dc.len() > 80 {
            dc.clear();
        }
        dc.insert(cache_key, det.clone());
    }
    Some(det)
}

/* ======================== PARALLEL BATCH IMAGE PREFETCH + GPU PRE-BAKE ======================== */

struct PrefetchJob {
    gen: u64,
    req: PrefetchReq,
    posters_dir: String,
    batch: Arc<BatchWait>,
}

struct BatchWait {
    state: Mutex<(usize, Vec<PrefetchHit>)>,
    cvar: Condvar,
}

impl BatchWait {
    fn finish_one(&self, hit: Option<PrefetchHit>) {
        if let Ok(mut g) = self.state.lock() {
            if let Some(h) = hit {
                g.1.push(h);
            }
            g.0 = g.0.saturating_sub(1);
            if g.0 == 0 {
                self.cvar.notify_all();
            }
        }
    }
}

struct PrefetchPool {
    queue: Mutex<VecDeque<PrefetchJob>>,
    cvar: Condvar,
}

static PREFETCH_POOL: OnceLock<&'static PrefetchPool> = OnceLock::new();

fn prefetch_pool() -> &'static PrefetchPool {
    *PREFETCH_POOL.get_or_init(|| {
        let pool: &'static PrefetchPool = Box::leak(Box::new(PrefetchPool {
            queue: Mutex::new(VecDeque::new()),
            cvar: Condvar::new(),
        }));
        for i in 0..MAX_CONCURRENT_IMG_DOWNLOADS {
            let _ = std::thread::Builder::new()
                .name(format!("st-img-{}", i))
                .spawn(move || loop {
                    let job = {
                        let mut q = pool.queue.lock().unwrap_or_else(|e| e.into_inner());
                        while q.is_empty() {
                            q = pool.cvar.wait(q).unwrap_or_else(|e| e.into_inner());
                        }
                        q.pop_front()
                    };
                    if let Some(j) = job {
                        // Allow the 2 most recent generations (active rail + next visible rail)
                        // while cancelling anything older from rapid scroll bursts.
                        let latest = PREFETCH_GEN.load(Ordering::Acquire);
                        let hit = if j.gen + 1 >= latest {
                            let tw = if j.req.target_w > 0 { j.req.target_w as usize } else { 180 };
                            let th = if j.req.target_h > 0 { j.req.target_h as usize } else { 270 };
                            ensure_image(&j.req.url, &j.req.base_path, &j.posters_dir, tw, th, false)
                                .map(|res| PrefetchHit { index: j.req.index, path: res.path })
                        } else {
                            None
                        };
                        j.batch.finish_one(hit);
                    }
                });
        }
        pool
    })
}

pub fn prefetch_images_batch(reqs: &[PrefetchReq], posters_dir: &str) -> Vec<PrefetchHit> {
    let mut cached_hits: Vec<PrefetchHit> = Vec::with_capacity(reqs.len());
    let mut pending: Vec<PrefetchReq> = Vec::new();
    for r in reqs {
        if r.url.is_empty() || r.base_path.is_empty() {
            continue;
        }
        if let Some(existing) = find_cached_image(&r.base_path) {
            cached_hits.push(PrefetchHit { index: r.index, path: existing });
        } else if !is_recently_failed_url(&r.url) {
            pending.push(r.clone());
        }
    }
    if pending.is_empty() {
        return cached_hits;
    }

    let pool = prefetch_pool();
    let batch = Arc::new(BatchWait {
        state: Mutex::new((pending.len(), cached_hits)),
        cvar: Condvar::new(),
    });
    let pdir = posters_dir.to_string();
    {
        let mut q = pool.queue.lock().unwrap_or_else(|e| e.into_inner());
        // Increment generation INSIDE the queue lock so concurrent callers are strictly ordered!
        let my_gen = PREFETCH_GEN.fetch_add(1, Ordering::AcqRel) + 1;
        // Retain the previous generation (for dual visible-row hydration), evicting anything older
        let mut kept = VecDeque::with_capacity(q.len() + pending.len());
        while let Some(old) = q.pop_front() {
            if old.gen + 1 >= my_gen {
                kept.push_back(old);
            } else {
                old.batch.finish_one(None);
            }
        }
        *q = kept;
        for req in pending {
            q.push_back(PrefetchJob {
                gen: my_gen,
                req,
                posters_dir: pdir.clone(),
                batch: batch.clone(),
            });
        }
        pool.cvar.notify_all();
    }

    let mut g = batch.state.lock().unwrap_or_else(|e| e.into_inner());
    while g.0 > 0 {
        g = batch.cvar.wait(g).unwrap_or_else(|e| e.into_inner());
    }
    std::mem::take(&mut g.1)
}

/* ======================== 7-THREAD PARALLEL BOOT SYNC FAN-OUT ======================== */

fn should_run_daily_opt(posters_dir: &str) -> bool {
    if posters_dir.is_empty() {
        return false;
    }
    let stamp = Path::new(posters_dir).join(".opt_stamp");
    if let Ok(meta) = std::fs::metadata(&stamp) {
        if let Ok(mod_t) = meta.modified() {
            if let Ok(age) = std::time::SystemTime::now().duration_since(mod_t) {
                if age.as_secs() < 24 * 3600 {
                    return false;
                }
            }
        }
    }
    true
}

#[allow(clippy::too_many_arguments)]
pub fn sync_all_boot(
    data_dir: &str,
    posters_dir: &str,
    pc_url: &str,
    velvet_base: &str,
    tmdb_key: &str,
    unsplash_key: &str,
    queries_json: &str,
    lat: f64,
    lon: f64,
    place: &str,
    tz: &str,
    wall_w: i32,
    wall_h: i32,
) -> SyncAllResult {
    // Detach daily poster cache maintenance completely off the boot data critical path
    if should_run_daily_opt(posters_dir) {
        let pdir_bg = posters_dir.to_string();
        let _ = std::thread::Builder::new()
            .name("settle-opt-bg".into())
            .spawn(move || {
                let _ = optimize_existing_cache(&pdir_bg);
            });
    }

    let (weather, eth, bcv, (lan_mask, mut vh, mut live), gallery, mut shows, mut movies) = std::thread::scope(|s| {
        let t_wx = s.spawn(|| fetch_weather(data_dir, lat, lon, place, tz, false));
        let t_eth = s.spawn(|| fetch_eth(data_dir, false));
        let t_bcv = s.spawn(|| fetch_bcv(data_dir, false));
        let t_wall = s.spawn(|| gallery_fetch(data_dir, unsplash_key, queries_json, wall_w, wall_h, false));
        let t_shows = s.spawn(|| fetch_tmdb_trending_inner(data_dir, tmdb_key, "tv", false, false));
        let t_movies = s.spawn(|| fetch_tmdb_trending_inner(data_dir, tmdb_key, "movie", false, false));
        // Gate Velvet Home & Live Sports behind fast LAN probe so an asleep PC fails in <=1.5s
        // instead of burning 2 x 9s (18 thread-seconds) blocking every healthy widget!
        let t_lan_velvet = s.spawn(|| {
            let mask = probe_lan(pc_url, velvet_base);
            if (mask & 2) == 0 {
                return (mask, VelvetHomeResult::default(), Vec::new());
            }
            let (vh_res, live_res) = std::thread::scope(|ls| {
                let tv = ls.spawn(|| fetch_velvet_home_inner(data_dir, velvet_base, false));
                let tl = ls.spawn(|| fetch_live_sports_inner(data_dir, velvet_base, false));
                (tv.join().unwrap_or_default(), tl.join().unwrap_or_default())
            });
            (mask, vh_res, live_res)
        });
        (
            t_wx.join().ok().flatten(),
            t_eth.join().ok().flatten(),
            t_bcv.join().ok().flatten(),
            t_lan_velvet.join().unwrap_or((0, VelvetHomeResult::default(), Vec::new())),
            t_wall.join().unwrap_or_default(),
            t_shows.join().unwrap_or_default(),
            t_movies.join().unwrap_or_default(),
        )
    });

    // Apply newly harvested Velvet warm-* enrichment onto TMDB Shows & Movies before returning
    apply_enrichment_and_providers(data_dir, &mut shows);
    apply_enrichment_and_providers(data_dir, &mut movies);

    // Detach first-6 top-row + first-6 Live Events poster prefetch onto a background thread AFTER
    // collecting metadata so slow CDNs never stall boot hydration, while Live Events banners are
    // already cached on disk before the user scrolls down!
    let top_row: &[MediaItem] = if vh.ok && !vh.items.is_empty() {
        &vh.items
    } else if !shows.is_empty() {
        &shows
    } else {
        &movies
    };
    if !posters_dir.is_empty() && (!top_row.is_empty() || !live.is_empty()) {
        let mut reqs = Vec::with_capacity(12);
        let mut push_item = |idx_i: i32, it: &MediaItem| {
            if !it.poster_url.is_empty() {
                let key = if !it.live_id.is_empty() {
                    it.live_id.as_str()
                } else if !it.velvet_id.is_empty() {
                    it.velvet_id.as_str()
                } else {
                    it.poster_url.as_str()
                };
                reqs.push(PrefetchReq {
                    index: idx_i,
                    url: it.poster_url.clone(),
                    base_path: Path::new(posters_dir).join(format!("art_{:016x}", fnv1a64(key.as_bytes()))).to_string_lossy().to_string(),
                    target_w: 180,
                    target_h: 270,
                });
            } else if !it.poster_path.is_empty() {
                reqs.push(PrefetchReq {
                    index: idx_i,
                    url: format!("https://image.tmdb.org/t/p/w185{}", it.poster_path),
                    base_path: Path::new(posters_dir).join(format!("{}_{}_w185", it.media_type, it.tmdb)).to_string_lossy().to_string(),
                    target_w: 180,
                    target_h: 270,
                });
            }
        };
        for (i, it) in top_row.iter().take(6).enumerate() {
            push_item(i as i32, it);
        }
        for (i, it) in live.iter().take(6).enumerate() {
            push_item((100 + i) as i32, it);
        }
        if !reqs.is_empty() {
            let pdir_bg = posters_dir.to_string();
            let _ = std::thread::Builder::new()
                .name("settle-prefetch-bg".into())
                .spawn(move || {
                    let _ = prefetch_images_batch(&reqs, &pdir_bg);
                });
        }
    }

    populate_derived_fields(posters_dir, &mut vh.items);
    populate_derived_fields(posters_dir, &mut live);
    populate_derived_fields(posters_dir, &mut shows);
    populate_derived_fields(posters_dir, &mut movies);
    update_index_all(
        data_dir,
        if vh.ok { Some(&vh.items) } else { None },
        Some(&live),
        None,
        Some(&movies),
        Some(&shows),
    );

    SyncAllResult {
        weather,
        eth,
        bcv,
        pc_online: (lan_mask & 1) != 0,
        velvet_online: (lan_mask & 2) != 0,
        gallery,
        velvet_ok: vh.ok,
        continue_watching: vh.items,
        shows,
        movies,
        live_events: live,
    }
}

#[cfg(test)]
mod data_10wh_tests {
    use super::*;
    use std::io::{Read, Write};
    use std::net::TcpListener;
    use std::sync::atomic::AtomicUsize;
    use std::time::{SystemTime, UNIX_EPOCH};

    #[test]
    fn test_poster_index_scan_record_invalidate_and_compact_json() {
        let ns = SystemTime::now().duration_since(UNIX_EPOCH).unwrap().as_nanos();
        let dir = std::env::temp_dir().join(format!("settle_pidx_test_{}", ns));
        std::fs::create_dir_all(&dir).unwrap();
        let ds = dir.to_string_lossy().to_string();

        // Create one valid (>128 B) poster and one tiny (<128 B) bogus file
        let p_ok = dir.join("movie_101_w185.jpg");
        std::fs::write(&p_ok, vec![0xFFu8; 256]).unwrap();
        let p_bad = dir.join("movie_102_w185.jpg");
        std::fs::write(&p_bad, vec![0u8; 16]).unwrap();

        let mut items = vec![
            MediaItem { tmdb: 101, media_type: "movie".into(), title: "A".into(), poster_path: "/a.jpg".into(), ..MediaItem::default() },
            MediaItem { tmdb: 102, media_type: "movie".into(), title: "B".into(), poster_path: "/b.jpg".into(), ..MediaItem::default() },
        ];
        populate_derived_fields(&ds, &mut items);
        assert_eq!(items[0].cached_poster, p_ok.to_string_lossy());
        assert!(items[1].cached_poster.is_empty());

        // Invalidation removes entry immediately
        poster_index_invalidate_path(&p_ok.to_string_lossy());
        populate_derived_fields(&ds, &mut items);
        assert!(items[0].cached_poster.is_empty());

        // Compact MediaItem skips empty/zero/false fields and round-trips cleanly
        let json = serde_json::to_string(&items[0]).unwrap();
        assert!(!json.contains("Overview"));
        assert!(!json.contains("HasAccent"));
        let back: MediaItem = serde_json::from_str(&json).unwrap();
        assert_eq!(back.tmdb, 101);
        assert_eq!(back.title, "A");

        poster_index_clear(&ds);
        let _ = std::fs::remove_dir_all(&dir);
    }

    #[test]
    fn test_typed_velvet_home_and_bounded_meta() {
        // Test escaped UTF-8 strings, null fields, continue watching progress, and warm enrichment
        let sample = r#"{
            "rails": [
                {
                    "id": "continue_watching",
                    "items": [
                        {
                            "id": "movie:550",
                            "title": "Fight \"Club\"\nSpecial",
                            "kind": "movie",
                            "ids": { "tmdb": 550 },
                            "year": 1999,
                            "rating": 8.43,
                            "overview": "Line 1\n\"Quoted\"",
                            "poster_path": "/p550.jpg",
                            "backdrop_path": null,
                            "landscape_path": "/api/v1/artwork/bg550",
                            "genres": ["Drama", null, "Thriller", "Extra"],
                            "certification": "R",
                            "runtime_mins": 139,
                            "palette": { "focus_rgb": [210, 60, 45] },
                            "progress": {
                                "last_played": "2026-12-27T10:00:00Z",
                                "percent": 42.4,
                                "watched": false,
                                "position_secs": 3500.0,
                                "duration_secs": 8340.0
                            },
                            "unused_giant_blob": [1, 2, 3, {"nested": "ignored"}]
                        }
                    ]
                },
                {
                    "id": "warm_trending",
                    "items": [
                        {
                            "id": "series:1399",
                            "kind": "series",
                            "ids": { "tmdb": 1399 },
                            "genres": ["Fantasy", "Drama"],
                            "certification": "TV-MA",
                            "runtime_mins": 55,
                            "palette": { "focus_rgb": [90, 120, 200] }
                        }
                    ]
                }
            ]
        }"#;
        let (items, cw_warm, other_warm) =
            parse_velvet_home_json(sample, "http://192.168.1.50:7421").expect("parse velvet home");
        assert_eq!(items.len(), 1);
        assert_eq!(items[0].tmdb, 550);
        assert_eq!(items[0].title, "Fight \"Club\"\nSpecial");
        assert_eq!(items[0].genres, "Drama · Thriller · Extra");
        assert_eq!(items[0].backdrop_url, "http://192.168.1.50:7421/api/v1/artwork/bg550");
        assert_eq!(items[0].progress_pct, 42);
        assert_eq!(items[0].accent_r, 210);
        assert!(items[0].has_accent);
        assert_eq!(cw_warm.len(), 1);
        assert_eq!(other_warm.len(), 1);
        assert_eq!(other_warm[0].0, "tv:1399");

        // Verify VELVET_META stays strictly <= MAX_VELVET_META across 5,000 rotating unique IDs
        for batch in 0..10 {
            let cw: Vec<(String, VelvetEnrich)> = (0..10)
                .map(|i| (format!("movie:{}", batch * 1000 + i), VelvetEnrich::default()))
                .collect();
            let other: Vec<(String, VelvetEnrich)> = (10..500)
                .map(|i| (format!("tv:{}", batch * 1000 + i), VelvetEnrich::default()))
                .collect();
            insert_velvet_meta_bounded(cw, other);
            let len = velvet_meta().lock().unwrap().len();
            assert!(len <= MAX_VELVET_META, "VELVET_META leaked: {}", len);
        }
    }

    #[test]
    fn test_typed_live_sports_and_tmdb_details_parity() {
        let live_json = r#"{
            "items": [
                {"category": "channels", "id": "ch1", "name": "Ignored"},
                {"category": "events", "id": "ev2", "name": "Lakers vs \"Celtics\"", "league": "NBA", "poster": "https://img/nba.jpg", "start_ts": 1700000000000},
                {"category": "events", "id": "ev1", "name": "Real Madrid vs Barca", "league": null, "poster": null, "start_ts": 0}
            ]
        }"#;
        let events = parse_live_sports_json(live_json, 1700000000000).expect("parse live");
        assert_eq!(events.len(), 2);
        assert_eq!(events[0].live_id, "ev2");
        assert_eq!(events[0].title, "Lakers vs \"Celtics\"");
        assert_eq!(events[0].poster_url, "https://img/nba.jpg");
        assert_eq!(events[0].backdrop_url, "https://img/nba.jpg");
        assert!(events[0].is_streaming);
        assert_eq!(events[1].live_id, "ev1");

        let movie_det = r#"{
            "tagline": "  Mischief. Mayhem. Soap.  ",
            "runtime": 139,
            "genres": [{"name": "Drama"}, {"name": "Thriller"}],
            "credits": {
                "cast": [{"name": "Edward Norton"}, {"name": "Brad Pitt"}],
                "crew": [{"name": "Ignored Crew 1"}, {"name": "Ignored Crew 2"}]
            },
            "release_dates": {
                "results": [
                    {"iso_3166_1": "GB", "release_dates": [{"certification": "18"}]},
                    {"iso_3166_1": "US", "release_dates": [{"certification": ""}, {"certification": "R"}]}
                ]
            }
        }"#;
        let md = parse_item_details_json(movie_det, "movie").expect("movie details");
        assert_eq!(md.tagline, "Mischief. Mayhem. Soap.");
        assert_eq!(md.runtime_mins, 139);
        assert_eq!(md.genres, "Drama · Thriller");
        assert_eq!(md.cast, "Edward Norton · Brad Pitt");
        assert_eq!(md.certification, "R");

        let tv_det = r#"{
            "tagline": "",
            "episode_run_time": [],
            "last_episode_to_air": {"runtime": 58},
            "content_ratings": {
                "results": [{"iso_3166_1": "US", "rating": "TV-MA"}]
            }
        }"#;
        let td = parse_item_details_json(tv_det, "tv").expect("tv details");
        assert_eq!(td.runtime_mins, 58);
        assert_eq!(td.certification, "TV-MA");
    }

    #[test]
    fn test_global_img_sem_and_negative_cache() {
        let bad_url = "http://127.0.0.1:1/never_reachable_test_10wh.jpg";
        assert!(!is_recently_failed_url(bad_url));
        record_failed_url(bad_url);
        assert!(is_recently_failed_url(bad_url));
        let t0 = std::time::Instant::now();
        assert!(ensure_image(bad_url, "D:\\Antigravity Temp\\tmp\\unused_neg_test", "", 180, 270, false).is_none());
        assert!(t0.elapsed().as_millis() < 50, "negative cache should short-circuit immediately");

        let listener = TcpListener::bind("127.0.0.1:0").expect("bind");
        let port = listener.local_addr().unwrap().port();
        let active = Arc::new(AtomicUsize::new(0));
        let max_seen = Arc::new(AtomicUsize::new(0));
        let stop = Arc::new(std::sync::atomic::AtomicBool::new(false));
        let active_s = active.clone();
        let max_s = max_seen.clone();
        let stop_s = stop.clone();

        let mut tiny_jpg = Vec::new();
        let enc = jpeg_encoder::Encoder::new(&mut tiny_jpg, 80);
        enc.encode(&[100u8, 120, 140], 1, 1, jpeg_encoder::ColorType::Rgb).unwrap();
        let jpg_arc = Arc::new(tiny_jpg);

        listener.set_nonblocking(true).unwrap();
        let srv = std::thread::spawn(move || {
            let mut conns = Vec::new();
            while !stop_s.load(Ordering::Relaxed) {
                match listener.accept() {
                    Ok((mut sock, _)) => {
                        let a = active_s.clone();
                        let m = max_s.clone();
                        let j = jpg_arc.clone();
                        conns.push(std::thread::spawn(move || {
                            let cur = a.fetch_add(1, Ordering::SeqCst) + 1;
                            m.fetch_max(cur, Ordering::SeqCst);
                            let mut buf = [0u8; 512];
                            let _ = sock.set_read_timeout(Some(std::time::Duration::from_millis(200)));
                            let _ = sock.read(&mut buf);
                            std::thread::sleep(std::time::Duration::from_millis(60));
                            let hdr = format!(
                                "HTTP/1.1 200 OK\r\nContent-Type: image/jpeg\r\nContent-Length: {}\r\nConnection: close\r\n\r\n",
                                j.len()
                            );
                            let _ = sock.write_all(hdr.as_bytes());
                            let _ = sock.write_all(&j);
                            a.fetch_sub(1, Ordering::SeqCst);
                        }));
                    }
                    Err(e) if e.kind() == std::io::ErrorKind::WouldBlock => {
                        std::thread::sleep(std::time::Duration::from_millis(5));
                    }
                    Err(_) => break,
                }
            }
            for c in conns {
                let _ = c.join();
            }
        });

        let dir = std::env::temp_dir().join(format!("settle_p7_sem_{}", now_ms()));
        let _ = std::fs::create_dir_all(&dir);
        std::thread::scope(|s| {
            for b in 0..4 {
                let d = dir.clone();
                s.spawn(move || {
                    let reqs: Vec<PrefetchReq> = (0..4)
                        .map(|i| PrefetchReq {
                            index: i,
                            url: format!("http://127.0.0.1:{}/b{}_{}.jpg", port, b, i),
                            base_path: d.join(format!("p_{}_{}", b, i)).to_string_lossy().to_string(),
                            target_w: 180,
                            target_h: 270,
                        })
                        .collect();
                    let _ = prefetch_images_batch(&reqs, "");
                });
            }
        });
        stop.store(true, Ordering::Relaxed);
        let _ = srv.join();
        let _ = std::fs::remove_dir_all(&dir);

        let peak = max_seen.load(Ordering::SeqCst);
        assert!(peak > 0 && peak <= MAX_CONCURRENT_IMG_DOWNLOADS, "peak inflight {} exceeded {}", peak, MAX_CONCURRENT_IMG_DOWNLOADS);
    }
}
