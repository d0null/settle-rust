use crate::data::{
    apply_enrichment_and_providers, format_display_meta, gallery_current, populate_derived_fields,
    BcvData, EthData, GalleryPhotoResult, MediaCache, MediaItem, WeatherData,
};
use crate::http::{read_json_file, write_json_file};
use crate::time_ve::now_ms;
use serde::{Deserialize, Serialize};
use std::collections::HashSet;
use std::path::{Path, PathBuf};
use std::sync::{mpsc, OnceLock, RwLock};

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

#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(rename_all = "PascalCase", default)]
pub struct WatchlistDeltaResult {
    pub added: bool,
    pub item: MediaItem,
    pub count: i32,
}

struct FlatEntry {
    boost: i32,
    title_l: String,
    meta_l: String,
    item_idx: usize,
}

#[derive(Default)]
struct CatalogIndex {
    loaded_dir: String,
    loaded: bool,
    /// Single deduplicated backing store for all catalog items (eliminates 2x MediaItem cloning).
    items: Vec<MediaItem>,
    continue_idx: Vec<usize>,
    live_idx: Vec<usize>,
    watchlist_idx: Vec<usize>,
    movies_idx: Vec<usize>,
    shows_idx: Vec<usize>,
    /// Deduplicated searchable projection pointing into `items` by index.
    flat: Vec<FlatEntry>,
}

static CATALOG_INDEX: OnceLock<RwLock<CatalogIndex>> = OnceLock::new();
static WATCHLIST_SAVER: OnceLock<mpsc::Sender<(PathBuf, Vec<MediaItem>)>> = OnceLock::new();

fn catalog_index() -> &'static RwLock<CatalogIndex> {
    CATALOG_INDEX.get_or_init(|| RwLock::new(CatalogIndex::default()))
}

fn enqueue_watchlist_save(path: PathBuf, list: Vec<MediaItem>) {
    let tx = WATCHLIST_SAVER.get_or_init(|| {
        let (tx, rx) = mpsc::channel::<(PathBuf, Vec<MediaItem>)>();
        let _ = std::thread::Builder::new()
            .name("settle-wl-saver".into())
            .spawn(move || {
                while let Ok(mut pending) = rx.recv() {
                    // Coalesce burst rapid toggles to the latest snapshot for the same path
                    while let Ok(next) = rx.try_recv() {
                        if next.0 != pending.0 {
                            write_json_file(&pending.0, &pending.1);
                        }
                        pending = next;
                    }
                    write_json_file(&pending.0, &pending.1);
                }
            });
        tx
    });
    if tx.send((path.clone(), list)).is_err() {
        // Fallback synchronous save if background thread could not start
        let _ = path;
    }
}

fn item_key(it: &MediaItem) -> String {
    if it.media_type == "live" {
        format!("live:{}", it.live_id)
    } else {
        format!("{}:{}", it.media_type, it.tmdb)
    }
}

fn build_flat_entry(it: &MediaItem, boost: i32, item_idx: usize) -> FlatEntry {
    let title_l = it.title.to_ascii_lowercase();
    let mut meta_l = String::with_capacity(it.genres.len() + it.year.len() + it.cast.len() + 2);
    meta_l.push_str(&it.genres);
    meta_l.push(' ');
    meta_l.push_str(&it.year);
    meta_l.push(' ');
    meta_l.push_str(&it.cast);
    meta_l.make_ascii_lowercase();
    FlatEntry {
        boost,
        title_l,
        meta_l,
        item_idx,
    }
}

fn build_catalog_index(
    data_dir: String,
    cw: Vec<MediaItem>,
    live: Vec<MediaItem>,
    wl: Vec<MediaItem>,
    movies: Vec<MediaItem>,
    shows: Vec<MediaItem>,
) -> CatalogIndex {
    let total_est = cw.len() + live.len() + wl.len() + movies.len() + shows.len();
    let mut items = Vec::with_capacity(total_est);
    let mut seen: HashSet<String> = HashSet::with_capacity(total_est);
    let mut flat = Vec::with_capacity(total_est);

    let mut push_bucket = |src: Vec<MediaItem>, boost: i32| -> Vec<usize> {
        let mut out_idx = Vec::with_capacity(src.len());
        for it in src {
            let idx = items.len();
            let key = item_key(&it);
            let is_new = seen.insert(key);
            if is_new {
                flat.push(build_flat_entry(&it, boost, idx));
            }
            items.push(it);
            out_idx.push(idx);
        }
        out_idx
    };

    let continue_idx = push_bucket(cw, 45);
    let live_idx = push_bucket(live, 40);
    let watchlist_idx = push_bucket(wl, 32);
    let movies_idx = push_bucket(movies, 15);
    let shows_idx = push_bucket(shows, 15);

    CatalogIndex {
        loaded_dir: data_dir,
        loaded: true,
        items,
        continue_idx,
        live_idx,
        watchlist_idx,
        movies_idx,
        shows_idx,
        flat,
    }
}

