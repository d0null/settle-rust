# Settle Rust

![Settle Rust Home Screen](docs/preview.png)

A native, ultra-fast home screen launcher for **Samsung Tizen TVs (Tizen 8 / 9 / 10)** — inspired by [Settle](https://github.com/SherrySingh03/settle), rebuilt without Chromium using **Rust (`libsettle.so`) + .NET 8 Tizen NUI (DALi GPU)**.

- **~41 MB RAM** (vs ~140+ MB for Chromium-based WebView launchers)
- **Instant cold boot & Home wake** on 1 GB RAM ARMv7 TVs (`mt5876` and similar)
- **100% native GPU rendering** at 1920×1080 via Tizen NUI (`net8.0-tizen8.0`)

---

## Features

- **Ambient Home Screen:** Daily Unsplash wallpaper cached to disk, clock & date, Open-Meteo current weather + 3-day forecast, live ETH/USD & BCV tickers, optional PC Ready indicator, Surprise Me pick, and Full-Screen Clock (**▲**).
- **Native App Dock & Hold-OK Editing:**
  - Real installed Tizen app icons + bundled icons for YouTube, All Apps, and Sources.
  - **Hold OK (0.5 s)** on any app in the Dock to **Move** it directly (`◀`/`▶` + `OK`).
  - **Hold OK (0.5 s)** or press **Blue** in **All Apps** to **Add**, **Replace**, **Remove**, **Uninstall** (via Vetro `/components/action`), or **Reset** the dock.
- **TMDB Discovery & Live Events Rails (▼):**
  - *Series this week*, *Movies this week*, optional *Live Events* (from Velvet `/live-sports/catalog` with local start times), and local *Watchlist* with disk-cached posters (LRU 60) and automatic GPU texture release in background (`OnPause`).
  - **Live Watch Providers pill** per region (*Prime Video*, *fuboTV*, *Netflix*, *YouTube · Rent*, *Not streaming*) directly below every poster, in the hero bar, and in Details — cached to disk for instant Frame-0 display.
  - **Deep-link launch** straight into **Nuvio** (`nuvio-legacy://` / `nuvio://`) or **Velvet** (direct movie, series, or live sports event via `AppControl` + LAN handoff).
- **Vetro Integration (Control Center & Default Home):**
  - **Red** (or double **Play/Pause** / **Menu**): Control Center (Sleep, Brightness, Picture Mode, Sound Mode, Input Sources, RAM monitor, Refresh wallpaper/TMDB, and 1-click **Default Home Launcher** toggle via Vetro `POST /dock`).
  - **Green**: Open Apps Switcher to jump between or kill background apps.

---

## Quick Install (Prebuilt `.tpk`)

1. Download the latest `SettleRs01-x.y.z.tpk` from [**Releases**](../../releases).
2. Enable **Developer Mode** on your Samsung TV (or use [Apps2Samsung](https://github.com/Apps2Samsung/Apps2Samsung) / `apps2samsung-cli`).
3. Install the `.tpk` with a **Partner** certificate:
   ```bash
   apps2samsung-cli install SettleRs01-1.0.0.tpk --tv <TV_IP> --partner
   ```
4. Launch **Settle Rust** (`SettleRs01.Native`).
   - If [Vetro](https://github.com/andrearicci93/vetro) is installed on your TV, Settle Rust automatically registers itself as your custom Home launcher via Vetro's `/dock` API (you can switch back anytime from the Control Center).

> **Note on API keys:** The prebuilt Release `.tpk` ships **without** personal API keys. Out of the box, the clock, dock, All Apps, Sources, Control Center, and weather work immediately. To enable **TMDB movie/series rails**, **Watch Providers**, and **daily Unsplash wallpapers**, add your own free API keys in `tizen-nui/res/config.json` and build from source below.

---

## Configure & Build from Source

### 1. Create your config
Copy the template and add your own location and free API keys ([TMDB](https://www.themoviedb.org/settings/api), [Unsplash](https://unsplash.com/developers)):
```bash
cp tizen-nui/res/config.example.json tizen-nui/res/config.json
```
Edit `tizen-nui/res/config.json`:
- `region`: ISO country code for TMDB Watch Providers (e.g. `"US"`, `"ES"`, `"MX"`, `"VE"`).
- `weather`: your `latitude`, `longitude`, `label`, and `timezone` (`"auto"` works automatically).
- `keys.tmdb` & `keys.unsplash`: your API keys (`config.json` is gitignored).
- `controlCenter.vetroHost`: optional TV IP if loopback `127.0.0.1` is blocked on your Tizen firmware.
- `pcUrl`: optional HTTP endpoint (e.g. Sunshine `http://<PC_IP>:47989/serverinfo`) for the **PC Ready** pill.

### 2. Prerequisites
- **Rust** with target `armv7-unknown-linux-gnueabi` (Samsung Tizen TVs use ARMv7 **armel** softfp, `/lib/ld-linux.so.3`):
  ```bash
  rustup target add armv7-unknown-linux-gnueabi
  ```
- **Zig** (used as the `arm-linux-gnueabi.2.28` cross-linker via `zig-cc-armv7.cmd`).
- **.NET 8 SDK** + Samsung Tizen workload:
  ```bash
  dotnet workload install tizen
  ```

### 3. Build the Rust library & `.tpk`
```bash
# 1. Cross-compile libsettle.so (ARMv7 armel)
cargo build --release --target armv7-unknown-linux-gnueabi
cp target/armv7-unknown-linux-gnueabi/release/libsettle.so tizen-nui/lib/libsettle.so

# 2. Build the Tizen NUI .tpk
cd tizen-nui
dotnet build -c Release
```
The output package is generated at:
`tizen-nui/bin/Release/net8.0-tizen8.0/SettleRs01-1.0.0.tpk`

---

## Remote Controls

| Key | Action |
|---|---|
| `◀` / `▶` / `OK` | Navigate Dock & launch apps |
| **Hold `OK` (0.5 s)** on Dock | Move app position directly (`◀`/`▶` + `OK`) |
| **Hold `OK`** or **Blue** in All Apps | Add, Replace, Remove, or Uninstall apps |
| `▲` | Full-Screen Clock (or *Surprise me* from the last dock slot) |
| `▼` | TMDB Series / Movies / Watchlist rails |
| **Red** / double `Play/Pause` / `Menu` | Control Center (via Vetro) |
| **Green** | Open Apps Switcher (via Vetro) |

---

## Credits & License

Settle Rust is licensed under the **MIT License** (see [LICENSE](LICENSE)).

- Design, UX, and TV control patterns inspired by [**Settle**](https://github.com/SherrySingh03/settle) by Sharandeep Singh (fork of [**arn0-tv**](https://github.com/NelsonEU/arn0-tv) by Arnaud Etienne).
- Tizen TV Control Center commands derived from [**APL Launcher for TizenOS**](https://github.com/Knikt/APL-Launcher-for-TizenOS) (MIT).
- Home button interception & root TV controls powered by [**Vetro**](https://github.com/andrearicci93/vetro) by Andrea Ricci.
