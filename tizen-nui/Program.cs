using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using Path = System.IO.Path;
using Timer = Tizen.NUI.Timer;

namespace SettleRust
{
    internal enum Zone { Dock, Move, Sheet, Full, Surprise, Rail, Details, Apps, Sources, ControlCenter, Switcher }

    internal sealed class Program : NUIApplication
    {
        private AppConfig _cfg;
        private DataServices _svc;
        private VetroClient _vetro;
        private AppCatalog _cat;
        private SynchronizationContext _uiCtx;

        private Zone _zone = Zone.Dock;
        private Zone _prevZone = Zone.Dock;

        // Wallpaper & main layers
        private View _stage;
        private ImageView _wallImg;
        private View _wallDim;
        private View _ambientBox;
        private TextLabel _clkLbl, _dateLbl, _wxLbl;
        private ImageView _wxIcon;
        private View _fcRow;
        private View _ethPill, _bcvPill, _pcPill, _pcDot;
        private TextLabel _ethPx, _ethChg, _bcvPx, _pcTxt;
        private TextLabel _cap1, _cap2;
        private View _surpriseBtn;
        private View _fullBox;
        private TextLabel _fullClk, _fullDate, _fullWx;

        // Dock & Move mode
        private View _dockWrap, _dockPill;
        private List<AppEntry> _dockEntries = new();
        private readonly List<(View Card, TextLabel Lbl)> _dockNodes = new();
        private int _di;
        private List<string> _moveBackup;
        private int _moveStartIdx;

        // App options sheet (Hold OK / Blue on Dock or All Apps)
        private View _sheetModal, _sheetList;
        private TextLabel _sheetTitle, _sheetSub;
        private readonly List<View> _sheetRows = new();
        private readonly List<(string Key, string Label, string Right, int Index)> _sheetOpts = new();
        private AppEntry _sheetApp;
        private Zone _sheetReturn = Zone.Dock;
        private string _sheetMode = "menu"; // "menu" | "replace"
        private int _sheetSel;

        // Hold-OK state
        private bool _okHeld;
        private bool _okHoldFired;
        private Timer _okHoldTimer;

        // Rails & Hero
        private View _heroBox, _heroProvPill;
        private TextLabel _heroBadge, _heroProvLbl, _heroTitle, _heroMeta, _heroDesc;
        private View _railsWrap;
        private const int RowCount = 4;
        private readonly string[] _rowTitles = { "SERIES THIS WEEK", "MOVIES THIS WEEK", "LIVE EVENTS", "WATCHLIST" };
        private readonly List<MediaItem>[] _rowItems = { new(), new(), new(), new() };
        private readonly View[] _rowContainers = new View[RowCount];
        private readonly View[] _rowTracks = new View[RowCount];
        private readonly List<(View Wrap, View Card, ImageView Poster, TextLabel Fallback, View TagPill, TextLabel TagLbl)>[] _rowCells = { new(), new(), new(), new() };
        private int _rowIdx;
        private readonly int[] _railSel = new int[RowCount];
        private List<MediaItem> _watchlist = new();

        // Details modal
        private View _dtModal, _dtProvPill;
        private ImageView _dtPoster;
        private TextLabel _dtTitle, _dtMeta, _dtProvLbl, _dtProvInfo, _dtDesc;
        private readonly View[] _dtBtns = new View[3];
        private readonly TextLabel[] _dtBtnLbls = new TextLabel[3];
        private MediaItem _dtItem;
        private int _dtSel;

        // All Apps modal
        private View _appsModal, _appsGrid;
        private readonly List<(View Card, View Badge)> _appCells = new();
        private int _appSel;

        // Sources modal
        private View _srcModal, _srcList;
        private readonly List<View> _srcRows = new();
        private int _srcSel;

        // Control Center modal
        private View _ccModal, _ccList;
        private readonly List<(View Row, TextLabel Val)> _ccRows = new();
        private int _ccSel;
        private VetroState _ccState = new();
        private int _ccPicIdx, _ccSndIdx, _ccInpIdx;

        // App Switcher modal
        private View _swModal, _swRow;
        private TextLabel _swMem;
        private List<AppEntry> _swItems = new();
        private readonly List<View> _swCells = new();
        private int _swSel;

        // Toast & timers
        private View _toastBox;
        private TextLabel _toastLbl;
        private Timer _clockTimer, _toastTimer, _bgPollTimer;
        private long _lastPlayPauseMs;
        private long _lastPcCheckMs;

        private static readonly Color C_BG = new(0.039f, 0.043f, 0.055f, 1f);
        private static readonly Color C_ACC = new(1.0f, 0.698f, 0.247f, 1f);
        private static readonly Color C_T1 = new(0.957f, 0.949f, 0.933f, 1f);
        private static readonly Color C_T2 = new(0.706f, 0.722f, 0.749f, 1f);
        private static readonly Color C_T3 = new(0.525f, 0.545f, 0.580f, 1f);

        private void OnUi(Action a)
        {
            if (_uiCtx != null) _uiCtx.Post(_ => { try { a(); } catch { } }, null);
            else try { a(); } catch { }
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            _uiCtx = SynchronizationContext.Current;
            NativeRust.Init();
            _cfg = Store.LoadConfig();
            _svc = new DataServices(_cfg);
            _vetro = new VetroClient(_cfg.ControlCenter);
            _cat = new AppCatalog(_cfg);
            _watchlist = _svc.LoadWatchlist();

            var win = Window.Instance;
            win.BackgroundColor = C_BG;
            win.KeyEvent += OnKeyEvent;

            _stage = new View { Size2D = new Size2D(1920, 1080), BackgroundColor = C_BG };

            BuildWallpaperLayer();
            BuildAmbientLayer();
            BuildHeroAndRails();
            BuildDockLayer();
            BuildFullLayer();
            BuildDetailsModal();
            BuildAppsModal();
            BuildAppSheetModal();
            BuildSourcesModal();
            BuildControlCenterModal();
            BuildSwitcherModal();
            BuildToast();

            win.GetDefaultLayer().Add(_stage);

            // Instant cached frame 0 render (zero network blocking!)
            UpdateClock();
            ApplyWeather(_svc.LoadCachedWeather());
            ApplyEth(_svc.LoadCachedEth());
            ApplyBcv(_svc.LoadCachedBcv());
            ApplyWallpaper(_svc.WallpaperPath, _svc.LoadWallMeta());
            RebuildDock();
            _rowItems[0] = _svc.LoadCachedShows();
            _rowItems[1] = _svc.LoadCachedMovies();
            _rowItems[2] = new List<MediaItem>();
            _rowItems[3] = new List<MediaItem>(_watchlist);
            _svc.ApplyCachedProviders(_rowItems[0]);
            _svc.ApplyCachedProviders(_rowItems[1]);
            _svc.ApplyCachedProviders(_rowItems[3]);
            BuildRailShells();
            UpdateVisualMode();

            // Clock tick every 15s (low CPU)
            _clockTimer = new Timer(15000);
            _clockTimer.Tick += (_, __) => { UpdateClock(); return true; };
            _clockTimer.Start();

            // Background PC + ETH poll every 45s
            _bgPollTimer = new Timer(45000);
            _bgPollTimer.Tick += (_, __) => { _ = RefreshLiveTickersAsync(); return true; };
            _bgPollTimer.Start();

            // Defer all network / IPC work until after first frame paints!
            _ = BootBackgroundAsync();
        }

        protected override void OnPause()
        {
            base.OnPause();
            // Zero background CPU & release decoded rail poster GPU textures while another app is active
            try { _clockTimer?.Stop(); } catch { }
            try { _bgPollTimer?.Stop(); } catch { }
            _svc.FlushProviderCache(true);
            ReleaseRailTextures(-1);
        }

        protected override void OnResume()
        {
            base.OnResume();
            UpdateClock();
            try { _clockTimer?.Start(); } catch { }
            try { _bgPollTimer?.Start(); } catch { }
            // Return cleanly to dock on Home press
            if (_zone != Zone.Dock)
            {
                CloseAllModals();
                _zone = Zone.Dock;
                UpdateVisualMode();
            }
            _ = Task.Run(async () =>
            {
                await Task.Delay(500);
                await RefreshLiveTickersAsync();
                var (wp, wm) = await _svc.RefreshWallpaperAsync(false);
                if (wp != null) OnUi(() => ApplyWallpaper(wp, wm));
            });
        }

        private void ReleaseRailTextures(int keepRow)
        {
            for (int r = 0; r < RowCount; r++)
            {
                if (r == keepRow) continue;
                foreach (var c in _rowCells[r])
                {
                    if (!string.IsNullOrEmpty(c.Poster.ResourceUrl))
                    {
                        c.Poster.ResourceUrl = "";
                        c.Fallback.Show();
                    }
                }
            }
        }

        private async Task BootBackgroundAsync()
        {
            await Task.Delay(250);

            // 1. Set Settle Rust as default Home launcher in Vetro automatically (once)
            var flagPath = Path.Combine(Store.DataDir, "home_remapped_v2.flag");
            if (!File.Exists(flagPath))
            {
                var (ok, msg) = await _vetro.SetDefaultHomeAsync(VetroClient.NativeAppId);
                if (ok)
                {
                    try { File.WriteAllText(flagPath, DateTime.UtcNow.ToString("O")); } catch { }
                    OnUi(() => ShowToast(msg));
                }
                else
                {
                    OnUi(() => ShowToast("Home: " + msg));
                }
            }

            // 2. Refresh installed Tizen apps list
            await _cat.RefreshInstalledAsync();
            OnUi(RebuildDock);

            // 3. Staggered network updates (weather, ETH, BCV, PC Ready, Wallpaper, TMDB)
            await Task.Delay(400);
            await RefreshLiveTickersAsync();

            var (wp, wm) = await _svc.RefreshWallpaperAsync(false);
            if (wp != null) OnUi(() => ApplyWallpaper(wp, wm));

            await Task.Delay(350);
            var showsTask = _svc.RefreshTrendingAsync("tv", false);
            var moviesTask = _svc.RefreshTrendingAsync("movie", false);
            var liveTask = _svc.RefreshLiveEventsAsync();
            await Task.WhenAll(showsTask, moviesTask, liveTask);
            var shows = showsTask.Result;
            var movies = moviesTask.Result;
            var live = liveTask.Result;
            _svc.ApplyCachedProviders(shows);
            _svc.ApplyCachedProviders(movies);
            OnUi(() =>
            {
                bool changed = live.Count != _rowItems[2].Count;
                if (shows.Count > 0 && (_rowItems[0].Count != shows.Count || (_rowItems[0].Count > 0 && _rowItems[0][0].Tmdb != shows[0].Tmdb)))
                {
                    _rowItems[0] = shows;
                    changed = true;
                }
                if (movies.Count > 0 && (_rowItems[1].Count != movies.Count || (_rowItems[1].Count > 0 && _rowItems[1][0].Tmdb != movies[0].Tmdb)))
                {
                    _rowItems[1] = movies;
                    changed = true;
                }
                _rowItems[2] = live;
                if (changed) BuildRailShells();
            });
        }

