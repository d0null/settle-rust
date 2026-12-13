using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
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
    }

    internal sealed class MediaItem
    {
        public int Tmdb { get; set; }
        public string Type { get; set; } = "movie"; // "movie" | "tv" | "live"
        public string LiveId { get; set; } = "";
        public string PosterUrl { get; set; } = "";
        public string Title { get; set; } = "";
        public string Year { get; set; } = "";
        public double Rating { get; set; }
        public string Overview { get; set; } = "";
        public string PosterPath { get; set; } = "";
        public string BackdropPath { get; set; } = "";
        public string Genres { get; set; } = "";
        public string ProviderBadge { get; set; } = "";
        public bool IsStreaming { get; set; }
        public bool IsRent { get; set; }
        public string StreamOn { get; set; } = "";
        public string RentOn { get; set; } = "";
        public bool ProvidersLoaded { get; set; }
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

    internal sealed class DataServices
    {
        private readonly AppConfig _cfg;
        private readonly HttpClient _http;
        private readonly SemaphoreSlim _posterSem = new(4);
        private readonly SemaphoreSlim _provSem = new(4);
        private readonly Dictionary<string, ProviderCacheEntry> _provMem;
        private bool _provDirty;
        private long _lastProvSaveMs;

        public DataServices(AppConfig cfg)
        {
            _cfg = cfg;
            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("SettleNative/1.0");
            _provMem = Store.ReadJson<Dictionary<string, ProviderCacheEntry>>("cache_providers.json") ?? new();
        }

        public void ApplyCachedProviders(List<MediaItem> items)
        {
            if (items == null || items.Count == 0) return;
            long now = NowMs();
            lock (_provMem)
            {
                foreach (var it in items)
                {
                    if (it == null || it.Type == "live" || it.ProvidersLoaded) continue;
                    var key = $"{it.Type}:{it.Tmdb}";
                    if (_provMem.TryGetValue(key, out var hit) && now - hit.At < 24 * 3600_000L)
                    {
                        it.ProviderBadge = hit.Badge;
                        it.IsStreaming = hit.IsStreaming;
                        it.IsRent = hit.IsRent;
                        it.StreamOn = hit.StreamOn;
                        it.RentOn = hit.RentOn;
                        it.ProvidersLoaded = true;
                    }
                }
            }
        }

        public void FlushProviderCache(bool force = false)
        {
            Dictionary<string, ProviderCacheEntry> snap = null;
            long now = NowMs();
            lock (_provMem)
            {
                if (!_provDirty || (!force && now - _lastProvSaveMs < 4000)) return;
                // Keep at most 120 recent entries
                if (_provMem.Count > 120)
                {
                    foreach (var k in _provMem.OrderBy(kv => kv.Value.At).Take(_provMem.Count - 100).Select(kv => kv.Key).ToList())
                        _provMem.Remove(k);
                }
                snap = new Dictionary<string, ProviderCacheEntry>(_provMem);
                _provDirty = false;
                _lastProvSaveMs = now;
            }
            if (snap != null) Store.WriteJson("cache_providers.json", snap);
        }

        private static string TodayKey()
        {
            var ve = DateTime.UtcNow.AddHours(-4);
            return $"{ve.Year}-{ve.Month}-{ve.Day}";
        }

        private static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        /* ---------- Weather (Open-Meteo) ---------- */
        public WeatherData LoadCachedWeather() => Store.ReadJson<WeatherData>("cache_wx.json");

        public async Task<WeatherData> RefreshWeatherAsync(bool force = false)
        {
            var cached = LoadCachedWeather();
            if (!force && cached != null && NowMs() - cached.At < 30 * 60_000) return cached;
            try
            {
                var lat = _cfg.Weather.Latitude.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var lon = _cfg.Weather.Longitude.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var tz = string.IsNullOrWhiteSpace(_cfg.Weather.Timezone) ? "auto" : _cfg.Weather.Timezone;
                var url = $"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}" +
                          "&current=temperature_2m,weather_code,is_day" +
                          "&daily=temperature_2m_max,temperature_2m_min,precipitation_probability_max,weather_code" +
                          $"&forecast_days=4&timezone={Uri.EscapeDataString(tz)}";
                var json = await _http.GetStringAsync(url);
                using var doc = JsonDocument.Parse(json);
                var cur = doc.RootElement.GetProperty("current");
                var code = cur.GetProperty("weather_code").GetInt32();
                var w = new WeatherData
                {
                    At = NowMs(),
                    Temp = (int)Math.Round(cur.GetProperty("temperature_2m").GetDouble()),
                    Label = WxLabel(code),
                    Place = _cfg.Weather.Label,
                    IsDay = cur.GetProperty("is_day").GetInt32() != 0
                };
                if (doc.RootElement.TryGetProperty("daily", out var dl))
                {
                    var times = dl.GetProperty("time");
                    var highs = dl.GetProperty("temperature_2m_max");
                    var lows = dl.GetProperty("temperature_2m_min");
                    var rains = dl.GetProperty("precipitation_probability_max");
                    var codes = dl.GetProperty("weather_code");
                    for (int i = 1; i <= 3 && i < times.GetArrayLength(); i++)
                    {
                        w.Days.Add(new ForecastDay
                        {
                            Day = NativeRust.IsoDayEs(times[i].GetString() ?? ""),
                            Hi = (int)Math.Round(highs[i].GetDouble()),
                            Lo = (int)Math.Round(lows[i].GetDouble()),
                            Rain = (int)Math.Round(rains[i].GetDouble()),
                            Icon = WxIcon(codes[i].GetInt32())
                        });
                    }
                }
                Store.WriteJson("cache_wx.json", w);
                return w;
            }
            catch { return cached; }
        }

        private static string WxLabel(int c) => c <= 1 ? "Clear" : c <= 3 ? "Cloudy" : c <= 48 ? "Fog" : c <= 67 ? "Rain" : c <= 84 ? "Showers" : "Storm";
        private static string WxIcon(int c) => c <= 1 ? "sun" : c <= 48 ? "cloud" : "rain";

        /* ---------- ETH/USD ---------- */
        public EthData LoadCachedEth() => Store.ReadJson<EthData>("cache_eth.json");

        public async Task<EthData> RefreshEthAsync(bool force = false)
        {
            var cached = LoadCachedEth();
            if (!force && cached != null && NowMs() - cached.At < 5 * 60_000) return cached;
            try
            {
                var json = await _http.GetStringAsync("https://api.binance.com/api/v3/ticker/24hr?symbol=ETHUSDT");
                using var doc = JsonDocument.Parse(json);
                var px = double.Parse(doc.RootElement.GetProperty("lastPrice").GetString() ?? "0", System.Globalization.CultureInfo.InvariantCulture);
                var chg = double.Parse(doc.RootElement.GetProperty("priceChangePercent").GetString() ?? "0", System.Globalization.CultureInfo.InvariantCulture);
                if (px > 0)
                {
                    var e = new EthData { At = NowMs(), Price = px, Change = chg };
                    Store.WriteJson("cache_eth.json", e);
                    return e;
                }
            }
            catch { }
            try
            {
                var json = await _http.GetStringAsync("https://api.coingecko.com/api/v3/simple/price?ids=ethereum&vs_currencies=usd&include_24hr_change=true");
                using var doc = JsonDocument.Parse(json);
                var eth = doc.RootElement.GetProperty("ethereum");
                var e = new EthData { At = NowMs(), Price = eth.GetProperty("usd").GetDouble(), Change = eth.GetProperty("usd_24h_change").GetDouble() };
                Store.WriteJson("cache_eth.json", e);
                return e;
            }
            catch { return cached; }
        }

        /* ---------- BCV USD/VES ---------- */
        public BcvData LoadCachedBcv() => Store.ReadJson<BcvData>("cache_bcv.json");

        public async Task<BcvData> RefreshBcvAsync(bool force = false)
        {
            var cached = LoadCachedBcv();
            if (!force && cached != null && NowMs() - cached.At < 30 * 60_000) return cached;
            try
            {
                var json = await _http.GetStringAsync("https://ve.dolarapi.com/v1/dolares/oficial");
                using var doc = JsonDocument.Parse(json);
                var rate = doc.RootElement.GetProperty("promedio").GetDouble();
                if (rate > 0)
                {
                    var b = new BcvData { At = NowMs(), Rate = rate };
                    Store.WriteJson("cache_bcv.json", b);
                    return b;
                }
            }
            catch { }
            return cached;
        }

        /* ---------- PC Ready probe ---------- */
        public async Task<bool> CheckPcAsync()
        {
            if (string.IsNullOrWhiteSpace(_cfg.PcUrl)) return false;
            try
            {
                using var cts = new CancellationTokenSource(2000);
                using var resp = await _http.GetAsync(_cfg.PcUrl, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                return true;
            }
            catch { return false; }
        }

        /* ---------- Daily Wallpaper (Unsplash) ---------- */
        public string WallpaperPath => Path.Combine(Store.DataDir, "wall.jpg");
        public WallMeta LoadWallMeta() => Store.ReadJson<WallMeta>("wall_meta.json");

        public async Task<(string Path, WallMeta Meta)> RefreshWallpaperAsync(bool force = false)
        {
            var meta = LoadWallMeta() ?? new WallMeta();
            var today = TodayKey();
            if (!force && File.Exists(WallpaperPath) && meta.Day == today)
                return (WallpaperPath, meta);
            if (string.IsNullOrWhiteSpace(_cfg.Keys.Unsplash))
                return (File.Exists(WallpaperPath) ? WallpaperPath : null, meta);

            try
            {
                var qs = _cfg.Wallpaper.Queries;
                var idx = (meta.TopicIdx + (force ? 1 : 0)) % Math.Max(1, qs.Count);
                var query = Uri.EscapeDataString(qs[idx]);
                using var req = new HttpRequestMessage(HttpMethod.Get,
                    $"https://api.unsplash.com/photos/random?orientation=landscape&content_filter=high&query={query}");
                req.Headers.Add("Authorization", "Client-ID " + _cfg.Keys.Unsplash);
                req.Headers.Add("Accept-Version", "v1");
                using var resp = await _http.SendAsync(req);
                if (!resp.IsSuccessStatusCode) return (File.Exists(WallpaperPath) ? WallpaperPath : null, meta);
                var json = await resp.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                var rawUrl = root.GetProperty("urls").GetProperty("raw").GetString();
                if (string.IsNullOrEmpty(rawUrl)) return (File.Exists(WallpaperPath) ? WallpaperPath : null, meta);

                var sep = rawUrl.Contains('?') ? "&" : "?";
                var imgUrl = $"{rawUrl}{sep}w={_cfg.Wallpaper.Width}&h={_cfg.Wallpaper.Height}&fit=crop&q=80&fm=jpg";
                var bytes = await _http.GetByteArrayAsync(imgUrl);
                var tmp = WallpaperPath + ".tmp";
                await File.WriteAllBytesAsync(tmp, bytes);
                File.Move(tmp, WallpaperPath, true);

                string loc = "";
                if (root.TryGetProperty("location", out var l) && l.ValueKind == JsonValueKind.Object &&
                    l.TryGetProperty("name", out var ln) && ln.ValueKind == JsonValueKind.String)
                    loc = ln.GetString() ?? "";
                if (string.IsNullOrEmpty(loc) && root.TryGetProperty("alt_description", out var ad) && ad.ValueKind == JsonValueKind.String)
                    loc = ad.GetString() ?? "";
                if (loc.Length > 52) loc = loc.Substring(0, 51) + "…";

                string user = "";
                if (root.TryGetProperty("user", out var u) && u.TryGetProperty("name", out var un))
                    user = un.GetString() ?? "";

                var nextMeta = new WallMeta
                {
                    Day = today,
                    Caption = loc,
                    Credit = string.IsNullOrEmpty(user) ? "Unsplash" : $"Photo by {user} on Unsplash",
                    TopicIdx = (idx + 1) % Math.Max(1, qs.Count)
                };
                Store.WriteJson("wall_meta.json", nextMeta);
                return (WallpaperPath, nextMeta);
            }
            catch
            {
                return (File.Exists(WallpaperPath) ? WallpaperPath : null, meta);
            }
        }

        /* ---------- TMDB Rails ---------- */
        public List<MediaItem> LoadCachedShows() => Store.ReadJson<MediaCache>("cache_shows.json")?.Items ?? new();
        public List<MediaItem> LoadCachedMovies() => Store.ReadJson<MediaCache>("cache_movies.json")?.Items ?? new();
        public List<MediaItem> LoadWatchlist() => Store.ReadJson<List<MediaItem>>("watchlist.json") ?? new();
        public void SaveWatchlist(List<MediaItem> list) => Store.WriteJson("watchlist.json", list);

        public async Task<List<MediaItem>> RefreshTrendingAsync(string kind, bool force = false)
        {
            var file = kind == "tv" ? "cache_shows.json" : "cache_movies.json";
            var cached = Store.ReadJson<MediaCache>(file);
            var today = TodayKey();
            if (!force && cached != null && cached.Day == today && cached.Items.Count > 0)
                return cached.Items;
            if (string.IsNullOrWhiteSpace(_cfg.Keys.Tmdb))
                return cached?.Items ?? new();

            try
            {
                var ep = kind == "tv" ? "/trending/tv/week" : "/trending/movie/week";
                var url = $"https://api.themoviedb.org/3{ep}?api_key={Uri.EscapeDataString(_cfg.Keys.Tmdb)}&language=en-US";
                var json = await _http.GetStringAsync(url);
                using var doc = JsonDocument.Parse(json);
                var items = new List<MediaItem>();
                var skipTv = new HashSet<int> { 10762, 10763, 10764, 10766, 10767 };

                foreach (var el in doc.RootElement.GetProperty("results").EnumerateArray())
                {
                    var poster = el.TryGetProperty("poster_path", out var pp) && pp.ValueKind == JsonValueKind.String ? pp.GetString() : "";
                    if (string.IsNullOrEmpty(poster)) continue;
                    if (kind == "tv" && el.TryGetProperty("genre_ids", out var gids))
                    {
                        bool skip = false;
                        foreach (var g in gids.EnumerateArray()) if (skipTv.Contains(g.GetInt32())) { skip = true; break; }
                        if (skip) continue;
                    }
                    var title = kind == "tv"
                        ? (el.TryGetProperty("name", out var n) ? n.GetString() : "")
                        : (el.TryGetProperty("title", out var t) ? t.GetString() : "");
                    var date = kind == "tv"
                        ? (el.TryGetProperty("first_air_date", out var d1) ? d1.GetString() : "")
                        : (el.TryGetProperty("release_date", out var d2) ? d2.GetString() : "");
                    items.Add(new MediaItem
                    {
                        Tmdb = el.GetProperty("id").GetInt32(),
                        Type = kind,
                        Title = title ?? "",
                        Year = (date ?? "").Length >= 4 ? date.Substring(0, 4) : "",
                        Rating = el.TryGetProperty("vote_average", out var va) ? Math.Round(va.GetDouble(), 1) : 0,
                        Overview = el.TryGetProperty("overview", out var ov) ? (ov.GetString() ?? "") : "",
                        PosterPath = poster,
                        BackdropPath = el.TryGetProperty("backdrop_path", out var bp) && bp.ValueKind == JsonValueKind.String ? (bp.GetString() ?? "") : ""
                    });
                    if (items.Count >= 14) break;
                }
                if (items.Count > 0) Store.WriteJson(file, new MediaCache { Day = today, Items = items });
                return items;
            }
            catch { return cached?.Items ?? new(); }
        }

        public async Task<MediaItem> RollSurpriseAsync()
        {
            if (string.IsNullOrWhiteSpace(_cfg.Keys.Tmdb)) return null;
            try
            {
                var rng = new Random();
                bool isTv = rng.Next(2) == 0;
                int page = rng.Next(1, 8);
                var path = isTv ? "/discover/tv" : "/discover/movie";
                var url = $"https://api.themoviedb.org/3{path}?api_key={Uri.EscapeDataString(_cfg.Keys.Tmdb)}" +
                          $"&sort_by=popularity.desc&vote_average.gte=7.5&vote_count.gte=400&include_adult=false&language=en-US&page={page}";
                var json = await _http.GetStringAsync(url);
                using var doc = JsonDocument.Parse(json);
                var arr = doc.RootElement.GetProperty("results").EnumerateArray()
                    .Where(e => e.TryGetProperty("poster_path", out var p) && p.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(p.GetString()))
                    .ToList();
                if (arr.Count == 0) return null;
                var el = arr[rng.Next(arr.Count)];
                var date = isTv
                    ? (el.TryGetProperty("first_air_date", out var d1) ? d1.GetString() : "")
                    : (el.TryGetProperty("release_date", out var d2) ? d2.GetString() : "");
                return new MediaItem
                {
                    Tmdb = el.GetProperty("id").GetInt32(),
                    Type = isTv ? "tv" : "movie",
                    Title = (isTv ? el.GetProperty("name").GetString() : el.GetProperty("title").GetString()) ?? "",
                    Year = (date ?? "").Length >= 4 ? date.Substring(0, 4) : "",
                    Rating = el.TryGetProperty("vote_average", out var va) ? Math.Round(va.GetDouble(), 1) : 0,
                    Overview = el.TryGetProperty("overview", out var ov) ? (ov.GetString() ?? "") : "",
                    PosterPath = el.GetProperty("poster_path").GetString() ?? ""
                };
            }
            catch { return null; }
        }

        /// Fetches TMDB watch providers for the configured region (e.g. Prime Video, YouTube · Rent, Not streaming).
        public async Task<bool> EnsureWatchProvidersAsync(MediaItem item)
        {
            if (item == null || item.Tmdb <= 0) return false;
            if (item.ProvidersLoaded && !string.IsNullOrEmpty(item.ProviderBadge)) return true;

            var key = $"{item.Type}:{item.Tmdb}";
            long now = NowMs();
            lock (_provMem)
            {
                if (_provMem.TryGetValue(key, out var hit) && now - hit.At < 24 * 3600_000L)
                {
                    item.ProviderBadge = hit.Badge;
                    item.IsStreaming = hit.IsStreaming;
                    item.IsRent = hit.IsRent;
                    item.StreamOn = hit.StreamOn;
                    item.RentOn = hit.RentOn;
                    item.ProvidersLoaded = true;
                    return true;
                }
            }

            if (string.IsNullOrWhiteSpace(_cfg.Keys.Tmdb)) return false;
            await _provSem.WaitAsync();
            try
            {
                lock (_provMem)
                {
                    if (_provMem.TryGetValue(key, out var hit) && now - hit.At < 24 * 3600_000L)
                    {
                        item.ProviderBadge = hit.Badge;
                        item.IsStreaming = hit.IsStreaming;
                        item.IsRent = hit.IsRent;
                        item.StreamOn = hit.StreamOn;
                        item.RentOn = hit.RentOn;
                        item.ProvidersLoaded = true;
                        return true;
                    }
                }

                var mediaPath = item.Type == "tv" ? "tv" : "movie";
                var url = $"https://api.themoviedb.org/3/{mediaPath}/{item.Tmdb}/watch/providers?api_key={Uri.EscapeDataString(_cfg.Keys.Tmdb)}";
                var json = await _http.GetStringAsync(url);
                using var doc = JsonDocument.Parse(json);

                var reg = string.IsNullOrWhiteSpace(_cfg.Region) ? "US" : _cfg.Region.Trim().ToUpperInvariant();
                var flat = new List<string>();
                var rent = new List<string>();

                if (doc.RootElement.TryGetProperty("results", out var results) &&
                    results.TryGetProperty(reg, out var regObj) && regObj.ValueKind == JsonValueKind.Object)
                {
                    ReadProviderNames(regObj, "flatrate", flat);
                    ReadProviderNames(regObj, "free", flat);
                    ReadProviderNames(regObj, "ads", flat);
                    ReadProviderNames(regObj, "rent", rent);
                    ReadProviderNames(regObj, "buy", rent);
                }

                string badge;
                bool isStreaming = false;
                bool isRent = false;
                if (flat.Count > 0)
                {
                    badge = flat[0];
                    isStreaming = true;
                }
                else if (rent.Count > 0)
                {
                    badge = rent[0] + " · Rent";
                    isRent = true;
                }
                else
                {
                    badge = "Not streaming";
                }

                var streamOn = string.Join(", ", flat.Take(4));
                var rentOn = string.Join(", ", rent.Where(r => !flat.Contains(r)).Take(4));

                item.ProviderBadge = badge;
                item.IsStreaming = isStreaming;
                item.IsRent = isRent;
                item.StreamOn = streamOn;
                item.RentOn = rentOn;
                item.ProvidersLoaded = true;

                lock (_provMem)
                {
                    _provMem[key] = new ProviderCacheEntry
                    {
                        At = NowMs(),
                        Badge = badge,
                        IsStreaming = isStreaming,
                        IsRent = isRent,
                        StreamOn = streamOn,
                        RentOn = rentOn
                    };
                    _provDirty = true;
                }
                FlushProviderCache(false);
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                _provSem.Release();
            }
        }

        private static void ReadProviderNames(JsonElement regObj, string prop, List<string> target)
        {
            if (!regObj.TryGetProperty(prop, out var arr) || arr.ValueKind != JsonValueKind.Array) return;
            foreach (var p in arr.EnumerateArray())
            {
                if (!p.TryGetProperty("provider_name", out var pn) || pn.ValueKind != JsonValueKind.String) continue;
                var name = ShortProviderName(pn.GetString() ?? "");
                if (!string.IsNullOrEmpty(name) && !target.Contains(name)) target.Add(name);
            }
        }

        private static string ShortProviderName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            var n = System.Text.RegularExpressions.Regex.Replace(
                raw.Trim(),
                @"\s+(with Ads|Amazon Channel|Apple TV Channel|Roku Premium Channel|Store)$",
                "",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
            return n.ToLowerInvariant() switch
            {
                "amazon prime video" or "amazon video" => "Prime Video",
                "apple tv plus" or "apple tv+" => "Apple TV",
                "disney plus" => "Disney+",
                "paramount plus" => "Paramount+",
                "hbo max" => "Max",
                "youtube tv" => "YouTube",
                _ => n
            };
        }

        /// Fetches live sports events from Velvet's local server (/live-sports/catalog) when pcUrl is configured.
        public async Task<List<MediaItem>> RefreshLiveEventsAsync()
        {
            var outList = new List<MediaItem>();
            try
            {
                if (string.IsNullOrWhiteSpace(_cfg.PcUrl) || !Uri.TryCreate(_cfg.PcUrl, UriKind.Absolute, out var pcUri) || string.IsNullOrEmpty(pcUri.Host))
                    return outList;
                using var cts = new CancellationTokenSource(4000);
                var json = await _http.GetStringAsync($"http://{pcUri.Host}:7421/live-sports/catalog", cts.Token);
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
                    return outList;

                long nowMs = NowMs();
                var events = new List<MediaItem>();
                var channels = new List<MediaItem>();

                foreach (var el in items.EnumerateArray())
                {
                    var id = el.TryGetProperty("id", out var idEl) ? (idEl.GetString() ?? "") : "";
                    var name = el.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? "") : "";
                    if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name)) continue;
                    var cat = el.TryGetProperty("category", out var cEl) ? (cEl.GetString() ?? "") : "";
                    var league = el.TryGetProperty("league", out var lEl) ? (lEl.GetString() ?? "") : "";
                    var poster = el.TryGetProperty("poster", out var pEl) ? (pEl.GetString() ?? "") : "";
                    long startTs = 0;
                    if (el.TryGetProperty("start_ts", out var stEl) && stEl.ValueKind == JsonValueKind.Number)
                        startTs = stEl.GetInt64();

                    bool isLive = startTs == 0 || startTs <= nowMs + 5 * 60_000;
                    string badge;
                    string meta;
                    if (startTs > 0)
                    {
                        var localDt = DateTimeOffset.FromUnixTimeMilliseconds(startTs).UtcDateTime.AddHours(-4);
                        int h12 = localDt.Hour % 12; if (h12 == 0) h12 = 12;
                        string ampm = localDt.Hour >= 12 ? "PM" : "AM";
                        badge = $"{h12}:{localDt.Minute:00} {ampm}";
                        meta = string.IsNullOrEmpty(league) ? badge : $"{league}  ·  {badge}";
                    }
                    else
                    {
                        badge = "● LIVE";
                        meta = string.IsNullOrEmpty(league) ? "Live channel" : $"{league}  ·  Live";
                    }

                    var item = new MediaItem
                    {
                        Tmdb = Math.Abs(id.GetHashCode()),
                        Type = "live",
                        LiveId = id,
                        Title = name,
                        Year = meta,
                        Overview = string.IsNullOrEmpty(league) ? "Live event on Velvet" : $"{league} — Press OK to watch in Velvet Live Sports.",
                        PosterUrl = poster,
                        ProviderBadge = badge,
                        IsStreaming = isLive,
                        IsRent = !isLive,
                        ProvidersLoaded = true
                    };
                    if (cat == "events") events.Add(item);
                    else channels.Add(item);
                }

                outList.AddRange(events.Take(16));
                if (outList.Count < 8) outList.AddRange(channels.Take(12 - outList.Count));
            }
            catch { }
            return outList;
        }

        /// Downloads a TMDB or Live Sports poster to disk cache on demand and prunes old files (max 60).
        public async Task<string> EnsurePosterAsync(MediaItem item)
        {
            if (item == null) return null;
            string url;
            string file;
            if (!string.IsNullOrEmpty(item.PosterUrl))
            {
                url = item.PosterUrl;
                var ext = url.Contains(".webp", StringComparison.OrdinalIgnoreCase) ? ".webp" : ".jpg";
                file = Path.Combine(Store.PostersDir, $"live_{Math.Abs(item.LiveId.GetHashCode())}{ext}");
            }
            else if (!string.IsNullOrEmpty(item.PosterPath))
            {
                url = "https://image.tmdb.org/t/p/w342" + item.PosterPath;
                file = Path.Combine(Store.PostersDir, $"{item.Type}_{item.Tmdb}.jpg");
            }
            else return null;

            if (File.Exists(file)) return file;
            await _posterSem.WaitAsync();
            try
            {
                if (File.Exists(file)) return file;
                var bytes = await _http.GetByteArrayAsync(url);
                var tmp = file + ".tmp";
                await File.WriteAllBytesAsync(tmp, bytes);
                File.Move(tmp, file, true);
                PrunePosters();
                return file;
            }
            catch { return null; }
            finally { _posterSem.Release(); }
        }

        private static void PrunePosters()
        {
            try
            {
                var files = new DirectoryInfo(Store.PostersDir).GetFiles("*.jpg");
                if (files.Length <= 60) return;
                foreach (var f in files.OrderBy(x => x.LastWriteTimeUtc).Take(files.Length - 50))
                {
                    try { f.Delete(); } catch { }
                }
            }
            catch { }
        }
    }
}
