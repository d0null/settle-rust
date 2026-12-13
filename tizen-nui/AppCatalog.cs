using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Tizen.Applications;
using Tizen.NUI;

namespace SettleRust
{
    internal sealed class AppEntry
    {
        public string Id { get; set; } = "";
        public string PackageId { get; set; } = "";
        public string Label { get; set; } = "";
        public string IconPath { get; set; } = "";
        public Color Bg { get; set; } = new(0.11f, 0.13f, 0.17f, 1f);
        public string Kind { get; set; } = "app"; // "app" | "apps" | "sources"
    }

    internal sealed class AppCatalog
    {
        private static readonly Regex NoiseRe = new(
            @"service|worker|preview|promotion|plugin|sdk|daemon|agent|dummy|factory|e-?manual|adplayer|account|privacy|security|cmsWebApp|^ep[ -]",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex StoreIdRe = new(@"^[A-Za-z0-9]{10}\.[A-Za-z0-9_-]+$", RegexOptions.Compiled);
        private static readonly HashSet<string> Preloaded = new()
        {
            "org.tizen.netflix-app", "org.tizen.primevideo", "org.tizen.apple.apple-music",
            "org.tizen.browser", "com.samsung.tv.aria-video"
        };

        private static readonly string[] DefaultDockOrder =
        {
            "NuvioTV002.Nuvio",
            "fJLSz0Ik1d.NetUno",
            "MoonLightS.MoonlightWasm",
            "9Ur5IzDKqV.TizenYouTube",
            "VelvetTV01.Velvet"
        };

        private static readonly HttpClient SharedHttp = new() { Timeout = TimeSpan.FromMilliseconds(900) };
        private readonly AppConfig _cfg;
        public List<AppEntry> AllApps { get; private set; } = new();
        public List<string> DockIds { get; private set; } = new();

        public AppCatalog(AppConfig cfg)
        {
            _cfg = cfg;
            DockIds = Store.ReadJson<List<string>>("dock.json") ?? new List<string>(DefaultDockOrder);
            // Instant fallback entries before async Tizen query completes
            AllApps = BuildFallbackEntries();
        }

        private static List<AppEntry> BuildFallbackEntries() => new()
        {
            MakeDecorated("NuvioTV002.Nuvio", "Nuvio Legacy", "/opt/usr/apps/NuvioTV002/shared/res/NuvioTpk.png"),
            MakeDecorated("fJLSz0Ik1d.NetUno", "NetUno Go", "/opt/usr/apps/fJLSz0Ik1d/shared/res/fJLSz0Ik1d.NetUno.png"),
            MakeDecorated("MoonLightS.MoonlightWasm", "Moonlight", "/opt/usr/apps/MoonLightS/shared/res/MoonLightS.MoonlightWasm.png"),
            MakeDecorated("9Ur5IzDKqV.TizenYouTube", "YouTube", ""),
            MakeDecorated("VelvetTV01.Velvet", "Velvet", "/opt/usr/apps/VelvetTV01/shared/res/VelvetTV01.Velvet.png"),
            MakeDecorated("NuvioTV001.NuvioTV", "Nuvio TV", "/opt/usr/apps/NuvioTV001/shared/res/NuvioTV001.NuvioTV.png"),
            MakeDecorated("SettleTv01.Settle", "Settle Web", "/opt/usr/apps/SettleTv01/shared/res/SettleTv01.Settle.png")
        };

        public async Task RefreshInstalledAsync()
        {
            try
            {
                var infos = await ApplicationManager.GetInstalledApplicationsAsync();
                var list = new List<AppEntry>();
                foreach (var a in infos)
                {
                    if (a == null || string.IsNullOrEmpty(a.ApplicationId)) continue;
                    var id = a.ApplicationId;
                    if (id == VetroClient.NativeAppId) continue;
                    var name = a.Label ?? id;
                    bool keep = Preloaded.Contains(id) ||
                                (a.IsNoDisplay == false && StoreIdRe.IsMatch(id) && !NoiseRe.IsMatch(id + " " + name));
                    if (!keep) continue;
                    list.Add(MakeDecorated(id, name, a.IconPath ?? "", a.PackageId ?? ""));
                }
                if (list.Count > 0)
                {
                    list.Sort((x, y) => string.Compare(x.Label, y.Label, StringComparison.OrdinalIgnoreCase));
                    AllApps = list;
                }
            }
            catch { }
        }

        private static AppEntry MakeDecorated(string id, string rawName, string iconPath, string packageId = "")
        {
            var pkg = !string.IsNullOrEmpty(packageId) ? packageId : (id.Contains('.') ? id.Substring(0, id.IndexOf('.')) : id);
            var label = rawName.Split(new[] { " - ", " : ", " | " }, StringSplitOptions.None)[0].Trim();
            if (id.Contains("YouTube", StringComparison.OrdinalIgnoreCase) || label.Equals("YouTube", StringComparison.OrdinalIgnoreCase))
            {
                return new AppEntry { Id = id, PackageId = pkg, Label = "YouTube", IconPath = Store.BrandIcon("youtube.png"), Bg = new Color(0.11f, 0.12f, 0.15f, 1f) };
            }
            string resolvedIcon = ResolveIcon(id, iconPath);
            var bg = new Color(0.11f, 0.13f, 0.17f, 1f);
            if (id == "VelvetTV01.Velvet") bg = new Color(0.45f, 0.10f, 0.17f, 1f);
            else if (id.StartsWith("NuvioTV", StringComparison.OrdinalIgnoreCase)) bg = new Color(0.13f, 0.16f, 0.30f, 1f);
            else if (id.Contains("NetUno", StringComparison.OrdinalIgnoreCase)) bg = new Color(0.09f, 0.18f, 0.28f, 1f);
            else if (id.Contains("MoonLight", StringComparison.OrdinalIgnoreCase)) bg = new Color(0.13f, 0.15f, 0.22f, 1f);
            else if (id == "SettleTv01.Settle") bg = new Color(0.24f, 0.19f, 0.11f, 1f);
            return new AppEntry { Id = id, PackageId = pkg, Label = label, IconPath = resolvedIcon, Bg = bg };
        }

        public bool CanUninstall(AppEntry app)
        {
            if (app == null || app.Kind != "app" || string.IsNullOrEmpty(app.Id)) return false;
            if (app.Id == VetroClient.NativeAppId) return false;
            if (app.Id.Contains("vetro", StringComparison.OrdinalIgnoreCase)) return false;
            if (Preloaded.Contains(app.Id)) return false;
            if (app.Id.StartsWith("com.samsung.", StringComparison.OrdinalIgnoreCase) || app.Id.StartsWith("org.tizen.", StringComparison.OrdinalIgnoreCase)) return false;
            return StoreIdRe.IsMatch(app.Id);
        }

        private static string ResolveIcon(string id, string reported)
        {
            if (!string.IsNullOrEmpty(reported) && File.Exists(reported)) return reported;
            var pkg = id.Contains('.') ? id.Substring(0, id.IndexOf('.')) : id;
            foreach (var cand in new[]
            {
                $"/opt/usr/apps/{pkg}/shared/res/{id}.png",
                $"/opt/usr/apps/{pkg}/shared/res/{pkg}.png",
                $"/opt/usr/apps/{pkg}/shared/res/NuvioTpk.png",
                $"/opt/usr/apps/{pkg}/shared/res/icon.png"
            })
            {
                if (File.Exists(cand)) return cand;
            }
            return "";
        }

        public List<AppEntry> BuildDock()
        {
            var dock = new List<AppEntry>();
            foreach (var id in DockIds)
            {
                var found = AllApps.FirstOrDefault(a => a.Id == id);
                if (found != null && dock.All(x => x.Id != found.Id)) dock.Add(found);
                if (dock.Count >= 7) break;
            }
            if (dock.Count == 0) dock.AddRange(AllApps.Take(5));
            dock.Add(new AppEntry { Id = "__apps", Label = "Apps", Kind = "apps", IconPath = Store.BrandIcon("apps.png"), Bg = new Color(0.13f, 0.15f, 0.20f, 1f) });
            dock.Add(new AppEntry { Id = "__sources", Label = "Sources", Kind = "sources", IconPath = Store.BrandIcon("sources.png"), Bg = new Color(0.13f, 0.15f, 0.20f, 1f) });
            return dock;
        }

        public const int MaxDockApps = 7;

        public bool IsOnDock(string id) => DockIds.Contains(id);
        public int DockPosition(string id) => DockIds.IndexOf(id);

        private void SaveDock() => Store.WriteJson("dock.json", DockIds);

        public bool AddToDock(string id)
        {
            if (string.IsNullOrEmpty(id) || DockIds.Contains(id)) return false;
            if (DockIds.Count >= MaxDockApps) return false;
            DockIds.Add(id);
            SaveDock();
            return true;
        }

        public bool RemoveFromDock(string id)
        {
            if (!DockIds.Contains(id) || DockIds.Count <= 1) return false;
            DockIds.Remove(id);
            SaveDock();
            return true;
        }

        public bool ReplaceOnDock(int dockIndex, string newId)
        {
            if (dockIndex < 0 || dockIndex >= DockIds.Count || string.IsNullOrEmpty(newId)) return false;
            int existing = DockIds.IndexOf(newId);
            if (existing >= 0) DockIds.RemoveAt(existing);
            if (dockIndex >= DockIds.Count) DockIds.Add(newId);
            else DockIds[dockIndex] = newId;
            SaveDock();
            return true;
        }

        public bool MoveDockItem(int fromIndex, int toIndex)
        {
            if (fromIndex < 0 || fromIndex >= DockIds.Count || toIndex < 0 || toIndex >= DockIds.Count || fromIndex == toIndex) return false;
            var tmp = DockIds[fromIndex];
            DockIds[fromIndex] = DockIds[toIndex];
            DockIds[toIndex] = tmp;
            return true;
        }

        public void CommitDockOrder(List<string> ids)
        {
            if (ids == null || ids.Count == 0) return;
            DockIds = new List<string>(ids);
            SaveDock();
        }

        public void ResetDockToDefault()
        {
            DockIds = new List<string>(DefaultDockOrder);
            SaveDock();
        }

        public bool ToggleOnDock(string id)
        {
            if (DockIds.Contains(id)) return RemoveFromDock(id);
            if (DockIds.Count >= MaxDockApps) DockIds.RemoveAt(DockIds.Count - 1);
            return AddToDock(id);
        }

        public AppEntry FindById(string id) => AllApps.FirstOrDefault(a => a.Id == id);

        public bool Launch(string appId)
        {
            try
            {
                var ctl = new AppControl { ApplicationId = appId };
                AppControl.SendLaunchRequest(ctl);
                return true;
            }
            catch { return false; }
        }

        public async Task<bool> LaunchInVelvetAsync(MediaItem item)
        {
            if (item == null) return Launch("VelvetTV01.Velvet");
            var mediaId = item.Type == "live" && !string.IsNullOrEmpty(item.LiveId)
                ? "live_sports:" + item.LiveId
                : (item.Type == "tv" ? "series:" : "movie:") + item.Tmdb;
            // 1. Notify Velvet PC server (/api/v1/deeplink) if pcUrl is configured
            try
            {
                if (!string.IsNullOrWhiteSpace(_cfg.PcUrl) && Uri.TryCreate(_cfg.PcUrl, UriKind.Absolute, out var pcUri) && !string.IsNullOrEmpty(pcUri.Host))
                {
                    var payload = JsonSerializer.Serialize(new { media_id = mediaId, title = item.Title ?? "", type = item.Type ?? "movie", tmdb = item.Tmdb });
                    using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                    await SharedHttp.PostAsync($"http://{pcUri.Host}:7421/api/v1/deeplink", content);
                }
            }
            catch { }

            // 2. Also attach Tizen AppControl ExtraData directly
            try
            {
                var ctl = new AppControl { ApplicationId = "VelvetTV01.Velvet" };
                ctl.ExtraData.Add("velvet_media_id", mediaId);
                ctl.ExtraData.Add("velvet_title", item.Title ?? "");
                ctl.ExtraData.Add("velvet_type", item.Type ?? "movie");
                ctl.ExtraData.Add("velvet_tmdb", item.Tmdb.ToString());
                AppControl.SendLaunchRequest(ctl);
                return true;
            }
            catch
            {
                return Launch("VelvetTV01.Velvet");
            }
        }

        public bool LaunchInNuvio(MediaItem item)
        {
            if (item == null) return false;
            var typeStr = item.Type == "tv" ? "series" : "movie";
            foreach (var na in _cfg.Nuvio.Apps)
            {
                if (AllApps.All(a => a.Id != na.AppId)) continue;
                try
                {
                    var link = na.Link.Replace("{type}", typeStr).Replace("{tmdb}", item.Tmdb.ToString());
                    var ctl = new AppControl
                    {
                        ApplicationId = na.AppId,
                        Operation = _cfg.Nuvio.Operation
                    };
                    ctl.ExtraData.Add(_cfg.Nuvio.Key, link);
                    AppControl.SendLaunchRequest(ctl);
                    return true;
                }
                catch { }
            }
            return Launch("NuvioTV002.Nuvio") || Launch("NuvioTV001.NuvioTV");
        }
    }
}