        private async Task RefreshLiveTickersAsync()
        {
            var wxTask = _svc.RefreshWeatherAsync(false);
            var ethTask = _svc.RefreshEthAsync(false);
            var bcvTask = _svc.RefreshBcvAsync(false);

            bool checkPc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - _lastPcCheckMs > 15000;
            Task<bool> pcTask = checkPc ? _svc.CheckPcAsync() : null;
            if (checkPc) _lastPcCheckMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            var wx = await wxTask;
            var eth = await ethTask;
            var bcv = await bcvTask;
            OnUi(() =>
            {
                ApplyWeather(wx);
                ApplyEth(eth);
                ApplyBcv(bcv);
            });
            if (pcTask != null)
            {
                var online = await pcTask;
                OnUi(() => ApplyPc(online));
            }
        }

        /* ======================== UI CONSTRUCTION ======================== */

        private void BuildWallpaperLayer()
        {
            _wallImg = new ImageView
            {
                Position2D = new Position2D(0, 0),
                Size2D = new Size2D(1920, 1080),
                FittingMode = FittingModeType.ScaleToFill,
                Opacity = 0.72f
            };
            _stage.Add(_wallImg);

            // Left + bottom dark reading scrims
            _stage.Add(new View { Position2D = new Position2D(0, 0), Size2D = new Size2D(1020, 1080), BackgroundColor = new Color(0.03f, 0.035f, 0.05f, 0.48f) });
            _stage.Add(new View { Position2D = new Position2D(0, 620), Size2D = new Size2D(1920, 460), BackgroundColor = new Color(0.025f, 0.03f, 0.045f, 0.62f) });

            _wallDim = new View
            {
                Position2D = new Position2D(0, 0),
                Size2D = new Size2D(1920, 1080),
                BackgroundColor = new Color(0.03f, 0.035f, 0.045f, 0.72f),
                Opacity = 0f
            };
            _stage.Add(_wallDim);
        }

        private void BuildAmbientLayer()
        {
            _ambientBox = new View { Position2D = new Position2D(96, 54), Size2D = new Size2D(1100, 380) };

            _clkLbl = new TextLabel
            {
                Position2D = new Position2D(0, 0),
                Size2D = new Size2D(720, 110),
                PointSize = 86f,
                TextColor = C_T1,
                VerticalAlignment = VerticalAlignment.Center
            };
            _ambientBox.Add(_clkLbl);

            _dateLbl = new TextLabel
            {
                Position2D = new Position2D(4, 112),
                Size2D = new Size2D(720, 46),
                PointSize = 32f,
                TextColor = C_T1,
                VerticalAlignment = VerticalAlignment.Center
            };
            _ambientBox.Add(_dateLbl);

            _wxIcon = new ImageView
            {
                Position2D = new Position2D(4, 166),
                Size2D = new Size2D(32, 32),
                FittingMode = FittingModeType.ScaleToFill
            };
            _ambientBox.Add(_wxIcon);

            _wxLbl = new TextLabel
            {
                Position2D = new Position2D(44, 162),
                Size2D = new Size2D(680, 40),
                PointSize = 27f,
                TextColor = C_T2,
                VerticalAlignment = VerticalAlignment.Center
            };
            _ambientBox.Add(_wxLbl);

            // 3-day forecast row
            _fcRow = new View { Position2D = new Position2D(0, 214), Size2D = new Size2D(780, 62) };
            _ambientBox.Add(_fcRow);

            // Info pills bar: ETH · BCV · PC Ready
            int py = 288;
            _ethPill = MakePill(0, py, 240);
            _ethPill.Add(MakePillSym("ETH", 16));
            _ethPx = new TextLabel { Position2D = new Position2D(66, 0), Size2D = new Size2D(102, 42), PointSize = 19f, TextColor = C_T1, VerticalAlignment = VerticalAlignment.Center };
            _ethChg = new TextLabel { Position2D = new Position2D(164, 0), Size2D = new Size2D(70, 42), PointSize = 17f, TextColor = new Color(0.29f, 0.87f, 0.50f, 1f), VerticalAlignment = VerticalAlignment.Center };
            _ethPill.Add(_ethPx); _ethPill.Add(_ethChg);
            _ethPill.Hide();
            _ambientBox.Add(_ethPill);

            _bcvPill = MakePill(252, py, 206);
            _bcvPill.Add(MakePillSym("BCV", 16));
            _bcvPx = new TextLabel { Position2D = new Position2D(66, 0), Size2D = new Size2D(130, 42), PointSize = 19f, TextColor = C_T1, VerticalAlignment = VerticalAlignment.Center };
            _bcvPill.Add(_bcvPx);
            _bcvPill.Hide();
            _ambientBox.Add(_bcvPill);

            _pcPill = MakePill(470, py, 168);
            _pcDot = new View { Position2D = new Position2D(16, 15), Size2D = new Size2D(12, 12), CornerRadius = 6f, BackgroundColor = new Color(0.58f, 0.64f, 0.72f, 0.6f) };
            _pcTxt = new TextLabel("PC Off") { Position2D = new Position2D(38, 0), Size2D = new Size2D(120, 42), PointSize = 19f, TextColor = C_T2, VerticalAlignment = VerticalAlignment.Center };
            _pcPill.Add(_pcDot); _pcPill.Add(_pcTxt);
            _ambientBox.Add(_pcPill);

            _stage.Add(_ambientBox);

            // Top-right "Surprise me" pill + wallpaper credit
            _surpriseBtn = new View
            {
                Position2D = new Position2D(1600, 52),
                Size2D = new Size2D(224, 62),
                CornerRadius = 31f,
                BackgroundColor = new Color(0.08f, 0.10f, 0.14f, 0.78f),
                BorderlineWidth = 1.5f,
                BorderlineColor = new Color(1f, 1f, 1f, 0.22f)
            };
            _surpriseBtn.Add(new TextLabel("🎲  Surprise me")
            {
                Size2D = new Size2D(224, 62),
                PointSize = 22f,
                TextColor = C_T1,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            });
            _stage.Add(_surpriseBtn);

            _cap1 = new TextLabel { Position2D = new Position2D(1120, 132), Size2D = new Size2D(704, 30), PointSize = 19f, TextColor = C_T2, HorizontalAlignment = HorizontalAlignment.End };
            _cap2 = new TextLabel { Position2D = new Position2D(1120, 162), Size2D = new Size2D(704, 28), PointSize = 17f, TextColor = C_T3, HorizontalAlignment = HorizontalAlignment.End };
            _stage.Add(_cap1);
            _stage.Add(_cap2);
        }

        private static View MakePill(int x, int y, int w) => new()
        {
            Position2D = new Position2D(x, y),
            Size2D = new Size2D(w, 42),
            CornerRadius = 21f,
            BackgroundColor = new Color(0.06f, 0.075f, 0.11f, 0.76f),
            BorderlineWidth = 1.2f,
            BorderlineColor = new Color(1f, 1f, 1f, 0.18f)
        };

        private static TextLabel MakePillSym(string txt, int x) => new(txt)
        {
            Position2D = new Position2D(x, 0),
            Size2D = new Size2D(46, 42),
            PointSize = 15f,
            TextColor = C_T3,
            VerticalAlignment = VerticalAlignment.Center
        };

        private void BuildDockLayer()
        {
            _dockWrap = new View { Position2D = new Position2D(0, 720), Size2D = new Size2D(1920, 210) };
            _dockPill = new View
            {
                Position2D = new Position2D(68, 0),
                Size2D = new Size2D(1500, 164),
                CornerRadius = 36f,
                BackgroundColor = new Color(0.065f, 0.08f, 0.115f, 0.82f),
                BorderlineWidth = 1.5f,
                BorderlineColor = new Color(1f, 1f, 1f, 0.22f)
            };
            _dockWrap.Add(_dockPill);
            _stage.Add(_dockWrap);
        }

