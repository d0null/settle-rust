using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SettleRust
{
    internal sealed class ForecastDay
    {
        public string Day { get; set; } = "";
        public int Hi { get; set; }
        public int Lo { get; set; }
        public int Rain { get; set; }
        public string Icon { get; set; } = "cloud";
    }

    internal sealed class WeatherData
    {
        public long At { get; set; }
        public int Temp { get; set; }
        public string Label { get; set; } = "";
        public string Place { get; set; } = "";
        public bool IsDay { get; set; }
        public List<ForecastDay> Days { get; set; } = new();
    }

    internal sealed class EthData
    {
        public long At { get; set; }
        public double Price { get; set; }
        public double Change { get; set; }
    }

    internal sealed class BcvData
    {
        public long At { get; set; }
        public double Rate { get; set; }
    }

    internal sealed class WallMeta
    {
        public string Day { get; set; } = "";
        public string Caption { get; set; } = "";
        public string Credit { get; set; } = "";
        public int TopicIdx { get; set; }
        public byte AccentR { get; set; }
        public byte AccentG { get; set; }
        public byte AccentB { get; set; }
        public bool HasAccent { get; set; }
        public byte AvgLuma { get; set; }
        public int GalleryIndex { get; set; }
        public int GalleryTotal { get; set; }
    }

    internal sealed class WallGalleryItem
    {
        public string File { get; set; } = "";
        public string Caption { get; set; } = "";
        public string Credit { get; set; } = "";
        public byte AccentR { get; set; }
        public byte AccentG { get; set; }
        public byte AccentB { get; set; }
        public bool HasAccent { get; set; }
        public byte AvgLuma { get; set; }
    }

    internal sealed class WallGallery
    {
        public string Day { get; set; } = "";
        public int Index { get; set; }
        public int TopicIdx { get; set; }
        public List<WallGalleryItem> Items { get; set; } = new();
    }

    internal sealed class MediaItem
    {
        public int Tmdb { get; set; }
        public string Type { get; set; } = "movie"; // "movie" | "tv" | "live"
        public string VelvetId { get; set; } = "";
        public string LiveId { get; set; } = "";
        public string PosterUrl { get; set; } = "";
        public string Title { get; set; } = "";
        public string Year { get; set; } = "";
        public double Rating { get; set; }
        public string Overview { get; set; } = "";
        public string PosterPath { get; set; } = "";
        public string BackdropPath { get; set; } = "";
        public string BackdropUrl { get; set; } = "";
        public string Genres { get; set; } = "";
        public string Certification { get; set; } = "";
        public int RuntimeMins { get; set; }
        public string Tagline { get; set; } = "";
        public string Cast { get; set; } = "";
        public string DisplayMeta { get; set; } = "";
        public string CachedPoster { get; set; } = "";
        public string CachedBackdrop { get; set; } = "";
        public byte AccentR { get; set; }
        public byte AccentG { get; set; }
        public byte AccentB { get; set; }
        public bool HasAccent { get; set; }
        public string ProviderBadge { get; set; } = "";
        public bool IsStreaming { get; set; }
        public bool IsRent { get; set; }
        public string StreamOn { get; set; } = "";
        public string RentOn { get; set; } = "";
        public bool ProvidersLoaded { get; set; }
        public int ProgressPct { get; set; }
    }

    internal sealed class MediaCache
    {
        public string Day { get; set; } = "";
        public List<MediaItem> Items { get; set; } = new();
    }

    internal sealed class ProviderCacheEntry
    {
        public long At { get; set; }
        public string Badge { get; set; } = "";
        public bool IsStreaming { get; set; }
        public bool IsRent { get; set; }
        public string StreamOn { get; set; } = "";
        public string RentOn { get; set; } = "";
    }

    /// Thin async facade over native Rust data/network/cache/search/gallery engine (`src/data.rs`).
    /// Zero HttpClient, zero Regex, zero JsonDocument DOM allocations in .NET!
    internal sealed class DataServices
    {
        private static readonly string[] PosterExts = { ".jpg", ".webp", ".png", ".gif" };
        private readonly AppConfig _cfg;
        private readonly SemaphoreSlim _imgSem = new(4);
        private readonly SemaphoreSlim _provSem = new(4);
        private readonly SemaphoreSlim _provPrioSem = new(2);
        private readonly SemaphoreSlim _searchSem = new(1);
        private readonly ConcurrentDictionary<string, Task<string>> _inFlightImgs = new();
        private readonly ConcurrentDictionary<string, Task<bool>> _inFlightProvs = new();

        public DataServices(AppConfig cfg) => _cfg = cfg;

        private string VelvetBase()
        {
            if (string.IsNullOrWhiteSpace(_cfg.PcUrl)) return "";
            if (!Uri.TryCreate(_cfg.PcUrl, UriKind.Absolute, out var u) || string.IsNullOrEmpty(u.Host)) return "";
            return $"http://{u.Host}:7421";
        }

        /* --- Frame 0 Unified Rust Snapshot & Parallel 7-Thread Boot Sync --- */
        public BootSnapshot LoadBootSnapshot() => NativeRust.LoadBootSnapshot(Store.DataDir, Store.PostersDir);

        public Task<SyncAllResult> SyncAllBootAsync() =>
            Task.Run(() => NativeRust.SyncAllBoot(
                Store.DataDir, Store.PostersDir, _cfg.PcUrl, VelvetBase(),
                _cfg.Keys.Tmdb, _cfg.Keys.Unsplash, _cfg.Wallpaper.Queries,
                _cfg.Weather.Latitude, _cfg.Weather.Longitude, _cfg.Weather.Label, _cfg.Weather.Timezone,
                _cfg.Wallpaper.Width, _cfg.Wallpaper.Height));

        public List<MediaItem> LocalFuzzySearch(string query) => NativeRust.LocalFuzzySearch(Store.DataDir, Store.PostersDir, query);

        public List<MediaItem> QuickPicks() => NativeRust.QuickPicks(Store.DataDir, Store.PostersDir);

        public WatchlistToggleResult ToggleWatchlist(MediaItem item) => NativeRust.WatchlistToggle(Store.DataDir, Store.PostersDir, item);

        public WatchlistDeltaResult ToggleWatchlistDelta(MediaItem item) => NativeRust.WatchlistToggleDelta(Store.DataDir, Store.PostersDir, item);

        public List<string> RecordSearchHistory(string query) => NativeRust.RecordSearchHistory(Store.DataDir, query);

        public Task<ItemDetails> FetchItemDetailsAsync(MediaItem item)
        {
            if (item == null || item.Type == "live" || item.Tmdb <= 0) return Task.FromResult<ItemDetails>(null);
            return Task.Run(() =>
            {
                var d = NativeRust.FetchItemDetails(_cfg.Keys.Tmdb, item.Type, item.Tmdb);
                if (d != null)
                {
                    if (!string.IsNullOrEmpty(d.Tagline)) item.Tagline = d.Tagline;
                    if (!string.IsNullOrEmpty(d.Cast)) item.Cast = d.Cast;
                    if (string.IsNullOrEmpty(item.Genres) && !string.IsNullOrEmpty(d.Genres)) item.Genres = d.Genres;
                    if (string.IsNullOrEmpty(item.Certification) && !string.IsNullOrEmpty(d.Certification)) item.Certification = d.Certification;
                    if (item.RuntimeMins <= 0 && d.RuntimeMins > 0) item.RuntimeMins = d.RuntimeMins;
                }
                return d;
            });
        }

        public Task<List<PrefetchHit>> PrefetchPostersBatchAsync(List<MediaItem> items, int startIdx, int endIdx)
        {
            var reqs = new List<PrefetchReq>();
            int hi = Math.Min(endIdx, items.Count - 1);
            for (int i = Math.Max(0, startIdx); i <= hi; i++)
            {
                var it = items[i];
                if (IsValidLocalFile(it.CachedPoster)) continue;
                it.CachedPoster = "";
                var (url, basePath) = ResolvePosterBase(it, false);
                if (!string.IsNullOrEmpty(url) && !string.IsNullOrEmpty(basePath))
                    reqs.Add(new PrefetchReq { Index = i, Url = url, BasePath = basePath, TargetW = 180, TargetH = 270 });
            }
            if (reqs.Count == 0) return Task.FromResult(new List<PrefetchHit>());
            return Task.Run(() => NativeRust.PrefetchBatch(reqs, Store.PostersDir));
        }

        public CacheStats GetPosterCacheStats() => NativeRust.PosterCacheStats(Store.PostersDir);

        /* --- Frame 0 Instant Local Cache Reads --- */
        public WeatherData LoadCachedWeather() => Store.ReadJson("cache_wx.json", SettleJsonContext.Default.WeatherData);
        public EthData LoadCachedEth() => Store.ReadJson("cache_eth.json", SettleJsonContext.Default.EthData);
        public BcvData LoadCachedBcv() => Store.ReadJson("cache_bcv.json", SettleJsonContext.Default.BcvData);
        public List<MediaItem> LoadCachedContinueWatching() => Store.ReadJson("cache_continue.json", SettleJsonContext.Default.MediaCache)?.Items ?? new();
        public List<MediaItem> LoadCachedShows() => Store.ReadJson("cache_shows.json", SettleJsonContext.Default.MediaCache)?.Items ?? new();
        public List<MediaItem> LoadCachedMovies() => Store.ReadJson("cache_movies.json", SettleJsonContext.Default.MediaCache)?.Items ?? new();
        public List<MediaItem> LoadWatchlist() => Store.ReadJson("watchlist.json", SettleJsonContext.Default.ListMediaItem) ?? new();
        public void SaveWatchlist(List<MediaItem> list) => Store.WriteJson("watchlist.json", list, SettleJsonContext.Default.ListMediaItem);

        public List<MediaItem> LoadCachedLiveEvents()
        {
            var c = Store.ReadJson("cache_live.json", SettleJsonContext.Default.MediaCache);
            if (c != null && long.TryParse(c.Day, out var ts) && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - ts < 10 * 60_000L)
                return c.Items ?? new();
            return new();
        }

        public void ApplyCachedProviders(List<MediaItem> items) => ApplyVelvetEnrichment(items);

        public void ApplyVelvetEnrichment(List<MediaItem> items)
        {
            if (items == null || items.Count == 0) return;
            var enriched = NativeRust.ApplyEnrichment(Store.DataDir, items);
            if (enriched == null || enriched.Count != items.Count) return;
            for (int i = 0; i < items.Count; i++)
            {
                var src = enriched[i];
                var dst = items[i];
                if (string.IsNullOrEmpty(dst.Certification)) dst.Certification = src.Certification;
                if (dst.RuntimeMins <= 0) dst.RuntimeMins = src.RuntimeMins;
                if (string.IsNullOrEmpty(dst.Genres)) dst.Genres = src.Genres;
                if (!string.IsNullOrEmpty(src.DisplayMeta)) dst.DisplayMeta = src.DisplayMeta;
                if (!string.IsNullOrEmpty(src.CachedPoster)) dst.CachedPoster = src.CachedPoster;
                if (!string.IsNullOrEmpty(src.CachedBackdrop)) dst.CachedBackdrop = src.CachedBackdrop;
                if (!dst.HasAccent && src.HasAccent) { dst.AccentR = src.AccentR; dst.AccentG = src.AccentG; dst.AccentB = src.AccentB; dst.HasAccent = true; }
                if (!dst.ProvidersLoaded && src.ProvidersLoaded)
                {
                    dst.ProviderBadge = src.ProviderBadge;
                    dst.IsStreaming = src.IsStreaming;
                    dst.IsRent = src.IsRent;
                    dst.StreamOn = src.StreamOn;
                    dst.RentOn = src.RentOn;
                    dst.ProvidersLoaded = true;
                }
            }
        }

        public void FlushProviderCache(bool force = false) => NativeRust.FlushProviders(Store.DataDir, force);

        /* --- Rust Network & Data Engine Calls --- */
        public Task<WeatherData> RefreshWeatherAsync(bool force = false) =>
            Task.Run(() => NativeRust.FetchWeather(Store.DataDir, _cfg.Weather.Latitude, _cfg.Weather.Longitude, _cfg.Weather.Label, _cfg.Weather.Timezone, force));

        public Task<EthData> RefreshEthAsync(bool force = false) =>
            Task.Run(() => NativeRust.FetchEth(Store.DataDir, force));

        public Task<BcvData> RefreshBcvAsync(bool force = false) =>
            Task.Run(() => NativeRust.FetchBcv(Store.DataDir, force));

        public Task<(bool PcOnline, bool VelvetOnline)> CheckPcAndVelvetAsync() =>
            Task.Run(() => NativeRust.ProbeLan(_cfg.PcUrl, VelvetBase()));

        public Task<(bool Ok, List<MediaItem> Items)> RefreshContinueWatchingAsync() =>
            Task.Run(() =>
            {
                var r = NativeRust.FetchVelvetHome(Store.DataDir, VelvetBase());
                return (r.Ok, r.Items ?? new List<MediaItem>());
            });

        public Task<List<MediaItem>> RefreshLiveEventsAsync() =>
            Task.Run(() => NativeRust.FetchLiveSports(Store.DataDir, VelvetBase()));

        public Task<List<MediaItem>> RefreshTrendingAsync(string kind, bool force = false) =>
            Task.Run(() => NativeRust.FetchTmdbTrending(Store.DataDir, _cfg.Keys.Tmdb, kind, force));

        public Task<MediaItem> RollSurpriseAsync() =>
            Task.Run(() => NativeRust.RollSurprise(Store.DataDir, _cfg.Keys.Tmdb));

        public async Task<List<MediaItem>> SearchAllAsync(string query, List<MediaItem> livePool, CancellationToken ct)
        {
            if (ct.IsCancellationRequested) return new List<MediaItem>();
            await _searchSem.WaitAsync(ct);
            try
            {
                if (ct.IsCancellationRequested) return new List<MediaItem>();
                return await Task.Run(() => ct.IsCancellationRequested ? new List<MediaItem>() : NativeRust.SearchAll(Store.DataDir, VelvetBase(), _cfg.Keys.Tmdb, query), ct);
            }
            finally { _searchSem.Release(); }
        }

        public async Task<bool> EnsureWatchProvidersAsync(MediaItem item, CancellationToken ct = default, bool priority = false)
        {
            if (item == null || item.Tmdb <= 0 || item.Type == "live" || ct.IsCancellationRequested) return false;
            if (item.ProvidersLoaded && !string.IsNullOrEmpty(item.ProviderBadge)) return true;
            if (priority)
                return await FetchProvCoreAsync(item, ct, _provPrioSem);
            var key = $"{item.Type}:{item.Tmdb}";
            var task = _inFlightProvs.GetOrAdd(key, _ => FetchProvCoreAsync(item, ct, _provSem));
            try { return await task; }
            catch (OperationCanceledException) { return false; }
            finally { _inFlightProvs.TryRemove(new KeyValuePair<string, Task<bool>>(key, task)); }
        }

        private async Task<bool> FetchProvCoreAsync(MediaItem item, CancellationToken ct, SemaphoreSlim sem)
        {
            try
            {
                await sem.WaitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            try
            {
                if (ct.IsCancellationRequested) return false;
                if (item.ProvidersLoaded && !string.IsNullOrEmpty(item.ProviderBadge)) return true;
                var e = await Task.Run(() => ct.IsCancellationRequested ? null : NativeRust.FetchWatchProviders(Store.DataDir, _cfg.Keys.Tmdb, _cfg.Region, item.Type, item.Tmdb));
                if (e == null || string.IsNullOrEmpty(e.Badge)) return false;
                item.ProviderBadge = e.Badge;
                item.IsStreaming = e.IsStreaming;
                item.IsRent = e.IsRent;
                item.StreamOn = e.StreamOn;
                item.RentOn = e.RentOn;
                item.ProvidersLoaded = true;
                return true;
            }
            finally { sem.Release(); }
        }

        /* --- Living Art Gallery (Rust) --- */
        public (string Path, WallMeta Meta) GetCurrentGalleryPhoto()
        {
            var r = NativeRust.GalleryCurrent(Store.DataDir);
            return (string.IsNullOrEmpty(r.Path) ? null : r.Path, r.Meta);
        }

        public (string Path, WallMeta Meta, bool NeedsFetch) StepGalleryPhoto(int delta)
        {
            var r = NativeRust.GalleryStep(Store.DataDir, delta);
            return (string.IsNullOrEmpty(r.Path) ? null : r.Path, r.Meta, r.NeedsFetch);
        }

        public Task<(string Path, WallMeta Meta)> RefreshWallpaperAsync(bool force = false) =>
            Task.Run(() =>
            {
                var r = NativeRust.GalleryFetch(Store.DataDir, _cfg.Keys.Unsplash, _cfg.Wallpaper.Queries, _cfg.Wallpaper.Width, _cfg.Wallpaper.Height, force);
                return (string.IsNullOrEmpty(r.Path) ? null : r.Path, r.Meta);
            });

        /* --- Posters, Backdrops & In-Memory Rust Palette --- */
        internal static bool IsValidLocalFile(string p)
        {
            if (string.IsNullOrEmpty(p)) return false;
            try
            {
                var fi = new FileInfo(p);
                return fi.Exists && fi.Length >= 128;
            }
            catch { return false; }
        }

        private static string FindCached(string basePath)
        {
            if (string.IsNullOrEmpty(basePath)) return null;
            foreach (var ext in PosterExts)
            {
                var p = basePath + ext;
                if (IsValidLocalFile(p)) return p;
            }
            return null;
        }

        public void InvalidateCachedImage(MediaItem item, string badPath, bool isBackdrop)
        {
            if (!string.IsNullOrEmpty(badPath))
            {
                try
                {
                    if (badPath.StartsWith(Store.PostersDir, StringComparison.Ordinal) && File.Exists(badPath))
                        File.Delete(badPath);
                }
                catch { }
                NativeRust.InvalidatePosterIndex(badPath);
            }
            if (item != null)
            {
                if (isBackdrop) item.CachedBackdrop = "";
                else item.CachedPoster = "";
            }
        }

        private static (string Url, string BasePath) ResolvePosterBase(MediaItem item, bool large)
        {
            if (item == null) return (null, null);
            if (!string.IsNullOrEmpty(item.PosterUrl))
            {
                var key = !string.IsNullOrEmpty(item.LiveId) ? item.LiveId : (!string.IsNullOrEmpty(item.VelvetId) ? item.VelvetId : item.PosterUrl);
                return (item.PosterUrl, Path.Combine(Store.PostersDir, $"art_{NativeRust.Fnv1a64(key):x16}"));
            }
            if (!string.IsNullOrEmpty(item.PosterPath))
            {
                var size = large ? "w342" : "w185";
                return ($"https://image.tmdb.org/t/p/{size}{item.PosterPath}", Path.Combine(Store.PostersDir, $"{item.Type}_{item.Tmdb}_{size}"));
            }
            return (null, null);
        }

        private static (string Url, string BasePath) ResolveBackdropBase(MediaItem item)
        {
            if (item == null) return (null, null);
            var bgUrl = !string.IsNullOrEmpty(item.BackdropUrl)
                ? item.BackdropUrl
                : (item.Type == "live" ? item.PosterUrl : null);
            if (!string.IsNullOrEmpty(bgUrl))
            {
                if (!string.IsNullOrEmpty(item.LiveId) && bgUrl == item.PosterUrl)
                    return (bgUrl, Path.Combine(Store.PostersDir, $"art_{NativeRust.Fnv1a64(item.LiveId):x16}"));
                var key = !string.IsNullOrEmpty(item.VelvetId) ? item.VelvetId : bgUrl;
                return (bgUrl, Path.Combine(Store.PostersDir, $"bg_{NativeRust.Fnv1a64(key):x16}"));
            }
            if (!string.IsNullOrEmpty(item.BackdropPath))
                return ($"https://image.tmdb.org/t/p/w780{item.BackdropPath}", Path.Combine(Store.PostersDir, $"bg_{item.Type}_{item.Tmdb}"));
            return (null, null);
        }

        public string GetExistingPosterPath(MediaItem item, bool preferLarge = true)
        {
            if (item == null) return null;
            if (!preferLarge)
            {
                if (IsValidLocalFile(item.CachedPoster)) return item.CachedPoster;
                item.CachedPoster = "";
            }
            if (preferLarge)
            {
                var lp = FindCached(ResolvePosterBase(item, true).BasePath);
                if (lp != null) return lp;
            }
            if (IsValidLocalFile(item.CachedPoster)) return item.CachedPoster;
            item.CachedPoster = "";
            var sp = FindCached(ResolvePosterBase(item, false).BasePath);
            if (sp != null) item.CachedPoster = sp;
            return sp;
        }

        public string GetExistingBackdropPath(MediaItem item)
        {
            if (item == null) return null;
            if (IsValidLocalFile(item.CachedBackdrop)) return item.CachedBackdrop;
            item.CachedBackdrop = "";
            var bp = FindCached(ResolveBackdropBase(item).BasePath);
            if (bp != null) item.CachedBackdrop = bp;
            return bp;
        }

        public Task<string> EnsurePosterAsync(MediaItem item, bool large = false)
        {
            var (url, basePath) = ResolvePosterBase(item, large);
            return EnsureImageAsync(url, basePath, item, large ? 340 : 180, large ? 510 : 270, isBackdrop: false, extractAccent: false);
        }

        public Task<string> EnsureBackdropAsync(MediaItem item)
        {
            var (url, basePath) = ResolveBackdropBase(item);
            return EnsureImageAsync(url, basePath, item, 960, 540, isBackdrop: true, extractAccent: item != null && !item.HasAccent);
        }

        private async Task<string> EnsureImageAsync(string url, string basePath, MediaItem item, int targetW, int targetH, bool isBackdrop, bool extractAccent)
        {
            if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(basePath)) return null;
            var existing = FindCached(basePath);
            if (existing != null)
            {
                if (item != null) { if (isBackdrop) item.CachedBackdrop = existing; else if (targetW <= 200) item.CachedPoster = existing; }
                return existing;
            }

            var task = _inFlightImgs.GetOrAdd(basePath, _ => DownloadImageCoreAsync(url, basePath, item, targetW, targetH, isBackdrop, extractAccent));
            try { return await task; }
            finally { _inFlightImgs.TryRemove(new KeyValuePair<string, Task<string>>(basePath, task)); }
        }

        private async Task<string> DownloadImageCoreAsync(string url, string basePath, MediaItem item, int targetW, int targetH, bool isBackdrop, bool extractAccent)
        {
            await _imgSem.WaitAsync();
            try
            {
                var res = await Task.Run(() => NativeRust.EnsureImage(url, basePath, Store.PostersDir, targetW, targetH, extractAccent));
                if (res == null || string.IsNullOrEmpty(res.Path)) return null;
                if (item != null)
                {
                    if (isBackdrop) item.CachedBackdrop = res.Path;
                    else if (targetW <= 200) item.CachedPoster = res.Path;
                    if (!item.HasAccent && res.HasAccent)
                    {
                        item.AccentR = res.R; item.AccentG = res.G; item.AccentB = res.B; item.HasAccent = true;
                    }
                }
                return res.Path;
            }
            finally { _imgSem.Release(); }
        }

        public bool EnsureItemAccent(MediaItem item)
        {
            if (item == null) return false;
            if (item.HasAccent) return true;
            var path = GetExistingPosterPath(item, false) ?? GetExistingBackdropPath(item);
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)) return false;
            if (NativeRust.TryExtractJpegPalette(path, out var acc, out _))
            {
                item.AccentR = acc.R; item.AccentG = acc.G; item.AccentB = acc.B; item.HasAccent = true;
                return true;
            }
            return false;
        }
    }
}
