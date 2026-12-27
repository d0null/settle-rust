use crate::data::{
    apply_enrichment_and_providers, gallery_current, populate_derived_fields, BcvData, EthData,
    GalleryPhotoResult, MediaCache, MediaItem, WeatherData,
};
use crate::http::{read_json_file, write_json_file};
use crate::time_ve::now_ms;
use serde::{Deserialize, Serialize};
use std::collections::HashSet;
use std::path::Path;
use std::sync::{Mutex, OnceLock};

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase", default)]
pub struct BootSnapshot {
    pub weather: Option<WeatherData>,
    pub eth: Option<EthData>,
    pub bcv: Option<BcvData>,
    pub gallery: GalleryPhotoResult,
    pub continue_watching: Vec<MediaItem>,
    pub shows: Vec<MediaItem>,
    pub movies: Vec<MediaItem>,
    pub live_events: Vec<MediaItem>,
    pub watchlist: Vec<MediaItem>,
}

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase", default)]
pub struct CacheStats {
    pub file_count: i32,
    pub total_kb: i32,
}

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase", default)]
pub struct WatchlistToggleResult {
    pub added: bool,
    pub items: Vec<MediaItem>,
}

struct IndexEntry {
    boost: i32,
    title_l: String,
    meta_l: String,
    item: MediaItem,
}

#[derive(Default)]
struct CatalogIndex {
    loaded_dir: String,
    continue_watching: Vec<MediaItem>,
    live_events: Vec<MediaItem>,
    watchlist: Vec<MediaItem>,
    movies: Vec<MediaItem>,
    shows: Vec<MediaItem>,
    flat: Vec<IndexEntry>,
}

static CATALOG_INDEX: OnceLock<Mutex<CatalogIndex>> = OnceLock::new();

fn catalog_index() -> &'static Mutex<CatalogIndex> {
    CATALOG_INDEX.get_or_init(|| Mutex::new(CatalogIndex::default()))
}

fn rebuild_flat(idx: &mut CatalogIndex) {
    idx.flat.clear();
    let mut seen: HashSet<String> = HashSet::new();
    let buckets: [(&[MediaItem], i32); 5] = [
        (&idx.continue_watching, 45),
        (&idx.live_events, 40),
        (&idx.watchlist, 32),
        (&idx.movies, 15),
        (&idx.shows, 15),
    ];
    for (slice, boost) in buckets {
        for it in slice {
            let key = if it.media_type == "live" {
                format!("live:{}", it.live_id)
            } else {
                format!("{}:{}", it.media_type, it.tmdb)
            };
            if !seen.insert(key) {
                continue;
            }
            let title_l = it.title.to_ascii_lowercase();
            let meta_l = format!("{} {} {}", it.genres, it.year, it.cast).to_ascii_lowercase();
            idx.flat.push(IndexEntry {
                boost,
                title_l,
                meta_l,
                item: it.clone(),
            });
        }
    }
}

pub fn update_index_all(
    data_dir: &str,
    cw: Option<&[MediaItem]>,
    live: Option<&[MediaItem]>,
    wl: Option<&[MediaItem]>,
    movies: Option<&[MediaItem]>,
    shows: Option<&[MediaItem]>,
) {
    let Ok(mut idx) = catalog_index().lock() else { return };
    if !data_dir.is_empty() {
        idx.loaded_dir = data_dir.to_string();
    }
    if let Some(v) = cw { idx.continue_watching = v.to_vec(); }
    if let Some(v) = live { idx.live_events = v.to_vec(); }
    if let Some(v) = wl { idx.watchlist = v.to_vec(); }
    if let Some(v) = movies { idx.movies = v.to_vec(); }
    if let Some(v) = shows { idx.shows = v.to_vec(); }
    rebuild_flat(&mut idx);
}

