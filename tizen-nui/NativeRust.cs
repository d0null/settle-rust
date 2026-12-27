using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace SettleRust
{
    internal static unsafe partial class NativeRust
    {
        /* --- Lifecycle & Memory --- */
        [LibraryImport("libsettle.so")] [SuppressGCTransition] private static partial int settle_init();
        [LibraryImport("libsettle.so")] private static partial void settle_free_string(byte* ptr);
        [LibraryImport("libsettle.so")] [SuppressGCTransition] private static partial long settle_uptime_ms();

        /* --- Telemetry, Hashing, Cache --- */
        [LibraryImport("libsettle.so")] private static partial int settle_rss_mb_x10();
        [LibraryImport("libsettle.so")] private static partial int settle_free_mem_mb();
        [LibraryImport("libsettle.so")] private static partial int settle_mem_stats(int* rssX10Out, int* availMbOut);
        [LibraryImport("libsettle.so")] private static partial int settle_sys_stats(int* rssX10Out, int* availMbOut, int* socTempX10Out, int* uptimeMinsOut);
        [LibraryImport("libsettle.so")] [SuppressGCTransition] private static partial ulong settle_fnv1a64(byte* ptr, int len);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial int settle_prune_cache(string dir, int maxFiles, int keepFiles, long maxBytes);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial void settle_poster_index_invalidate(string path);

        /* --- Image Magic & Palette --- */
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial int settle_detect_image_type(string path);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial int settle_extract_jpeg_palette(string path, byte* accentOut, byte* ambientOut);

        /* --- Time & Greeting --- */
        [LibraryImport("libsettle.so")] [SuppressGCTransition] private static partial int settle_ve_time_12h(long unixSecs, byte* outBuf, int outCap);
        [LibraryImport("libsettle.so")] private static partial int settle_ve_clock(byte* clkBuf, int clkCap, byte* dateBuf, int dateCap, byte* shortBuf, int shortCap);
        [LibraryImport("libsettle.so")] [SuppressGCTransition] private static partial int settle_iso_day_es(byte* isoUtf8, byte* outBuf, int outCap);
        [LibraryImport("libsettle.so")] private static partial int settle_ve_greeting(byte* outBuf, int outCap);

        /* --- Zero-Regex App Filter --- */
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial int settle_should_keep_app(string id, string label, int isNoDisplay);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial int settle_is_store_id(string id);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial int settle_is_preloaded_app(string id);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial int settle_clean_app_label(string raw, byte* outBuf, int outCap);

        /* --- Data, Velvet, TMDB, Search, Gallery & Images --- */
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_fetch_weather(string dataDir, double lat, double lon, string place, string tz, int force);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_fetch_eth(string dataDir, int force);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_fetch_bcv(string dataDir, int force);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial int settle_probe_lan(string pcUrl, string velvetBase);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_fetch_velvet_home(string dataDir, string velvetBase);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_fetch_live_sports(string dataDir, string velvetBase);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_fetch_tmdb_trending(string dataDir, string tmdbKey, string kind, int force);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_roll_surprise(string dataDir, string tmdbKey);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_fetch_watch_providers(string dataDir, string tmdbKey, string region, string mediaType, int tmdbId);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial void settle_flush_providers(string dataDir, int force);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_apply_enrichment(string dataDir, string itemsJson);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_search_all(string dataDir, string velvetBase, string tmdbKey, string query);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_ensure_image(string url, string basePath, string postersDir, int targetW, int targetH, int extractAccent);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_gallery_current(string dataDir);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_gallery_step(string dataDir, int delta);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_gallery_fetch(string dataDir, string unsplashKey, string queriesJson, int w, int h, int force);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial int settle_velvet_deeplink(string velvetBase, string mediaId, string title, string mediaType, int tmdb);

        /* --- Boot Snapshot, Sync All, Details, In-RAM Fuzzy Search, Watchlist & Batch Prefetch --- */
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_load_boot_snapshot(string dataDir, string postersDir);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_sync_all_boot(string dataDir, string postersDir, string pcUrl, string velvetBase, string tmdbKey, string unsplashKey, string queriesJson, double lat, double lon, string place, string tz, int wallW, int wallH);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_fetch_item_details(string tmdbKey, string mediaType, int tmdbId);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_local_fuzzy_search(string dataDir, string postersDir, string query);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_quick_picks(string dataDir, string postersDir);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_watchlist_toggle(string dataDir, string postersDir, string itemJson);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_watchlist_toggle_delta(string dataDir, string postersDir, string itemJson);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_record_search_history(string dataDir, string query);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_prefetch_batch(string reqsJson, string postersDir);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_poster_cache_stats(string postersDir);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial int settle_optimize_poster_cache(string postersDir);

        /* --- Vetro Hardware Controller --- */
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial void settle_vetro_init(string hintHost, int port);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_vetro_exec(string cmd);
        [LibraryImport("libsettle.so")] private static partial byte* settle_vetro_read_state();
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_vetro_set_home(string targetAppId);
        [LibraryImport("libsettle.so")] private static partial byte* settle_vetro_set_backlight(int val);
        [LibraryImport("libsettle.so")] private static partial byte* settle_vetro_set_picture_mode(int code);
        [LibraryImport("libsettle.so")] private static partial byte* settle_vetro_set_sound_mode(int code);
        [LibraryImport("libsettle.so")] private static partial byte* settle_vetro_apply_scene(int bl, int picMode, int sndMode);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_vetro_switch_input(int inpType, string label);
        [LibraryImport("libsettle.so")] private static partial byte* settle_vetro_sleep(int mins);
        [LibraryImport("libsettle.so")] private static partial byte* settle_vetro_launch_youtube();
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_vetro_launch_app(string appId);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_vetro_kill_app(string appId);
        [LibraryImport("libsettle.so", StringMarshalling = StringMarshalling.Utf8)] private static partial byte* settle_vetro_uninstall_app(string pkgId, string appId);
        [LibraryImport("libsettle.so")] private static partial byte* settle_vetro_running_apps();

        public static bool Ready { get; private set; }

        public static void Init()
        {
            try { Ready = settle_init() == 1; } catch { Ready = false; }
        }

        private static string TakeString(byte* ptr)
        {
            if (ptr == null) return null;
            try { return Marshal.PtrToStringUTF8((IntPtr)ptr); }
            finally { settle_free_string(ptr); }
        }

        private static T TakeJson<T>(byte* ptr, JsonTypeInfo<T> typeInfo) where T : class
        {
            if (ptr == null) return null;
            try
            {
                var utf8 = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(ptr);
                if (utf8.IsEmpty) return null;
                return JsonSerializer.Deserialize(utf8, typeInfo);
            }
            catch { return null; }
            finally { settle_free_string(ptr); }
        }

        public static void InvalidatePosterIndex(string path)
        {
            if (!Ready || string.IsNullOrEmpty(path)) return;
            try { settle_poster_index_invalidate(path); } catch { }
        }

        /* --- Telemetry & Time --- */
        public static long UptimeMs() => Ready ? TryOr(() => settle_uptime_ms(), 0L) : 0L;
        public static float RssMb() => Ready ? TryOr(() => settle_rss_mb_x10() / 10.0f, 0f) : 0f;
        public static int FreeMemMb() => Ready ? TryOr(() => settle_free_mem_mb(), -1) : -1;

        public static (float RssMb, int FreeMemMb) MemStats()
        {
            if (!Ready) return (0f, -1);
            try { int r = 0, a = -1; settle_mem_stats(&r, &a); return (r / 10.0f, a); }
            catch { return (0f, -1); }
        }

        public static (float RssMb, int FreeMemMb, float SocTempC, int UptimeMins) SysStats()
        {
            if (!Ready) return (0f, -1, -1f, -1);
            try
            {
                int r = 0, a = -1, t = -1, u = -1;
                settle_sys_stats(&r, &a, &t, &u);
                return (r / 10.0f, a, t > 0 ? t / 10.0f : -1f, u);
            }
            catch { return (0f, -1, -1f, -1); }
        }

        public static bool TryExtractJpegPalette(string path, out (byte R, byte G, byte B) accent, out (byte R, byte G, byte B) ambient)
        {
            accent = (255, 178, 63);
            ambient = (24, 20, 16);
            if (!Ready || string.IsNullOrEmpty(path)) return false;
            try
            {
                byte* acc = stackalloc byte[3];
                byte* amb = stackalloc byte[3];
                if (settle_extract_jpeg_palette(path, acc, amb) == 1)
                {
                    accent = (acc[0], acc[1], acc[2]);
                    ambient = (amb[0], amb[1], amb[2]);
                    return true;
                }
            }
            catch { }
            return false;
        }

        public static ulong Fnv1a64(string s)
        {
            if (string.IsNullOrEmpty(s)) return 14695981039346656037UL;
            if (Ready && s.Length <= 256)
            {
                try
                {
                    int maxBytes = Encoding.UTF8.GetMaxByteCount(s.Length);
                    if (maxBytes <= 512)
                    {
                        byte* buf = stackalloc byte[maxBytes];
                        int n = Encoding.UTF8.GetBytes(s.AsSpan(), new Span<byte>(buf, maxBytes));
                        return settle_fnv1a64(buf, n);
                    }
                }
                catch { }
            }
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < s.Length; i++) { h ^= (byte)s[i]; h *= 1099511628211UL; }
            return h;
        }

        public static (string Clock, string DateLong, string DateShort) VeClock()
        {
            if (Ready)
            {
                try
                {
                    byte* cb = stackalloc byte[64];
                    byte* db = stackalloc byte[64];
                    byte* sb = stackalloc byte[64];
                    settle_ve_clock(cb, 64, db, 64, sb, 64);
                    return (ReadC(cb, 64), ReadC(db, 64), ReadC(sb, 64));
                }
                catch { }
            }
            var ve = DateTime.UtcNow.AddHours(-4);
            return (ve.ToString("h:mm tt"), ve.ToString("dddd, d MMMM"), ve.ToString("ddd d MMM"));
        }

        public static (int Period, string Text) VeGreeting()
        {
            if (Ready)
            {
                try
                {
                    byte* dst = stackalloc byte[32];
                    int bucket = settle_ve_greeting(dst, 32);
                    var s = ReadC(dst, 32);
                    if (!string.IsNullOrEmpty(s)) return (bucket, s);
                }
                catch { }
            }
            int h = DateTime.UtcNow.AddHours(-4).Hour;
            return h switch { >= 5 and <= 11 => (1, "BUENOS DÍAS"), >= 12 and <= 18 => (2, "BUENAS TARDES"), _ => (3, "BUENAS NOCHES") };
        }

        /* --- Zero-Regex App Filter --- */
        public static bool ShouldKeepApp(string id, string label, bool isNoDisplay) =>
            Ready && TryOr(() => settle_should_keep_app(id ?? "", label ?? "", isNoDisplay ? 1 : 0) == 1, false);

        public static bool IsStoreId(string id) =>
            Ready && TryOr(() => settle_is_store_id(id ?? "") == 1, false);

        public static bool IsPreloadedApp(string id) =>
            Ready && TryOr(() => settle_is_preloaded_app(id ?? "") == 1, false);

        public static string CleanAppLabel(string raw)
        {
            if (!Ready || string.IsNullOrEmpty(raw)) return raw ?? "";
            try
            {
                byte* dst = stackalloc byte[128];
                int n = settle_clean_app_label(raw, dst, 128);
                if (n > 0) return Encoding.UTF8.GetString(dst, Math.Min(n, 127));
            }
            catch { }
            return raw.Trim();
        }

        /* --- Data, Velvet, TMDB, Search, Gallery & Images --- */
        public static WeatherData FetchWeather(string dataDir, double lat, double lon, string place, string tz, bool force) =>
            Ready ? TryOr(() => TakeJson(settle_fetch_weather(dataDir, lat, lon, place ?? "", tz ?? "auto", force ? 1 : 0), SettleJsonContext.Default.WeatherData), null) : null;

        public static EthData FetchEth(string dataDir, bool force) =>
            Ready ? TryOr(() => TakeJson(settle_fetch_eth(dataDir, force ? 1 : 0), SettleJsonContext.Default.EthData), null) : null;

        public static BcvData FetchBcv(string dataDir, bool force) =>
            Ready ? TryOr(() => TakeJson(settle_fetch_bcv(dataDir, force ? 1 : 0), SettleJsonContext.Default.BcvData), null) : null;

        public static (bool PcOnline, bool VelvetOnline) ProbeLan(string pcUrl, string velvetBase)
        {
            if (!Ready) return (false, false);
            int mask = TryOr(() => settle_probe_lan(pcUrl ?? "", velvetBase ?? ""), 0);
            return ((mask & 1) != 0, (mask & 2) != 0);
        }

        public static VelvetHomeResult FetchVelvetHome(string dataDir, string velvetBase) =>
            Ready ? TryOr(() => TakeJson(settle_fetch_velvet_home(dataDir, velvetBase ?? ""), SettleJsonContext.Default.VelvetHomeResult), null) ?? new() : new();

        public static List<MediaItem> FetchLiveSports(string dataDir, string velvetBase) =>
            Ready ? TryOr(() => TakeJson(settle_fetch_live_sports(dataDir, velvetBase ?? ""), SettleJsonContext.Default.ListMediaItem), null) ?? new() : new();

        public static List<MediaItem> FetchTmdbTrending(string dataDir, string tmdbKey, string kind, bool force) =>
            Ready ? TryOr(() => TakeJson(settle_fetch_tmdb_trending(dataDir, tmdbKey ?? "", kind ?? "movie", force ? 1 : 0), SettleJsonContext.Default.ListMediaItem), null) ?? new() : new();

        public static MediaItem RollSurprise(string dataDir, string tmdbKey) =>
            Ready ? TryOr(() => TakeJson(settle_roll_surprise(dataDir, tmdbKey ?? ""), SettleJsonContext.Default.MediaItem), null) : null;

        public static ProviderCacheEntry FetchWatchProviders(string dataDir, string tmdbKey, string region, string mediaType, int tmdbId) =>
            Ready ? TryOr(() => TakeJson(settle_fetch_watch_providers(dataDir, tmdbKey ?? "", region ?? "US", mediaType ?? "movie", tmdbId), SettleJsonContext.Default.ProviderCacheEntry), null) : null;

        public static void FlushProviders(string dataDir, bool force)
        {
            if (!Ready) return;
            try { settle_flush_providers(dataDir, force ? 1 : 0); } catch { }
        }

        public static List<MediaItem> ApplyEnrichment(string dataDir, List<MediaItem> items)
        {
            if (!Ready || items == null || items.Count == 0) return items;
            try
            {
                var json = JsonSerializer.Serialize(items, SettleJsonContext.Default.ListMediaItem);
                return TakeJson(settle_apply_enrichment(dataDir, json), SettleJsonContext.Default.ListMediaItem) ?? items;
            }
            catch { return items; }
        }

        public static List<MediaItem> SearchAll(string dataDir, string velvetBase, string tmdbKey, string query) =>
            Ready ? TryOr(() => TakeJson(settle_search_all(dataDir, velvetBase ?? "", tmdbKey ?? "", query ?? ""), SettleJsonContext.Default.ListMediaItem), null) ?? new() : new();

        public static ImageEnsureResult EnsureImage(string url, string basePath, string postersDir, int targetW, int targetH, bool extractAccent) =>
            Ready ? TryOr(() => TakeJson(settle_ensure_image(url ?? "", basePath ?? "", postersDir ?? "", targetW, targetH, extractAccent ? 1 : 0), SettleJsonContext.Default.ImageEnsureResult), null) : null;

        public static GalleryPhotoResult GalleryCurrent(string dataDir) =>
            Ready ? TryOr(() => TakeJson(settle_gallery_current(dataDir), SettleJsonContext.Default.GalleryPhotoResult), null) ?? new() : new();

        public static GalleryPhotoResult GalleryStep(string dataDir, int delta) =>
            Ready ? TryOr(() => TakeJson(settle_gallery_step(dataDir, delta), SettleJsonContext.Default.GalleryPhotoResult), null) ?? new() { NeedsFetch = true } : new() { NeedsFetch = true };

        public static GalleryPhotoResult GalleryFetch(string dataDir, string unsplashKey, List<string> queries, int w, int h, bool force)
        {
            if (!Ready) return new();
            try
            {
                var qJson = JsonSerializer.Serialize(queries ?? new(), SettleJsonContext.Default.ListString);
                return TakeJson(settle_gallery_fetch(dataDir, unsplashKey ?? "", qJson, w, h, force ? 1 : 0), SettleJsonContext.Default.GalleryPhotoResult) ?? new();
            }
            catch { return new(); }
        }

        public static bool VelvetDeeplink(string velvetBase, string mediaId, string title, string mediaType, int tmdb) =>
            Ready && TryOr(() => settle_velvet_deeplink(velvetBase ?? "", mediaId ?? "", title ?? "", mediaType ?? "movie", tmdb) == 1, false);

        /* --- Boot Snapshot, Sync All, Details, In-RAM Fuzzy Search, Watchlist & Batch Prefetch --- */
        public static BootSnapshot LoadBootSnapshot(string dataDir, string postersDir) =>
            Ready ? TryOr(() => TakeJson(settle_load_boot_snapshot(dataDir, postersDir ?? ""), SettleJsonContext.Default.BootSnapshot), null) : null;

        public static SyncAllResult SyncAllBoot(
            string dataDir, string postersDir, string pcUrl, string velvetBase, string tmdbKey,
            string unsplashKey, List<string> queries, double lat, double lon, string place, string tz, int wallW, int wallH)
        {
            if (!Ready) return null;
            try
            {
                var qJson = JsonSerializer.Serialize(queries ?? new(), SettleJsonContext.Default.ListString);
                return TakeJson(settle_sync_all_boot(dataDir, postersDir, pcUrl ?? "", velvetBase ?? "", tmdbKey ?? "", unsplashKey ?? "", qJson, lat, lon, place ?? "", tz ?? "auto", wallW, wallH), SettleJsonContext.Default.SyncAllResult);
            }
            catch { return null; }
        }

        public static ItemDetails FetchItemDetails(string tmdbKey, string mediaType, int tmdbId) =>
            Ready ? TryOr(() => TakeJson(settle_fetch_item_details(tmdbKey ?? "", mediaType ?? "movie", tmdbId), SettleJsonContext.Default.ItemDetails), null) : null;

        public static List<MediaItem> LocalFuzzySearch(string dataDir, string postersDir, string query) =>
            Ready ? TryOr(() => TakeJson(settle_local_fuzzy_search(dataDir, postersDir ?? "", query ?? ""), SettleJsonContext.Default.ListMediaItem), null) ?? new() : new();

        public static List<MediaItem> QuickPicks(string dataDir, string postersDir) =>
            Ready ? TryOr(() => TakeJson(settle_quick_picks(dataDir, postersDir ?? ""), SettleJsonContext.Default.ListMediaItem), null) ?? new() : new();

        public static WatchlistToggleResult WatchlistToggle(string dataDir, string postersDir, MediaItem item)
        {
            if (!Ready || item == null) return null;
            try
            {
                var json = JsonSerializer.Serialize(item, SettleJsonContext.Default.MediaItem);
                return TakeJson(settle_watchlist_toggle(dataDir, postersDir ?? "", json), SettleJsonContext.Default.WatchlistToggleResult);
            }
            catch { return null; }
        }

        public static WatchlistDeltaResult WatchlistToggleDelta(string dataDir, string postersDir, MediaItem item)
        {
            if (!Ready || item == null) return null;
            try
            {
                var json = JsonSerializer.Serialize(item, SettleJsonContext.Default.MediaItem);
                return TakeJson(settle_watchlist_toggle_delta(dataDir, postersDir ?? "", json), SettleJsonContext.Default.WatchlistDeltaResult);
            }
            catch { return null; }
        }

        public static List<string> RecordSearchHistory(string dataDir, string query) =>
            Ready ? TryOr(() => TakeJson(settle_record_search_history(dataDir, query ?? ""), SettleJsonContext.Default.ListString), null) ?? new() : new();

        public static List<PrefetchHit> PrefetchBatch(List<PrefetchReq> reqs, string postersDir)
        {
            if (!Ready || reqs == null || reqs.Count == 0) return new();
            try
            {
                var json = JsonSerializer.Serialize(reqs, SettleJsonContext.Default.ListPrefetchReq);
                return TakeJson(settle_prefetch_batch(json, postersDir ?? ""), SettleJsonContext.Default.ListPrefetchHit) ?? new();
            }
            catch { return new(); }
        }

        public static CacheStats PosterCacheStats(string postersDir) =>
            Ready ? TryOr(() => TakeJson(settle_poster_cache_stats(postersDir ?? ""), SettleJsonContext.Default.CacheStats), null) ?? new() : new();

        public static int OptimizePosterCache(string postersDir) =>
            Ready ? TryOr(() => settle_optimize_poster_cache(postersDir ?? ""), 0) : 0;

        /* --- Vetro Hardware Controller --- */
        public static void VetroInit(string hintHost, int port) { if (Ready) try { settle_vetro_init(hintHost ?? "", port); } catch { } }
        public static VetroActionResult VetroExec(string cmd) => Ready ? TryOr(() => TakeJson(settle_vetro_exec(cmd ?? ""), SettleJsonContext.Default.VetroActionResult), null) ?? new() : new();
        public static VetroState VetroReadState() => Ready ? TryOr(() => TakeJson(settle_vetro_read_state(), SettleJsonContext.Default.VetroState), null) ?? new() : new();
        public static VetroActionResult VetroSetHome(string appId) => Ready ? TryOr(() => TakeJson(settle_vetro_set_home(appId ?? ""), SettleJsonContext.Default.VetroActionResult), null) ?? new() : new();
        public static VetroActionResult VetroSetBacklight(int val) => Ready ? TryOr(() => TakeJson(settle_vetro_set_backlight(val), SettleJsonContext.Default.VetroActionResult), null) ?? new() : new();
        public static VetroActionResult VetroSetPictureMode(int code) => Ready ? TryOr(() => TakeJson(settle_vetro_set_picture_mode(code), SettleJsonContext.Default.VetroActionResult), null) ?? new() : new();
        public static VetroActionResult VetroSetSoundMode(int code) => Ready ? TryOr(() => TakeJson(settle_vetro_set_sound_mode(code), SettleJsonContext.Default.VetroActionResult), null) ?? new() : new();
        public static VetroActionResult VetroApplyScene(int bl, int pic, int snd) => Ready ? TryOr(() => TakeJson(settle_vetro_apply_scene(bl, pic, snd), SettleJsonContext.Default.VetroActionResult), null) ?? new() : new();
        public static VetroActionResult VetroSwitchInput(int type, string label) => Ready ? TryOr(() => TakeJson(settle_vetro_switch_input(type, label ?? ""), SettleJsonContext.Default.VetroActionResult), null) ?? new() : new();
        public static VetroActionResult VetroSleep(int mins) => Ready ? TryOr(() => TakeJson(settle_vetro_sleep(mins), SettleJsonContext.Default.VetroActionResult), null) ?? new() : new();
        public static VetroActionResult VetroLaunchYouTube() => Ready ? TryOr(() => TakeJson(settle_vetro_launch_youtube(), SettleJsonContext.Default.VetroActionResult), null) ?? new() : new();
        public static VetroActionResult VetroLaunchApp(string appId) => Ready ? TryOr(() => TakeJson(settle_vetro_launch_app(appId ?? ""), SettleJsonContext.Default.VetroActionResult), null) ?? new() : new();
        public static VetroActionResult VetroKillApp(string appId) => Ready ? TryOr(() => TakeJson(settle_vetro_kill_app(appId ?? ""), SettleJsonContext.Default.VetroActionResult), null) ?? new() : new();
        public static VetroActionResult VetroUninstallApp(string pkgId, string appId) => Ready ? TryOr(() => TakeJson(settle_vetro_uninstall_app(pkgId ?? "", appId ?? ""), SettleJsonContext.Default.VetroActionResult), null) ?? new() : new();
        public static List<string> VetroRunningApps() => Ready ? TryOr(() => TakeJson(settle_vetro_running_apps(), SettleJsonContext.Default.ListString), null) ?? new() : new();

        private static T TryOr<T>(Func<T> fn, T fallback) { try { return fn(); } catch { return fallback; } }

        private static string ReadC(byte* buf, int cap)
        {
            var span = new ReadOnlySpan<byte>(buf, cap);
            int n = span.IndexOf((byte)0);
            if (n < 0) n = cap;
            return Encoding.UTF8.GetString(span.Slice(0, n));
        }
    }
}