        private void RebuildDock()
        {
            foreach (var n in _dockNodes) _dockWrap.Remove(n.Card);
            _dockNodes.Clear();
            _dockEntries = _cat.BuildDock();

            const int startX = 96;
            const int cardY = 22;
            const int cardW = 176;
            const int cardH = 120;
            const int gap = 18;

            _dockPill.Size2D = new Size2D(Math.Min(1784, _dockEntries.Count * (cardW + gap) + 38), 164);

            for (int i = 0; i < _dockEntries.Count; i++)
            {
                var app = _dockEntries[i];
                var card = new View
                {
                    Position2D = new Position2D(startX + i * (cardW + gap), cardY),
                    Size2D = new Size2D(cardW, cardH),
                    CornerRadius = 22f,
                    BackgroundColor = app.Bg,
                    PivotPoint = PivotPoint.Center,
                    PositionUsesPivotPoint = false
                };

                bool hasIcon = !string.IsNullOrEmpty(app.IconPath) && File.Exists(app.IconPath);
                if (hasIcon)
                {
                    int iw = app.Kind == "app" ? 96 : 56;
                    int ih = app.Kind == "app" ? 80 : 56;
                    card.Add(new ImageView(app.IconPath)
                    {
                        Position2D = new Position2D((cardW - iw) / 2, (cardH - ih) / 2),
                        Size2D = new Size2D(iw, ih),
                        FittingMode = FittingModeType.ScaleToFill
                    });
                }

                var lbl = new TextLabel(hasIcon ? "" : app.Label)
                {
                    Size2D = new Size2D(cardW - 16, cardH),
                    Position2D = new Position2D(8, 0),
                    PointSize = 21f,
                    TextColor = C_T1,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                if (!hasIcon) card.Add(lbl);

                _dockWrap.Add(card);
                _dockNodes.Add((card, lbl));
            }
            if (_di >= _dockEntries.Count) _di = 0;
            UpdateDockFocus();
        }

        private void BuildHeroAndRails()
        {
            _heroBox = new View { Position2D = new Position2D(96, 120), Size2D = new Size2D(1360, 336), Opacity = 0f };
            _heroBadge = new TextLabel { Position2D = new Position2D(0, 4), Size2D = new Size2D(280, 34), PointSize = 20f, TextColor = C_ACC };
            _heroProvPill = new View
            {
                Position2D = new Position2D(292, 0),
                Size2D = new Size2D(290, 40),
                CornerRadius = 20f,
                BackgroundColor = new Color(1f, 1f, 1f, 0.14f),
                BorderlineWidth = 1.2f,
                BorderlineColor = new Color(1f, 1f, 1f, 0.22f)
            };
            _heroProvLbl = new TextLabel("Checking availability…")
            {
                Position2D = new Position2D(16, 0),
                Size2D = new Size2D(258, 40),
                PointSize = 18f,
                TextColor = C_T1,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Ellipsis = true
            };
            _heroProvPill.Add(_heroProvLbl);
            _heroTitle = new TextLabel { Position2D = new Position2D(0, 48), Size2D = new Size2D(1280, 84), PointSize = 62f, TextColor = C_T1, Ellipsis = true };
            _heroMeta = new TextLabel { Position2D = new Position2D(0, 136), Size2D = new Size2D(1040, 36), PointSize = 24f, TextColor = C_T2 };
            _heroDesc = new TextLabel { Position2D = new Position2D(0, 182), Size2D = new Size2D(1080, 84), PointSize = 23f, TextColor = C_T1, MultiLine = true, Ellipsis = true };
            _heroBox.Add(_heroBadge); _heroBox.Add(_heroProvPill); _heroBox.Add(_heroTitle); _heroBox.Add(_heroMeta); _heroBox.Add(_heroDesc);
            _heroBox.Add(new TextLabel("OK: Detalles · Abrir en Nuvio / Velvet   ·   ▲ / ▼ Filas   ·   Back: Dock")
            {
                Position2D = new Position2D(0, 276),
                Size2D = new Size2D(960, 32),
                PointSize = 19f,
                TextColor = C_T3
            });
            _stage.Add(_heroBox);

            _railsWrap = new View { Position2D = new Position2D(96, 956), Size2D = new Size2D(1824, 1800) };
            for (int r = 0; r < RowCount; r++)
            {
                var box = new View { Position2D = new Position2D(0, r * 400), Size2D = new Size2D(1824, 390) };
                box.Add(new View { Position2D = new Position2D(0, 9), Size2D = new Size2D(13, 13), CornerRadius = 3f, BackgroundColor = C_ACC });
                box.Add(new TextLabel(_rowTitles[r]) { Position2D = new Position2D(26, 0), Size2D = new Size2D(600, 34), PointSize = 24f, TextColor = C_T2 });
                var track = new View { Position2D = new Position2D(0, 52), Size2D = new Size2D(3600, 330) };
                box.Add(track);
                _railsWrap.Add(box);
                _rowContainers[r] = box;
                _rowTracks[r] = track;
            }
            _stage.Add(_railsWrap);
        }

        private void BuildRailShells()
        {
            int pos = 0;
            for (int r = 0; r < RowCount; r++)
            {
                foreach (var c in _rowCells[r]) _rowTracks[r].Remove(c.Wrap);
                _rowCells[r].Clear();
                var list = _rowItems[r];
                if (list.Count == 0)
                {
                    _rowContainers[r].Hide();
                    continue;
                }
                _rowContainers[r].Show();
                _rowContainers[r].Position2D = new Position2D(0, pos * 395);
                pos++;

                for (int i = 0; i < list.Count; i++)
                {
                    var it = list[i];
                    var wrap = new View
                    {
                        Position2D = new Position2D(i * 212, 8),
                        Size2D = new Size2D(180, 312)
                    };
                    var card = new View
                    {
                        Position2D = new Position2D(0, 0),
                        Size2D = new Size2D(180, 270),
                        CornerRadius = 10f,
                        BackgroundColor = new Color(0.14f, 0.16f, 0.21f, 1f),
                        PivotPoint = PivotPoint.Center,
                        PositionUsesPivotPoint = false
                    };
                    var poster = new ImageView
                    {
                        Size2D = new Size2D(180, 270),
                        CornerRadius = 10f,
                        FittingMode = FittingModeType.ScaleToFill
                    };
                    var fb = new TextLabel(it.Title)
                    {
                        Position2D = new Position2D(12, 160),
                        Size2D = new Size2D(156, 96),
                        PointSize = 18f,
                        TextColor = C_T1,
                        MultiLine = true,
                        Ellipsis = true
                    };
                    card.Add(fb);
                    card.Add(poster);

                    var tagPill = new View
                    {
                        Position2D = new Position2D(0, 280),
                        Size2D = new Size2D(180, 28),
                        CornerRadius = 14f,
                        BackgroundColor = new Color(1f, 1f, 1f, 0.10f),
                        BorderlineWidth = 1f,
                        BorderlineColor = new Color(1f, 1f, 1f, 0.16f)
                    };
                    var tagLbl = new TextLabel(it.ProvidersLoaded && !string.IsNullOrEmpty(it.ProviderBadge) ? it.ProviderBadge : "…")
                    {
                        Position2D = new Position2D(10, 0),
                        Size2D = new Size2D(160, 28),
                        PointSize = 14f,
                        TextColor = C_T2,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        Ellipsis = true
                    };
                    tagPill.Add(tagLbl);
                    if (it.ProvidersLoaded && !string.IsNullOrEmpty(it.ProviderBadge))
                        ApplyProviderPill(tagPill, tagLbl, it);

                    wrap.Add(card);
                    wrap.Add(tagPill);
                    _rowTracks[r].Add(wrap);
                    _rowCells[r].Add((wrap, card, poster, fb, tagPill, tagLbl));
                }
                if (_railSel[r] >= list.Count) _railSel[r] = 0;
            }
            if (_zone == Zone.Rail) HydrateRailPosters(_rowIdx);
        }

        private void HydrateRailPosters(int r)
        {
            var list = _rowItems[r];
            var cells = _rowCells[r];
            int center = _railSel[r];
            int lo = Math.Max(0, center - 2);
            int hi = Math.Min(list.Count - 1, center + 8);
            for (int i = lo; i <= hi; i++)
            {
                var item = list[i];
                var cell = cells[i];
                int idxCapture = i;
                if (string.IsNullOrEmpty(cell.Poster.ResourceUrl))
                {
                    _ = Task.Run(async () =>
                    {
                        var path = await _svc.EnsurePosterAsync(item);
                        if (path != null) OnUi(() =>
                        {
                            if (idxCapture < _rowCells[r].Count)
                            {
                                _rowCells[r][idxCapture].Poster.ResourceUrl = path;
                                _rowCells[r][idxCapture].Fallback.Hide();
                            }
                        });
                    });
                }
                if (!item.ProvidersLoaded)
                {
                    _ = Task.Run(async () =>
                    {
                        if (await _svc.EnsureWatchProvidersAsync(item))
                        {
                            OnUi(() =>
                            {
                                if (idxCapture < _rowCells[r].Count)
                                    ApplyProviderPill(_rowCells[r][idxCapture].TagPill, _rowCells[r][idxCapture].TagLbl, item);
                                if (_zone == Zone.Rail && _rowIdx == r && _railSel[r] == idxCapture)
                                    ApplyProviderPill(_heroProvPill, _heroProvLbl, item);
                                if (_zone == Zone.Details && _dtItem == item)
                                    UpdateDetailsProviderLine(item);
                            });
                        }
                    });
                }
            }
        }

        private void BuildFullLayer()
        {
            _fullBox = new View { Position2D = new Position2D(0, 320), Size2D = new Size2D(1920, 420), Opacity = 0f };
            _fullClk = new TextLabel { Position2D = new Position2D(0, 0), Size2D = new Size2D(1920, 180), PointSize = 148f, TextColor = C_T1, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _fullDate = new TextLabel { Position2D = new Position2D(0, 194), Size2D = new Size2D(1920, 56), PointSize = 36f, TextColor = C_T1, HorizontalAlignment = HorizontalAlignment.Center };
            _fullWx = new TextLabel { Position2D = new Position2D(0, 260), Size2D = new Size2D(1920, 46), PointSize = 28f, TextColor = C_T2, HorizontalAlignment = HorizontalAlignment.Center };
            _fullBox.Add(_fullClk); _fullBox.Add(_fullDate); _fullBox.Add(_fullWx);
            _fullBox.Hide();
            _stage.Add(_fullBox);
        }

        private void BuildDetailsModal()
        {
            _dtModal = new View { Size2D = new Size2D(1920, 1080), BackgroundColor = new Color(0.03f, 0.035f, 0.05f, 0.94f) };
            _dtPoster = new ImageView { Position2D = new Position2D(160, 150), Size2D = new Size2D(340, 510), CornerRadius = 18f, FittingMode = FittingModeType.ScaleToFill };
            _dtModal.Add(_dtPoster);

            _dtTitle = new TextLabel { Position2D = new Position2D(560, 150), Size2D = new Size2D(1180, 78), PointSize = 54f, TextColor = C_T1, Ellipsis = true };
            _dtMeta = new TextLabel { Position2D = new Position2D(560, 236), Size2D = new Size2D(1180, 38), PointSize = 25f, TextColor = C_ACC };

            _dtProvPill = new View
            {
                Position2D = new Position2D(560, 290),
                Size2D = new Size2D(320, 46),
                CornerRadius = 23f,
                BackgroundColor = new Color(1f, 1f, 1f, 0.14f),
                BorderlineWidth = 1.5f,
                BorderlineColor = new Color(1f, 1f, 1f, 0.26f)
            };
            _dtProvLbl = new TextLabel("Checking availability…")
            {
                Position2D = new Position2D(18, 0),
                Size2D = new Size2D(284, 46),
                PointSize = 20f,
                TextColor = C_T1,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Ellipsis = true
            };
            _dtProvPill.Add(_dtProvLbl);

            _dtProvInfo = new TextLabel
            {
                Position2D = new Position2D(900, 296),
                Size2D = new Size2D(820, 36),
                PointSize = 20f,
                TextColor = C_T2,
                Ellipsis = true
            };

            _dtDesc = new TextLabel { Position2D = new Position2D(560, 360), Size2D = new Size2D(1120, 185), PointSize = 24f, TextColor = C_T2, MultiLine = true, Ellipsis = true };
            _dtModal.Add(_dtTitle); _dtModal.Add(_dtMeta); _dtModal.Add(_dtProvPill); _dtModal.Add(_dtProvInfo); _dtModal.Add(_dtDesc);

            string[] labels = { "▶  Open in Nuvio", "▶  Open in Velvet", "+  Watchlist" };
            for (int i = 0; i < 3; i++)
            {
                var btn = new View
                {
                    Position2D = new Position2D(560 + i * 310, 580),
                    Size2D = new Size2D(286, 68),
                    CornerRadius = 12f,
                    BackgroundColor = new Color(1f, 1f, 1f, 0.14f)
                };
                var bl = new TextLabel(labels[i]) { Size2D = new Size2D(286, 68), PointSize = 23f, TextColor = C_T1, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                btn.Add(bl);
                _dtModal.Add(btn);
                _dtBtns[i] = btn;
                _dtBtnLbls[i] = bl;
            }
            _dtModal.Add(new TextLabel("◀ / ▶ Elegir   ·   OK Confirmar   ·   Back Cerrar")
            {
                Position2D = new Position2D(160, 960), Size2D = new Size2D(1000, 36), PointSize = 22f, TextColor = C_T3
            });
            _dtModal.Hide();
            _stage.Add(_dtModal);
        }

        private void BuildAppsModal()
        {
            _appsModal = new View { Size2D = new Size2D(1920, 1080), BackgroundColor = new Color(0.03f, 0.035f, 0.05f, 0.94f) };
            _appsModal.Add(new TextLabel("All Apps") { Position2D = new Position2D(96, 54), Size2D = new Size2D(500, 64), PointSize = 48f, TextColor = C_T1 });
            _appsGrid = new View { Position2D = new Position2D(96, 154), Size2D = new Size2D(1728, 800) };
            _appsModal.Add(_appsGrid);
            _appsModal.Add(new TextLabel("OK: Abrir app   ·   Mantener OK / Azul: Añadir, reemplazar o quitar del Dock   ·   Back: Volver")
            {
                Position2D = new Position2D(96, 990), Size2D = new Size2D(1600, 36), PointSize = 22f, TextColor = C_T3
            });
            _appsModal.Hide();
            _stage.Add(_appsModal);
        }

        private void BuildAppSheetModal()
        {
            _sheetModal = new View { Size2D = new Size2D(1920, 1080), BackgroundColor = new Color(0f, 0f, 0f, 0.62f) };
            var panel = new View
            {
                Position2D = new Position2D(580, 150),
                Size2D = new Size2D(760, 780),
                CornerRadius = 30f,
                BackgroundColor = new Color(0.07f, 0.085f, 0.125f, 0.98f),
                BorderlineWidth = 1.5f,
                BorderlineColor = new Color(1f, 1f, 1f, 0.24f)
            };
            _sheetTitle = new TextLabel { Position2D = new Position2D(36, 28), Size2D = new Size2D(688, 52), PointSize = 36f, TextColor = C_T1, Ellipsis = true };
            _sheetSub = new TextLabel { Position2D = new Position2D(36, 82), Size2D = new Size2D(688, 30), PointSize = 20f, TextColor = C_T2, Ellipsis = true };
            _sheetList = new View { Position2D = new Position2D(32, 130), Size2D = new Size2D(696, 580) };
            panel.Add(_sheetTitle);
            panel.Add(_sheetSub);
            panel.Add(_sheetList);
            panel.Add(new TextLabel("▲ / ▼ Elegir   ·   OK Confirmar   ·   Back Cancelar")
            {
                Position2D = new Position2D(36, 728), Size2D = new Size2D(688, 30), PointSize = 18f, TextColor = C_T3
            });
            _sheetModal.Add(panel);
            _sheetModal.Hide();
            _stage.Add(_sheetModal);
        }

        private void BuildSourcesModal()
        {
            _srcModal = new View { Size2D = new Size2D(1920, 1080), BackgroundColor = new Color(0.03f, 0.035f, 0.05f, 0.93f) };
            _srcModal.Add(new TextLabel("Sources") { Position2D = new Position2D(96, 64), Size2D = new Size2D(500, 64), PointSize = 48f, TextColor = C_T1 });
            _srcList = new View { Position2D = new Position2D(96, 184), Size2D = new Size2D(720, 680) };
            _srcModal.Add(_srcList);
            _srcModal.Add(new TextLabel("▲ / ▼ Elegir entrada   ·   OK Cambiar   ·   Back Cerrar")
            {
                Position2D = new Position2D(96, 980), Size2D = new Size2D(900, 36), PointSize = 22f, TextColor = C_T3
            });
            _srcModal.Hide();
            _stage.Add(_srcModal);
        }

        private void BuildControlCenterModal()
        {
            _ccModal = new View { Size2D = new Size2D(1920, 1080), BackgroundColor = new Color(0f, 0f, 0f, 0.45f) };
            var panel = new View
            {
                Position2D = new Position2D(1120, 60),
                Size2D = new Size2D(740, 960),
                CornerRadius = 32f,
                BackgroundColor = new Color(0.07f, 0.085f, 0.125f, 0.96f),
                BorderlineWidth = 1.5f,
                BorderlineColor = new Color(1f, 1f, 1f, 0.22f)
            };
            panel.Add(new TextLabel("Control Center") { Position2D = new Position2D(36, 28), Size2D = new Size2D(500, 50), PointSize = 36f, TextColor = C_T1 });
            _ccList = new View { Position2D = new Position2D(28, 96), Size2D = new Size2D(684, 800) };
            panel.Add(_ccList);
            panel.Add(new TextLabel("▲ / ▼ Mover   ·   ◀ / ▶ / OK Cambiar   ·   Back Cerrar")
            {
                Position2D = new Position2D(36, 908), Size2D = new Size2D(668, 32), PointSize = 18f, TextColor = C_T3
            });
            _ccModal.Add(panel);
            _ccModal.Hide();
            _stage.Add(_ccModal);
        }

        private void BuildSwitcherModal()
        {
            _swModal = new View { Size2D = new Size2D(1920, 1080), BackgroundColor = new Color(0.03f, 0.035f, 0.05f, 0.94f) };
            _swModal.Add(new TextLabel("Open Apps") { Position2D = new Position2D(96, 54), Size2D = new Size2D(500, 64), PointSize = 48f, TextColor = C_T1 });
            _swMem = new TextLabel { Position2D = new Position2D(1200, 66), Size2D = new Size2D(624, 44), PointSize = 26f, TextColor = C_ACC, HorizontalAlignment = HorizontalAlignment.End };
            _swModal.Add(_swMem);
            _swRow = new View { Position2D = new Position2D(96, 360), Size2D = new Size2D(1728, 360) };
            _swModal.Add(_swRow);
            _swModal.Add(new TextLabel("OK: Volver a la app   ·   ▲ Cerrar app   ·   Back: Home")
            {
                Position2D = new Position2D(96, 980), Size2D = new Size2D(1000, 36), PointSize = 22f, TextColor = C_T3
            });
            _swModal.Hide();
            _stage.Add(_swModal);
        }

        private void BuildToast()
        {
            _toastBox = new View
            {
                Position2D = new Position2D(1120, 980),
                Size2D = new Size2D(704, 54),
                CornerRadius = 27f,
                BackgroundColor = new Color(0.08f, 0.10f, 0.15f, 0.92f),
                BorderlineWidth = 1.5f,
                BorderlineColor = new Color(1f, 0.698f, 0.247f, 0.6f)
            };
            _toastLbl = new TextLabel { Position2D = new Position2D(24, 0), Size2D = new Size2D(656, 54), PointSize = 21f, TextColor = C_T1, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _toastBox.Add(_toastLbl);
            _toastBox.Hide();
            _stage.Add(_toastBox);
        }

        private void ShowToast(string msg)
        {
            _toastLbl.Text = msg;
            _toastBox.Show();
            _toastTimer?.Stop();
            _toastTimer = new Timer(3200);
            _toastTimer.Tick += (_, __) => { _toastBox.Hide(); return false; };
            _toastTimer.Start();
        }

        /* ======================== DATA RENDERING ======================== */

        private void UpdateClock()
        {
            var (clk, dtLong, _) = NativeRust.VeClock();
            _clkLbl.Text = clk;
            _dateLbl.Text = dtLong;
            _fullClk.Text = clk;
            _fullDate.Text = dtLong;
        }

        private void ApplyWallpaper(string path, WallMeta meta)
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                _wallImg.ResourceUrl = "";
                _wallImg.ResourceUrl = path;
            }
            if (meta != null)
            {
                _cap1.Text = meta.Caption ?? "";
                _cap2.Text = meta.Credit ?? "";
            }
        }

        private void ApplyWeather(WeatherData w)
        {
            if (w == null) return;
            var txt = $"{w.Temp}° {w.Label}" + (string.IsNullOrEmpty(w.Place) ? "" : $" · {w.Place}");
            _wxLbl.Text = txt;
            _fullWx.Text = txt;
            var ic = w.Label == "Clear" ? (w.IsDay ? "wx_sun.png" : "wx_moon.png") : (w.Label.Contains("Rain") || w.Label.Contains("Show") || w.Label.Contains("Storm") ? "wx_rain.png" : "wx_cloud.png");
            var icPath = Store.BrandIcon(ic);
            if (File.Exists(icPath)) _wxIcon.ResourceUrl = icPath;

            while (_fcRow.ChildCount > 0) _fcRow.Remove(_fcRow.GetChildAt(0));
            for (int i = 0; i < w.Days.Count && i < 3; i++)
            {
                var d = w.Days[i];
                var card = new View
                {
                    Position2D = new Position2D(i * 194, 0),
                    Size2D = new Size2D(182, 56),
                    CornerRadius = 15f,
                    BackgroundColor = new Color(0.06f, 0.075f, 0.11f, 0.68f),
                    BorderlineWidth = 1.2f,
                    BorderlineColor = new Color(1f, 1f, 1f, 0.14f)
                };
                var dIcon = Store.BrandIcon(d.Icon == "sun" ? "wx_sun.png" : (d.Icon == "rain" ? "wx_rain.png" : "wx_cloud.png"));
                if (File.Exists(dIcon)) card.Add(new ImageView(dIcon) { Position2D = new Position2D(12, 14), Size2D = new Size2D(28, 28) });
                card.Add(new TextLabel(d.Day) { Position2D = new Position2D(48, 6), Size2D = new Size2D(120, 20), PointSize = 14f, TextColor = C_T3 });
                var rain = d.Rain >= 15 ? $" {d.Rain}%" : "";
                card.Add(new TextLabel($"{d.Hi}° {d.Lo}°{rain}") { Position2D = new Position2D(48, 27), Size2D = new Size2D(128, 22), PointSize = 17f, TextColor = C_T1 });
                _fcRow.Add(card);
            }
        }

        private void ApplyEth(EthData e)
        {
            if (e == null || e.Price <= 0) return;
            _ethPx.Text = "$" + Math.Round(e.Price).ToString("N0", CultureInfo.InvariantCulture);
            _ethChg.Text = (e.Change >= 0 ? "+" : "") + e.Change.ToString("0.0", CultureInfo.InvariantCulture) + "%";
            _ethChg.TextColor = e.Change >= 0 ? new Color(0.29f, 0.87f, 0.50f, 1f) : new Color(0.97f, 0.44f, 0.44f, 1f);
            _ethPill.Show();
        }

        private void ApplyBcv(BcvData b)
        {
            if (b == null || b.Rate <= 0) return;
            _bcvPx.Text = b.Rate.ToString("0.00", CultureInfo.InvariantCulture) + " Bs";
            _bcvPill.Show();
        }

        private void ApplyPc(bool online)
        {
            _pcTxt.Text = online ? "PC Ready" : "PC Off";
            _pcTxt.TextColor = online ? new Color(0.90f, 0.98f, 0.93f, 1f) : C_T3;
            _pcDot.BackgroundColor = online ? new Color(0.29f, 0.87f, 0.50f, 1f) : new Color(0.58f, 0.64f, 0.72f, 0.45f);
        }

        /* ======================== FOCUS & MODES ======================== */

        private void UpdateVisualMode()
        {
            bool isFull = _zone == Zone.Full;
            bool isRail = _zone == Zone.Rail;
            bool isSurprise = _zone == Zone.Surprise;

            _wallImg.Opacity = isFull ? 0.95f : (isRail ? 0.28f : 0.72f);
            _wallDim.Opacity = isRail ? 0.62f : 0f;

            if (isFull) { _ambientBox.Hide(); _dockWrap.Hide(); _railsWrap.Hide(); _heroBox.Hide(); _surpriseBtn.Hide(); _fullBox.Show(); _fullBox.Opacity = 1f; }
            else
            {
                _fullBox.Hide();
                if (isRail) { _ambientBox.Hide(); _dockWrap.Hide(); _surpriseBtn.Hide(); _heroBox.Show(); _heroBox.Opacity = 1f; _railsWrap.Show(); }
                else { _ambientBox.Show(); _dockWrap.Show(); _surpriseBtn.Show(); _heroBox.Hide(); _railsWrap.Show(); }
            }

            // Surprise button focus
            _surpriseBtn.BorderlineColor = isSurprise ? Color.White : new Color(1f, 1f, 1f, 0.22f);
            _surpriseBtn.BorderlineWidth = isSurprise ? 3.5f : 1.5f;
            _surpriseBtn.Scale = isSurprise ? new Vector3(1.08f, 1.08f, 1f) : new Vector3(1f, 1f, 1f);

            // Position rails smoothly
            if (isRail)
            {
                int visPos = 0;
                for (int r = 0; r < _rowIdx; r++) if (_rowItems[r].Count > 0) visPos++;
                _railsWrap.Position2D = new Position2D(96, 480 - visPos * 395);
                for (int r = 0; r < RowCount; r++) _rowContainers[r].Opacity = r < _rowIdx ? 0f : 1f;
                UpdateRailFocus();
            }
            else
            {
                _railsWrap.Position2D = new Position2D(96, 956);
                for (int r = 0; r < RowCount; r++) _rowContainers[r].Opacity = 1f;
            }
            UpdateDockFocus();
        }

        private void UpdateDockFocus()
        {
            bool inDock = _zone == Zone.Dock || _zone == Zone.Move;
            bool isMove = _zone == Zone.Move;
            for (int i = 0; i < _dockNodes.Count; i++)
            {
                var card = _dockNodes[i].Card;
                bool on = inDock && i == _di;
                card.Scale = on ? (isMove ? new Vector3(1.18f, 1.18f, 1f) : new Vector3(1.12f, 1.12f, 1f)) : new Vector3(1f, 1f, 1f);
                card.BorderlineWidth = on ? (isMove ? 4.5f : 3.5f) : 0f;
                card.BorderlineColor = on ? (isMove ? C_ACC : Color.White) : Color.Transparent;
                card.Opacity = on ? 1f : (isMove ? 0.55f : 0.78f);
            }
        }

        private void ApplyProviderPill(View pill, TextLabel lbl, MediaItem it)
        {
            if (it == null) { pill.Hide(); return; }
            pill.Show();
            if (!it.ProvidersLoaded || string.IsNullOrEmpty(it.ProviderBadge))
            {
                lbl.Text = "Checking availability…";
                lbl.TextColor = C_T2;
                pill.BackgroundColor = new Color(1f, 1f, 1f, 0.10f);
                pill.BorderlineColor = new Color(1f, 1f, 1f, 0.18f);
                return;
            }
            lbl.Text = it.ProviderBadge;
            if (it.IsStreaming)
            {
                lbl.TextColor = new Color(0.84f, 1f, 0.90f, 1f);
                pill.BackgroundColor = new Color(0.09f, 0.36f, 0.22f, 0.85f);
                pill.BorderlineColor = new Color(0.32f, 0.88f, 0.54f, 0.85f);
            }
            else if (it.IsRent)
            {
                lbl.TextColor = new Color(1f, 0.91f, 0.72f, 1f);
                pill.BackgroundColor = new Color(0.42f, 0.27f, 0.06f, 0.85f);
                pill.BorderlineColor = new Color(1f, 0.72f, 0.26f, 0.85f);
            }
            else
            {
                lbl.TextColor = C_T2;
                pill.BackgroundColor = new Color(0.18f, 0.20f, 0.25f, 0.85f);
                pill.BorderlineColor = new Color(1f, 1f, 1f, 0.22f);
            }
        }

        private void UpdateDetailsProviderLine(MediaItem it)
        {
            ApplyProviderPill(_dtProvPill, _dtProvLbl, it);
            if (it == null || !it.ProvidersLoaded) { _dtProvInfo.Text = ""; return; }
            var parts = new List<string>();
            if (!string.IsNullOrEmpty(it.StreamOn)) parts.Add("Stream: " + it.StreamOn);
            if (!string.IsNullOrEmpty(it.RentOn)) parts.Add("Rent/Buy: " + it.RentOn);
            _dtProvInfo.Text = parts.Count > 0 ? string.Join("   ·   ", parts) : $"Not streaming in {_cfg.Region} yet";
        }

        private void UpdateRailFocus()
        {
            var list = _rowItems[_rowIdx];
            if (list.Count == 0) return;
            int sel = Math.Clamp(_railSel[_rowIdx], 0, list.Count - 1);
            _railSel[_rowIdx] = sel;
            var it = list[sel];

            _heroBadge.Text = it.Type == "live"
                ? "LIVE SPORTS  ·  VELVET"
                : (it.Type == "tv" ? "SERIES" : "MOVIE") + (it.Rating > 0 ? $"  ·  ★ {it.Rating:0.0}" : "");
            ApplyProviderPill(_heroProvPill, _heroProvLbl, it);
            _heroTitle.Text = it.Title;
            _heroMeta.Text = $"{it.Year}" + (_watchlist.Any(w => w.Tmdb == it.Tmdb && w.Type == it.Type) ? "  ·  ✓ Watchlist" : "");
            _heroDesc.Text = it.Overview;

            if (!it.ProvidersLoaded)
            {
                int rowCap = _rowIdx, selCap = sel;
                _ = Task.Run(async () =>
                {
                    if (await _svc.EnsureWatchProvidersAsync(it))
                    {
                        OnUi(() =>
                        {
                            if (_zone == Zone.Rail && _rowIdx == rowCap && _railSel[rowCap] == selCap)
                                ApplyProviderPill(_heroProvPill, _heroProvLbl, it);
                            if (_zone == Zone.Details && _dtItem == it)
                                UpdateDetailsProviderLine(it);
                        });
                    }
                });
            }

            int scrollX = Math.Max(0, sel - 3) * 212;
            _rowTracks[_rowIdx].Position2D = new Position2D(-scrollX, 56);

            for (int r = 0; r < RowCount; r++)
            {
                for (int i = 0; i < _rowCells[r].Count; i++)
                {
                    bool on = r == _rowIdx && i == sel;
                    var c = _rowCells[r][i].Card;
                    c.Scale = on ? new Vector3(1.08f, 1.08f, 1f) : new Vector3(1f, 1f, 1f);
                    c.BorderlineWidth = on ? 3.5f : 0f;
                    c.BorderlineColor = on ? Color.White : Color.Transparent;
                    c.Opacity = on ? 1f : 0.72f;
                }
            }
            HydrateRailPosters(_rowIdx);
        }

        /* ======================== MODALS ======================== */

        private void CloseAllModals()
        {
            CancelOkHold();
            _dtModal.Hide();
            _appsModal.Hide();
            _sheetModal.Hide();
            _srcModal.Hide();
            _ccModal.Hide();
            _swModal.Hide();
        }

        private void OpenDetails(MediaItem item, Zone returnTo)
        {
            if (item == null) return;
            _dtItem = item;
            _prevZone = returnTo;
            _dtSel = 0;
            _zone = Zone.Details;
            _dtTitle.Text = item.Title;
            _dtMeta.Text = $"{(item.Type == "tv" ? "Series" : "Movie")}  ·  {item.Year}" + (item.Rating > 0 ? $"  ·  ★ {item.Rating:0.0}" : "");
            UpdateDetailsProviderLine(item);
            _dtDesc.Text = string.IsNullOrEmpty(item.Overview) ? "No overview available." : item.Overview;
            _dtPoster.ResourceUrl = "";
            UpdateDetailsButtons();
            _dtModal.Show();
            _ = Task.Run(async () =>
            {
                var posterTask = _svc.EnsurePosterAsync(item);
                var provTask = _svc.EnsureWatchProvidersAsync(item);
                var p = await posterTask;
                if (p != null) OnUi(() => { if (_dtItem == item) _dtPoster.ResourceUrl = p; });
                if (await provTask) OnUi(() => { if (_dtItem == item) UpdateDetailsProviderLine(item); });
            });
        }

        private void UpdateDetailsButtons()
        {
            bool inWl = _dtItem != null && _watchlist.Any(w => w.Tmdb == _dtItem.Tmdb && w.Type == _dtItem.Type);
            _dtBtnLbls[2].Text = inWl ? "✓  In Watchlist" : "+  Watchlist";
            for (int i = 0; i < 3; i++)
            {
                bool on = i == _dtSel;
                _dtBtns[i].BackgroundColor = on ? Color.White : new Color(1f, 1f, 1f, 0.14f);
                _dtBtnLbls[i].TextColor = on ? C_BG : C_T1;
                _dtBtns[i].Scale = on ? new Vector3(1.06f, 1.06f, 1f) : new Vector3(1f, 1f, 1f);
            }
        }

        private void OpenApps()
        {
            _zone = Zone.Apps;
            _appSel = 0;
            while (_appsGrid.ChildCount > 0) _appsGrid.Remove(_appsGrid.GetChildAt(0));
            _appCells.Clear();

            const int cols = 6;
            const int cw = 250, ch = 176, gx = 42, gy = 36;
            for (int i = 0; i < _cat.AllApps.Count; i++)
            {
                var app = _cat.AllApps[i];
                int r = i / cols, c = i % cols;
                var card = new View
                {
                    Position2D = new Position2D(c * (cw + gx), r * (ch + gy)),
                    Size2D = new Size2D(cw, ch),
                    CornerRadius = 24f,
                    BackgroundColor = app.Bg,
                    PivotPoint = PivotPoint.Center,
                    PositionUsesPivotPoint = false
                };
                if (!string.IsNullOrEmpty(app.IconPath) && File.Exists(app.IconPath))
                {
                    card.Add(new ImageView(app.IconPath) { Position2D = new Position2D(75, 18), Size2D = new Size2D(100, 92), FittingMode = FittingModeType.ScaleToFill });
                }
                card.Add(new TextLabel(app.Label) { Position2D = new Position2D(10, 122), Size2D = new Size2D(cw - 20, 40), PointSize = 21f, TextColor = C_T1, HorizontalAlignment = HorizontalAlignment.Center, Ellipsis = true });
                var badge = new View { Position2D = new Position2D(cw - 32, 12), Size2D = new Size2D(20, 20), CornerRadius = 10f, BackgroundColor = C_ACC };
                if (!_cat.IsOnDock(app.Id)) badge.Hide();
                card.Add(badge);
                _appsGrid.Add(card);
                _appCells.Add((card, badge));
            }
            UpdateAppsFocus();
            _appsModal.Show();
        }

        private void UpdateAppsFocus()
        {
            if (_appCells.Count == 0) return;
            _appSel = Math.Clamp(_appSel, 0, _appCells.Count - 1);
            int row = _appSel / 6;
            _appsGrid.Position2D = new Position2D(96, 154 - Math.Max(0, row - 2) * 212);
            for (int i = 0; i < _appCells.Count; i++)
            {
                bool on = i == _appSel;
                var c = _appCells[i].Card;
                c.Scale = on ? new Vector3(1.08f, 1.08f, 1f) : new Vector3(1f, 1f, 1f);
                c.BorderlineWidth = on ? 3.5f : 0f;
                c.BorderlineColor = on ? Color.White : Color.Transparent;
                c.Opacity = on ? 1f : 0.78f;
            }
        }

        private void OpenSources()
        {
            _zone = Zone.Sources;
            _srcSel = 0;
            while (_srcList.ChildCount > 0) _srcList.Remove(_srcList.GetChildAt(0));
            _srcRows.Clear();
            var inputs = _cfg.ControlCenter.Inputs;
            for (int i = 0; i < inputs.Count; i++)
            {
                var row = new View { Position2D = new Position2D(0, i * 84), Size2D = new Size2D(680, 70), CornerRadius = 12f, BackgroundColor = new Color(1f, 1f, 1f, 0.12f) };
                row.Add(new TextLabel(inputs[i].Label) { Position2D = new Position2D(28, 0), Size2D = new Size2D(500, 70), PointSize = 26f, TextColor = C_T1, VerticalAlignment = VerticalAlignment.Center });
                _srcList.Add(row);
                _srcRows.Add(row);
            }
            UpdateSourcesFocus();
            _srcModal.Show();
        }

        private void UpdateSourcesFocus()
        {
            for (int i = 0; i < _srcRows.Count; i++)
            {
                bool on = i == _srcSel;
                _srcRows[i].BackgroundColor = on ? new Color(1f, 1f, 1f, 0.28f) : new Color(1f, 1f, 1f, 0.12f);
                _srcRows[i].BorderlineWidth = on ? 3f : 0f;
                _srcRows[i].BorderlineColor = on ? Color.White : Color.Transparent;
            }
        }

        private void OpenControlCenter()
        {
            _prevZone = _zone == Zone.ControlCenter ? Zone.Dock : _zone;
            _zone = Zone.ControlCenter;
            _ccSel = 0;
            BuildCcRows();
            _ccModal.Show();
            _ = Task.Run(async () =>
            {
                var st = await _vetro.ReadControlStateAsync();
                OnUi(() =>
                {
                    _ccState = st;
                    int pi = _cfg.ControlCenter.PictureModes.FindIndex(m => m.Code == st.PictureMode);
                    if (pi >= 0) _ccPicIdx = pi;
                    int si = _cfg.ControlCenter.SoundModes.FindIndex(m => m.Code == st.SoundMode);
                    if (si >= 0) _ccSndIdx = si;
                    RefreshCcValues();
                });
            });
        }

        private void BuildCcRows()
        {
            while (_ccList.ChildCount > 0) _ccList.Remove(_ccList.GetChildAt(0));
            _ccRows.Clear();
            string[] names =
            {
                "Sleep TV", "Brightness", "Picture Mode", "Sound Mode", "Input Source",
                "Open Apps (Switcher)", "New Wallpaper", "Refresh Movies & Series",
                "Default Home Launcher", "Open Samsung Home"
            };
            for (int i = 0; i < names.Length; i++)
            {
                var row = new View { Position2D = new Position2D(0, i * 76), Size2D = new Size2D(684, 66), CornerRadius = 14f, BackgroundColor = new Color(1f, 1f, 1f, 0.08f) };
                row.Add(new TextLabel(names[i]) { Position2D = new Position2D(24, 0), Size2D = new Size2D(360, 66), PointSize = 23f, TextColor = C_T1, VerticalAlignment = VerticalAlignment.Center });
                var val = new TextLabel("…") { Position2D = new Position2D(384, 0), Size2D = new Size2D(276, 66), PointSize = 21f, TextColor = C_ACC, HorizontalAlignment = HorizontalAlignment.End, VerticalAlignment = VerticalAlignment.Center };
                row.Add(val);
                _ccList.Add(row);
                _ccRows.Add((row, val));
            }
            RefreshCcValues();
            UpdateCcFocus();
        }

        private void RefreshCcValues()
        {
            if (_ccRows.Count < 10) return;
            var pics = _cfg.ControlCenter.PictureModes;
            var snds = _cfg.ControlCenter.SoundModes;
            var inps = _cfg.ControlCenter.Inputs;
            _ccRows[0].Val.Text = "OK: Now · ▶ 30m";
            _ccRows[1].Val.Text = _ccState.Brightness >= 0 ? $"◀ {_ccState.Brightness} / 50 ▶" : "◀ / ▶";
            _ccRows[2].Val.Text = pics.Count > 0 ? $"◀ {pics[_ccPicIdx % pics.Count].Name} ▶" : "—";
            _ccRows[3].Val.Text = snds.Count > 0 ? $"◀ {snds[_ccSndIdx % snds.Count].Name} ▶" : "—";
            _ccRows[4].Val.Text = inps.Count > 0 ? $"◀ {inps[_ccInpIdx % inps.Count].Label} ▶" : "—";
            _ccRows[5].Val.Text = _ccState.FreeMemMb > 0 ? $"Free {_ccState.FreeMemMb} MB" : "See open";
            _ccRows[6].Val.Text = "Fetch now";
            _ccRows[7].Val.Text = "TMDB refresh";
            bool isRustHome = _ccState.HomeAppId == VetroClient.NativeAppId;
            _ccRows[8].Val.Text = string.IsNullOrEmpty(_ccState.HomeAppId) ? "Set Settle Rust" : (isRustHome ? "Settle Rust ✓" : "Settle Web (OK→Rust)");
            _ccRows[9].Val.Text = $"RAM {NativeRust.RssMb():0.0} MB";
        }

        private void UpdateCcFocus()
        {
            for (int i = 0; i < _ccRows.Count; i++)
            {
                bool on = i == _ccSel;
                _ccRows[i].Row.BackgroundColor = on ? new Color(1f, 1f, 1f, 0.22f) : new Color(1f, 1f, 1f, 0.08f);
                _ccRows[i].Row.BorderlineWidth = on ? 3f : 0f;
                _ccRows[i].Row.BorderlineColor = on ? Color.White : Color.Transparent;
            }
        }

        private void OpenSwitcher()
        {
            CloseAllModals();
            _zone = Zone.Switcher;
            _swSel = 0;
            _swMem.Text = "Reading open apps…";
            while (_swRow.ChildCount > 0) _swRow.Remove(_swRow.GetChildAt(0));
            _swCells.Clear();
            _swItems.Clear();
            _swModal.Show();

            _ = Task.Run(async () =>
            {
                var ids = await _vetro.GetRunningAppIdsAsync();
                var st = await _vetro.ReadControlStateAsync();
                OnUi(() =>
                {
                    _swMem.Text = st.FreeMemMb > 0 ? $"Free memory: {st.FreeMemMb} MB  ·  Settle RAM: {NativeRust.RssMb():0.0} MB" : $"Settle RAM: {NativeRust.RssMb():0.0} MB";
                    _swItems = ids.Select(id => _cat.FindById(id) ?? new AppEntry { Id = id, Label = id }).ToList();
                    for (int i = 0; i < _swItems.Count; i++)
                    {
                        var app = _swItems[i];
                        var card = new View { Position2D = new Position2D(i * 340, 20), Size2D = new Size2D(304, 240), CornerRadius = 28f, BackgroundColor = app.Bg };
                        if (!string.IsNullOrEmpty(app.IconPath) && File.Exists(app.IconPath))
                            card.Add(new ImageView(app.IconPath) { Position2D = new Position2D(92, 30), Size2D = new Size2D(120, 110), FittingMode = FittingModeType.ScaleToFill });
                        card.Add(new TextLabel(app.Label) { Position2D = new Position2D(16, 160), Size2D = new Size2D(272, 54), PointSize = 26f, TextColor = C_T1, HorizontalAlignment = HorizontalAlignment.Center, Ellipsis = true });
                        _swRow.Add(card);
                        _swCells.Add(card);
                    }
                    if (_swItems.Count == 0) _swRow.Add(new TextLabel("No background apps running.") { Size2D = new Size2D(800, 60), PointSize = 28f, TextColor = C_T2 });
                    UpdateSwitcherFocus();
                });
            });
        }

        private void UpdateSwitcherFocus()
        {
            if (_swCells.Count == 0) return;
            _swSel = Math.Clamp(_swSel, 0, _swCells.Count - 1);
            for (int i = 0; i < _swCells.Count; i++)
            {
                bool on = i == _swSel;
                _swCells[i].Scale = on ? new Vector3(1.08f, 1.08f, 1f) : new Vector3(1f, 1f, 1f);
                _swCells[i].BorderlineWidth = on ? 4f : 0f;
                _swCells[i].BorderlineColor = on ? Color.White : Color.Transparent;
            }
        }

        /* ======================== DOCK MOVE & APP OPTIONS SHEET ======================== */

        private int DockAppCount() => _dockEntries.Count(e => e.Kind == "app");

        private void StartMoveMode()
        {
            if (_di < 0 || _di >= DockAppCount()) return;
            _moveBackup = new List<string>(_cat.DockIds);
            _moveStartIdx = _di;
            _sheetModal.Hide();
            _zone = Zone.Move;
            UpdateDockFocus();
            ShowToast("◀ / ▶ Mover   ·   OK Guardar   ·   Back Cancelar");
        }

        private void HandleMoveKey(string k, bool isOk, bool isBack)
        {
            int n = DockAppCount();
            if (k == "Left" && _di > 0)
            {
                if (_cat.MoveDockItem(_di, _di - 1)) { _di--; RebuildDock(); UpdateDockFocus(); }
            }
            else if (k == "Right" && _di + 1 < n)
            {
                if (_cat.MoveDockItem(_di, _di + 1)) { _di++; RebuildDock(); UpdateDockFocus(); }
            }
            else if (isOk)
            {
                _cat.CommitDockOrder(_cat.DockIds);
                _zone = Zone.Dock;
                UpdateDockFocus();
                ShowToast("Dock guardado");
            }
            else if (isBack)
            {
                if (_moveBackup != null) _cat.CommitDockOrder(_moveBackup);
                _di = Math.Clamp(_moveStartIdx, 0, Math.Max(0, _dockEntries.Count - 1));
                _zone = Zone.Dock;
                RebuildDock();
                UpdateDockFocus();
                ShowToast("Cambio cancelado");
            }
        }

        private void OpenAppSheet(AppEntry app, Zone returnTo)
        {
            if (app == null || app.Kind != "app") return;
            _sheetApp = app;
            _sheetReturn = returnTo;
            _sheetMode = "menu";
            _sheetSel = 0;
            _zone = Zone.Sheet;
            PaintAppSheet();
            _sheetModal.Show();
        }

        private void CloseAppSheet()
        {
            _sheetModal.Hide();
            _zone = _sheetReturn;
            if (_zone == Zone.Apps) RefreshAppBadges();
            UpdateVisualMode();
        }

        private void RefreshAppBadges()
        {
            for (int i = 0; i < _appCells.Count && i < _cat.AllApps.Count; i++)
            {
                if (_cat.IsOnDock(_cat.AllApps[i].Id)) _appCells[i].Badge.Show();
                else _appCells[i].Badge.Hide();
            }
        }

        private void PaintAppSheet()
        {
            while (_sheetList.ChildCount > 0) _sheetList.Remove(_sheetList.GetChildAt(0));
            _sheetRows.Clear();
            _sheetOpts.Clear();

            bool onDock = _cat.IsOnDock(_sheetApp.Id);
            int pos = _cat.DockPosition(_sheetApp.Id);
            int dockCount = _cat.DockIds.Count;
            bool full = dockCount >= AppCatalog.MaxDockApps;

            if (_sheetMode == "menu")
            {
                _sheetTitle.Text = _sheetApp.Label;
                _sheetSub.Text = $"Dock {dockCount} / {AppCatalog.MaxDockApps}" + (onDock ? $"  ·  Posición {pos + 1}" : (full ? "  ·  Lleno" : ""));
                if (_sheetReturn == Zone.Dock && onDock)
                {
                    _sheetOpts.Add(("move", "◀ ▶  Mover en el Dock", "", -1));
                    if (dockCount > 1) _sheetOpts.Add(("remove", "✕  Quitar del Dock", "", -1));
                    _sheetOpts.Add(("add_pick", "+  Añadir otra app al Dock…", "All Apps", -1));
                    _sheetOpts.Add(("open", "▶  Abrir app", "", -1));
                    if (_cat.CanUninstall(_sheetApp)) _sheetOpts.Add(("uninstall", "🗑  Desinstalar app…", "", -1));
                    _sheetOpts.Add(("reset", "↺  Restablecer Dock", "", -1));
                    _sheetOpts.Add(("cancel", "Cancelar", "", -1));
                }
                else
                {
                    _sheetOpts.Add(("open", "▶  Abrir app", "", -1));
                    if (!onDock && !full) _sheetOpts.Add(("add", "+  Añadir al Dock", "", -1));
                    if (!onDock) _sheetOpts.Add(("replace_pick", "⇄  Reemplazar una app del Dock…", "", -1));
                    if (onDock && dockCount > 1) _sheetOpts.Add(("remove", "✕  Quitar del Dock", "", -1));
                    if (_cat.CanUninstall(_sheetApp)) _sheetOpts.Add(("uninstall", "🗑  Desinstalar app…", "", -1));
                    _sheetOpts.Add(("reset", "↺  Restablecer Dock por defecto", "", -1));
                    _sheetOpts.Add(("cancel", "Cancelar", "", -1));
                }
            }
            else if (_sheetMode == "confirm_uninstall")
            {
                _sheetTitle.Text = $"Desinstalar {_sheetApp.Label}?";
                _sheetSub.Text = "Se borrará la app y sus datos del TV. No se puede deshacer.";
                _sheetOpts.Add(("cancel", "Cancelar", "Seguro", -1));
                _sheetOpts.Add(("uninstall_ok", $"🗑  Sí, desinstalar {_sheetApp.Label}", "", -1));
            }
            else
            {
                _sheetTitle.Text = "Reemplazar qué app?";
                _sheetSub.Text = $"Se cambiará por {_sheetApp.Label} en esa misma posición";
                for (int i = 0; i < _cat.DockIds.Count; i++)
                {
                    var existing = _cat.FindById(_cat.DockIds[i]);
                    _sheetOpts.Add(("swap", existing?.Label ?? _cat.DockIds[i], $"Posición {i + 1}", i));
                }
            }

            for (int i = 0; i < _sheetOpts.Count; i++)
            {
                var opt = _sheetOpts[i];
                var row = new View { Position2D = new Position2D(0, i * 74), Size2D = new Size2D(696, 64), CornerRadius = 14f, BackgroundColor = new Color(1f, 1f, 1f, 0.08f) };
                row.Add(new TextLabel(opt.Label) { Position2D = new Position2D(24, 0), Size2D = new Size2D(460, 64), PointSize = 23f, TextColor = C_T1, VerticalAlignment = VerticalAlignment.Center, Ellipsis = true });
                if (!string.IsNullOrEmpty(opt.Right))
                    row.Add(new TextLabel(opt.Right) { Position2D = new Position2D(490, 0), Size2D = new Size2D(182, 64), PointSize = 19f, TextColor = C_ACC, HorizontalAlignment = HorizontalAlignment.End, VerticalAlignment = VerticalAlignment.Center });
                _sheetList.Add(row);
                _sheetRows.Add(row);
            }
            _sheetSel = Math.Clamp(_sheetSel, 0, Math.Max(0, _sheetRows.Count - 1));
            UpdateSheetFocus();
        }

        private void UpdateSheetFocus()
        {
            for (int i = 0; i < _sheetRows.Count; i++)
            {
                bool on = i == _sheetSel;
                _sheetRows[i].BackgroundColor = on ? new Color(1f, 1f, 1f, 0.24f) : new Color(1f, 1f, 1f, 0.08f);
                _sheetRows[i].BorderlineWidth = on ? 3f : 0f;
                _sheetRows[i].BorderlineColor = on ? Color.White : Color.Transparent;
            }
        }

        private void HandleSheetKey(string k, bool isOk, bool isBack)
        {
            if (isBack)
            {
                if (_sheetMode != "menu") { _sheetMode = "menu"; _sheetSel = 0; PaintAppSheet(); return; }
                CloseAppSheet();
                return;
            }
            if (k == "Up" && _sheetSel > 0) { _sheetSel--; UpdateSheetFocus(); return; }
            if (k == "Down" && _sheetSel + 1 < _sheetRows.Count) { _sheetSel++; UpdateSheetFocus(); return; }
            if (!isOk || _sheetSel < 0 || _sheetSel >= _sheetOpts.Count) return;

            var opt = _sheetOpts[_sheetSel];
            switch (opt.Key)
            {
                case "cancel":
                    CloseAppSheet();
                    break;
                case "open":
                    CloseAppSheet();
                    if (!_cat.Launch(_sheetApp.Id)) _ = _vetro.LaunchAppAsync(_sheetApp.Id);
                    break;
                case "move":
                    StartMoveMode();
                    break;
                case "add_pick":
                    _sheetModal.Hide();
                    OpenApps();
                    ShowToast("Mantén OK en cualquier app para añadirla al Dock");
                    break;
                case "add":
                    if (_cat.AddToDock(_sheetApp.Id))
                    {
                        RebuildDock();
                        CloseAppSheet();
                        ShowToast($"{_sheetApp.Label} añadida al Dock");
                    }
                    else ShowToast($"El Dock ya tiene {AppCatalog.MaxDockApps} apps");
                    break;
                case "remove":
                    if (_cat.RemoveFromDock(_sheetApp.Id))
                    {
                        RebuildDock();
                        CloseAppSheet();
                        ShowToast($"{_sheetApp.Label} quitada del Dock");
                    }
                    else ShowToast("Debe quedar al menos 1 app en el Dock");
                    break;
                case "replace_pick":
                    _sheetMode = "replace";
                    _sheetSel = 0;
                    PaintAppSheet();
                    break;
                case "swap":
                    if (_cat.ReplaceOnDock(opt.Index, _sheetApp.Id))
                    {
                        RebuildDock();
                        CloseAppSheet();
                        ShowToast($"{_sheetApp.Label} puesta en posición {opt.Index + 1}");
                    }
                    break;
                case "uninstall":
                    _sheetMode = "confirm_uninstall";
                    _sheetSel = 0; // Cancel focused first
                    PaintAppSheet();
                    break;
                case "uninstall_ok":
                    {
                        var targetApp = _sheetApp;
                        CloseAppSheet();
                        _ = RunUninstallAppAsync(targetApp);
                    }
                    break;
                case "reset":
                    _cat.ResetDockToDefault();
                    RebuildDock();
                    CloseAppSheet();
                    ShowToast("Dock restablecido");
                    break;
            }
        }

        private async Task RunUninstallAppAsync(AppEntry app)
        {
            if (app == null) return;
            OnUi(() => ShowToast($"Desinstalando {app.Label}…"));
            var (ok, output) = await _vetro.UninstallAppAsync(app.PackageId, app.Id);
            await Task.Delay(500);
            await _cat.RefreshInstalledAsync();
            bool stillInstalled = _cat.AllApps.Any(a => a.Id == app.Id);
            OnUi(() =>
            {
                if (!stillInstalled)
                {
                    if (_cat.IsOnDock(app.Id)) _cat.RemoveFromDock(app.Id);
                    RebuildDock();
                    if (_zone == Zone.Apps) OpenApps();
                    ShowToast($"{app.Label} desinstalada");
                }
                else
                {
                    var tail = string.IsNullOrWhiteSpace(output) ? "Vetro no pudo desinstalarla" : output.Trim().Split('\n').Last().Trim();
                    if (tail.Length > 48) tail = tail.Substring(0, 47) + "…";
                    ShowToast($"El TV mantuvo {app.Label}: {tail}");
                }
            });
        }

        private void CancelOkHold()
        {
            _okHeld = false;
            _okHoldFired = false;
            try { _okHoldTimer?.Stop(); } catch { }
        }

        /* ======================== KEY HANDLER ======================== */

        private void OnKeyEvent(object sender, Window.KeyEventArgs e)
        {
            var k = e.Key.KeyPressedName;
            bool isOk = k == "Return" || k == "Select" || k == "KP_Enter";

            // Hold-OK (550 ms) on Dock apps or All Apps -> open Move / Add / Remove sheet
            if (isOk && (_zone == Zone.Dock || _zone == Zone.Apps))
            {
                bool canHold = _zone == Zone.Apps
                    ? (_appSel >= 0 && _appSel < _cat.AllApps.Count)
                    : (_di >= 0 && _di < _dockEntries.Count && _dockEntries[_di].Kind == "app");

                if (canHold)
                {
                    if (e.Key.State == Key.StateType.Down)
                    {
                        if (!_okHeld)
                        {
                            _okHeld = true;
                            _okHoldFired = false;
                            var capturedZone = _zone;
                            _okHoldTimer?.Stop();
                            _okHoldTimer = new Timer(550);
                            _okHoldTimer.Tick += (_, __) =>
                            {
                                if (!_okHeld || _zone != capturedZone) return false;
                                _okHoldFired = true;
                                if (capturedZone == Zone.Dock && _di < _dockEntries.Count)
                                    StartMoveMode();
                                else if (capturedZone == Zone.Apps && _appSel < _cat.AllApps.Count)
                                    OpenAppSheet(_cat.AllApps[_appSel], Zone.Apps);
                                return false;
                            };
                            _okHoldTimer.Start();
                        }
                        return;
                    }
                    if (e.Key.State == Key.StateType.Up)
                    {
                        bool wasHeld = _okHeld;
                        bool fired = _okHoldFired;
                        CancelOkHold();
                        if (wasHeld && !fired)
                        {
                            if (_zone == Zone.Dock) HandleDockKey(k, true, false);
                            else if (_zone == Zone.Apps) HandleAppsKey(k, true, false);
                        }
                        return;
                    }
                }
            }

            if (e.Key.State != Key.StateType.Down) return;
            if (!isOk && _okHeld) CancelOkHold();

            // Global shortcuts: Red / double PlayPause -> Control Center; Green -> Switcher
            if (k == "XF86Red" || k == "Menu")
            {
                if (_zone == Zone.ControlCenter) { _ccModal.Hide(); _zone = _prevZone; UpdateVisualMode(); }
                else OpenControlCenter();
                return;
            }
            if (k == "XF86PlayPause" || k == "XF86AudioPlay" || k == "XF86AudioPause")
            {
                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                if (now - _lastPlayPauseMs < 480)
                {
                    _lastPlayPauseMs = 0;
                    if (_zone == Zone.ControlCenter) { _ccModal.Hide(); _zone = _prevZone; UpdateVisualMode(); }
                    else OpenControlCenter();
                }
                else _lastPlayPauseMs = now;
                return;
            }
            if (k == "XF86Green")
            {
                if (_zone == Zone.Switcher) { _swModal.Hide(); _zone = Zone.Dock; UpdateVisualMode(); }
                else OpenSwitcher();
                return;
            }

            bool isBack = k == "XF86Back" || k == "Escape" || k == "BackSpace";

            switch (_zone)
            {
                case Zone.Dock: HandleDockKey(k, isOk, isBack); break;
                case Zone.Move: HandleMoveKey(k, isOk, isBack); break;
                case Zone.Sheet: HandleSheetKey(k, isOk, isBack); break;
                case Zone.Full: _zone = Zone.Dock; UpdateVisualMode(); break;
                case Zone.Surprise: HandleSurpriseKey(k, isOk, isBack); break;
                case Zone.Rail: HandleRailKey(k, isOk, isBack); break;
                case Zone.Details: HandleDetailsKey(k, isOk, isBack); break;
                case Zone.Apps: HandleAppsKey(k, isOk, isBack); break;
                case Zone.Sources: HandleSourcesKey(k, isOk, isBack); break;
                case Zone.ControlCenter: HandleCcKey(k, isOk, isBack); break;
                case Zone.Switcher: HandleSwitcherKey(k, isOk, isBack); break;
            }
        }

        private void HandleDockKey(string k, bool isOk, bool isBack)
        {
            if (k == "Left" && _di > 0) { _di--; UpdateDockFocus(); }
            else if (k == "Right" && _di + 1 < _dockEntries.Count) { _di++; UpdateDockFocus(); }
            else if (k == "Up") { _zone = _di == _dockEntries.Count - 1 ? Zone.Surprise : Zone.Full; UpdateVisualMode(); }
            else if (k == "Down")
            {
                int first = FirstNonEmptyRow();
                if (first >= 0) { _rowIdx = first; _zone = Zone.Rail; UpdateVisualMode(); }
            }
            else if ((k == "XF86Blue" || k == "XF86Info" || k == "XF86Yellow") && _di < _dockEntries.Count && _dockEntries[_di].Kind == "app")
            {
                OpenAppSheet(_dockEntries[_di], Zone.Dock);
            }
            else if (isOk && _di < _dockEntries.Count)
            {
                var entry = _dockEntries[_di];
                if (entry.Kind == "apps") OpenApps();
                else if (entry.Kind == "sources") OpenSources();
                else if (!_cat.Launch(entry.Id)) _ = _vetro.LaunchAppAsync(entry.Id);
            }
            else if (isBack) { Window.Instance.Lower(); }
        }

        private void HandleSurpriseKey(string k, bool isOk, bool isBack)
        {
            if (k == "Down" || isBack) { _zone = Zone.Dock; UpdateVisualMode(); }
            else if (isOk)
            {
                ShowToast("Rolling a surprise pick…");
                _ = Task.Run(async () =>
                {
                    var pick = await _svc.RollSurpriseAsync();
                    OnUi(() => { if (pick != null) OpenDetails(pick, Zone.Dock); else ShowToast("Couldn't roll a pick right now"); });
                });
            }
        }

        private int FirstNonEmptyRow() { for (int r = 0; r < RowCount; r++) if (_rowItems[r].Count > 0) return r; return -1; }

        private void HandleRailKey(string k, bool isOk, bool isBack)
        {
            var list = _rowItems[_rowIdx];
            if (k == "Left" && _railSel[_rowIdx] > 0) { _railSel[_rowIdx]--; UpdateRailFocus(); }
            else if (k == "Right" && _railSel[_rowIdx] + 1 < list.Count) { _railSel[_rowIdx]++; UpdateRailFocus(); }
            else if (k == "Up")
            {
                int prev = -1;
                for (int r = _rowIdx - 1; r >= 0; r--) if (_rowItems[r].Count > 0) { prev = r; break; }
                if (prev >= 0) { _rowIdx = prev; UpdateVisualMode(); }
                else { _zone = Zone.Dock; UpdateVisualMode(); }
            }
            else if (k == "Down")
            {
                for (int r = _rowIdx + 1; r < RowCount; r++) if (_rowItems[r].Count > 0) { _rowIdx = r; UpdateVisualMode(); break; }
            }
            else if (isBack) { _zone = Zone.Dock; UpdateVisualMode(); }
            else if (isOk && list.Count > 0)
            {
                var picked = list[_railSel[_rowIdx]];
                if (picked.Type == "live")
                {
                    ShowToast($"Opening {picked.Title} in Velvet…");
                    _ = _cat.LaunchInVelvetAsync(picked);
                }
                else
                {
                    OpenDetails(picked, Zone.Rail);
                }
            }
        }

        private void HandleDetailsKey(string k, bool isOk, bool isBack)
        {
            if (isBack) { _dtModal.Hide(); _zone = _prevZone; UpdateVisualMode(); return; }
            if (k == "Left" && _dtSel > 0) { _dtSel--; UpdateDetailsButtons(); }
            else if (k == "Right" && _dtSel < 2) { _dtSel++; UpdateDetailsButtons(); }
            else if (isOk && _dtItem != null)
            {
                if (_dtSel == 0) { ShowToast("Opening in Nuvio…"); _cat.LaunchInNuvio(_dtItem); }
                else if (_dtSel == 1) { ShowToast($"Opening {_dtItem.Title} in Velvet…"); _ = _cat.LaunchInVelvetAsync(_dtItem); }
                else
                {
                    int idx = _watchlist.FindIndex(w => w.Tmdb == _dtItem.Tmdb && w.Type == _dtItem.Type);
                    if (idx >= 0) { _watchlist.RemoveAt(idx); ShowToast("Removed from Watchlist"); }
                    else { _watchlist.Insert(0, _dtItem); ShowToast("Added to Watchlist"); }
                    _svc.SaveWatchlist(_watchlist);
                    _rowItems[3] = new List<MediaItem>(_watchlist);
                    BuildRailShells();
                    UpdateDetailsButtons();
                }
            }
        }

        private void HandleAppsKey(string k, bool isOk, bool isBack)
        {
            if (isBack) { _appsModal.Hide(); _zone = Zone.Dock; UpdateVisualMode(); return; }
            if (k == "Left" && _appSel > 0) { _appSel--; UpdateAppsFocus(); }
            else if (k == "Right" && _appSel + 1 < _cat.AllApps.Count) { _appSel++; UpdateAppsFocus(); }
            else if (k == "Up" && _appSel >= 6) { _appSel -= 6; UpdateAppsFocus(); }
            else if (k == "Down" && _appSel + 6 < _cat.AllApps.Count) { _appSel += 6; UpdateAppsFocus(); }
            else if ((k == "XF86Blue" || k == "XF86Info" || k == "XF86Yellow") && _appSel < _cat.AllApps.Count)
            {
                OpenAppSheet(_cat.AllApps[_appSel], Zone.Apps);
            }
            else if (isOk && _appSel < _cat.AllApps.Count)
            {
                var app = _cat.AllApps[_appSel];
                if (!_cat.Launch(app.Id)) _ = _vetro.LaunchAppAsync(app.Id);
            }
        }

        private void HandleSourcesKey(string k, bool isOk, bool isBack)
        {
            if (isBack) { _srcModal.Hide(); _zone = Zone.Dock; UpdateVisualMode(); return; }
            if (k == "Up" && _srcSel > 0) { _srcSel--; UpdateSourcesFocus(); }
            else if (k == "Down" && _srcSel + 1 < _srcRows.Count) { _srcSel++; UpdateSourcesFocus(); }
            else if (isOk && _srcSel < _cfg.ControlCenter.Inputs.Count)
            {
                var inp = _cfg.ControlCenter.Inputs[_srcSel];
                ShowToast($"Switching to {inp.Label}…");
                _ = _vetro.SwitchInputAsync(inp.Type, inp.Label);
            }
        }

        private void HandleCcKey(string k, bool isOk, bool isBack)
        {
            if (isBack) { _ccModal.Hide(); _zone = _prevZone; UpdateVisualMode(); return; }
            if (k == "Up" && _ccSel > 0) { _ccSel--; UpdateCcFocus(); return; }
            if (k == "Down" && _ccSel + 1 < _ccRows.Count) { _ccSel++; UpdateCcFocus(); return; }

            int dir = k == "Right" ? 1 : (k == "Left" ? -1 : 0);
            if (_ccSel == 0 && (isOk || dir != 0))
            {
                if (dir > 0) { ShowToast("Sleep timer: 30 minutes"); _ = _vetro.SleepInMinutesAsync(30); }
                else { _ = _vetro.SleepNowAsync(); }
            }
            else if (_ccSel == 1 && dir != 0)
            {
                int next = Math.Clamp((_ccState.Brightness >= 0 ? _ccState.Brightness : 24) + dir * 2, 0, 50);
                _ccState.Brightness = next;
                RefreshCcValues();
                _ = _vetro.SetBrightnessAsync(next);
            }
            else if (_ccSel == 2 && (isOk || dir != 0) && _cfg.ControlCenter.PictureModes.Count > 0)
            {
                int n = _cfg.ControlCenter.PictureModes.Count;
                _ccPicIdx = (_ccPicIdx + (dir < 0 ? n - 1 : 1)) % n;
                var m = _cfg.ControlCenter.PictureModes[_ccPicIdx];
                RefreshCcValues();
                _ = _vetro.SetPictureModeAsync(m.Code);
            }
            else if (_ccSel == 3 && (isOk || dir != 0) && _cfg.ControlCenter.SoundModes.Count > 0)
            {
                int n = _cfg.ControlCenter.SoundModes.Count;
                _ccSndIdx = (_ccSndIdx + (dir < 0 ? n - 1 : 1)) % n;
                var m = _cfg.ControlCenter.SoundModes[_ccSndIdx];
                RefreshCcValues();
                _ = _vetro.SetSoundModeAsync(m.Code);
            }
            else if (_ccSel == 4 && (isOk || dir != 0) && _cfg.ControlCenter.Inputs.Count > 0)
            {
                int n = _cfg.ControlCenter.Inputs.Count;
                if (dir != 0) { _ccInpIdx = (_ccInpIdx + (dir < 0 ? n - 1 : 1)) % n; RefreshCcValues(); }
                if (isOk) { var inp = _cfg.ControlCenter.Inputs[_ccInpIdx]; ShowToast($"Switching to {inp.Label}…"); _ = _vetro.SwitchInputAsync(inp.Type, inp.Label); }
            }
            else if (_ccSel == 5 && isOk) { OpenSwitcher(); }
            else if (_ccSel == 6 && isOk)
            {
                ShowToast("Fetching new wallpaper…");
                _ = Task.Run(async () =>
                {
                    var (wp, wm) = await _svc.RefreshWallpaperAsync(true);
                    OnUi(() => { ApplyWallpaper(wp, wm); ShowToast(wp != null ? "Wallpaper updated!" : "Couldn't fetch wallpaper"); });
                });
            }
            else if (_ccSel == 7 && isOk)
            {
                ShowToast("Refreshing TMDB picks…");
                _ = Task.Run(async () =>
                {
                    var s = await _svc.RefreshTrendingAsync("tv", true);
                    var m = await _svc.RefreshTrendingAsync("movie", true);
                    var lv = await _svc.RefreshLiveEventsAsync();
                    OnUi(() => { _rowItems[0] = s; _rowItems[1] = m; _rowItems[2] = lv; BuildRailShells(); ShowToast("Picks & Live Events refreshed!"); });
                });
            }
            else if (_ccSel == 8 && isOk)
            {
                var target = _ccState.HomeAppId == VetroClient.NativeAppId ? VetroClient.WebAppId : VetroClient.NativeAppId;
                ShowToast("Updating Vetro Home rule…");
                _ = Task.Run(async () =>
                {
                    var (ok, msg) = await _vetro.SetDefaultHomeAsync(target);
                    OnUi(() => { if (ok) _ccState.HomeAppId = target; RefreshCcValues(); ShowToast(msg); });
                });
            }
            else if (_ccSel == 9 && isOk && _cfg.SamsungHome.Count > 0)
            {
                _ccModal.Hide(); _zone = Zone.Dock; UpdateVisualMode();
                _ = _vetro.LaunchAppAsync(_cfg.SamsungHome[0]);
            }
        }

        private void HandleSwitcherKey(string k, bool isOk, bool isBack)
        {
            if (isBack) { _swModal.Hide(); _zone = Zone.Dock; UpdateVisualMode(); return; }
            if (_swItems.Count == 0) return;
            if (k == "Left" && _swSel > 0) { _swSel--; UpdateSwitcherFocus(); }
            else if (k == "Right" && _swSel + 1 < _swItems.Count) { _swSel++; UpdateSwitcherFocus(); }
            else if (isOk) { _cat.Launch(_swItems[_swSel].Id); }
            else if (k == "Up")
            {
                var app = _swItems[_swSel];
                ShowToast($"Closing {app.Label}…");
                _ = Task.Run(async () =>
                {
                    await _vetro.KillAppAsync(app.Id);
                    await Task.Delay(350);
                    OnUi(OpenSwitcher);
                });
            }
        }

        static void Main(string[] args)
        {
            var app = new Program();
            app.Run(args);
        }
    }
}
