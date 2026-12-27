using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Tizen.Applications;

namespace SettleRust
{
    internal sealed class AppConfig
    {
        [JsonPropertyName("locale")] public string Locale { get; set; } = "en-US";
        [JsonPropertyName("region")] public string Region { get; set; } = "US";
        [JsonPropertyName("pcUrl")] public string PcUrl { get; set; } = "";
        [JsonPropertyName("weather")] public WeatherCfg Weather { get; set; } = new();
        [JsonPropertyName("wallpaper")] public WallpaperCfg Wallpaper { get; set; } = new();
        [JsonPropertyName("keys")] public KeysCfg Keys { get; set; } = new();
        [JsonPropertyName("controlCenter")] public ControlCenterCfg ControlCenter { get; set; } = new();
        [JsonPropertyName("samsungHome")] public List<string> SamsungHome { get; set; } = new();
        [JsonPropertyName("nuvio")] public NuvioCfg Nuvio { get; set; } = new();
    }

    internal sealed class WeatherCfg
    {
        [JsonPropertyName("latitude")] public double Latitude { get; set; } = 40.7128;
        [JsonPropertyName("longitude")] public double Longitude { get; set; } = -74.0060;
        [JsonPropertyName("label")] public string Label { get; set; } = "New York";
        [JsonPropertyName("timezone")] public string Timezone { get; set; } = "auto";
    }

    internal sealed class WallpaperCfg
    {
        [JsonPropertyName("queries")] public List<string> Queries { get; set; } = new() { "mountain landscape" };
        [JsonPropertyName("width")] public int Width { get; set; } = 1280;
        [JsonPropertyName("height")] public int Height { get; set; } = 720;
    }

    internal sealed class KeysCfg
    {
        [JsonPropertyName("tmdb")] public string Tmdb { get; set; } = "";
        [JsonPropertyName("unsplash")] public string Unsplash { get; set; } = "";
        [JsonPropertyName("omdb")] public string Omdb { get; set; } = "";
    }

    internal sealed class ModeItem
    {
        [JsonPropertyName("code")] public int Code { get; set; }
        [JsonPropertyName("name")] public string Name { get; set; } = "";
    }

    internal sealed class InputItem
    {
        [JsonPropertyName("type")] public int Type { get; set; }
        [JsonPropertyName("label")] public string Label { get; set; } = "";
    }

    internal sealed class ControlCenterCfg
    {
        [JsonPropertyName("vetroPort")] public int VetroPort { get; set; } = 8099;
        [JsonPropertyName("vetroHost")] public string VetroHost { get; set; } = "";
        [JsonPropertyName("pictureModes")] public List<ModeItem> PictureModes { get; set; } = new();
        [JsonPropertyName("soundModes")] public List<ModeItem> SoundModes { get; set; } = new();
        [JsonPropertyName("inputs")] public List<InputItem> Inputs { get; set; } = new();
    }

    internal sealed class NuvioAppCfg
    {
        [JsonPropertyName("appId")] public string AppId { get; set; } = "";
        [JsonPropertyName("link")] public string Link { get; set; } = "";
    }

    internal sealed class NuvioCfg
    {
        [JsonPropertyName("operation")] public string Operation { get; set; } = "http://tizen.org/appcontrol/operation/default";
        [JsonPropertyName("key")] public string Key { get; set; } = "contentTarget";
        [JsonPropertyName("apps")] public List<NuvioAppCfg> Apps { get; set; } = new();
    }

    internal sealed class CachedAppInfo
    {
        public string Id { get; set; } = "";
        public string PackageId { get; set; } = "";
        public string Label { get; set; } = "";
        public string IconPath { get; set; } = "";
    }

    internal sealed class VelvetHomeResult
    {
        public bool Ok { get; set; }
        public List<MediaItem> Items { get; set; } = new();
    }

    internal sealed class GalleryPhotoResult
    {
        public string Path { get; set; } = "";
        public WallMeta Meta { get; set; }
        public bool NeedsFetch { get; set; }
    }

    internal sealed class ImageEnsureResult
    {
        public string Path { get; set; } = "";
        public byte R { get; set; }
        public byte G { get; set; }
        public byte B { get; set; }
        public bool HasAccent { get; set; }
    }

    internal sealed class VetroActionResult
    {
        public bool Ok { get; set; }
        public string Message { get; set; } = "";
    }

    internal sealed class BootSnapshot
    {
        public WeatherData Weather { get; set; }
        public EthData Eth { get; set; }
        public BcvData Bcv { get; set; }
        public GalleryPhotoResult Gallery { get; set; }
        public List<MediaItem> ContinueWatching { get; set; } = new();
        public List<MediaItem> Shows { get; set; } = new();
        public List<MediaItem> Movies { get; set; } = new();
        public List<MediaItem> LiveEvents { get; set; } = new();
        public List<MediaItem> Watchlist { get; set; } = new();
    }