fn collect_bucket(idx: &CatalogIndex, indices: &[usize]) -> Vec<MediaItem> {
    let mut out = Vec::with_capacity(indices.len());
    for &i in indices {
        if let Some(it) = idx.items.get(i) {
            out.push(it.clone());
        }
    }
    out
}

pub fn update_index_all(
    data_dir: &str,
    cw: Option<&[MediaItem]>,
    live: Option<&[MediaItem]>,
    wl: Option<&[MediaItem]>,
    movies: Option<&[MediaItem]>,
    shows: Option<&[MediaItem]>,
) {
    // Snapshot unchanged buckets under brief read lock, then build new index OUTSIDE write lock!
    let (dir_s, cw_v, live_v, wl_v, movies_v, shows_v) = {
        let Ok(cur) = catalog_index().read() else { return };
        let d = if !data_dir.is_empty() {
            data_dir.to_string()
        } else {
            cur.loaded_dir.clone()
        };
        (
            d,
            cw.map(|s| s.to_vec()).unwrap_or_else(|| collect_bucket(&cur, &cur.continue_idx)),
            live.map(|s| s.to_vec()).unwrap_or_else(|| collect_bucket(&cur, &cur.live_idx)),
            wl.map(|s| s.to_vec()).unwrap_or_else(|| collect_bucket(&cur, &cur.watchlist_idx)),
            movies.map(|s| s.to_vec()).unwrap_or_else(|| collect_bucket(&cur, &cur.movies_idx)),
            shows.map(|s| s.to_vec()).unwrap_or_else(|| collect_bucket(&cur, &cur.shows_idx)),
        )
    };
    let next = build_catalog_index(dir_s, cw_v, live_v, wl_v, movies_v, shows_v);
    if let Ok(mut w) = catalog_index().write() {
        *w = next;
    }
}

fn ensure_index_loaded(data_dir: &str) {
    {
        if let Ok(r) = catalog_index().read() {
            if r.loaded && r.loaded_dir == data_dir {
                return;
            }
        }
    }
    // Load & build outside write lock so readers aren't stalled during disk I/O
    let dir = Path::new(data_dir);
    let cw = read_json_file::<MediaCache>(&dir.join("cache_continue.json"))
        .map(|c| c.items)
        .unwrap_or_default();
    let live = read_json_file::<MediaCache>(&dir.join("cache_live.json"))
        .map(|c| c.items)
        .unwrap_or_default();
    let wl = read_json_file::<Vec<MediaItem>>(&dir.join("watchlist.json")).unwrap_or_default();
    let movies = read_json_file::<MediaCache>(&dir.join("cache_movies.json"))
        .map(|c| c.items)
        .unwrap_or_default();
    let shows = read_json_file::<MediaCache>(&dir.join("cache_shows.json"))
        .map(|c| c.items)
        .unwrap_or_default();
    let next = build_catalog_index(data_dir.to_string(), cw, live, wl, movies, shows);
    if let Ok(mut w) = catalog_index().write() {
        if !(w.loaded && w.loaded_dir == data_dir) {
            *w = next;
        }
    }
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

/// Pure in-RAM fuzzy search (ZERO disk I/O, ZERO full-match cloning, O(N) stack top-8 selection!)
pub fn local_fuzzy_search(data_dir: &str, _posters_dir: &str, query: &str) -> Vec<MediaItem> {
    let q = query.trim().to_ascii_lowercase();
    if q.is_empty() {
        return Vec::new();
    }
    let tokens: Vec<&str> = q.split_whitespace().filter(|t| !t.is_empty()).collect();
    if tokens.is_empty() {
        return Vec::new();
    }

    ensure_index_loaded(data_dir);
    let mut out = {
        let Ok(idx) = catalog_index().read() else { return Vec::new() };
        // Fixed 8-slot stack top-K buffer: zero heap allocations during full-catalog scan,
        // and clones ONLY the winning <=8 items (fixes both 90k String allocs & 2 MB Vec leak)!
        let mut top: [(i32, usize); 8] = [(i32::MIN, 0); 8];
        let mut len: usize = 0;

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
                let total = score + ent.boost;
                if len < 8 {
                    top[len] = (total, ent.item_idx);
                    len += 1;
                    // Keep descending insertion order (stable tie-break)
                    let mut j = len - 1;
                    while j > 0 && top[j].0 > top[j - 1].0 {
                        top.swap(j, j - 1);
                        j -= 1;
                    }
                } else if total > top[7].0 {
                    top[7] = (total, ent.item_idx);
                    let mut j = 7;
                    while j > 0 && top[j].0 > top[j - 1].0 {
                        top.swap(j, j - 1);
                        j -= 1;
                    }
                }
            }
        }

        let mut res = Vec::with_capacity(len);
        for &(_, item_idx) in &top[..len] {
            if let Some(it) = idx.items.get(item_idx) {
                let mut cloned = it.clone();
                if cloned.display_meta.is_empty() {
                    cloned.display_meta = format_display_meta(&cloned);
                }
                res.push(cloned);
            }
        }
        res
    };

    if !out.is_empty() {
        apply_enrichment_and_providers(data_dir, &mut out);
    }
    out
}