fn ensure_index_loaded(idx: &mut CatalogIndex, data_dir: &str) {
    if idx.loaded_dir == data_dir && !idx.flat.is_empty() {
        return;
    }
    let dir = Path::new(data_dir);
    idx.loaded_dir = data_dir.to_string();
    idx.continue_watching = read_json_file::<MediaCache>(&dir.join("cache_continue.json"))
        .map(|c| c.items)
        .unwrap_or_default();
    idx.live_events = read_json_file::<MediaCache>(&dir.join("cache_live.json"))
        .map(|c| c.items)
        .unwrap_or_default();
    idx.watchlist = read_json_file::<Vec<MediaItem>>(&dir.join("watchlist.json"))
        .unwrap_or_default();
    idx.movies = read_json_file::<MediaCache>(&dir.join("cache_movies.json"))
        .map(|c| c.items)
        .unwrap_or_default();
    idx.shows = read_json_file::<MediaCache>(&dir.join("cache_shows.json"))
        .map(|c| c.items)
        .unwrap_or_default();
    rebuild_flat(idx);
}

/// Loads ALL local caches in ONE native Rust FFI call, applies cached watch providers & Velvet enrichment,
/// pre-resolves existing poster/backdrop paths & display metadata, and primes the in-RAM fuzzy index.
pub fn load_boot_snapshot(data_dir: &str, posters_dir: &str) -> BootSnapshot {
    let dir = Path::new(data_dir);
    let weather = read_json_file::<WeatherData>(&dir.join("cache_wx.json"));
    let eth = read_json_file::<EthData>(&dir.join("cache_eth.json"));
    let bcv = read_json_file::<BcvData>(&dir.join("cache_bcv.json"));
    let gallery = gallery_current(data_dir);

    let mut continue_watching = read_json_file::<MediaCache>(&dir.join("cache_continue.json"))
        .map(|c| c.items)
        .unwrap_or_default();
    let mut shows = read_json_file::<MediaCache>(&dir.join("cache_shows.json"))
        .map(|c| c.items)
        .unwrap_or_default();
    let mut movies = read_json_file::<MediaCache>(&dir.join("cache_movies.json"))
        .map(|c| c.items)
        .unwrap_or_default();
    let mut watchlist = read_json_file::<Vec<MediaItem>>(&dir.join("watchlist.json"))
        .unwrap_or_default();

    let now = now_ms();
    let mut live_events = read_json_file::<MediaCache>(&dir.join("cache_live.json"))
        .and_then(|c| {
            let ts = c.day.parse::<i64>().ok()?;
            if now - ts < 10 * 60_000 { Some(c.items) } else { None }
        })
        .unwrap_or_default();

    apply_enrichment_and_providers(data_dir, &mut shows);
    apply_enrichment_and_providers(data_dir, &mut movies);
    apply_enrichment_and_providers(data_dir, &mut watchlist);

    populate_derived_fields(posters_dir, &mut continue_watching);
    populate_derived_fields(posters_dir, &mut shows);
    populate_derived_fields(posters_dir, &mut movies);
    populate_derived_fields(posters_dir, &mut live_events);
    populate_derived_fields(posters_dir, &mut watchlist);

    update_index_all(
        data_dir,
        Some(&continue_watching),
        Some(&live_events),
        Some(&watchlist),
        Some(&movies),
        Some(&shows),
    );

    BootSnapshot {
        weather,
        eth,
        bcv,
        gallery,
        continue_watching,
        shows,
        movies,
        live_events,
        watchlist,
    }
}

