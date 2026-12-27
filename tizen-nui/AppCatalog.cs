using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        public string Kind { get; set; } = "app"; // "app" | "search" | "apps" | "sources"
    }

    /// Zero-Regex, zero-HttpClient app catalog delegating filtering & Velvet deeplink to Rust (`libsettle.so`).
    internal sealed class AppCatalog
    {
        private static readonly string[] DefaultDockOrder =
        {
            "VelvetTV01.Velvet",
            "vFZroxtuNO.NuvioTV",
            "fJLSz0Ik1d.NetUno",
            "MoonLightS.MoonlightWasm",
            "9Ur5IzDKqV.TizenYouTube"
        };

        private readonly AppConfig _cfg;
        private readonly Dictionary<string, AppEntry> _byId = new(StringComparer.Ordinal);
        public List<AppEntry> AllApps { get; private set; } = new();
        public List<string> DockIds { get; private set; } = new();
        public int AppsVersion { get; private set; } = 1;

        public AppCatalog(AppConfig cfg)
        {
            _cfg = cfg;
            DockIds = Store.ReadJson("dock.json", SettleJsonContext.Default.ListString) ?? new List<string>(DefaultDockOrder);
            var cached = Store.ReadJson("apps_cache.json", SettleJsonContext.Default.ListCachedAppInfo);
            if (cached != null && cached.Count > 0)
            {
                var hydrated = new List<AppEntry>(cached.Count);
                foreach (var c in cached)
                    if (!string.IsNullOrEmpty(c.Id))
                        hydrated.Add(MakeDecorated(c.Id, c.Label ?? c.Id, c.IconPath ?? "", c.PackageId ?? ""));
                SetAllApps(hydrated.Count > 0 ? hydrated : BuildFallbackEntries());
            }
            else
            {
                SetAllApps(BuildFallbackEntries());
            }
        }

        private void SetAllApps(List<AppEntry> list)
        {
            AllApps = list;
            _byId.Clear();
            foreach (var app in list)
                if (!string.IsNullOrEmpty(app.Id)) _byId[app.Id] = app;
            AppsVersion++;
        }

        private static List<AppEntry> BuildFallbackEntries() => new()
        {
            MakeDecorated("VelvetTV01.Velvet", "Velvet", "/opt/usr/apps/VelvetTV01/shared/res/VelvetTV01.Velvet.png"),
            MakeDecorated("vFZroxtuNO.NuvioTV", "Nuvio", "/opt/usr/apps/vFZroxtuNO/shared/res/vFZroxtuNO.NuvioTV.png"),
            MakeDecorated("fJLSz0Ik1d.NetUno", "NetUno Go", "/opt/usr/apps/fJLSz0Ik1d/shared/res/fJLSz0Ik1d.NetUno.png"),
            MakeDecorated("MoonLightS.MoonlightWasm", "Moonlight", "/opt/usr/apps/MoonLightS/shared/res/MoonLightS.MoonlightWasm.png"),
            MakeDecorated("9Ur5IzDKqV.TizenYouTube", "YouTube", "")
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
                    var name = a.Label ?? id;
                    if (!NativeRust.ShouldKeepApp(id, name, a.IsNoDisplay)) continue;
                    list.Add(MakeDecorated(id, name, a.IconPath ?? "", a.PackageId ?? ""));
                }
                if (list.Count > 0)
                {
                    list.Sort((x, y) => string.Compare(x.Label, y.Label, StringComparison.OrdinalIgnoreCase));
                    SetAllApps(list);
                    var snap = new List<CachedAppInfo>(list.Count);
                    foreach (var a in list)
                        snap.Add(new CachedAppInfo { Id = a.Id, PackageId = a.PackageId, Label = a.Label, IconPath = a.IconPath });
                    Store.WriteJson("apps_cache.json", snap, SettleJsonContext.Default.ListCachedAppInfo);
                }
            }
            catch { }
        }

        private static AppEntry MakeDecorated(string id, string rawName, string iconPath, string packageId = "")
        {
            var pkg = !string.IsNullOrEmpty(packageId) ? packageId : (id.Contains('.') ? id.Substring(0, id.IndexOf('.')) : id);
            var label = NativeRust.CleanAppLabel(rawName);
            if (id.Contains("YouTube", StringComparison.OrdinalIgnoreCase) || label.Equals("YouTube", StringComparison.OrdinalIgnoreCase))
            {
                return new AppEntry { Id = id, PackageId = pkg, Label = "YouTube", IconPath = Store.BrandIcon("youtube.png"), Bg = new Color(0.11f, 0.12f, 0.15f, 1f) };
            }
            string resolvedIcon = ResolveIcon(id, iconPath);
            var bg = new Color(0.11f, 0.13f, 0.17f, 1f);
            if (id == "VelvetTV01.Velvet") bg = new Color(0.45f, 0.10f, 0.17f, 1f);
            else if (id.Contains("Nuvio", StringComparison.OrdinalIgnoreCase)) bg = new Color(0.13f, 0.16f, 0.30f, 1f);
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
            if (NativeRust.IsPreloadedApp(app.Id)) return false;
            if (app.Id.StartsWith("com.samsung.", StringComparison.OrdinalIgnoreCase) || app.Id.StartsWith("org.tizen.", StringComparison.OrdinalIgnoreCase)) return false;
            return NativeRust.IsStoreId(app.Id);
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
            var dock = new List<AppEntry>(MaxDockApps + 3);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in DockIds)
            {
                if (_byId.TryGetValue(id, out var found) && seen.Add(found.Id))
                    dock.Add(found);
                if (dock.Count >= MaxDockApps) break;
            }
            if (dock.Count == 0) dock.AddRange(AllApps.Take(5));
            dock.Add(new AppEntry { Id = "__search", Label = "Search", Kind = "search", IconPath = Store.BrandIcon("search.png"), Bg = new Color(0.13f, 0.15f, 0.20f, 1f) });
            dock.Add(new AppEntry { Id = "__apps", Label = "Apps", Kind = "apps", IconPath = Store.BrandIcon("apps.png"), Bg = new Color(0.13f, 0.15f, 0.20f, 1f) });
            dock.Add(new AppEntry { Id = "__sources", Label = "Sources", Kind = "sources", IconPath = Store.BrandIcon("sources.png"), Bg = new Color(0.13f, 0.15f, 0.20f, 1f) });
            return dock;
        }

        public const int MaxDockApps = 6;

        public bool IsOnDock(string id) => DockIds.Contains(id);
        public int DockPosition(string id) => DockIds.IndexOf(id);
        private void SaveDock() => Store.WriteJson("dock.json", DockIds, SettleJsonContext.Default.ListString);

        public bool AddToDock(string id)
        {
            if (string.IsNullOrEmpty(id) || DockIds.Contains(id) || DockIds.Count >= MaxDockApps) return false;
            DockIds.Add(id); SaveDock(); return true;
        }

        public bool RemoveFromDock(string id)
        {
            if (!DockIds.Contains(id) || DockIds.Count <= 1) return false;
            DockIds.Remove(id); SaveDock(); return true;
        }

        public bool ReplaceOnDock(int dockIndex, string newId)
        {
            if (dockIndex < 0 || dockIndex >= DockIds.Count || string.IsNullOrEmpty(newId)) return false;
            int existing = DockIds.IndexOf(newId);
            if (existing >= 0) DockIds.RemoveAt(existing);
            if (dockIndex >= DockIds.Count) DockIds.Add(newId);
            else DockIds[dockIndex] = newId;
            SaveDock(); return true;
        }

        public bool MoveDockItem(int fromIndex, int toIndex)
        {
            if (fromIndex < 0 || fromIndex >= DockIds.Count || toIndex < 0 || toIndex >= DockIds.Count || fromIndex == toIndex) return false;
            (DockIds[fromIndex], DockIds[toIndex]) = (DockIds[toIndex], DockIds[fromIndex]);
            return true;
        }

        public void CommitDockOrder(List<string> ids)
        {
            if (ids == null || ids.Count == 0) return;
            DockIds = new List<string>(ids); SaveDock();
        }

        public void ResetDockToDefault() { DockIds = new List<string>(DefaultDockOrder); SaveDock(); }
        public AppEntry FindById(string id) => !string.IsNullOrEmpty(id) && _byId.TryGetValue(id, out var entry) ? entry : null;

        public bool Launch(string appId)
        {
            try { AppControl.SendLaunchRequest(new AppControl { ApplicationId = appId }); return true; }
            catch { return false; }
        }

        public async Task<bool> LaunchInVelvetAsync(MediaItem item)
        {
            if (item == null) return Launch("VelvetTV01.Velvet");
            var mediaId = !string.IsNullOrEmpty(item.VelvetId)
                ? item.VelvetId
                : (item.Type == "live" && !string.IsNullOrEmpty(item.LiveId)
                    ? "live_sports:" + item.LiveId
                    : (item.Type == "tv" ? "series:" : "movie:") + item.Tmdb);

            if (!string.IsNullOrWhiteSpace(_cfg.PcUrl) && Uri.TryCreate(_cfg.PcUrl, UriKind.Absolute, out var pcUri) && !string.IsNullOrEmpty(pcUri.Host))
            {
                var vBase = $"http://{pcUri.Host}:7421";
                await Task.Run(() => NativeRust.VelvetDeeplink(vBase, mediaId, item.Title ?? "", item.Type ?? "movie", item.Tmdb));
            }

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
            catch { return Launch("VelvetTV01.Velvet"); }
        }

        public bool LaunchInNuvio(MediaItem item)
        {
            if (item == null) return false;
            var typeStr = item.Type == "tv" ? "series" : "movie";
            foreach (var na in _cfg.Nuvio.Apps)
            {
                if (!_byId.ContainsKey(na.AppId)) continue;
                try
                {
                    var link = na.Link.Replace("{type}", typeStr).Replace("{tmdb}", item.Tmdb.ToString());
                    var ctl = new AppControl { ApplicationId = na.AppId, Operation = _cfg.Nuvio.Operation };
                    ctl.ExtraData.Add(_cfg.Nuvio.Key, link);
                    AppControl.SendLaunchRequest(ctl);
                    return true;
                }
                catch { }
            }
            return Launch("vFZroxtuNO.NuvioTV");
        }
    }
}
