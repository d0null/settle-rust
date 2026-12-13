using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace SettleRust
{
    internal sealed class VetroState
    {
        public bool Online { get; set; }
        public int Brightness { get; set; } = -1;
        public int PictureMode { get; set; } = -1;
        public int SoundMode { get; set; } = -1;
        public int FreeMemMb { get; set; } = -1;
        public string HomeAppId { get; set; } = "";
    }

    internal sealed class VetroClient
    {
        private const string AVOC = "busctl --system call org.tizen.tv.avoc /org/tizen/tv/avoc org.tizen.tv.avoc.AvOutputControl ";
        private const string ICON_DIR = "/usr/apps/com.samsung.tv.theme-resource/shared/res/org.tizen.menu/Settings_Popup/device_icon/";
        public const string NativeAppId = "SettleRs01.Native";
        public const string WebAppId = "SettleTv01.Settle";

        private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(45) };
        private readonly string[] _hosts;
        private readonly int _port;
        private string _activeBase;

        public VetroClient(ControlCenterCfg cfg)
        {
            _port = cfg.VetroPort > 0 ? cfg.VetroPort : 8099;
            var list = new List<string>();
            if (!string.IsNullOrWhiteSpace(cfg.VetroHost)) list.Add(cfg.VetroHost.Trim());
            // Auto-discover TV's own LAN IPv4 addresses (some Tizen 9/10 TVs block 127.0.0.1 loopback)
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        var ip = ua.Address.ToString();
                        if (!ip.StartsWith("127.") && !ip.StartsWith("169.254.") && !list.Contains(ip))
                            list.Add(ip);
                    }
                }
            }
            catch { }
            if (!list.Contains("127.0.0.1")) list.Add("127.0.0.1");
            _hosts = list.ToArray();
        }

        private async Task<string> EnsureBaseAsync()
        {
            if (_activeBase != null) return _activeBase;
            foreach (var h in _hosts)
            {
                var b = $"http://{h}:{_port}";
                try
                {
                    using var content = new StringContent("{\"cmd\":\"true\"}", Encoding.UTF8, "text/plain");
                    using var resp = await _http.PostAsync(b + "/exec", content);
                    if (resp.IsSuccessStatusCode)
                    {
                        _activeBase = b;
                        return b;
                    }
                }
                catch { }
            }
            return null;
        }

        public async Task<(bool Ok, string Output)> ExecAsync(string cmd)
        {
            var b = await EnsureBaseAsync();
            if (b == null) return (false, "");
            try
            {
                var body = JsonSerializer.Serialize(new { cmd });
                using var content = new StringContent(body, Encoding.UTF8, "text/plain");
                using var resp = await _http.PostAsync(b + "/exec", content);
                if (!resp.IsSuccessStatusCode) return (false, "");
                var text = await resp.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(text);
                var ok = doc.RootElement.TryGetProperty("ok", out var okEl) && okEl.GetBoolean();
                var outStr = doc.RootElement.TryGetProperty("output", out var outEl) ? (outEl.GetString() ?? "") : "";
                return (ok, outStr);
            }
            catch { _activeBase = null; return (false, ""); }
        }

        /// Switches Vetro's Custom Launcher (/dock enableCustom) AND any /remap rule to targetAppId.
        public async Task<(bool Ok, string Message)> SetDefaultHomeAsync(string targetAppId)
        {
            var b = await EnsureBaseAsync();
            if (b == null) return (false, "Vetro unreachable");

            bool dockOk = false;
            string dockMsg = "";

            // 1. Primary path: Vetro Custom Launcher API (POST /dock { action: "enableCustom", appId })
            try
            {
                var dockPayload = JsonSerializer.Serialize(new { action = "enableCustom", appId = targetAppId });
                using var dockContent = new StringContent(dockPayload, Encoding.UTF8, "application/json");
                using var dockResp = await _http.PostAsync(b + "/dock", dockContent);
                var dockBody = await dockResp.Content.ReadAsStringAsync();
                if (dockResp.IsSuccessStatusCode)
                {
                    dockOk = true;
                    dockMsg = $"Botón Home → {(targetAppId == NativeAppId ? "Settle Rust" : "Settle Web")}";
                }
                else
                {
                    // Try extracting error field from Vetro JSON response
                    try
                    {
                        using var doc = JsonDocument.Parse(dockBody);
                        if (doc.RootElement.TryGetProperty("error", out var errEl))
                            dockMsg = errEl.GetString() ?? $"HTTP {(int)dockResp.StatusCode}";
                    }
                    catch { dockMsg = $"dock HTTP {(int)dockResp.StatusCode}"; }
                }
            }
            catch (Exception ex)
            {
                dockMsg = ex.Message;
            }

            // 2. Also update any /remap rule that points to Settle (in case user mapped a button there too)
            bool remapChanged = false;
            try
            {
                var raw = await _http.GetStringAsync(b + "/remap");
                var root = JsonNode.Parse(raw);
                if (root != null)
                {
                    var otherId = targetAppId == NativeAppId ? WebAppId : NativeAppId;
                    void Walk(JsonNode node)
                    {
                        if (node is JsonObject obj)
                        {
                            var keys = new List<string>();
                            foreach (var kv in obj) keys.Add(kv.Key);
                            foreach (var k in keys)
                            {
                                var child = obj[k];
                                if (child is JsonValue val && val.TryGetValue<string>(out var s))
                                {
                                    if (s == otherId) { obj[k] = targetAppId; remapChanged = true; }
                                    else if (s.Contains(otherId)) { obj[k] = s.Replace(otherId, targetAppId); remapChanged = true; }
                                }
                                else if (child != null) Walk(child);
                            }
                        }
                        else if (node is JsonArray arr)
                        {
                            for (int i = 0; i < arr.Count; i++)
                            {
                                var child = arr[i];
                                if (child is JsonValue val && val.TryGetValue<string>(out var s) && s.Contains(otherId))
                                {
                                    arr[i] = s.Replace(otherId, targetAppId);
                                    remapChanged = true;
                                }
                                else if (child != null) Walk(child);
                            }
                        }
                    }
                    Walk(root);
                    if (remapChanged)
                    {
                        using var content = new StringContent(root.ToJsonString(), Encoding.UTF8, "application/json");
                        await _http.PostAsync(b + "/remap", content);
                    }
                }
            }
            catch { }

            if (dockOk) return (true, dockMsg);
            if (remapChanged) return (true, $"Remap → {targetAppId}");
            return (false, string.IsNullOrEmpty(dockMsg) ? "Vetro no cambió el launcher" : dockMsg);
        }

        public async Task<string> GetHomeTargetAsync()
        {
            var b = await EnsureBaseAsync();
            if (b == null) return "";
            try
            {
                var raw = await _http.GetStringAsync(b + "/dock");
                using var doc = JsonDocument.Parse(raw);
                if (doc.RootElement.TryGetProperty("customApp", out var ca) && ca.ValueKind == JsonValueKind.String)
                {
                    var s = ca.GetString() ?? "";
                    if (!string.IsNullOrEmpty(s)) return s;
                }
            }
            catch { }
            try
            {
                var raw = await _http.GetStringAsync(b + "/remap");
                if (raw.Contains(NativeAppId)) return NativeAppId;
                if (raw.Contains(WebAppId)) return WebAppId;
            }
            catch { }
            return "";
        }

        public async Task<VetroState> ReadControlStateAsync()
        {
            var st = new VetroState();
            var cmd =
                "echo BRI $(" + AVOC + "GetBacklight i 0 2>/dev/null); " +
                "echo PMD $(" + AVOC + "GetPictureMode i 0 2>/dev/null); " +
                "echo SMD $(" + AVOC + "GetSoundMode u 0 2>/dev/null); " +
                "grep MemAvailable /proc/meminfo 2>/dev/null";
            var (ok, outStr) = await ExecAsync(cmd);
            st.Online = ok;
            if (!ok) return st;

            st.Brightness = ParseAvoc(outStr, "BRI");
            st.PictureMode = ParseAvoc(outStr, "PMD");
            st.SoundMode = ParseAvoc(outStr, "SMD");
            var mm = Regex.Match(outStr, @"MemAvailable:\s+(\d+)");
            if (mm.Success && int.TryParse(mm.Groups[1].Value, out var kb)) st.FreeMemMb = kb / 1024;
            st.HomeAppId = await GetHomeTargetAsync();
            return st;
        }

        private static int ParseAvoc(string text, string tag)
        {
            var m = Regex.Match(text, "^" + tag + @"\s+\S+\s+(-?\d+)\s+0\b", RegexOptions.Multiline);
            return m.Success && int.TryParse(m.Groups[1].Value, out var v) ? v : -1;
        }

        public Task<(bool, string)> SetBrightnessAsync(int val) =>
            ExecAsync(AVOC + $"SetBacklight ii {Math.Clamp(val, 0, 50)} 1 2>&1");

        public Task<(bool, string)> SetPictureModeAsync(int code) =>
            ExecAsync(AVOC + $"SetPictureMode ii {code} 1 2>&1");

        public Task<(bool, string)> SetSoundModeAsync(int code) =>
            ExecAsync(AVOC + $"SetSoundMode uu -- {code} 1 2>&1");

        public Task<(bool, string)> SwitchInputAsync(int type, string label)
        {
            var safe = Regex.Replace(label ?? "HDMI", @"[^A-Za-z0-9 +-]", "");
            var icon = ICON_DIR + (type >= 13 && type <= 16 ? $"r_icon_device_s_hdmi{type - 12}" : "r_icon_device_s_tv") + ".webp";
            var cmd = $"app_launcher -s org.tizen.tv-viewer change_source '{type}' sourceType '{type}' sourceName '{safe}' sourceIcon '{icon}' __K_EX_LAUNCH_REQUESTOR 'user' 2>&1";
            return ExecAsync(cmd);
        }

        public Task<(bool, string)> SleepNowAsync() =>
            ExecAsync("/usr/bin/input_keyevent XF86PowerOff 2>&1");

        public Task<(bool, string)> SleepInMinutesAsync(int mins) =>
            ExecAsync($"(sleep {Math.Clamp(mins, 1, 240) * 60}; /usr/bin/input_keyevent XF86PowerOff) > /dev/null 2>&1 < /dev/null & echo OK");

        public Task<(bool, string)> LaunchAppAsync(string appId)
        {
            if (!Regex.IsMatch(appId ?? "", @"^[A-Za-z0-9._-]+$")) return Task.FromResult((false, "bad id"));
            return ExecAsync($"app_launcher -s {appId} 2>&1");
        }

        public Task<(bool, string)> KillAppAsync(string appId)
        {
            if (!Regex.IsMatch(appId ?? "", @"^[A-Za-z0-9._-]+$")) return Task.FromResult((false, "bad id"));
            return ExecAsync($"app_launcher -k {appId} 2>&1");
        }

        public async Task<(bool, string)> UninstallAppAsync(string pkgId, string appId)
        {
            if (!Regex.IsMatch(pkgId ?? "", @"^[A-Za-z0-9._-]+$") || !Regex.IsMatch(appId ?? "", @"^[A-Za-z0-9._-]+$"))
                return (false, "bad package id");

            // 1. Primary path: Vetro's official POST /components/action { appId, action: "uninstall" }
            var b = await EnsureBaseAsync();
            if (b != null)
            {
                try
                {
                    var payload = JsonSerializer.Serialize(new { appId, action = "uninstall" });
                    using var content = new StringContent(payload, Encoding.UTF8, "application/json");
                    using var resp = await _http.PostAsync(b + "/components/action", content);
                    var body = await resp.Content.ReadAsStringAsync();
                    if (resp.IsSuccessStatusCode)
                    {
                        using var doc = JsonDocument.Parse(body);
                        if (doc.RootElement.TryGetProperty("ok", out var okEl) && okEl.GetBoolean())
                            return (true, "uninstalled via Vetro");
                    }
                }
                catch { }
            }

            // 2. Fallback: direct root pkgcmd / vd_appuninstall via /exec
            var cmd = $"pkgcmd -u -n {pkgId} 2>&1; r=$?; echo pkgcmd_exit_$r; " +
                      $"if [ $r -ne 0 ] && command -v vd_appuninstall >/dev/null 2>&1; then vd_appuninstall {appId} 2>&1; echo vd_exit_$?; fi";
            return await ExecAsync(cmd);
        }

        public async Task<List<string>> GetRunningAppIdsAsync()
        {
            var outList = new List<string>();
            var (ok, txt) = await ExecAsync("app_launcher -S 2>&1");
            if (!ok) return outList;
            foreach (Match m in Regex.Matches(txt, @"\b([A-Za-z0-9]{10}\.[A-Za-z0-9_-]+|org\.tizen\.[A-Za-z0-9_-]+)\b"))
            {
                var id = m.Groups[1].Value;
                if (id == NativeAppId || id.Contains("vetro", StringComparison.OrdinalIgnoreCase) ||
                    id.Contains("tv-viewer", StringComparison.OrdinalIgnoreCase)) continue;
                if (!outList.Contains(id)) outList.Add(id);
            }
            return outList;
        }
    }
}