    internal sealed class SyncAllResult
    {
        public WeatherData Weather { get; set; }
        public EthData Eth { get; set; }
        public BcvData Bcv { get; set; }
        public bool PcOnline { get; set; }
        public bool VelvetOnline { get; set; }
        public GalleryPhotoResult Gallery { get; set; }
        public bool VelvetOk { get; set; }
        public List<MediaItem> ContinueWatching { get; set; } = new();
        public List<MediaItem> Shows { get; set; } = new();
        public List<MediaItem> Movies { get; set; } = new();
        public List<MediaItem> LiveEvents { get; set; } = new();
    }

    internal sealed class ItemDetails
    {
        public string Tagline { get; set; } = "";
        public string Cast { get; set; } = "";
        public string Genres { get; set; } = "";
        public string Certification { get; set; } = "";
        public int RuntimeMins { get; set; }
    }

    internal sealed class PrefetchReq
    {
        public int Index { get; set; }
        public string Url { get; set; } = "";
        public string BasePath { get; set; } = "";
        public int TargetW { get; set; }
        public int TargetH { get; set; }
    }

    internal sealed class PrefetchHit
    {
        public int Index { get; set; }
        public string Path { get; set; } = "";
    }

    internal sealed class WatchlistToggleResult
    {
        public bool Added { get; set; }
        public List<MediaItem> Items { get; set; } = new();
    }

    internal sealed class WatchlistDeltaResult
    {
        public bool Added { get; set; }
        public MediaItem Item { get; set; }
        public int Count { get; set; }
    }

    internal sealed class CacheStats
    {
        public int FileCount { get; set; }
        public int TotalKb { get; set; }
    }

    [JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true, WriteIndented = false)]
    [JsonSerializable(typeof(AppConfig))]
    [JsonSerializable(typeof(WeatherData))]
    [JsonSerializable(typeof(EthData))]
    [JsonSerializable(typeof(BcvData))]
    [JsonSerializable(typeof(WallMeta))]
    [JsonSerializable(typeof(WallGallery))]
    [JsonSerializable(typeof(GalleryPhotoResult))]
    [JsonSerializable(typeof(MediaItem))]
    [JsonSerializable(typeof(MediaCache))]
    [JsonSerializable(typeof(VelvetHomeResult))]
    [JsonSerializable(typeof(List<MediaItem>))]
    [JsonSerializable(typeof(ProviderCacheEntry))]
    [JsonSerializable(typeof(ImageEnsureResult))]
    [JsonSerializable(typeof(VetroState))]
    [JsonSerializable(typeof(VetroActionResult))]
    [JsonSerializable(typeof(BootSnapshot))]
    [JsonSerializable(typeof(SyncAllResult))]
    [JsonSerializable(typeof(ItemDetails))]
    [JsonSerializable(typeof(List<PrefetchReq>))]
    [JsonSerializable(typeof(List<PrefetchHit>))]
    [JsonSerializable(typeof(WatchlistToggleResult))]
    [JsonSerializable(typeof(WatchlistDeltaResult))]
    [JsonSerializable(typeof(CacheStats))]
    [JsonSerializable(typeof(List<string>))]
    [JsonSerializable(typeof(List<CachedAppInfo>))]
    internal sealed partial class SettleJsonContext : JsonSerializerContext
    {
    }

    internal static class Store
    {
        private static volatile bool _dirsEnsured;

        public static string ResDir => Application.Current.DirectoryInfo.Resource;
        public static string DataDir => Application.Current.DirectoryInfo.Data;
        public static string PostersDir => Path.Combine(DataDir, "posters");

        private static void EnsureDirs()
        {
            if (_dirsEnsured) return;
            Directory.CreateDirectory(DataDir);
            Directory.CreateDirectory(PostersDir);
            _dirsEnsured = true;
        }

        public static AppConfig LoadConfig()
        {
            try
            {
                EnsureDirs();
                var p = Path.Combine(ResDir, "config.json");
                if (File.Exists(p))
                {
                    using var fs = File.OpenRead(p);
                    var cfg = JsonSerializer.Deserialize(fs, SettleJsonContext.Default.AppConfig);
                    if (cfg != null) return cfg;
                }
            }
            catch { }
            return new AppConfig();
        }

        public static T ReadJson<T>(string fileName, JsonTypeInfo<T> typeInfo) where T : class
        {
            try
            {
                var p = Path.Combine(DataDir, fileName);
                if (!File.Exists(p)) return null;
                using var fs = File.OpenRead(p);
                return JsonSerializer.Deserialize(fs, typeInfo);
            }
            catch { return null; }
        }

        public static void WriteJson<T>(string fileName, T val, JsonTypeInfo<T> typeInfo)
        {
            try
            {
                EnsureDirs();
                var p = Path.Combine(DataDir, fileName);
                var tmp = p + ".tmp";
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 4096))
                {
                    JsonSerializer.Serialize(fs, val, typeInfo);
                }
                File.Move(tmp, p, true);
            }
            catch { }
        }

        public static string BrandIcon(string fileName) => Path.Combine(ResDir, "brands", fileName);
        public static string UiAsset(string fileName) => Path.Combine(ResDir, "ui", fileName);
    }
}
