using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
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

    internal static class Store
    {
        public static readonly JsonSerializerOptions JsonOpts = new()
        {
            PropertyNameCaseInsensitive = true,
            WriteIndented = false
        };

        public static string ResDir => Application.Current.DirectoryInfo.Resource;
        public static string DataDir => Application.Current.DirectoryInfo.Data;
        public static string PostersDir => Path.Combine(DataDir, "posters");

        public static AppConfig LoadConfig()
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                Directory.CreateDirectory(PostersDir);
                var p = Path.Combine(ResDir, "config.json");
                if (File.Exists(p))
                {
                    var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(p), JsonOpts);
                    if (cfg != null) return cfg;
                }
            }
            catch { }
            return new AppConfig();
        }

        public static T ReadJson<T>(string fileName) where T : class
        {
            try
            {
                var p = Path.Combine(DataDir, fileName);
                if (!File.Exists(p)) return null;
                return JsonSerializer.Deserialize<T>(File.ReadAllText(p), JsonOpts);
            }
            catch { return null; }
        }

        public static void WriteJson<T>(string fileName, T val)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                var p = Path.Combine(DataDir, fileName);
                var tmp = p + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(val, JsonOpts));
                File.Move(tmp, p, true);
            }
            catch { }
        }

        public static string BrandIcon(string fileName) => Path.Combine(ResDir, "brands", fileName);
    }
}