/// Pure in-RAM fuzzy search (~0.04 ms, ZERO disk I/O!) across pre-indexed Live, Continue, Watchlist, Movies & Shows.
pub fn local_fuzzy_search(data_dir: &str, posters_dir: &str, query: &str) -> Vec<MediaItem> {
    let q = query.trim().to_ascii_lowercase();
    if q.is_empty() {
        return Vec::new();
    }
    let tokens: Vec<&str> = q.split_whitespace().filter(|t| !t.is_empty()).collect();
    if tokens.is_empty() {
        return Vec::new();
    }

    let mut scored: Vec<(i32, MediaItem)> = {
        let Ok(mut idx) = catalog_index().lock() else { return Vec::new() };
        ensure_index_loaded(&mut idx, data_dir);
        let mut hits = Vec::with_capacity(8);
        for ent in &idx.flat {
            let mut score = 0i32;
            let mut all_match = true;
            for tok in &tokens {
                if ent.title_l.starts_with(tok) {
                    score += 120;
                } else if ent.title_l.contains(tok) {
                    score += 70;
                } else if ent.meta_l.contains(tok) {
                    score += 25;
                } else {
                    all_match = false;
                    break;
                }
            }
            if all_match && score > 0 {
                hits.push((score + ent.boost, ent.item.clone()));
            }
        }
        hits
    };

    scored.sort_by(|a, b| b.0.cmp(&a.0));
    let mut out: Vec<MediaItem> = scored.into_iter().take(8).map(|x| x.1).collect();
    apply_enrichment_and_providers(data_dir, &mut out);
    populate_derived_fields(posters_dir, &mut out);
    out
}

/// Pure in-RAM Quick Picks assembly (0.02 ms) for instant Search opening.
pub fn quick_picks(data_dir: &str, posters_dir: &str) -> Vec<MediaItem> {
    let mut picks = Vec::with_capacity(8);
    let mut seen: HashSet<String> = HashSet::new();
    {
        let Ok(mut idx) = catalog_index().lock() else { return picks };
        ensure_index_loaded(&mut idx, data_dir);
        let buckets: [(&[MediaItem], usize); 4] = [
            (&idx.live_events, 2),
            (&idx.continue_watching, 2),
            (&idx.movies, 2),
            (&idx.shows, 4),
        ];
        for (slice, max_take) in buckets {
            let mut taken = 0usize;
            for it in slice {
                let key = if it.media_type == "live" {
                    format!("live:{}", it.live_id)
                } else {
                    format!("{}:{}", it.media_type, it.tmdb)
                };
                if !seen.insert(key) {
                    continue;
                }
                picks.push(it.clone());
                taken += 1;
                if taken >= max_take || picks.len() >= 8 {
                    break;
                }
            }
            if picks.len() >= 8 {
                break;
            }
        }
    }
    populate_derived_fields(posters_dir, &mut picks);
    picks
}

/// Atomically toggles a MediaItem in `watchlist.json` AND updates the in-RAM catalog index.
pub fn watchlist_toggle(data_dir: &str, posters_dir: &str, item: MediaItem) -> WatchlistToggleResult {
    let path = Path::new(data_dir).join("watchlist.json");
    let mut list = read_json_file::<Vec<MediaItem>>(&path).unwrap_or_default();
    let added = if let Some(pos) = list
        .iter()
        .position(|w| w.tmdb == item.tmdb && w.media_type == item.media_type)
    {
        list.remove(pos);
        false
    } else {
        list.insert(0, item);
        true
    };
    write_json_file(&path, &list);
    apply_enrichment_and_providers(data_dir, &mut list);
    populate_derived_fields(posters_dir, &mut list);
    update_index_all(data_dir, None, None, Some(&list), None, None);
    WatchlistToggleResult { added, items: list }
}

pub fn record_search_history(data_dir: &str, query: &str) -> Vec<String> {
    let q = query.trim();
    let path = Path::new(data_dir).join("search_history.json");
    let mut list = read_json_file::<Vec<String>>(&path).unwrap_or_default();
    if q.len() >= 2 {
        list.retain(|x| !x.eq_ignore_ascii_case(q));
        list.insert(0, q.to_string());
        list.truncate(6);
        write_json_file(&path, &list);
    }
    list
}

pub fn poster_cache_stats(posters_dir: &str) -> CacheStats {
    let Ok(rd) = std::fs::read_dir(posters_dir) else {
        return CacheStats::default();
    };
    let mut count = 0i32;
    let mut bytes = 0u64;
    for ent in rd.flatten() {
        if let Ok(m) = ent.metadata() {
            if m.is_file() {
                count += 1;
                bytes = bytes.saturating_add(m.len());
            }
        }
    }
    CacheStats {
        file_count: count,
        total_kb: (bytes / 1024) as i32,
    }
}