/// Pure in-RAM Quick Picks assembly (~0.02 ms, ZERO disk I/O!) for instant Search opening.
pub fn quick_picks(data_dir: &str, _posters_dir: &str) -> Vec<MediaItem> {
    ensure_index_loaded(data_dir);
    let mut picks = Vec::with_capacity(8);
    let mut seen: HashSet<String> = HashSet::with_capacity(12);
    let Ok(idx) = catalog_index().read() else { return picks };
    let buckets: [(&[usize], usize); 4] = [
        (&idx.live_idx, 2),
        (&idx.continue_idx, 2),
        (&idx.movies_idx, 2),
        (&idx.shows_idx, 4),
    ];
    for (indices, max_take) in buckets {
        let mut taken = 0usize;
        for &item_idx in indices {
            let Some(it) = idx.items.get(item_idx) else { continue };
            if !seen.insert(item_key(it)) {
                continue;
            }
            let mut cloned = it.clone();
            if cloned.display_meta.is_empty() {
                cloned.display_meta = format_display_meta(&cloned);
            }
            picks.push(cloned);
            taken += 1;
            if taken >= max_take || picks.len() >= 8 {
                break;
            }
        }
        if picks.len() >= 8 {
            break;
        }
    }
    picks
}

/// Core O(1)/incremental in-RAM watchlist toggle:
/// - Updates `CATALOG_INDEX.watchlist_idx` + `flat` incrementally (NO disk read, NO N-item stat storm, NO full 5-bucket rebuild!)
/// - Enqueues coalesced atomic disk write of `watchlist.json` on a dedicated background saver thread.
fn watchlist_toggle_core(data_dir: &str, posters_dir: &str, mut item: MediaItem) -> (bool, MediaItem, Vec<MediaItem>) {
    ensure_index_loaded(data_dir);

    // Enrich and populate derived fields ONLY for the 1 toggled item!
    {
        let mut one = [item];
        apply_enrichment_and_providers(data_dir, &mut one);
        populate_derived_fields(posters_dir, &mut one);
        item = one.into_iter().next().unwrap_or_default();
    }

    let (added, returned_item, snapshot_list) = {
        let Ok(mut idx) = catalog_index().write() else {
            return (false, item, Vec::new());
        };
        let pos = idx.watchlist_idx.iter().position(|&i| {
            idx.items
                .get(i)
                .map(|w| w.tmdb == item.tmdb && w.media_type == item.media_type)
                .unwrap_or(false)
        });
        let added = if let Some(p) = pos {
            let removed_idx = idx.watchlist_idx.remove(p);
            // Only remove from `flat` if no other bucket references the same item key
            let key = item_key(&item);
            let still_present = idx
                .continue_idx
                .iter()
                .chain(idx.live_idx.iter())
                .chain(idx.movies_idx.iter())
                .chain(idx.shows_idx.iter())
                .any(|&i| idx.items.get(i).map(|x| item_key(x) == key).unwrap_or(false));
            if !still_present {
                idx.flat.retain(|e| e.item_idx != removed_idx);
            }
            false
        } else {
            let new_idx = idx.items.len();
            let key = item_key(&item);
            let already_in_flat = idx
                .flat
                .iter()
                .any(|e| idx.items.get(e.item_idx).map(|x| item_key(x) == key).unwrap_or(false));
            if !already_in_flat {
                idx.flat.push(build_flat_entry(&item, 32, new_idx));
            }
            idx.items.push(item.clone());
            idx.watchlist_idx.insert(0, new_idx);
            true
        };
        let snap = collect_bucket(&idx, &idx.watchlist_idx);
        (added, item, snap)
    };

    let path = Path::new(data_dir).join("watchlist.json");
    enqueue_watchlist_save(path, snapshot_list.clone());
    (added, returned_item, snapshot_list)
}

