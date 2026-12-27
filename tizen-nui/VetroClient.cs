using System;
using System.Collections.Generic;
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
        public bool YouTubeAdFree { get; set; }
        public string YouTubeLabel { get; set; } = "";
    }

    /// Thin async facade over native Rust Vetro hardware controller (`src/vetro.rs`).
    /// Zero HttpClient, zero Regex, zero JsonNode allocations in .NET!
    internal sealed class VetroClient
    {
        public const string NativeAppId = "SettleRs01.Native";
        public const string WebAppId = "SettleTv01.Settle";

        public VetroClient(ControlCenterCfg cfg)
        {
            NativeRust.VetroInit(cfg?.VetroHost ?? "", cfg?.VetroPort > 0 ? cfg.VetroPort : 8099);
        }

        public static bool IsYouTubeApp(string appId) =>
            !string.IsNullOrEmpty(appId) &&
            (appId.Equals("9Ur5IzDKqV.TizenYouTube", StringComparison.OrdinalIgnoreCase) ||
             appId.Equals("com.samsung.tv.cobalt-yt", StringComparison.OrdinalIgnoreCase));

        private static (bool, string) ToPair(VetroActionResult r) => (r?.Ok ?? false, r?.Message ?? "");

        public Task<(bool Ok, string Message)> SetDefaultHomeAsync(string targetAppId) =>
            Task.Run(() => ToPair(NativeRust.VetroSetHome(targetAppId)));

        public Task<VetroState> ReadControlStateAsync() =>
            Task.Run(() => NativeRust.VetroReadState());

        public Task<(bool, string)> SetBrightnessAsync(int val) =>
            Task.Run(() => ToPair(NativeRust.VetroSetBacklight(val)));

        public Task<(bool, string)> SetPictureModeAsync(int code) =>
            Task.Run(() => ToPair(NativeRust.VetroSetPictureMode(code)));

        public Task<(bool, string)> SetSoundModeAsync(int code) =>
            Task.Run(() => ToPair(NativeRust.VetroSetSoundMode(code)));

        public Task<(bool, string)> ApplyCinemaSceneAsync(int backlight, int pictureMode, int soundMode) =>
            Task.Run(() => ToPair(NativeRust.VetroApplyScene(backlight, pictureMode, soundMode)));

        public Task<(bool, string)> SwitchInputAsync(int type, string label) =>
            Task.Run(() => ToPair(NativeRust.VetroSwitchInput(type, label)));

        public Task<(bool, string)> SleepNowAsync() =>
            Task.Run(() => ToPair(NativeRust.VetroSleep(0)));

        public Task<(bool, string)> SleepInMinutesAsync(int mins) =>
            Task.Run(() => ToPair(NativeRust.VetroSleep(mins)));

        public Task<(bool Ok, string Note)> LaunchAdFreeYouTubeAsync() =>
            Task.Run(() => ToPair(NativeRust.VetroLaunchYouTube()));

        public Task<(bool, string)> LaunchAppAsync(string appId) =>
            Task.Run(() => ToPair(NativeRust.VetroLaunchApp(appId)));

        public Task<(bool, string)> KillAppAsync(string appId) =>
            Task.Run(() => ToPair(NativeRust.VetroKillApp(appId)));

        public Task<(bool Ok, string Output)> UninstallAppAsync(string pkgId, string appId) =>
            Task.Run(() => ToPair(NativeRust.VetroUninstallApp(pkgId, appId)));

        public Task<List<string>> GetRunningAppIdsAsync() =>
            Task.Run(() => NativeRust.VetroRunningApps());
    }
}