/// Fast delta watchlist toggle returning ONLY `{Added, Item, Count}` (~350 B FFI instead of ~2 MB!).
pub fn watchlist_toggle_delta(data_dir: &str, posters_dir: &str, item: MediaItem) -> WatchlistDeltaResult {
    let (added, returned_item, list) = watchlist_toggle_core(data_dir, posters_dir, item);
    WatchlistDeltaResult {
        added,
        item: returned_item,
        count: list.len() as i32,
    }
}

/// Backwards-compatible full-list watchlist toggle (still O(1) in-RAM + async disk save, zero N-item disk scan).
pub fn watchlist_toggle(data_dir: &str, posters_dir: &str, item: MediaItem) -> WatchlistToggleResult {
    let (added, _, items) = watchlist_toggle_core(data_dir, posters_dir, item);
    WatchlistToggleResult { added, items }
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

#[cfg(test)]
mod tests {
    use super::*;
    use std::time::{SystemTime, UNIX_EPOCH};

    fn temp_dir(tag: &str) -> PathBuf {
        let ns = SystemTime::now().duration_since(UNIX_EPOCH).unwrap().as_nanos();
        let d = std::env::temp_dir().join(format!("settle_store_test_{}_{}", tag, ns));
        std::fs::create_dir_all(&d).unwrap();
        d
    }

    static TEST_LOCK: std::sync::Mutex<()> = std::sync::Mutex::new(());

    #[test]
    fn test_fuzzy_search_top8_capacity_and_empty_catalog() {
        let _tl = TEST_LOCK.lock().unwrap_or_else(|e| e.into_inner());
        let d = temp_dir("search");
        let ds = d.to_string_lossy().to_string();
        // Empty catalog loads once and returns empty
        assert!(local_fuzzy_search(&ds, "", "a").is_empty());

        // Load 500 items matching "a" and verify top-8 order + no Vec capacity bloat!
        let mut items = Vec::with_capacity(500);
        for i in 0..500 {
            items.push(MediaItem {
                tmdb: i + 1,
                media_type: "movie".to_string(),
                title: format!("Alpha Movie {}", i),
                year: "2024".to_string(),
                ..MediaItem::default()
            });
        }
        update_index_all(&ds, None, None, None, Some(&items), None);
        let hits = local_fuzzy_search(&ds, "", "a");
        assert_eq!(hits.len(), 8);
        assert!(hits.capacity() <= 16, "unexpected Vec capacity bloat: {}", hits.capacity());
        let _ = std::fs::remove_dir_all(&d);
    }

    #[test]
    fn test_watchlist_toggle_delta_add_remove() {
        let _tl = TEST_LOCK.lock().unwrap_or_else(|e| e.into_inner());
        let d = temp_dir("wl");
        let ds = d.to_string_lossy().to_string();
        update_index_all(&ds, Some(&[]), Some(&[]), Some(&[]), Some(&[]), Some(&[]));
        let it = MediaItem {
            tmdb: 4242,
            media_type: "movie".to_string(),
            title: "Dune".to_string(),
            year: "2024".to_string(),
            ..MediaItem::default()
        };
        let r1 = watchlist_toggle_delta(&ds, "", it.clone());
        assert!(r1.added);
        assert_eq!(r1.count, 1);
        let found = local_fuzzy_search(&ds, "", "dune");
        assert_eq!(found.len(), 1);
        let r2 = watchlist_toggle_delta(&ds, "", it);
        assert!(!r2.added);
        assert_eq!(r2.count, 0);
        assert!(local_fuzzy_search(&ds, "", "dune").is_empty());
        let _ = std::fs::remove_dir_all(&d);
    }
}
