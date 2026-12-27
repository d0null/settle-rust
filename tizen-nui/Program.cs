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
    internal enum Zone { Dock, Move, Sheet, Full, Surprise, Rail, Details, Apps, Sources, ControlCenter, Switcher, Search }

    internal sealed class Program : NUIApplication
    {
        private AppConfig _cfg;
        private DataServices _svc;
        private VetroClient _vetro;
        private AppCatalog _cat;
        private SynchronizationContext _uiCtx;

        private Zone _zone = Zone.Dock;
        private Zone _prevZone = Zone.Dock;

        // Wallpaper, cinema backdrop, living gallery & adaptive theme layers
        private View _stage;
        private ImageView _wallImg;
        private ImageView _wallImgB;
        private bool _wallActiveA = true;
        private ImageView _backdropImg;
        private ImageView _backdropImgB;
        private bool _bgActiveA = true;
        private ImageView _moodGlow;
        private View _homeScrim, _heroScrim;
        private Color _wallAcc = new(1.0f, 0.698f, 0.247f, 1f);
        private Color _themeAcc = new(1.0f, 0.698f, 0.247f, 1f);
        private View _ambientBox, _greetDot;
        private TextLabel _greetLbl, _clkShadow, _clkLbl, _dateLbl, _wxLbl;
        private ImageView _wxIcon;
        private View _fcRow;
        private readonly (View Card, ImageView Icon, TextLabel Day, TextLabel Temp)[] _fcCards = new (View, ImageView, TextLabel, TextLabel)[3];
        private bool _fcBuilt;
        private View _ethPill, _bcvPill, _pcPill, _pcDot, _livePill, _liveDot;
        private TextLabel _ethPx, _ethChg, _bcvPx, _pcTxt, _liveTxt;
        private TextLabel _cap1, _cap2;
        private View _surpriseBtn;
        private View _fullBox;
        private TextLabel _fullClk, _fullDate, _fullWx, _fullCap, _fullCred;
        private Animation _wallFadeAnim, _kbAnim, _livePulseAnim;
        private bool _kbZoomed;
        private Timer _kbTimer, _idleTimer, _wallCleanupTimer;
        private bool _accentApplied;

        // Dock & Move mode
        private View _dockWrap, _dockPill, _dockBar, _dockLabelBox;
        private TextLabel _dockLabel;
        private ImageView _dockGlow, _dockShadow, _dockRim;
        private Animation _dockLabelAnim, _dockFocusAnim;
        private List<AppEntry> _dockEntries = new();
        private readonly List<(View Card, TextLabel Lbl)> _dockNodes = new();
        private int _di;
        private List<string> _moveBackup;
        private int _moveStartIdx;
        private const int DockStartX = 96;
        private const int DockCardY = 22;
        private const int DockCardW = 176;
        private const int DockCardH = 120;
        private const int DockGap = 18;

        // App options sheet (Hold OK / Blue on Dock or All Apps)
        private View _sheetModal, _sheetList;
        private TextLabel _sheetTitle, _sheetSub;
        private readonly List<View> _sheetRows = new();
        private readonly List<(string Key, string Label, string Right, int Index)> _sheetOpts = new();
        private AppEntry _sheetApp;
        private Zone _sheetReturn = Zone.Dock;
        private string _sheetMode = "menu"; // "menu" | "replace" | "confirm_uninstall"
        private int _sheetSel;

        // Hold-OK state
        private bool _okHeld;
        private bool _okHoldFired;
        private Zone _okHoldZone;
        private Timer _okHoldTimer;

        // Rails & Hero
        private View _heroBox, _heroProvPill;
        private TextLabel _heroBadge, _heroProvLbl, _heroCounter, _heroTitle, _heroTagline, _heroMeta, _heroDesc;
        private View _railsWrap;
        private ImageView _railCardGlow;
        private Animation _railGlowAnim;
        private const int RowContinue = 0;
        private const int RowShows = 1;
        private const int RowMovies = 2;
        private const int RowLive = 3;
        private const int RowWatchlist = 4;
        private const int RowCount = 5;
        private readonly string[] _rowTitles = { "CONTINUE WATCHING", "SERIES THIS WEEK", "MOVIES THIS WEEK", "LIVE EVENTS", "WATCHLIST" };
        private readonly List<MediaItem>[] _rowItems = { new(), new(), new(), new(), new() };
        private readonly View[] _rowContainers = new View[RowCount];
        private readonly View[] _rowTracks = new View[RowCount];
        private readonly View[] _rowAccDots = new View[RowCount];
        private readonly List<(View Wrap, View Card, ImageView Poster, TextLabel Fallback, View TagPill, TextLabel TagLbl)>[] _rowCells = { new(), new(), new(), new(), new() };
        private readonly bool[] _rowBuilt = new bool[RowCount];
        private readonly int[] _rowGen = new int[RowCount];
        private bool _railsDataLoaded;
        private int _rowIdx;
        private readonly int[] _railSel = new int[RowCount];
        private List<MediaItem> _watchlist = new();
        private readonly HashSet<(string Type, int Tmdb)> _watchlistSet = new();

        // Details modal (3 buttons: Velvet, Nuvio, Watchlist)
        private View _dtModal, _dtProvPill;
        private ImageView _dtPoster;
        private TextLabel _dtTitle, _dtTagline, _dtMeta, _dtProvLbl, _dtProvInfo, _dtDesc, _dtCast;
        private readonly View[] _dtBtns = new View[3];
        private readonly TextLabel[] _dtBtnLbls = new TextLabel[3];
        private MediaItem _dtItem;
        private int _dtSel;
        private Timer _bgCleanupTimer;

        // Unified Cinema Search modal (on-screen TV keyboard + live Velvet/TMDB/Live results)
        private View _srchModal, _srchKeysWrap, _srchResWrap;
        private TextLabel _srchQueryLbl, _srchStatusLbl;
        private readonly List<(View Btn, TextLabel Lbl, string Key)> _srchKeyBtns = new();
        private readonly List<(View Card, ImageView Poster, TextLabel Title, TextLabel Meta)> _srchResCards = new();
        private readonly MediaItem[] _srchSlotItems = new MediaItem[8];
        private int _srchActiveCount;
        private List<MediaItem> _srchResults = new();
        private string _srchQuery = "";
        private bool _srchInResults;
        private int _srchKeySel;
        private int _lastSrchKeySel = -1;
        private int _srchResSel;
        private int _lastSrchResSel = -1;
        private CancellationTokenSource _srchCts;

        // All Apps modal
        private View _appsModal, _appsGrid;
        private readonly List<(View Card, View Badge)> _appCells = new();
        private readonly List<(ImageView Img, string Path)> _appIcons = new();
        private int _appSel;
        private int _appsBuiltVersion = -1;

        // Sources modal
        private View _srcModal, _srcList;
        private readonly List<View> _srcRows = new();
        private int _srcSel;
        private bool _srcBuilt;
        private int _lastSrcSel = -1;

        // Control Center modal (12 rows + live Rust SoC/RAM telemetry + Cinema Scenes + Brightness bar)
        private View _ccModal, _ccPanel, _ccList, _ccBriTrack, _ccBriFill;
        private TextLabel _ccTelemetryLbl;
        private readonly List<(View Row, TextLabel Val)> _ccRows = new();
        private int _ccSel;
        private int _lastCcSel = -1;
        private VetroState _ccState = new();
        private CacheStats _ccCacheStats = new();
        private long _ccCacheStatsAtMs;
        private int _ccSceneIdx, _ccPicIdx, _ccSndIdx, _ccInpIdx;
        private static readonly (string Name, int Backlight, int PicMode, int SndMode)[] CinemaScenes =
        {
            ("Movie Night", 20, 65538, 1),
            ("Sports",      42, 65537, 5),
            ("Late Night",  10, 65538, 1),
            ("Daylight",    46, 65537, 1)
        };
        private CancellationTokenSource _ccBriCts, _ccPicCts, _ccSndCts;
        private CancellationTokenSource _railFocusCts;
        private CancellationTokenSource _railHydrateCts;

        // App Switcher modal
        private View _swModal, _swRow;
        private TextLabel _swMem;
        private List<AppEntry> _swItems = new();
        private readonly List<View> _swCells = new();
        private int _swSel;
        private int _lastSwSel = -1;
        private float _lastSwX;
        private Animation _swXAnim;

        // Toast & timers
        private View _toastBox;
        private TextLabel _toastLbl;
        private Timer _clockTimer, _toastTimer, _bgPollTimer;
        private long _lastPlayPauseMs;
        private long _lastPcCheckMs;
        private long _lastVelvetSyncMs;
        private long _bootStartMs;
        private int _pcOfflineStreak;

        // Change-detection & animation caches
        private string _lastClk = "";
        private string _lastDate = "";
        private string _lastGreet = "";
        private string _lastFullWx = "";
        private long _lastWxAt = -1;
        private long _lastEthAt = -1;
        private long _lastBcvAt = -1;
        private string _lastPcState = "";
        private int _lastLiveCount = -1;
        private string _loadedWallSig = "";
        private string _loadedBackdropPath = "";
        private int _lastFocusRow = -1;
        private int _lastFocusCol = -1;
        private int _lastDockIdx = -1;
        private bool _lastDockIn;
        private bool _lastDockMove;
        private Zone? _lastVisualZone;
        private int _lastAppSel = -1;
        private int _lastDtSel = -1;
        private int _lastSheetSel = -1;
        private float _lastRailsY = 956f;
        private readonly float[] _lastTrackX = new float[RowCount];
        private float _lastAppsY = 154f;
        private Animation _railsYAnim;
        private readonly Animation[] _trackXAnim = new Animation[RowCount];
        private Animation _appsYAnim;
        private Animation _backdropAnim;
        private Animation _dockGlowAnim;
        private Animation _dockBarAnim;
        private Animation _ccSlideAnim;
        private Animation _modalFadeAnim;
        private Animation _toastAnim;

        // Hoisted static colors & easing
        private static readonly Color C_WHITE = new(1f, 1f, 1f, 1f);
        private static readonly Color C_TRANSPARENT = new(0f, 0f, 0f, 0f);
        private static readonly Color C_BG = new(0.039f, 0.043f, 0.055f, 1f);
        private static readonly Color C_ACC = new(1.0f, 0.698f, 0.247f, 1f);
        private static readonly Color C_T1 = new(0.957f, 0.949f, 0.933f, 1f);
        private static readonly Color C_T2 = new(0.706f, 0.722f, 0.749f, 1f);
        private static readonly Color C_T3 = new(0.525f, 0.545f, 0.580f, 1f);
        private static readonly Color C_BORDER_DIM = new(1f, 1f, 1f, 0.22f);
        private static readonly Color C_ROW_OFF = new(1f, 1f, 1f, 0.08f);
        private static readonly Color C_ROW_ON = new(1f, 1f, 1f, 0.24f);
        private static readonly Color C_SRC_OFF = new(1f, 1f, 1f, 0.12f);
        private static readonly Color C_SRC_ON = new(1f, 1f, 1f, 0.28f);
        private static readonly Color C_BTN_OFF = new(1f, 1f, 1f, 0.14f);
        private static readonly Color C_SCRIM_L = new(0.03f, 0.035f, 0.05f, 0.48f);
        private static readonly Color C_SCRIM_B = new(0.025f, 0.03f, 0.045f, 0.62f);
        private static readonly Color C_WALL_DIM = new(0.03f, 0.035f, 0.045f, 0.72f);
        private static readonly Color C_PILL_BG = new(0.06f, 0.075f, 0.11f, 0.76f);
        private static readonly Color C_PILL_BD = new(1f, 1f, 1f, 0.18f);
        private static readonly Color C_FC_BG = new(0.06f, 0.075f, 0.11f, 0.68f);
        private static readonly Color C_FC_BD = new(1f, 1f, 1f, 0.14f);
        private static readonly Color C_SURPRISE_BG = new(0.08f, 0.10f, 0.14f, 0.78f);
        private static readonly Color C_DOCK_BG = new(0.065f, 0.08f, 0.115f, 0.82f);
        private static readonly Color C_CARD_BG = new(0.14f, 0.16f, 0.21f, 1f);
        private static readonly Color C_TAG_BG = new(1f, 1f, 1f, 0.10f);
        private static readonly Color C_TAG_BD = new(1f, 1f, 1f, 0.16f);
        private static readonly Color C_MODAL_BG = new(0.03f, 0.035f, 0.05f, 0.94f);
        private static readonly Color C_DT_GLASS_BG = new(0.025f, 0.03f, 0.048f, 0.68f);
        private static readonly Color C_LIVE_BG = new(0.45f, 0.07f, 0.11f, 0.84f);
        private static readonly Color C_LIVE_BD = new(0.98f, 0.36f, 0.42f, 0.82f);
        private static readonly Color C_LIVE_DOT = new(1.0f, 0.32f, 0.36f, 1f);
        private static readonly Color C_LIVE_TXT = new(1.0f, 0.90f, 0.91f, 1f);
        private static readonly Color C_SRC_MODAL_BG = new(0.03f, 0.035f, 0.05f, 0.93f);
        private static readonly Color C_SHEET_DIM = new(0f, 0f, 0f, 0.62f);
        private static readonly Color C_CC_DIM = new(0f, 0f, 0f, 0.45f);
        private static readonly Color C_PANEL_BG = new(0.07f, 0.085f, 0.125f, 0.98f);
        private static readonly Color C_CC_PANEL_BG = new(0.07f, 0.085f, 0.125f, 0.96f);
        private static readonly Color C_SHEET_BD = new(1f, 1f, 1f, 0.24f);
        private static readonly Color C_DT_PILL_BD = new(1f, 1f, 1f, 0.26f);
        private static readonly Color C_TOAST_BG = new(0.08f, 0.10f, 0.15f, 0.92f);
        private static readonly Color C_TOAST_BD = new(1f, 0.698f, 0.247f, 0.6f);
        private static readonly Color C_ETH_UP = new(0.29f, 0.87f, 0.50f, 1f);
        private static readonly Color C_ETH_DN = new(0.97f, 0.44f, 0.44f, 1f);
        private static readonly Color C_PC_ON_TXT = new(0.90f, 0.98f, 0.93f, 1f);
        private static readonly Color C_PC_OFF_DOT = new(0.58f, 0.64f, 0.72f, 0.45f);
        private static readonly Color C_PC_INIT_DOT = new(0.58f, 0.64f, 0.72f, 0.6f);
        private static readonly Color C_PROV_STR_FG = new(0.84f, 1f, 0.90f, 1f);
        private static readonly Color C_PROV_STR_BG = new(0.09f, 0.36f, 0.22f, 0.85f);
        private static readonly Color C_PROV_STR_BD = new(0.32f, 0.88f, 0.54f, 0.85f);
        private static readonly Color C_PROV_RENT_FG = new(1f, 0.91f, 0.72f, 1f);
        private static readonly Color C_PROV_RENT_BG = new(0.42f, 0.27f, 0.06f, 0.85f);
        private static readonly Color C_PROV_RENT_BD = new(1f, 0.72f, 0.26f, 0.85f);
        private static readonly Color C_PROV_NO_BG = new(0.18f, 0.20f, 0.25f, 0.85f);

        private static readonly AlphaFunction AF_EASE_OUT = new(AlphaFunction.BuiltinFunctions.EaseOut);
        private static readonly Vector3 V_ONE = new(1f, 1f, 1f);
        private static readonly Vector3 V_SCALE_106 = new(1.06f, 1.06f, 1f);
        private static readonly Vector3 V_SCALE_108 = new(1.08f, 1.08f, 1f);
        private static readonly Vector3 V_SCALE_112 = new(1.12f, 1.12f, 1f);
        private static readonly Vector3 V_SCALE_118 = new(1.18f, 1.18f, 1f);

        private static void ClearChildren(View parent)
        {
            if (parent == null) return;
            while (parent.ChildCount > 0)
            {
                var ch = parent.GetChildAt(0);
                parent.Remove(ch);
                try { ch?.Dispose(); } catch { }
            }
        }

        private static Animation AnimateProp(View v, string prop, object target, int ms, Animation prev)
        {
            try { prev?.Stop(); prev?.Dispose(); } catch { }
            var a = new Animation(ms);
            a.AnimateTo(v, prop, target, AF_EASE_OUT);
            a.Play();
            return a;
        }

        private void ShowModalAnimated(View modal)
        {
            if (modal == null) return;
            modal.Opacity = 0f;
            modal.RaiseToTop();
            modal.Show();
            _toastBox?.RaiseToTop();
            _modalFadeAnim = AnimateProp(modal, "Opacity", 1f, 135, _modalFadeAnim);
        }

        private static void ClearImageSafe(ImageView img, View fallback = null)
        {
            if (img == null) return;
            img.Opacity = 0f;
            img.Hide();
            fallback?.Show();
            if (!string.IsNullOrEmpty(img.ResourceUrl))
                img.ResourceUrl = "";
        }

        private static void AssignPosterSafe(ImageView poster, View fallback, string path)
        {
            if (poster == null) return;
            if (!DataServices.IsValidLocalFile(path))
            {
                ClearImageSafe(poster, fallback);
                return;
            }
            if (poster.ResourceUrl == path)
            {
                if (poster.LoadingStatus == ImageView.LoadingStatusType.Ready)
                {
                    poster.Show();
                    poster.Opacity = 1f;
                    fallback?.Hide();
                    return;
                }
                if (poster.LoadingStatus == ImageView.LoadingStatusType.Preparing)
                {
                    poster.Show();
                    return;
                }
                poster.Opacity = 0f;
                poster.Show();
                fallback?.Show();
                poster.ResourceUrl = "";
                poster.ResourceUrl = path;
                return;
            }
            // Keep ImageView staged (Show) at Opacity=0 while decoding so DALi never defers load,
            // and never flashes broken icon before ResourceReady confirms Ready!
            poster.Opacity = 0f;
            poster.Show();
            fallback?.Show();
            poster.ResourceUrl = path;
        }

        private void ReleaseSearchTextures()
        {
            foreach (var c in _srchResCards)
                ClearImageSafe(c.Poster);
        }

        private void OnUi(Action a)
        {
            if (_uiCtx != null) _uiCtx.Post(_ => { try { a(); } catch { } }, null);
            else try { a(); } catch { }
        }

        private void SyncWatchlistSet()
        {
            _watchlistSet.Clear();
            foreach (var w in _watchlist)
            {
                if (w != null) _watchlistSet.Add((w.Type, w.Tmdb));
            }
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

            var win = Window.Instance;
            win.BackgroundColor = C_BG;
            win.KeyEvent += OnKeyEvent;

            _stage = new View { Size2D = new Size2D(1920, 1080), BackgroundColor = C_BG };

            BuildWallpaperLayer();
            BuildAmbientLayer();
            BuildHeroAndRails();
            BuildDockLayer();
            BuildToast();

            win.GetDefaultLayer().Add(_stage);

            _okHoldTimer = new Timer(550);
            _okHoldTimer.Tick += (_, __) =>
            {
                if (!_okHeld || _zone != _okHoldZone) return false;
                _okHoldFired = true;
                if (_okHoldZone == Zone.Dock && _di < _dockEntries.Count)
                    StartMoveMode();
                else if (_okHoldZone == Zone.Apps && _appSel < _cat.AllApps.Count)
                    OpenAppSheet(_cat.AllApps[_appSel], Zone.Apps);
                return false;
            };

            // Instant Frame 0 render from ONE unified native Rust boot snapshot (zero network blocking!)
            _bootStartMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            UpdateClock();
            var snap = _svc.LoadBootSnapshot();
            if (snap != null)
            {
                ApplyWeather(snap.Weather);
                ApplyEth(snap.Eth);
                ApplyBcv(snap.Bcv);
                RelayoutInfoPills();
                ApplyWallpaper(snap.Gallery?.Path, snap.Gallery?.Meta, crossfade: false);
                ApplyLoadedCachedRails(snap.ContinueWatching, snap.Watchlist, snap.Shows, snap.Movies, snap.LiveEvents);
            }
            else
            {
                ApplyWeather(_svc.LoadCachedWeather());
                ApplyEth(_svc.LoadCachedEth());
                ApplyBcv(_svc.LoadCachedBcv());
                RelayoutInfoPills();
                var (initWallPath, initWallMeta) = _svc.GetCurrentGalleryPhoto();
                ApplyWallpaper(initWallPath, initWallMeta, crossfade: false);
            }
            RebuildDock(force: true);
            RepositionRailRows();
            UpdateVisualMode();

            // Clock tick every 15s (low CPU)
            _clockTimer = new Timer(15000);
            _clockTimer.Tick += (_, __) => { UpdateClock(); return true; };
            _clockTimer.Start();

            // Background PC + ETH poll every 45s
            _bgPollTimer = new Timer(45000);
            _bgPollTimer.Tick += (_, __) => { _ = RefreshLiveTickersAsync(); return true; };
            _bgPollTimer.Start();

            // Auto Living Gallery screensaver after 4 min idle on Dock
            _idleTimer = new Timer(240_000);
            _idleTimer.Tick += (_, __) =>
            {
                if (_zone == Zone.Dock)
                {
                    _zone = Zone.Full;
                    UpdateVisualMode();
                }
                return false;
            };
            _idleTimer.Start();

            // Defer all network / IPC work until after first frame paints!
            _ = BootBackgroundAsync();
        }

        private void ResetIdleTimer()
        {
            if (_idleTimer == null) return;
            try
            {
                _idleTimer.Stop();
                if (_zone == Zone.Dock) _idleTimer.Start();
            }
            catch { }
        }

        protected override void OnPause()
        {
            base.OnPause();
            // Zero background CPU & release decoded rail poster / backdrop GPU textures while another app is active
            try { _clockTimer?.Stop(); } catch { }
            try { _bgPollTimer?.Stop(); } catch { }
            try { _idleTimer?.Stop(); } catch { }
            try { _bgCleanupTimer?.Stop(); } catch { }
            try { _wallCleanupTimer?.Stop(); } catch { }
            try { _livePulseAnim?.Stop(); } catch { }
            StopKenBurns();
            try { _railFocusCts?.Cancel(); _railFocusCts?.Dispose(); _railFocusCts = null; } catch { }
            try { _railHydrateCts?.Cancel(); _railHydrateCts?.Dispose(); _railHydrateCts = null; } catch { }
            try { _srchCts?.Cancel(); _srchCts?.Dispose(); _srchCts = null; } catch { }
            ClearBackdropImmediate();
            if (BackWallView != null) { BackWallView.Hide(); BackWallView.Opacity = 0f; BackWallView.ResourceUrl = ""; }
            ReleaseSearchTextures();
            ReleaseAppsTextures();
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
            if (_livePill != null && _livePill.Visibility) try { _livePulseAnim?.Play(); } catch { }
            ResetIdleTimer();
            // Skip duplicate sync on cold start (Tizen fires OnResume immediately after OnCreate)
            if (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - _bootStartMs < 10_000) return;
            _ = Task.Run(async () =>
            {
                // Run wallpaper refresh in parallel so a sleeping/offline LAN PC never delays it by 11s!
                var wallTask = _svc.RefreshWallpaperAsync(false);
                bool velvetOnline = await RefreshLiveTickersAsync(forceLanProbe: true, autoRefreshVelvet: false);
                if (velvetOnline)
                    await RefreshVelvetRailsAsync(force: true);
                var (wp, wm) = await wallTask;
                if (wp != null) OnUi(() => ApplyWallpaper(wp, wm, crossfade: true));
            });
        }

        private void ReleaseRailTextures(int keepRow, int keepRow2 = -1)
        {
            for (int r = 0; r < RowCount; r++)
            {
                if (r == keepRow || r == keepRow2) continue;
                foreach (var c in _rowCells[r])
                    if (!string.IsNullOrEmpty(c.Poster.ResourceUrl))
                        ClearImageSafe(c.Poster, c.Fallback);
            }
        }

        private Task LoadCachedRailsAsync()
        {
            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _ = Task.Run(() =>
            {
                try
                {
                    var cw = _svc.LoadCachedContinueWatching();
                    var wl = _svc.LoadWatchlist();
                    var shows = _svc.LoadCachedShows();
                    var movies = _svc.LoadCachedMovies();
                    var live = _svc.LoadCachedLiveEvents();
                    _svc.ApplyCachedProviders(shows);
                    _svc.ApplyCachedProviders(movies);
                    _svc.ApplyCachedProviders(wl);
                    OnUi(() =>
                    {
                        try
                        {
                            if (!_railsDataLoaded)
                                ApplyLoadedCachedRails(cw, wl, shows, movies, live);
                        }
                        finally
                        {
                            tcs.TrySetResult(true);
                        }
                    });
                }
                catch
                {
                    tcs.TrySetResult(false);
                }
            });
            return tcs.Task;
        }

        private void ApplyLoadedCachedRails(List<MediaItem> cw, List<MediaItem> wl, List<MediaItem> shows, List<MediaItem> movies, List<MediaItem> live)
        {
            _railsDataLoaded = true;
            _watchlist = wl ?? new List<MediaItem>();
            SyncWatchlistSet();
            _rowItems[RowContinue] = cw ?? new List<MediaItem>();
            _rowItems[RowShows] = shows ?? new List<MediaItem>();
            _rowItems[RowMovies] = movies ?? new List<MediaItem>();
            _rowItems[RowLive] = live ?? new List<MediaItem>();
            _rowItems[RowWatchlist] = new List<MediaItem>(_watchlist);
            for (int r = 0; r < RowCount; r++) _rowBuilt[r] = false;

            int first = FirstNonEmptyRow();
            if (first >= 0) EnsureRailRowBuilt(first);
            if (_zone == Zone.Rail)
            {
                for (int r = 0; r < RowCount; r++) EnsureRailRowBuilt(r);
            }
            RepositionRailRows();
            UpdateLivePill();
            if (_zone == Zone.Rail) UpdateRailRow();
            else if (first >= 0) HydrateRailPosters(first, allowNetwork: false);
        }

        private void EnsureRailsReady()
        {
            if (!_railsDataLoaded)
            {
                var cw = _svc.LoadCachedContinueWatching();
                var wl = _svc.LoadWatchlist();
                var shows = _svc.LoadCachedShows();
                var movies = _svc.LoadCachedMovies();
                var live = _svc.LoadCachedLiveEvents();
                _svc.ApplyCachedProviders(shows);
                _svc.ApplyCachedProviders(movies);
                _svc.ApplyCachedProviders(wl);
                ApplyLoadedCachedRails(cw, wl, shows, movies, live);
            }
            else
            {
                int first = FirstNonEmptyRow();
                if (first >= 0) EnsureRailRowBuilt(first);
            }
        }

        private static bool SameContinueList(List<MediaItem> a, List<MediaItem> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].VelvetId != b[i].VelvetId || a[i].ProviderBadge != b[i].ProviderBadge || a[i].ProgressPct != b[i].ProgressPct)
                    return false;
            }
            return true;
        }

        private static bool SameLiveList(List<MediaItem> a, List<MediaItem> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (a[i].LiveId != b[i].LiveId || a[i].ProviderBadge != b[i].ProviderBadge || a[i].IsStreaming != b[i].IsStreaming)
                    return false;
            }
            return true;
        }

        private async Task RefreshVelvetRailsAsync(bool force)
        {
            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if (!force && nowMs - _lastVelvetSyncMs < 180_000) return;
            _lastVelvetSyncMs = nowMs;

            var cwTask = _svc.RefreshContinueWatchingAsync();
            var liveTask = _svc.RefreshLiveEventsAsync();
            await Task.WhenAll(cwTask, liveTask);
            var (cwOk, cw) = cwTask.Result;
            var live = liveTask.Result;

            OnUi(() =>
            {
                bool cwChanged = cwOk && !SameContinueList(_rowItems[RowContinue], cw);
                bool liveChanged = !SameLiveList(_rowItems[RowLive], live) && (live.Count > 0 || cwOk);
                if (!cwChanged && !liveChanged) return;

                if (cwChanged)
                {
                    _rowItems[RowContinue] = cw;
                    _rowBuilt[RowContinue] = false;
                    if (_zone == Zone.Rail || FirstNonEmptyRow() == RowContinue) EnsureRailRowBuilt(RowContinue);
                }
                if (liveChanged)
                {
                    _rowItems[RowLive] = live;
                    _rowBuilt[RowLive] = false;
                    if (_zone == Zone.Rail) EnsureRailRowBuilt(RowLive);
                }
                RepositionRailRows();
                UpdateLivePill();
                if (_zone == Zone.Rail)
                {
                    if (_rowItems[_rowIdx].Count == 0)
                    {
                        int first = FirstNonEmptyRow();
                        if (first >= 0) _rowIdx = first;
                    }
                    UpdateRailRow();
                    HydrateRailPosters(_rowIdx);
                }
                else
                {
                    int first = FirstNonEmptyRow();
                    if (first >= 0) HydrateRailPosters(first);
                }
            });
        }

        private async Task BootBackgroundAsync()
        {
            await Task.Delay(40);
            if (!_railsDataLoaded) await LoadCachedRailsAsync();

            // 1. Set Settle Rust as default Home launcher in Vetro (once) in detached background task
            //    so a slow/hung Vetro daemon NEVER blocks RebuildDock or boot data hydration!
            var flagPath = Path.Combine(Store.DataDir, "home_remapped_v2.flag");
            if (!File.Exists(flagPath))
            {
                _ = Task.Run(async () =>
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
                });
            }
            var appsTask = _cat.RefreshInstalledAsync();

            // 2. Kick off ONE unified native Rust boot sync fan-out (Weather, ETH, BCV, LAN->Velvet, Gallery, TMDB)
            _lastVelvetSyncMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var syncTask = _svc.SyncAllBootAsync();

            await appsTask;
            OnUi(() => RebuildDock(force: false));

            var res = await syncTask;
            if (res == null) return;
            _lastVelvetSyncMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            _lastPcCheckMs = _lastVelvetSyncMs;
            _pcOfflineStreak = (res.PcOnline || res.VelvetOnline) ? 0 : 1;

            OnUi(() =>
            {
                ApplyWeather(res.Weather);
                ApplyEth(res.Eth);
                ApplyBcv(res.Bcv);
                ApplyPc(res.PcOnline, res.VelvetOnline);
                if (!string.IsNullOrEmpty(res.Gallery?.Path))
                    ApplyWallpaper(res.Gallery.Path, res.Gallery.Meta, crossfade: true);

                var cw = res.ContinueWatching ?? new List<MediaItem>();
                var shows = res.Shows ?? new List<MediaItem>();
                var movies = res.Movies ?? new List<MediaItem>();
                var live = res.LiveEvents ?? new List<MediaItem>();

                bool cwChanged = res.VelvetOk && !SameContinueList(_rowItems[RowContinue], cw);
                bool liveChanged = !SameLiveList(_rowItems[RowLive], live) && (live.Count > 0 || res.VelvetOk);
                bool showsChanged = shows.Count > 0 && (_rowItems[RowShows].Count != shows.Count || (_rowItems[RowShows].Count > 0 && _rowItems[RowShows][0].Tmdb != shows[0].Tmdb));
                bool moviesChanged = movies.Count > 0 && (_rowItems[RowMovies].Count != movies.Count || (_rowItems[RowMovies].Count > 0 && _rowItems[RowMovies][0].Tmdb != movies[0].Tmdb));

                if (cwChanged) { _rowItems[RowContinue] = cw; _rowBuilt[RowContinue] = false; }
                if (showsChanged) { _rowItems[RowShows] = shows; _rowBuilt[RowShows] = false; }
                if (moviesChanged) { _rowItems[RowMovies] = movies; _rowBuilt[RowMovies] = false; }
                if (liveChanged) { _rowItems[RowLive] = live; _rowBuilt[RowLive] = false; }

                int first = FirstNonEmptyRow();
                if (first >= 0) EnsureRailRowBuilt(first);
                if (_zone == Zone.Rail)
                    for (int r = 0; r < RowCount; r++) EnsureRailRowBuilt(r);

                if (cwChanged || showsChanged || moviesChanged || liveChanged)
                {
                    RepositionRailRows();
                    UpdateLivePill();
                    if (_zone == Zone.Rail) { UpdateRailRow(); HydrateRailPosters(_rowIdx); }
                    else if (first >= 0) HydrateRailPosters(first);
                }
                else if (_zone == Zone.Dock && first >= 0)
                {
                    HydrateRailPosters(first);
                }
            });
        }

        private async Task<bool> RefreshLiveTickersAsync(bool forceLanProbe = false, bool autoRefreshVelvet = true)
        {
            var wxTask = _svc.RefreshWeatherAsync(false);
            var ethTask = _svc.RefreshEthAsync(false);
            var bcvTask = _svc.RefreshBcvAsync(false);

            long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            long pcIntervalMs = _pcOfflineStreak >= 2 ? 120_000 : (_pcOfflineStreak == 1 ? 75_000 : 15_000);
            bool checkPc = forceLanProbe || (nowMs - _lastPcCheckMs > pcIntervalMs);
            Task<(bool PcOnline, bool VelvetOnline)> pcTask = checkPc ? _svc.CheckPcAndVelvetAsync() : null;
            if (checkPc) _lastPcCheckMs = nowMs;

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
                var (pcOn, velvetOn) = await pcTask;
                _pcOfflineStreak = (pcOn || velvetOn) ? 0 : Math.Min(_pcOfflineStreak + 1, 3);
                OnUi(() => ApplyPc(pcOn, velvetOn));
                if (velvetOn && autoRefreshVelvet) _ = RefreshVelvetRailsAsync(force: false);
                return velvetOn;
            }
            return false;
        }

        /* ======================== UI CONSTRUCTION ======================== */

        private static ImageView MakeUiImage(string path, int x, int y, int w, int h) => new()
        {
            Position2D = new Position2D(x, y),
            Size2D = new Size2D(w, h),
            FittingMode = FittingModeType.Fill,
            SynchronousLoading = true,
            ResourceUrl = path
        };

        private static View MakeUiGradient(string assetName, int x, int y, int w, int h, Color fallback)
        {
            var p = Store.UiAsset(assetName);
            if (File.Exists(p)) return MakeUiImage(p, x, y, w, h);
            return new View { Position2D = new Position2D(x, y), Size2D = new Size2D(w, h), BackgroundColor = fallback };
        }

        private void ApplyAdaptiveAccent(Color acc)
        {
            if (_accentApplied && _themeAcc != null &&
                Math.Abs(_themeAcc.R - acc.R) < 0.002f &&
                Math.Abs(_themeAcc.G - acc.G) < 0.002f &&
                Math.Abs(_themeAcc.B - acc.B) < 0.002f)
                return;
            _accentApplied = true;
            _themeAcc = acc;
            if (_greetLbl != null) _greetLbl.TextColor = acc;
            if (_greetDot != null) _greetDot.BackgroundColor = acc;
            if (_heroBadge != null) _heroBadge.TextColor = acc;
            if (_heroTagline != null) _heroTagline.TextColor = new Color(acc.R, acc.G, acc.B, 0.92f);
            if (_dtMeta != null) _dtMeta.TextColor = acc;
            if (_dtTagline != null) _dtTagline.TextColor = new Color(acc.R, acc.G, acc.B, 0.92f);
            if (_dockGlow != null) _dockGlow.Color = new Color(acc.R, acc.G, acc.B, 0.92f);
            if (_dockRim != null) _dockRim.Color = new Color(Math.Min(1f, acc.R * 0.45f + 0.55f), Math.Min(1f, acc.G * 0.45f + 0.55f), Math.Min(1f, acc.B * 0.45f + 0.55f), 0.95f);
            if (_moodGlow != null) _moodGlow.Color = new Color(acc.R, acc.G, acc.B, 0.28f);
            if (_railCardGlow != null) _railCardGlow.Color = new Color(acc.R, acc.G, acc.B, 0.92f);
            if (_dockBar != null && _zone != Zone.Move) _dockBar.BackgroundColor = acc;
            if (_ccBriFill != null) _ccBriFill.BackgroundColor = acc;
            if (_toastBox != null) _toastBox.BorderlineColor = new Color(acc.R, acc.G, acc.B, 0.65f);
            for (int r = 0; r < RowCount; r++)
                if (_rowAccDots[r] != null) _rowAccDots[r].BackgroundColor = acc;
        }

        private ImageView ActiveWallView => _wallActiveA ? _wallImg : _wallImgB;
        private ImageView BackWallView => _wallActiveA ? _wallImgB : _wallImg;
        private ImageView ActiveBgView => _bgActiveA ? _backdropImg : _backdropImgB;
        private ImageView BackBgView => _bgActiveA ? _backdropImgB : _backdropImg;

        private void StartKenBurns()
        {
            StopKenBurns();
            _kbZoomed = false;
            StepKenBurns();
            _kbTimer = new Timer(14000);
            _kbTimer.Tick += (_, __) =>
            {
                if (_zone != Zone.Full) { StopKenBurns(); return false; }
                StepKenBurns();
                return true;
            };
            _kbTimer.Start();
        }

        private void StepKenBurns()
        {
            var v = ActiveWallView;
            if (v == null) return;
            _kbZoomed = !_kbZoomed;
            try { _kbAnim?.Stop(); _kbAnim?.Dispose(); } catch { }
            var a = new Animation(13800);
            a.AnimateTo(v, "Scale", _kbZoomed ? new Vector3(1.075f, 1.075f, 1f) : V_ONE, AF_EASE_OUT);
            a.Play();
            _kbAnim = a;
        }

        private void StopKenBurns()
        {
            try { _kbTimer?.Stop(); _kbTimer?.Dispose(); _kbTimer = null; } catch { }
            try { _kbAnim?.Stop(); _kbAnim?.Dispose(); _kbAnim = null; } catch { }
            if (_wallImg != null) _wallImg.Scale = V_ONE;
            if (_wallImgB != null) _wallImgB.Scale = V_ONE;
        }

        private void BuildWallpaperLayer()
        {
            // Decode at native download resolution (1280x720 = 3.6 MB RGBA vs 1920x1080 = 8.3 MB)
            // Dual-buffer A/B allows smooth GPU crossfade when changing wallpapers or cycling Gallery!
            int decW = Math.Clamp(_cfg.Wallpaper.Width > 0 ? _cfg.Wallpaper.Width : 1280, 640, 1920);
            int decH = Math.Clamp(_cfg.Wallpaper.Height > 0 ? _cfg.Wallpaper.Height : 720, 360, 1080);
            _wallImg = new ImageView
            {
                Position2D = new Position2D(0, 0),
                Size2D = new Size2D(1920, 1080),
                DesiredWidth = decW,
                DesiredHeight = decH,
                SynchronousLoading = false,
                FittingMode = FittingModeType.ScaleToFill,
                PivotPoint = PivotPoint.Center,
                PositionUsesPivotPoint = false,
                Opacity = 0.80f
            };
            _wallImgB = new ImageView
            {
                Position2D = new Position2D(0, 0),
                Size2D = new Size2D(1920, 1080),
                DesiredWidth = decW,
                DesiredHeight = decH,
                SynchronousLoading = false,
                FittingMode = FittingModeType.ScaleToFill,
                PivotPoint = PivotPoint.Center,
                PositionUsesPivotPoint = false,
                Opacity = 0f
            };
            _wallImgB.Hide();
            _stage.Add(_wallImg);
            _stage.Add(_wallImgB);

            // Dual-buffer A/B widescreen cinema backdrop for zero-flash crossfade in Rails & Details (960x540)
            _backdropImg = new ImageView
            {
                Position2D = new Position2D(0, 0),
                Size2D = new Size2D(1920, 1080),
                DesiredWidth = 960,
                DesiredHeight = 540,
                SynchronousLoading = false,
                FittingMode = FittingModeType.ScaleToFill,
                Opacity = 0f
            };
            _backdropImgB = new ImageView
            {
                Position2D = new Position2D(0, 0),
                Size2D = new Size2D(1920, 1080),
                DesiredWidth = 960,
                DesiredHeight = 540,
                SynchronousLoading = false,
                FittingMode = FittingModeType.ScaleToFill,
                Opacity = 0f
            };
            _backdropImg.Hide();
            _backdropImgB.Hide();
            foreach (var bgView in new[] { _backdropImg, _backdropImgB })
            {
                var vCap = bgView;
                vCap.ResourceReady += (_, __) =>
                {
                    if (vCap.LoadingStatus == ImageView.LoadingStatusType.Failed)
                    {
                        var bad = vCap.ResourceUrl;
                        vCap.Hide();
                        vCap.Opacity = 0f;
                        vCap.ResourceUrl = "";
                        if (!string.IsNullOrEmpty(bad) && bad == _loadedBackdropPath) _loadedBackdropPath = "";
                        _svc.InvalidateCachedImage(null, bad, isBackdrop: true);
                    }
                };
            }
            _stage.Add(_backdropImg);
            _stage.Add(_backdropImgB);

            // Single unified 16:9 cinema vignette scrim (192x108 -> 1920x1080, 3x less GPU overdraw, zero seams!)
            _homeScrim = MakeUiGradient("scrim_home.png", 0, 0, 1920, 1080, C_SCRIM_B);
            _stage.Add(_homeScrim);

            _heroScrim = MakeUiGradient("scrim_hero.png", 0, 0, 1920, 1080, C_WALL_DIM);
            _heroScrim.Hide();
            _stage.Add(_heroScrim);

            // Subtle GPU-tinted adaptive atmospheric mood wash
            var moodPath = Store.UiAsset("mood_glow.png");
            if (File.Exists(moodPath))
            {
                _moodGlow = MakeUiImage(moodPath, 0, 0, 1920, 1080);
                _moodGlow.Color = new Color(C_ACC.R, C_ACC.G, C_ACC.B, 0.24f);
                _stage.Add(_moodGlow);
            }
        }

        private void ClearBackdropImmediate()
        {
            try { _backdropAnim?.Stop(); _backdropAnim?.Dispose(); _backdropAnim = null; } catch { }
            _loadedBackdropPath = "";
            foreach (var v in new[] { _backdropImg, _backdropImgB })
            {
                if (v == null) continue;
                v.Hide();
                v.Opacity = 0f;
                if (!string.IsNullOrEmpty(v.ResourceUrl)) v.ResourceUrl = "";
            }
        }

        private void ApplyBackdropPath(string path)
        {
            if (_backdropImg == null) return;
            if (!DataServices.IsValidLocalFile(path))
            {
                if (!string.IsNullOrEmpty(_loadedBackdropPath))
                {
                    _loadedBackdropPath = "";
                    _backdropAnim = AnimateProp(ActiveBgView, "Opacity", 0f, 180, _backdropAnim);
                }
                return;
            }
            if (_loadedBackdropPath == path && ActiveBgView.Opacity > 0.7f && ActiveBgView.LoadingStatus != ImageView.LoadingStatusType.Failed) return;
            bool hadPrev = !string.IsNullOrEmpty(_loadedBackdropPath) && ActiveBgView.Opacity > 0.2f;
            _loadedBackdropPath = path;

            if (!hadPrev || _backdropImgB == null)
            {
                var cur = ActiveBgView;
                cur.Opacity = 0f;
                cur.ResourceUrl = path;
                cur.Show();
                _backdropAnim = AnimateProp(cur, "Opacity", 0.90f, 240, _backdropAnim);
            }
            else
            {
                var prev = ActiveBgView;
                var next = BackBgView;
                _bgActiveA = !_bgActiveA;
                next.Opacity = 0f;
                next.ResourceUrl = path;
                next.Show();
                try { _backdropAnim?.Stop(); _backdropAnim?.Dispose(); } catch { }
                var a = new Animation(260);
                a.AnimateTo(next, "Opacity", 0.90f, AF_EASE_OUT);
                a.AnimateTo(prev, "Opacity", 0f, AF_EASE_OUT);
                a.Play();
                _backdropAnim = a;
                // Release previous backdrop GPU texture (2 MB) once crossfade completes
                if (_bgCleanupTimer == null)
                {
                    _bgCleanupTimer = new Timer(320);
                    _bgCleanupTimer.Tick += (_, __) =>
                    {
                        var back = BackBgView;
                        if (back != null) { back.Hide(); back.Opacity = 0f; if (!string.IsNullOrEmpty(back.ResourceUrl)) back.ResourceUrl = ""; }
                        return false;
                    };
                }
                _bgCleanupTimer.Stop();
                _bgCleanupTimer.Start();
            }
        }

        private void RequestBackdropForItem(MediaItem item, bool immediateIfCached)
        {
            if (item == null) return;
            var cached = _svc.GetExistingBackdropPath(item);
            if (cached != null)
            {
                if (immediateIfCached) ApplyBackdropPath(cached);
                return;
            }
            _ = Task.Run(async () =>
            {
                var p = await _svc.EnsureBackdropAsync(item);
                if (p == null) return;
                OnUi(() =>
                {
                    bool stillFocused = (_zone == Zone.Details && _dtItem == item) ||
                                        (_zone == Zone.Rail && _rowItems[_rowIdx].Count > 0 &&
                                         _railSel[_rowIdx] < _rowItems[_rowIdx].Count &&
                                         _rowItems[_rowIdx][_railSel[_rowIdx]] == item);
                    if (stillFocused) ApplyBackdropPath(p);
                });
            });
        }

        private void BuildAmbientLayer()
        {
            _ambientBox = new View { Position2D = new Position2D(96, 44), Size2D = new Size2D(1180, 400) };

            _greetDot = new View
            {
                Position2D = new Position2D(4, 8),
                Size2D = new Size2D(9, 9),
                CornerRadius = 4.5f,
                BackgroundColor = C_ACC
            };
            _ambientBox.Add(_greetDot);

            _greetLbl = new TextLabel
            {
                Position2D = new Position2D(20, 0),
                Size2D = new Size2D(520, 26),
                PointSize = 17f,
                TextColor = C_ACC,
                VerticalAlignment = VerticalAlignment.Center
            };
            _ambientBox.Add(_greetLbl);

            _clkShadow = new TextLabel
            {
                Position2D = new Position2D(2, 27),
                Size2D = new Size2D(720, 106),
                PointSize = 86f,
                TextColor = new Color(0f, 0f, 0f, 0.42f),
                VerticalAlignment = VerticalAlignment.Center
            };
            _ambientBox.Add(_clkShadow);

            _clkLbl = new TextLabel
            {
                Position2D = new Position2D(0, 24),
                Size2D = new Size2D(720, 106),
                PointSize = 86f,
                TextColor = C_T1,
                VerticalAlignment = VerticalAlignment.Center
            };
            _ambientBox.Add(_clkLbl);

            _dateLbl = new TextLabel
            {
                Position2D = new Position2D(4, 130),
                Size2D = new Size2D(720, 42),
                PointSize = 31f,
                TextColor = C_T1,
                VerticalAlignment = VerticalAlignment.Center
            };
            _ambientBox.Add(_dateLbl);

            _wxIcon = new ImageView
            {
                Position2D = new Position2D(4, 182),
                Size2D = new Size2D(32, 32),
                DesiredWidth = 32,
                DesiredHeight = 32,
                SynchronousLoading = false,
                FittingMode = FittingModeType.ScaleToFill
            };
            _ambientBox.Add(_wxIcon);

            _wxLbl = new TextLabel
            {
                Position2D = new Position2D(44, 178),
                Size2D = new Size2D(680, 40),
                PointSize = 27f,
                TextColor = C_T2,
                VerticalAlignment = VerticalAlignment.Center
            };
            _ambientBox.Add(_wxLbl);

            // 3-day forecast row
            _fcRow = new View { Position2D = new Position2D(0, 230), Size2D = new Size2D(780, 62) };
            _ambientBox.Add(_fcRow);

            // Info pills bar: ETH · BCV · PC/Velvet Ready · Live Sports count
            int py = 304;
            _ethPill = MakePill(0, py, 240);
            _ethPill.Add(MakePillSym("ETH", 16));
            _ethPx = new TextLabel { Position2D = new Position2D(66, 0), Size2D = new Size2D(102, 42), PointSize = 19f, TextColor = C_T1, VerticalAlignment = VerticalAlignment.Center };
            _ethChg = new TextLabel { Position2D = new Position2D(164, 0), Size2D = new Size2D(70, 42), PointSize = 17f, TextColor = C_ETH_UP, VerticalAlignment = VerticalAlignment.Center };
            _ethPill.Add(_ethPx); _ethPill.Add(_ethChg);
            _ethPill.Hide();
            _ambientBox.Add(_ethPill);

            _bcvPill = MakePill(252, py, 206);
            _bcvPill.Add(MakePillSym("BCV", 16));
            _bcvPx = new TextLabel { Position2D = new Position2D(66, 0), Size2D = new Size2D(130, 42), PointSize = 19f, TextColor = C_T1, VerticalAlignment = VerticalAlignment.Center };
            _bcvPill.Add(_bcvPx);
            _bcvPill.Hide();
            _ambientBox.Add(_bcvPill);

            _pcPill = MakePill(470, py, 194);
            _pcDot = new View { Position2D = new Position2D(16, 15), Size2D = new Size2D(12, 12), CornerRadius = 6f, BackgroundColor = C_PC_INIT_DOT };
            _pcTxt = new TextLabel("PC Off") { Position2D = new Position2D(38, 0), Size2D = new Size2D(146, 42), PointSize = 19f, TextColor = C_T2, VerticalAlignment = VerticalAlignment.Center };
            _pcPill.Add(_pcDot); _pcPill.Add(_pcTxt);
            _ambientBox.Add(_pcPill);

            _livePill = new View
            {
                Position2D = new Position2D(676, py),
                Size2D = new Size2D(176, 42),
                CornerRadius = 21f,
                BackgroundColor = C_LIVE_BG,
                BorderlineWidth = 1.2f,
                BorderlineColor = C_LIVE_BD
            };
            _liveDot = new View { Position2D = new Position2D(16, 15), Size2D = new Size2D(12, 12), CornerRadius = 6f, BackgroundColor = C_LIVE_DOT };
            _livePill.Add(_liveDot);
            _liveTxt = new TextLabel("LIVE") { Position2D = new Position2D(36, 0), Size2D = new Size2D(128, 42), PointSize = 18f, TextColor = C_LIVE_TXT, VerticalAlignment = VerticalAlignment.Center };
            _livePill.Add(_liveTxt);
            _livePill.Hide();
            _livePulseAnim = new Animation(1150) { Looping = true };
            _livePulseAnim.AnimateTo(_liveDot, "Opacity", 0.30f, 0, 575, AF_EASE_OUT);
            _livePulseAnim.AnimateTo(_liveDot, "Opacity", 1.0f, 575, 1150, AF_EASE_OUT);
            _ambientBox.Add(_livePill);

            _stage.Add(_ambientBox);

            // Top-right "Surprise me" pill + wallpaper credit
            _surpriseBtn = new View
            {
                Position2D = new Position2D(1600, 52),
                Size2D = new Size2D(224, 62),
                CornerRadius = 31f,
                BackgroundColor = C_SURPRISE_BG,
                BorderlineWidth = 1.5f,
                BorderlineColor = C_BORDER_DIM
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
            BackgroundColor = C_PILL_BG,
            BorderlineWidth = 1.2f,
            BorderlineColor = C_PILL_BD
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
            _dockWrap = new View { Position2D = new Position2D(0, 676), Size2D = new Size2D(1920, 264) };

            // Floating gliding app label pill above focused Dock card (all positive local coords!)
            _dockLabelBox = new View
            {
                Position2D = new Position2D(DockStartX, 2),
                Size2D = new Size2D(DockCardW, 30),
                CornerRadius = 15f,
                BackgroundColor = new Color(0.05f, 0.065f, 0.10f, 0.78f),
                BorderlineWidth = 1f,
                BorderlineColor = C_PILL_BD
            };
            _dockLabel = new TextLabel
            {
                Size2D = new Size2D(DockCardW, 30),
                PointSize = 15f,
                TextColor = C_T1,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Ellipsis = true
            };
            _dockLabelBox.Add(_dockLabel);
            _dockWrap.Add(_dockLabelBox);

            // Soft 3D drop shadow under the floating glass Dock pill
            var shadowPath = Store.UiAsset("dock_shadow.png");
            if (File.Exists(shadowPath))
            {
                _dockShadow = MakeUiImage(shadowPath, 44, 42, 1548, 206);
                _dockWrap.Add(_dockShadow);
            }

            _dockPill = new View
            {
                Position2D = new Position2D(68, 44),
                Size2D = new Size2D(1500, 168),
                CornerRadius = 38f,
                BackgroundColor = C_DOCK_BG,
                BorderlineWidth = 1.5f,
                BorderlineColor = C_BORDER_DIM
            };
            var rimPath = Store.UiAsset("glass_rim.png");
            if (File.Exists(rimPath))
            {
                _dockRim = MakeUiImage(rimPath, 38, 0, 1424, 3);
                _dockPill.Add(_dockRim);
            }
            _dockWrap.Add(_dockPill);

            var glowPath = Store.UiAsset("focus_glow.png");
            if (File.Exists(glowPath))
            {
                _dockGlow = MakeUiImage(glowPath, DockStartX - 44, DockCardY + 44 - 38, DockCardW + 88, DockCardH + 76);
                _dockWrap.Add(_dockGlow);
            }

            _dockBar = new View
            {
                Position2D = new Position2D(DockStartX + (DockCardW - 48) / 2, 198),
                Size2D = new Size2D(48, 4),
                CornerRadius = 2f,
                BackgroundColor = C_ACC
            };
            _dockWrap.Add(_dockBar);
            _stage.Add(_dockWrap);
        }

        private bool IsSameDock(List<AppEntry> next)
        {
            if (_dockEntries.Count != next.Count) return false;
            for (int i = 0; i < next.Count; i++)
            {
                var a = _dockEntries[i];
                var b = next[i];
                if (a.Id != b.Id || a.Label != b.Label || a.IconPath != b.IconPath || a.Kind != b.Kind)
                    return false;
            }
            return true;
        }

        private void RebuildDock(bool force = false)
        {
            var next = _cat.BuildDock();
            if (!force && IsSameDock(next)) return;

            foreach (var n in _dockNodes)
            {
                _dockWrap.Remove(n.Card);
                try { n.Card.Dispose(); } catch { }
            }
            _dockNodes.Clear();
            _dockEntries = next;

            int pillW = Math.Min(1784, _dockEntries.Count * (DockCardW + DockGap) + 38);
            _dockPill.Size2D = new Size2D(pillW, 168);
            if (_dockShadow != null) _dockShadow.Size2D = new Size2D(pillW + 48, 206);
            if (_dockRim != null) _dockRim.Size2D = new Size2D(Math.Max(100, pillW - 76), 3);

            for (int i = 0; i < _dockEntries.Count; i++)
            {
                var app = _dockEntries[i];
                var card = new View
                {
                    Position2D = new Position2D(DockStartX + i * (DockCardW + DockGap), DockCardY + 44),
                    Size2D = new Size2D(DockCardW, DockCardH),
                    CornerRadius = 22f,
                    BackgroundColor = app.Bg,
                    PivotPoint = PivotPoint.Center,
                    PositionUsesPivotPoint = false
                };

                bool hasIcon = !string.IsNullOrEmpty(app.IconPath) && File.Exists(app.IconPath);
                TextLabel lbl = null;
                if (hasIcon)
                {
                    int iw = app.Kind == "app" ? 96 : 56;
                    int ih = app.Kind == "app" ? 80 : 56;
                    card.Add(new ImageView(app.IconPath)
                    {
                        Position2D = new Position2D((DockCardW - iw) / 2, (DockCardH - ih) / 2),
                        Size2D = new Size2D(iw, ih),
                        DesiredWidth = iw,
                        DesiredHeight = ih,
                        SynchronousLoading = false,
                        FittingMode = FittingModeType.ScaleToFill
                    });
                }
                else
                {
                    lbl = new TextLabel(app.Label)
                    {
                        Size2D = new Size2D(DockCardW - 16, DockCardH),
                        Position2D = new Position2D(8, 0),
                        PointSize = 21f,
                        TextColor = C_T1,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    card.Add(lbl);
                }

                _dockWrap.Add(card);
                _dockNodes.Add((card, lbl));
            }
            if (_di >= _dockEntries.Count) _di = 0;
            _lastDockIdx = -1;
            UpdateDockFocus();
        }

        private void SwapDockNodes(int a, int b)
        {
            var entryA = _dockEntries[a];
            _dockEntries[a] = _dockEntries[b];
            _dockEntries[b] = entryA;

            var nodeA = _dockNodes[a];
            _dockNodes[a] = _dockNodes[b];
            _dockNodes[b] = nodeA;

            _dockNodes[a].Card.Position2D = new Position2D(DockStartX + a * (DockCardW + DockGap), DockCardY + 44);
            _dockNodes[b].Card.Position2D = new Position2D(DockStartX + b * (DockCardW + DockGap), DockCardY + 44);
            _lastDockIdx = -1;
        }

        private void BuildHeroAndRails()
        {
            _heroBox = new View { Position2D = new Position2D(96, 86), Size2D = new Size2D(1728, 372), Opacity = 0f };
            _heroBadge = new TextLabel { Position2D = new Position2D(0, 4), Size2D = new Size2D(360, 34), PointSize = 20f, TextColor = C_ACC };
            _heroProvPill = new View
            {
                Position2D = new Position2D(372, 0),
                Size2D = new Size2D(290, 40),
                CornerRadius = 20f,
                BackgroundColor = C_BTN_OFF,
                BorderlineWidth = 1.2f,
                BorderlineColor = C_BORDER_DIM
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
            _heroCounter = new TextLabel { Position2D = new Position2D(1480, 4), Size2D = new Size2D(248, 34), PointSize = 20f, TextColor = C_T3, HorizontalAlignment = HorizontalAlignment.End };
            _heroTitle = new TextLabel { Position2D = new Position2D(0, 48), Size2D = new Size2D(1340, 82), PointSize = 60f, TextColor = C_T1, Ellipsis = true };
            _heroTagline = new TextLabel { Position2D = new Position2D(0, 128), Size2D = new Size2D(1180, 30), PointSize = 20f, TextColor = C_ACC, Ellipsis = true };
            _heroMeta = new TextLabel { Position2D = new Position2D(0, 162), Size2D = new Size2D(1180, 34), PointSize = 23f, TextColor = C_T2, Ellipsis = true };
            _heroDesc = new TextLabel { Position2D = new Position2D(0, 204), Size2D = new Size2D(1120, 86), PointSize = 22f, TextColor = C_T1, MultiLine = true, Ellipsis = true };
            _heroBox.Add(_heroBadge); _heroBox.Add(_heroProvPill); _heroBox.Add(_heroCounter); _heroBox.Add(_heroTitle); _heroBox.Add(_heroTagline); _heroBox.Add(_heroMeta); _heroBox.Add(_heroDesc);
            _heroBox.Add(new TextLabel("OK: Abrir / Detalles   ·   Play: Velvet   ·   Azul: Detalles   ·   FF/Rew ±5   ·   Back: Dock")
            {
                Position2D = new Position2D(0, 304),
                Size2D = new Size2D(1180, 32),
                PointSize = 18f,
                TextColor = C_T3
            });
            _stage.Add(_heroBox);

            _railsWrap = new View { Position2D = new Position2D(96, 956), Size2D = new Size2D(1824, 1800) };
            var cGlowPath = Store.UiAsset("card_glow.png");
            if (File.Exists(cGlowPath))
            {
                _railCardGlow = MakeUiImage(cGlowPath, -30, 30, 240, 330);
                _railCardGlow.Color = new Color(C_ACC.R, C_ACC.G, C_ACC.B, 0.90f);
                _railCardGlow.Hide();
                _railsWrap.Add(_railCardGlow);
            }
            for (int r = 0; r < RowCount; r++)
            {
                var box = new View { Position2D = new Position2D(0, r * 400), Size2D = new Size2D(1824, 390) };
                var dot = new View { Position2D = new Position2D(0, 9), Size2D = new Size2D(13, 13), CornerRadius = 3f, BackgroundColor = _themeAcc };
                _rowAccDots[r] = dot;
                box.Add(dot);
                box.Add(new TextLabel(_rowTitles[r]) { Position2D = new Position2D(26, 0), Size2D = new Size2D(600, 34), PointSize = 24f, TextColor = C_T2 });
                var track = new View { Position2D = new Position2D(0, 52), Size2D = new Size2D(3600, 330) };
                box.Add(track);
                _railsWrap.Add(box);
                _rowContainers[r] = box;
                _rowTracks[r] = track;
            }
            _stage.Add(_railsWrap);
        }

        private void BuildRailRow(int r)
        {
            int rowGen = ++_rowGen[r];
            if (_lastFocusRow == r)
            {
                _lastFocusRow = -1;
                _lastFocusCol = -1;
            }
            try { _trackXAnim[r]?.Stop(); _trackXAnim[r]?.Dispose(); _trackXAnim[r] = null; } catch { }
            _rowTracks[r].PositionX = 0f;
            _lastTrackX[r] = 0f;

            foreach (var c in _rowCells[r])
            {
                _rowTracks[r].Remove(c.Wrap);
                try { c.Wrap.Dispose(); } catch { }
            }
            _rowCells[r].Clear();

            var cardFadePath = Store.UiAsset("card_fade.png");
            bool hasCardFade = File.Exists(cardFadePath);
            var list = _rowItems[r];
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
                    BackgroundColor = C_CARD_BG,
                    PivotPoint = PivotPoint.Center,
                    PositionUsesPivotPoint = false
                };
                var poster = new ImageView
                {
                    Size2D = new Size2D(180, 270),
                    DesiredWidth = 180,
                    DesiredHeight = 270,
                    SynchronousLoading = false,
                    CornerRadius = 10f,
                    FittingMode = FittingModeType.ScaleToFill
                };
                poster.Hide();
                var fb = new TextLabel(it.Title)
                {
                    Position2D = new Position2D(12, 160),
                    Size2D = new Size2D(156, 96),
                    PointSize = 18f,
                    TextColor = C_T1,
                    MultiLine = true,
                    Ellipsis = true
                };
                // Self-healing ResourceReady lifecycle: NEVER show DALi's broken-image icon!
                var itemCap = it;
                var posterCap = poster;
                var fbCap = fb;
                int retryCnt = 0;
                posterCap.ResourceReady += (_, __) =>
                {
                    var urlNow = posterCap.ResourceUrl;
                    if (string.IsNullOrEmpty(urlNow))
                    {
                        posterCap.Opacity = 0f;
                        posterCap.Hide();
                        fbCap.Show();
                        return;
                    }
                    if (posterCap.LoadingStatus == ImageView.LoadingStatusType.Ready)
                    {
                        retryCnt = 0;
                        posterCap.Show();
                        posterCap.Opacity = 1f;
                        fbCap.Hide();
                    }
                    else if (posterCap.LoadingStatus == ImageView.LoadingStatusType.Failed)
                    {
                        posterCap.Opacity = 0f;
                        posterCap.Hide();
                        fbCap.Show();
                        posterCap.ResourceUrl = "";
                        if (retryCnt >= 2) return;
                        retryCnt++;
                        if (retryCnt == 1 && DataServices.IsValidLocalFile(urlNow))
                        {
                            // Async decode cancelled by rapid scrolling — retry once after settle
                            _ = Task.Run(async () =>
                            {
                                await Task.Delay(150);
                                OnUi(() =>
                                {
                                    if (_rowGen[r] != rowGen) return;
                                    if (posterCap != null && string.IsNullOrEmpty(posterCap.ResourceUrl) && DataServices.IsValidLocalFile(urlNow))
                                        AssignPosterSafe(posterCap, fbCap, urlNow);
                                });
                            });
                        }
                        else
                        {
                            // Corrupt or missing cache file — purge & re-download fresh copy
                            _svc.InvalidateCachedImage(itemCap, urlNow, isBackdrop: false);
                            _ = Task.Run(async () =>
                            {
                                var fresh = await _svc.EnsurePosterAsync(itemCap, large: false);
                                if (DataServices.IsValidLocalFile(fresh))
                                    OnUi(() => { if (_rowGen[r] == rowGen && posterCap != null && string.IsNullOrEmpty(posterCap.ResourceUrl)) AssignPosterSafe(posterCap, fbCap, fresh); });
                            });
                        }
                    }
                };
                card.Add(fb);
                card.Add(poster);

                if (it.ProgressPct > 1 && it.ProgressPct < 98)
                {
                    if (hasCardFade)
                        card.Add(MakeUiImage(cardFadePath, 0, 206, 180, 64));
                    int fillW = Math.Clamp((int)Math.Round(160.0 * it.ProgressPct / 100.0), 8, 160);
                    var progBg = new View
                    {
                        Position2D = new Position2D(10, 254),
                        Size2D = new Size2D(160, 6),
                        CornerRadius = 3f,
                        BackgroundColor = C_BORDER_DIM
                    };
                    var progFill = new View
                    {
                        Position2D = new Position2D(0, 0),
                        Size2D = new Size2D(fillW, 6),
                        CornerRadius = 3f,
                        BackgroundColor = C_ACC
                    };
                    progBg.Add(progFill);
                    card.Add(progBg);
                }

                var tagPill = new View
                {
                    Position2D = new Position2D(0, 280),
                    Size2D = new Size2D(180, 28),
                    CornerRadius = 14f,
                    BackgroundColor = C_TAG_BG,
                    BorderlineWidth = 1f,
                    BorderlineColor = C_TAG_BD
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
            _rowBuilt[r] = true;
        }

        private void EnsureRailRowBuilt(int r)
        {
            if (r < 0 || r >= RowCount || _rowBuilt[r]) return;
            BuildRailRow(r);
        }

        private void RepositionRailRows()
        {
            int pos = 0;
            bool isRail = _zone == Zone.Rail;
            for (int r = 0; r < RowCount; r++)
            {
                if (_rowItems[r].Count == 0)
                {
                    _rowContainers[r].Hide();
                    continue;
                }
                _rowContainers[r].Position2D = new Position2D(0, pos * 395);
                pos++;
                if (isRail && r < _rowIdx) _rowContainers[r].Hide();
                else _rowContainers[r].Show();
            }
        }

        private void BuildRailShells()
        {
            _lastFocusRow = -1;
            _lastFocusCol = -1;
            for (int r = 0; r < RowCount; r++)
            {
                _rowBuilt[r] = false;
                BuildRailRow(r);
            }
            RepositionRailRows();
            if (_zone == Zone.Rail) HydrateRailPosters(_rowIdx);
        }

        private void HydrateRailPosters(int r, bool allowNetwork = true, CancellationToken ct = default)
        {
            if (r < 0 || r >= RowCount) return;
            EnsureRailRowBuilt(r);
            var list = _rowItems[r];
            var cells = _rowCells[r];
            int maxIdx = Math.Min(list.Count, cells.Count) - 1;
            if (maxIdx < 0) return;
            int center = Math.Clamp(_railSel[r], 0, maxIdx);
            int keepLo = Math.Max(0, center - 5);
            int keepHi = Math.Min(maxIdx, center + 10);
            for (int i = 0; i <= maxIdx; i++)
            {
                if (i >= keepLo && i <= keepHi) continue;
                if (!string.IsNullOrEmpty(cells[i].Poster.ResourceUrl))
                    ClearImageSafe(cells[i].Poster, cells[i].Fallback);
            }
            int lo = Math.Max(0, center - 2);
            int hi = Math.Min(maxIdx, center + 8);
            bool anyUncached = false;
            for (int i = lo; i <= hi; i++)
            {
                var item = list[i];
                var cell = cells[i];
                bool needsBind = string.IsNullOrEmpty(cell.Poster.ResourceUrl) ||
                                 cell.Poster.LoadingStatus == ImageView.LoadingStatusType.Failed ||
                                 (cell.Poster.Opacity < 0.5f && cell.Poster.LoadingStatus != ImageView.LoadingStatusType.Preparing);
                if (needsBind)
                {
                    var cached = _svc.GetExistingPosterPath(item, preferLarge: false);
                    if (cached != null) AssignPosterSafe(cell.Poster, cell.Fallback, cached);
                    else anyUncached = true;
                }
                int idxCapture = i;
                if (allowNetwork && !item.ProvidersLoaded && !ct.IsCancellationRequested)
                {
                    _ = Task.Run(async () =>
                    {
                        if (ct.IsCancellationRequested) return;
                        if (await _svc.EnsureWatchProvidersAsync(item, ct, priority: false))
                        {
                            if (ct.IsCancellationRequested) return;
                            OnUi(() =>
                            {
                                if (idxCapture < _rowItems[r].Count && _rowItems[r][idxCapture] == item && idxCapture < _rowCells[r].Count)
                                    ApplyProviderPill(_rowCells[r][idxCapture].TagPill, _rowCells[r][idxCapture].TagLbl, item);
                                if (_zone == Zone.Rail && _rowIdx == r && _railSel[r] == idxCapture)
                                    ApplyProviderPill(_heroProvPill, _heroProvLbl, item);
                                if (_zone == Zone.Details && _dtItem == item && _dtModal != null)
                                    UpdateDetailsProviderLine(item);
                            });
                        }
                    });
                }
            }

            // Parallel native Rust batch prefetch + JPEG GPU pre-baker (returns resolved paths)
            if (allowNetwork && anyUncached)
            {
                int rowCap = r, loCap = lo, hiCap = hi;
                _ = Task.Run(async () =>
                {
                    var hits = await _svc.PrefetchPostersBatchAsync(list, loCap, hiCap);
                    if (hits == null || hits.Count == 0) return;
                    OnUi(() =>
                    {
                        if (_rowItems[rowCap] != list) return;
                        int m = Math.Min(list.Count, _rowCells[rowCap].Count);
                        foreach (var h in hits)
                        {
                            if (h.Index < 0 || h.Index >= m || !DataServices.IsValidLocalFile(h.Path)) continue;
                            list[h.Index].CachedPoster = h.Path;
                            var cell = _rowCells[rowCap][h.Index];
                            if (string.IsNullOrEmpty(cell.Poster.ResourceUrl) || cell.Poster.LoadingStatus == ImageView.LoadingStatusType.Failed)
                                AssignPosterSafe(cell.Poster, cell.Fallback, h.Path);
                        }
                    });
                });
            }
        }

        private void EnsureFullLayer()
        {
            if (_fullBox != null) return;
            _fullBox = new View { Position2D = new Position2D(0, 0), Size2D = new Size2D(1920, 1080), Opacity = 0f };
            // Subtle bottom gradient inside Living Gallery so clock & photo credit stay effortlessly legible
            _fullBox.Add(MakeUiGradient("scrim_full.png", 0, 680, 1920, 400, C_SCRIM_B));
            _fullCap = new TextLabel { Position2D = new Position2D(96, 876), Size2D = new Size2D(920, 44), PointSize = 28f, TextColor = C_T1, Ellipsis = true };
            _fullCred = new TextLabel { Position2D = new Position2D(96, 924), Size2D = new Size2D(920, 32), PointSize = 20f, TextColor = C_T2, Ellipsis = true };
            _fullBox.Add(new TextLabel("◀ / ▶ Galería   ·   OK Nueva foto   ·   Back Home")
            {
                Position2D = new Position2D(96, 976), Size2D = new Size2D(820, 30), PointSize = 18f, TextColor = C_T3
            });
            _fullClk = new TextLabel { Position2D = new Position2D(1080, 816), Size2D = new Size2D(744, 114), PointSize = 96f, TextColor = C_T1, HorizontalAlignment = HorizontalAlignment.End, VerticalAlignment = VerticalAlignment.Center };
            _fullDate = new TextLabel { Position2D = new Position2D(1080, 932), Size2D = new Size2D(744, 38), PointSize = 26f, TextColor = C_T1, HorizontalAlignment = HorizontalAlignment.End };
            _fullWx = new TextLabel { Position2D = new Position2D(1080, 972), Size2D = new Size2D(744, 34), PointSize = 22f, TextColor = C_T2, HorizontalAlignment = HorizontalAlignment.End };
            _fullBox.Add(_fullCap); _fullBox.Add(_fullCred);
            _fullBox.Add(_fullClk); _fullBox.Add(_fullDate); _fullBox.Add(_fullWx);
            _fullBox.Hide();
            _stage.Add(_fullBox);
            _toastBox?.RaiseToTop();
        }

        private void EnsureDetailsModal()
        {
            if (_dtModal != null) return;
            _dtModal = new View { Size2D = new Size2D(1920, 1080), BackgroundColor = C_DT_GLASS_BG };
            var pShadow = Store.UiAsset("poster_shadow.png");
            if (File.Exists(pShadow))
                _dtModal.Add(MakeUiImage(pShadow, 132, 126, 396, 566));
            _dtPoster = new ImageView
            {
                Position2D = new Position2D(160, 146),
                Size2D = new Size2D(340, 510),
                DesiredWidth = 340,
                DesiredHeight = 510,
                SynchronousLoading = false,
                CornerRadius = 18f,
                BorderlineWidth = 1.2f,
                BorderlineColor = C_BORDER_DIM,
                FittingMode = FittingModeType.ScaleToFill
            };
            _dtPoster.Hide();
            _dtPoster.ResourceReady += (_, __) =>
            {
                if (string.IsNullOrEmpty(_dtPoster.ResourceUrl)) { _dtPoster.Opacity = 0f; _dtPoster.Hide(); return; }
                if (_dtPoster.LoadingStatus == ImageView.LoadingStatusType.Ready) { _dtPoster.Show(); _dtPoster.Opacity = 1f; }
                else if (_dtPoster.LoadingStatus == ImageView.LoadingStatusType.Failed)
                {
                    var bad = _dtPoster.ResourceUrl;
                    _dtPoster.Opacity = 0f;
                    _dtPoster.Hide();
                    _dtPoster.ResourceUrl = "";
                    _svc.InvalidateCachedImage(_dtItem, bad, isBackdrop: false);
                }
            };
            _dtModal.Add(_dtPoster);

            _dtTitle = new TextLabel { Position2D = new Position2D(560, 142), Size2D = new Size2D(1220, 74), PointSize = 54f, TextColor = C_T1, Ellipsis = true };
            _dtTagline = new TextLabel { Position2D = new Position2D(560, 214), Size2D = new Size2D(1200, 32), PointSize = 21f, TextColor = _themeAcc, Ellipsis = true };
            _dtMeta = new TextLabel { Position2D = new Position2D(560, 250), Size2D = new Size2D(1200, 36), PointSize = 23f, TextColor = C_T1, Ellipsis = true };

            _dtProvPill = new View
            {
                Position2D = new Position2D(560, 300),
                Size2D = new Size2D(320, 46),
                CornerRadius = 23f,
                BackgroundColor = C_BTN_OFF,
                BorderlineWidth = 1.5f,
                BorderlineColor = C_DT_PILL_BD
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
                Position2D = new Position2D(900, 306),
                Size2D = new Size2D(860, 36),
                PointSize = 20f,
                TextColor = C_T2,
                Ellipsis = true
            };

            _dtDesc = new TextLabel { Position2D = new Position2D(560, 366), Size2D = new Size2D(1160, 168), PointSize = 23f, TextColor = C_T2, MultiLine = true, Ellipsis = true };
            _dtCast = new TextLabel { Position2D = new Position2D(560, 540), Size2D = new Size2D(1160, 34), PointSize = 19f, TextColor = C_T3, Ellipsis = true };
            _dtModal.Add(_dtTitle); _dtModal.Add(_dtTagline); _dtModal.Add(_dtMeta); _dtModal.Add(_dtProvPill); _dtModal.Add(_dtProvInfo); _dtModal.Add(_dtDesc); _dtModal.Add(_dtCast);

            string[] labels = { "▶  Open in Velvet", "▶  Open in Nuvio", "+  Watchlist" };
            for (int i = 0; i < 3; i++)
            {
                var btn = new View
                {
                    Position2D = new Position2D(560 + i * 366, 594),
                    Size2D = new Size2D(344, 66),
                    CornerRadius = 14f,
                    BackgroundColor = C_BTN_OFF,
                    PivotPoint = PivotPoint.Center,
                    PositionUsesPivotPoint = false
                };
                var bl = new TextLabel(labels[i]) { Size2D = new Size2D(344, 66), PointSize = 22f, TextColor = C_T1, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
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
            _toastBox?.RaiseToTop();
        }

        private void EnsureAppsModal()
        {
            if (_appsModal != null) return;
            _appsModal = new View { Size2D = new Size2D(1920, 1080), BackgroundColor = C_MODAL_BG };
            _appsModal.Add(new TextLabel("All Apps") { Position2D = new Position2D(96, 54), Size2D = new Size2D(500, 64), PointSize = 48f, TextColor = C_T1 });
            _appsGrid = new View { Position2D = new Position2D(96, 154), Size2D = new Size2D(1728, 800) };
            _appsModal.Add(_appsGrid);
            _appsModal.Add(new TextLabel("OK: Abrir app   ·   Mantener OK / Azul: Añadir, reemplazar o quitar del Dock   ·   Back: Volver")
            {
                Position2D = new Position2D(96, 990), Size2D = new Size2D(1600, 36), PointSize = 22f, TextColor = C_T3
            });
            _appsModal.Hide();
            _stage.Add(_appsModal);
            _toastBox?.RaiseToTop();
        }

        private void EnsureAppSheetModal()
        {
            if (_sheetModal != null) return;
            _sheetModal = new View { Size2D = new Size2D(1920, 1080), BackgroundColor = C_SHEET_DIM };
            var panel = new View
            {
                Position2D = new Position2D(580, 150),
                Size2D = new Size2D(760, 780),
                CornerRadius = 30f,
                BackgroundColor = C_PANEL_BG,
                BorderlineWidth = 1.5f,
                BorderlineColor = C_SHEET_BD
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
            _toastBox?.RaiseToTop();
        }

        private void EnsureSourcesModal()
        {
            if (_srcModal != null) return;
            _srcModal = new View { Size2D = new Size2D(1920, 1080), BackgroundColor = C_SRC_MODAL_BG };
            _srcModal.Add(new TextLabel("Sources") { Position2D = new Position2D(96, 64), Size2D = new Size2D(500, 64), PointSize = 48f, TextColor = C_T1 });
            _srcList = new View { Position2D = new Position2D(96, 184), Size2D = new Size2D(720, 680) };
            _srcModal.Add(_srcList);
            _srcModal.Add(new TextLabel("▲ / ▼ Elegir entrada   ·   OK Cambiar   ·   Back Cerrar")
            {
                Position2D = new Position2D(96, 980), Size2D = new Size2D(900, 36), PointSize = 22f, TextColor = C_T3
            });
            _srcModal.Hide();
            _stage.Add(_srcModal);
            _toastBox?.RaiseToTop();
        }

        private void EnsureControlCenterModal()
        {
            if (_ccModal != null) return;
            _ccModal = new View { Size2D = new Size2D(1920, 1080), BackgroundColor = C_CC_DIM };
            _ccPanel = new View
            {
                Position2D = new Position2D(1120, 48),
                Size2D = new Size2D(740, 984),
                CornerRadius = 32f,
                BackgroundColor = C_CC_PANEL_BG,
                BorderlineWidth = 1.5f,
                BorderlineColor = C_BORDER_DIM
            };
            var rimPath = Store.UiAsset("glass_rim.png");
            if (File.Exists(rimPath))
                _ccPanel.Add(MakeUiImage(rimPath, 32, 0, 676, 3));
            _ccPanel.Add(new TextLabel("Control Center") { Position2D = new Position2D(36, 18), Size2D = new Size2D(420, 44), PointSize = 34f, TextColor = C_T1 });
            _ccTelemetryLbl = new TextLabel("Reading TV telemetry…") { Position2D = new Position2D(36, 62), Size2D = new Size2D(668, 26), PointSize = 16f, TextColor = C_T3, Ellipsis = true };
            _ccPanel.Add(_ccTelemetryLbl);
            _ccList = new View { Position2D = new Position2D(28, 98), Size2D = new Size2D(684, 810) };
            _ccPanel.Add(_ccList);
            _ccPanel.Add(new TextLabel("▲ / ▼ Mover   ·   ◀ / ▶ / OK Cambiar   ·   Back Cerrar")
            {
                Position2D = new Position2D(36, 932), Size2D = new Size2D(668, 32), PointSize = 18f, TextColor = C_T3
            });
            _ccModal.Add(_ccPanel);
            _ccModal.Hide();
            _stage.Add(_ccModal);
            _toastBox?.RaiseToTop();
        }

        private void EnsureSwitcherModal()
        {
            if (_swModal != null) return;
            _swModal = new View { Size2D = new Size2D(1920, 1080), BackgroundColor = C_MODAL_BG };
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
            _toastBox?.RaiseToTop();
        }

        private void BuildToast()
        {
            _toastBox = new View
            {
                Position2D = new Position2D(1120, 976),
                Size2D = new Size2D(704, 54),
                CornerRadius = 27f,
                BackgroundColor = C_TOAST_BG,
                BorderlineWidth = 1.5f,
                BorderlineColor = C_TOAST_BD,
                Opacity = 0f
            };
            _toastLbl = new TextLabel { Position2D = new Position2D(24, 0), Size2D = new Size2D(656, 54), PointSize = 21f, TextColor = C_T1, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _toastBox.Add(_toastLbl);
            _toastBox.Hide();
            _stage.Add(_toastBox);

            _toastTimer = new Timer(3200);
            _toastTimer.Tick += (_, __) =>
            {
                try { _toastAnim?.Stop(); _toastAnim?.Dispose(); _toastAnim = null; } catch { }
                _toastBox.Hide();
                return false;
            };
        }

        private void ShowToast(string msg)
        {
            _toastLbl.Text = msg;
            _toastBox.RaiseToTop();
            _toastBox.PositionY = 1002f;
            _toastBox.Opacity = 0f;
            _toastBox.Show();
            try { _toastAnim?.Stop(); _toastAnim?.Dispose(); } catch { }
            var a = new Animation(150);
            a.AnimateTo(_toastBox, "PositionY", 976f, AF_EASE_OUT);
            a.AnimateTo(_toastBox, "Opacity", 1f, AF_EASE_OUT);
            a.Play();
            _toastAnim = a;
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        /* ======================== DATA RENDERING ======================== */

        private void RelayoutInfoPills()
        {
            const int py = 304;
            int x = 0;
            void Place(View pill, int w)
            {
                if (pill == null || !pill.Visibility) return;
                pill.Position2D = new Position2D(x, py);
                x += w + 12;
            }
            Place(_ethPill, 240);
            Place(_bcvPill, 206);
            Place(_pcPill, 194);
            Place(_livePill, 176);
        }

        private void UpdateLivePill()
        {
            if (_livePill == null) return;
            int liveNow = 0;
            foreach (var it in _rowItems[RowLive])
                if (it != null && it.IsStreaming) liveNow++;
            if (liveNow == _lastLiveCount) return;
            _lastLiveCount = liveNow;
            if (liveNow > 0)
            {
                _liveTxt.Text = liveNow == 1 ? "1 LIVE" : $"{liveNow} LIVE";
                _livePill.Show();
                try { _livePulseAnim?.Play(); } catch { }
            }
            else
            {
                try { _livePulseAnim?.Stop(); } catch { }
                _livePill.Hide();
            }
            RelayoutInfoPills();
        }

        private void UpdateClock()
        {
            var (clk, dtLong, _) = NativeRust.VeClock();
            var (_, greet) = NativeRust.VeGreeting();
            if (greet != _lastGreet)
            {
                _lastGreet = greet;
                if (_greetLbl != null) _greetLbl.Text = greet;
            }
            if (clk != _lastClk)
            {
                _lastClk = clk;
                _clkLbl.Text = clk;
                if (_clkShadow != null) _clkShadow.Text = clk;
            }
            if (dtLong != _lastDate)
            {
                _lastDate = dtLong;
                _dateLbl.Text = dtLong;
            }
            if (_zone == Zone.Full && _fullBox != null)
            {
                _fullClk.Text = _lastClk;
                _fullDate.Text = _lastDate;
            }
        }

        private float TargetWallOpacity()
        {
            if (_zone == Zone.Full) return 0.96f;
            if (_zone == Zone.Rail || _zone == Zone.Details) return 0.22f;
            return 0.80f;
        }

        private void ApplyWallpaper(string path, WallMeta meta, bool crossfade = true)
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                var sig = $"{path}|{File.GetLastWriteTimeUtc(path).Ticks}";
                if (sig != _loadedWallSig)
                {
                    bool firstLoad = string.IsNullOrEmpty(_loadedWallSig);
                    _loadedWallSig = sig;
                    float targetOp = TargetWallOpacity();
                    if (!crossfade || firstLoad || _wallImgB == null)
                    {
                        var cur = ActiveWallView;
                        cur.Scale = V_ONE;
                        cur.ResourceUrl = "";
                        cur.ResourceUrl = path;
                        cur.Opacity = targetOp;
                        cur.Show();
                        if (_wallImgB != null && cur == _wallImg) { _wallImgB.Opacity = 0f; _wallImgB.Hide(); }
                    }
                    else
                    {
                        var prev = ActiveWallView;
                        var next = BackWallView;
                        _wallActiveA = !_wallActiveA;
                        next.Scale = V_ONE;
                        next.Opacity = 0f;
                        next.ResourceUrl = "";
                        next.ResourceUrl = path;
                        next.Show();
                        try { _wallFadeAnim?.Stop(); _wallFadeAnim?.Dispose(); } catch { }
                        var a = new Animation(460);
                        a.AnimateTo(next, "Opacity", targetOp, AF_EASE_OUT);
                        a.AnimateTo(prev, "Opacity", 0f, AF_EASE_OUT);
                        a.Play();
                        _wallFadeAnim = a;
                        // Reclaim 3.7-8.3 MB GPU VRAM from the previous full-screen wallpaper once crossfade completes
                        if (_wallCleanupTimer == null)
                        {
                            _wallCleanupTimer = new Timer(520);
                            _wallCleanupTimer.Tick += (_, __) =>
                            {
                                var back = BackWallView;
                                if (back != null)
                                {
                                    back.Hide();
                                    back.Opacity = 0f;
                                    if (!string.IsNullOrEmpty(back.ResourceUrl)) back.ResourceUrl = "";
                                }
                                return false;
                            };
                        }
                        _wallCleanupTimer.Stop();
                        _wallCleanupTimer.Start();
                        if (_zone == Zone.Full) StartKenBurns();
                    }
                }
            }
            if (meta != null)
            {
                var galTag = meta.GalleryTotal > 1 ? $"  ·  {meta.GalleryIndex}/{meta.GalleryTotal}" : "";
                var cap = (meta.Caption ?? "") + (string.IsNullOrEmpty(meta.Caption) ? "" : galTag);
                var cred = meta.Credit ?? "";
                if (_cap1.Text != cap) _cap1.Text = cap;
                if (_cap2.Text != cred) _cap2.Text = cred;
                if (_fullCap != null) _fullCap.Text = cap;
                if (_fullCred != null) _fullCred.Text = cred;
                // Luminance-adaptive Home scrim: bright skies get crisp 1.0 protection, dark moody walls breathe at 0.64!
                if (_homeScrim != null && meta.AvgLuma > 0)
                {
                    float lumaNorm = Math.Clamp((meta.AvgLuma - 45f) / 110f, 0f, 1f);
                    _homeScrim.Opacity = 0.64f + 0.36f * lumaNorm;
                }
                if (meta.HasAccent && (meta.AccentR + meta.AccentG + meta.AccentB) > 40)
                {
                    _wallAcc = new Color(meta.AccentR / 255f, meta.AccentG / 255f, meta.AccentB / 255f, 1f);
                    if (_zone != Zone.Rail && _zone != Zone.Details) ApplyAdaptiveAccent(_wallAcc);
                }
            }
        }

        private void ApplyWeather(WeatherData w)
        {
            if (w == null || w.At == _lastWxAt) return;
            _lastWxAt = w.At;

            var txt = $"{w.Temp}° {w.Label}" + (string.IsNullOrEmpty(w.Place) ? "" : $" · {w.Place}");
            _wxLbl.Text = txt;
            _lastFullWx = txt;
            if (_zone == Zone.Full && _fullWx != null) _fullWx.Text = txt;

            var ic = w.Label == "Clear" ? (w.IsDay ? "wx_sun.png" : "wx_moon.png") : (w.Label.Contains("Rain") || w.Label.Contains("Show") || w.Label.Contains("Storm") ? "wx_rain.png" : "wx_cloud.png");
            var icPath = Store.BrandIcon(ic);
            if (File.Exists(icPath)) _wxIcon.ResourceUrl = icPath;

            if (!_fcBuilt)
            {
                for (int i = 0; i < 3; i++)
                {
                    var card = new View
                    {
                        Position2D = new Position2D(i * 194, 0),
                        Size2D = new Size2D(182, 56),
                        CornerRadius = 15f,
                        BackgroundColor = C_FC_BG,
                        BorderlineWidth = 1.2f,
                        BorderlineColor = C_FC_BD
                    };
                    var icon = new ImageView
                    {
                        Position2D = new Position2D(12, 14),
                        Size2D = new Size2D(28, 28),
                        DesiredWidth = 28,
                        DesiredHeight = 28,
                        SynchronousLoading = false
                    };
                    var dayLbl = new TextLabel { Position2D = new Position2D(48, 6), Size2D = new Size2D(120, 20), PointSize = 14f, TextColor = C_T3 };
                    var tempLbl = new TextLabel { Position2D = new Position2D(48, 27), Size2D = new Size2D(128, 22), PointSize = 17f, TextColor = C_T1 };
                    card.Add(icon);
                    card.Add(dayLbl);
                    card.Add(tempLbl);
                    card.Hide();
                    _fcRow.Add(card);
                    _fcCards[i] = (card, icon, dayLbl, tempLbl);
                }
                _fcBuilt = true;
            }
            for (int i = 0; i < 3; i++)
            {
                var slot = _fcCards[i];
                if (i >= w.Days.Count)
                {
                    slot.Card.Hide();
                    continue;
                }
                var d = w.Days[i];
                var dIcon = Store.BrandIcon(d.Icon == "sun" ? "wx_sun.png" : (d.Icon == "rain" ? "wx_rain.png" : "wx_cloud.png"));
                if (File.Exists(dIcon) && slot.Icon.ResourceUrl != dIcon) slot.Icon.ResourceUrl = dIcon;
                slot.Day.Text = d.Day;
                var rain = d.Rain >= 15 ? $" {d.Rain}%" : "";
                slot.Temp.Text = $"{d.Hi}° {d.Lo}°{rain}";
                slot.Card.Show();
            }
        }

        private void ApplyEth(EthData e)
        {
            if (e == null || e.Price <= 0 || e.At == _lastEthAt) return;
            _lastEthAt = e.At;
            _ethPx.Text = "$" + Math.Round(e.Price).ToString("N0", CultureInfo.InvariantCulture);
            _ethChg.Text = (e.Change >= 0 ? "+" : "") + e.Change.ToString("0.0", CultureInfo.InvariantCulture) + "%";
            _ethChg.TextColor = e.Change >= 0 ? C_ETH_UP : C_ETH_DN;
            _ethPill.Show();
            RelayoutInfoPills();
        }

        private void ApplyBcv(BcvData b)
        {
            if (b == null || b.Rate <= 0 || b.At == _lastBcvAt) return;
            _lastBcvAt = b.At;
            _bcvPx.Text = b.Rate.ToString("0.00", CultureInfo.InvariantCulture) + " Bs";
            _bcvPill.Show();
            RelayoutInfoPills();
        }

        private void ApplyPc(bool pcOnline, bool velvetOnline)
        {
            string state = pcOnline ? (velvetOnline ? "both" : "pc") : (velvetOnline ? "velvet" : "off");
            if (_lastPcState == state) return;
            _lastPcState = state;
            bool anyOnline = pcOnline || velvetOnline;
            _pcTxt.Text = pcOnline ? "PC Ready" : (velvetOnline ? "Velvet Ready" : "PC Off");
            _pcTxt.TextColor = anyOnline ? C_PC_ON_TXT : C_T3;
            _pcDot.BackgroundColor = anyOnline ? C_ETH_UP : C_PC_OFF_DOT;
        }

        /* ======================== FOCUS & MODES ======================== */

        private void UpdateRailRow()
        {
            EnsureRailRowBuilt(_rowIdx);
            int visPos = 0;
            for (int r = 0; r < _rowIdx; r++) if (_rowItems[r].Count > 0) visPos++;
            float targetY = 480f - visPos * 395f;
            if (Math.Abs(targetY - _lastRailsY) > 0.5f)
            {
                _lastRailsY = targetY;
                _railsYAnim = AnimateProp(_railsWrap, "PositionY", targetY, 170, _railsYAnim);
            }
            for (int r = 0; r < RowCount; r++)
            {
                if (_rowItems[r].Count == 0 || r < _rowIdx) _rowContainers[r].Hide();
                else _rowContainers[r].Show();
            }
            UpdateRailFocus();
        }

        private void UpdateVisualMode()
        {
            if (_lastVisualZone == _zone)
            {
                if (_zone == Zone.Rail)
                {
                    for (int r = 0; r < RowCount; r++) EnsureRailRowBuilt(r);
                    UpdateRailRow();
                }
                else
                {
                    UpdateDockFocus();
                }
                return;
            }
            _lastVisualZone = _zone;

            bool isFull = _zone == Zone.Full;
            bool isRail = _zone == Zone.Rail;
            bool isDetails = _zone == Zone.Details;
            bool isSurprise = _zone == Zone.Surprise;
            bool showCinemaBackdrop = isRail || isDetails;

            float wallOp = TargetWallOpacity();
            ActiveWallView.Opacity = wallOp;
            BackWallView.Opacity = 0f;
            if (isFull)
            {
                _homeScrim?.Hide(); _heroScrim?.Hide(); _moodGlow?.Hide();
                StartKenBurns();
            }
            else if (showCinemaBackdrop)
            {
                StopKenBurns();
                _homeScrim?.Hide(); _heroScrim?.Show(); _moodGlow?.Show();
            }
            else
            {
                StopKenBurns();
                _homeScrim?.Show(); _heroScrim?.Hide(); _moodGlow?.Show();
                ApplyAdaptiveAccent(_wallAcc);
            }

            if (!showCinemaBackdrop)
            {
                try { _railFocusCts?.Cancel(); _railFocusCts?.Dispose(); _railFocusCts = null; } catch { }
                ClearBackdropImmediate();
            }

            if (isFull)
            {
                EnsureFullLayer();
                _fullClk.Text = _lastClk;
                _fullDate.Text = _lastDate;
                _fullWx.Text = _lastFullWx;
                if (_fullCap != null) _fullCap.Text = _cap1?.Text ?? "";
                if (_fullCred != null) _fullCred.Text = _cap2?.Text ?? "";
                _ambientBox.Hide(); _dockWrap.Hide(); _railsWrap.Hide(); _heroBox.Hide(); _surpriseBtn.Hide(); _cap1.Hide(); _cap2.Hide();
                _fullBox.Show(); _fullBox.Opacity = 1f;
            }
            else
            {
                _fullBox?.Hide();
                if (isRail) { _ambientBox.Hide(); _dockWrap.Hide(); _surpriseBtn.Hide(); _cap1.Hide(); _cap2.Hide(); _heroBox.Show(); _heroBox.Opacity = 1f; _railsWrap.Show(); }
                else { _ambientBox.Show(); _dockWrap.Show(); _surpriseBtn.Show(); _cap1.Show(); _cap2.Show(); _heroBox.Hide(); _railsWrap.Show(); }
            }
            ResetIdleTimer();

            // Surprise button focus
            _surpriseBtn.BorderlineColor = isSurprise ? C_WHITE : C_BORDER_DIM;
            _surpriseBtn.BorderlineWidth = isSurprise ? 3.5f : 1.5f;
            _surpriseBtn.Scale = isSurprise ? V_SCALE_108 : V_ONE;

            if (!isRail) _railCardGlow?.Hide();
            // Smooth hardware-accelerated GPU rail positioning
            if (isRail)
            {
                for (int r = 0; r < RowCount; r++) EnsureRailRowBuilt(r);
                UpdateRailRow();
            }
            else
            {
                if (Math.Abs(956f - _lastRailsY) > 0.5f)
                {
                    _lastRailsY = 956f;
                    _railsYAnim = AnimateProp(_railsWrap, "PositionY", 956f, 170, _railsYAnim);
                }
                for (int r = 0; r < RowCount; r++)
                {
                    if (_rowItems[r].Count > 0) _rowContainers[r].Show();
                    else _rowContainers[r].Hide();
                }
                if (_zone == Zone.Dock) ReleaseRailTextures(FirstNonEmptyRow());
            }
            UpdateDockFocus();
        }

        private static void ApplyDockCardFocus(View card, bool on, bool isMove, Animation anim = null)
        {
            var targetScale = on ? (isMove ? V_SCALE_118 : V_SCALE_112) : V_ONE;
            float targetY = on ? (isMove ? DockCardY + 36f : DockCardY + 39f) : (DockCardY + 44f);
            float targetOp = on ? 1f : (isMove ? 0.52f : 0.82f);
            if (anim != null)
            {
                anim.AnimateTo(card, "Scale", targetScale, AF_EASE_OUT);
                anim.AnimateTo(card, "PositionY", targetY, AF_EASE_OUT);
                anim.AnimateTo(card, "Opacity", targetOp, AF_EASE_OUT);
            }
            else
            {
                card.Scale = targetScale;
                card.PositionY = targetY;
                card.Opacity = targetOp;
            }
            card.BorderlineWidth = on ? (isMove ? 4.5f : 3.5f) : 1f;
            card.BorderlineColor = on ? (isMove ? C_ACC : C_WHITE) : C_FC_BD;
        }

        private void UpdateDockGlowAndBar(bool inDock, bool isMove)
        {
            if (!inDock || _di < 0 || _di >= _dockNodes.Count)
            {
                _dockGlow?.Hide();
                _dockBar?.Hide();
                _dockLabelBox?.Hide();
                return;
            }
            float cardX = DockStartX + _di * (DockCardW + DockGap);
            if (_dockGlow != null)
            {
                _dockGlow.Show();
                _dockGlowAnim = AnimateProp(_dockGlow, "PositionX", cardX - 44f, 125, _dockGlowAnim);
            }
            if (_dockBar != null)
            {
                _dockBar.BackgroundColor = isMove ? C_WHITE : _themeAcc;
                _dockBar.Show();
                _dockBarAnim = AnimateProp(_dockBar, "PositionX", cardX + (DockCardW - 48f) / 2f, 125, _dockBarAnim);
            }
            if (_dockLabelBox != null && _dockLabel != null && _di < _dockEntries.Count)
            {
                var app = _dockEntries[_di];
                _dockLabel.Text = isMove ? $"◀  {app.Label}  ▶" : (app.Kind == "search" ? "Search Cinema" : app.Label);
                _dockLabelBox.BorderlineColor = isMove ? C_ACC : C_PILL_BD;
                _dockLabelBox.Show();
                _dockLabelAnim = AnimateProp(_dockLabelBox, "PositionX", cardX, 125, _dockLabelAnim);
            }
        }

        private void UpdateDockFocus()
        {
            if (_dockNodes.Count == 0)
            {
                _lastDockIdx = -1;
                UpdateDockGlowAndBar(false, false);
                return;
            }
            bool inDock = _zone == Zone.Dock || _zone == Zone.Move;
            bool isMove = _zone == Zone.Move;

            if (_lastDockIdx >= 0 && _lastDockIn == inDock && _lastDockMove == isMove)
            {
                if (_lastDockIdx == _di) return;
                try { _dockFocusAnim?.Stop(); _dockFocusAnim?.Dispose(); } catch { }
                var anim = new Animation(115);
                if (_lastDockIdx < _dockNodes.Count)
                    ApplyDockCardFocus(_dockNodes[_lastDockIdx].Card, false, isMove, anim);
                if (inDock && _di >= 0 && _di < _dockNodes.Count)
                    ApplyDockCardFocus(_dockNodes[_di].Card, true, isMove, anim);
                anim.Play();
                _dockFocusAnim = anim;
                _lastDockIdx = _di;
                UpdateDockGlowAndBar(inDock, isMove);
                return;
            }

            for (int i = 0; i < _dockNodes.Count; i++)
                ApplyDockCardFocus(_dockNodes[i].Card, inDock && i == _di, isMove);

            _lastDockIdx = _di;
            _lastDockIn = inDock;
            _lastDockMove = isMove;
            UpdateDockGlowAndBar(inDock, isMove);
        }

        private static void ApplyProviderPill(View pill, TextLabel lbl, MediaItem it)
        {
            if (it == null) { pill.Hide(); return; }
            pill.Show();
            if (!it.ProvidersLoaded || string.IsNullOrEmpty(it.ProviderBadge))
            {
                lbl.Text = "Checking availability…";
                lbl.TextColor = C_T2;
                pill.BackgroundColor = C_TAG_BG;
                pill.BorderlineColor = C_PILL_BD;
                return;
            }
            lbl.Text = it.ProviderBadge;
            if (it.IsStreaming)
            {
                lbl.TextColor = C_PROV_STR_FG;
                pill.BackgroundColor = C_PROV_STR_BG;
                pill.BorderlineColor = C_PROV_STR_BD;
            }
            else if (it.IsRent)
            {
                lbl.TextColor = C_PROV_RENT_FG;
                pill.BackgroundColor = C_PROV_RENT_BG;
                pill.BorderlineColor = C_PROV_RENT_BD;
            }
            else
            {
                lbl.TextColor = C_T2;
                pill.BackgroundColor = C_PROV_NO_BG;
                pill.BorderlineColor = C_BORDER_DIM;
            }
        }

        private void UpdateDetailsProviderLine(MediaItem it)
        {
            ApplyProviderPill(_dtProvPill, _dtProvLbl, it);
            if (it == null || !it.ProvidersLoaded) { _dtProvInfo.Text = ""; return; }
            var parts = new List<string>(2);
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

            _heroBadge.Text = _rowIdx == RowContinue
                ? "CONTINUE WATCHING  ·  VELVET" + (it.Rating > 0 ? $"  ·  ★ {it.Rating:0.0}" : "")
                : it.Type == "live"
                    ? "LIVE SPORTS  ·  VELVET"
                    : (it.Type == "tv" ? "SERIES" : "MOVIE") + (it.Rating > 0 ? $"  ·  ★ {it.Rating:0.0}" : "");
            ApplyProviderPill(_heroProvPill, _heroProvLbl, it);
            if (_heroCounter != null) _heroCounter.Text = $"{sel + 1} / {list.Count}";
            _heroTitle.Text = it.Title;
            if (_heroTagline != null) _heroTagline.Text = string.IsNullOrEmpty(it.Tagline) ? "" : $"“{it.Tagline}”";
            var baseMeta = !string.IsNullOrEmpty(it.DisplayMeta) ? it.DisplayMeta : it.Year;
            _heroMeta.Text = _watchlistSet.Contains((it.Type, it.Tmdb))
                ? (string.IsNullOrEmpty(baseMeta) ? "✓ Watchlist" : baseMeta + "  ·  ✓ Watchlist")
                : baseMeta;
            _heroDesc.Text = it.Overview;

            // Glide adaptive card glow behind the focused poster in the active row
            if (_railCardGlow != null)
            {
                int visPos = 0;
                for (int r = 0; r < _rowIdx; r++) if (_rowItems[r].Count > 0) visPos++;
                float glowX = Math.Min(sel, 3) * 212f - 30f;
                float glowY = visPos * 395f + 30f;
                _railCardGlow.PositionY = glowY;
                _railCardGlow.Show();
                _railGlowAnim = AnimateProp(_railCardGlow, "PositionX", glowX, 130, _railGlowAnim);
            }

            // Debounce heavy backdrop crossfade, adaptive Rust palette extraction & watch-provider lookups (60fps scroll!)
            try { _railFocusCts?.Cancel(); _railFocusCts?.Dispose(); } catch { }
            var focusCts = new CancellationTokenSource();
            _railFocusCts = focusCts;
            int rowCap = _rowIdx, selCap = sel;
            if (it.HasAccent && (it.AccentR + it.AccentG + it.AccentB) > 40)
                ApplyAdaptiveAccent(new Color(it.AccentR / 255f, it.AccentG / 255f, it.AccentB / 255f, 1f));
            else if (it.Type == "live")
                ApplyAdaptiveAccent(C_LIVE_DOT);
            else
                ApplyAdaptiveAccent(_wallAcc);
            var cachedBg = _svc.GetExistingBackdropPath(it);
            if (cachedBg != null) ApplyBackdropPath(cachedBg);

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(140, focusCts.Token);
                    if (focusCts.IsCancellationRequested) return;
                    if (cachedBg == null)
                    {
                        var bgPath = await _svc.EnsureBackdropAsync(it);
                        if (!focusCts.IsCancellationRequested)
                        {
                            OnUi(() =>
                            {
                                if (_zone == Zone.Rail && _rowIdx == rowCap && _railSel[rowCap] == selCap)
                                    ApplyBackdropPath(bgPath);
                            });
                        }
                    }
                    if (!it.HasAccent && _svc.EnsureItemAccent(it) && !focusCts.IsCancellationRequested)
                    {
                        OnUi(() =>
                        {
                            if (_zone == Zone.Rail && _rowIdx == rowCap && _railSel[rowCap] == selCap)
                                ApplyAdaptiveAccent(new Color(it.AccentR / 255f, it.AccentG / 255f, it.AccentB / 255f, 1f));
                        });
                    }
                    if (!it.ProvidersLoaded && !focusCts.IsCancellationRequested)
                    {
                        if (await _svc.EnsureWatchProvidersAsync(it, focusCts.Token, priority: true))
                        {
                            OnUi(() =>
                            {
                                if (_zone == Zone.Rail && _rowIdx == rowCap && _railSel[rowCap] == selCap)
                                    ApplyProviderPill(_heroProvPill, _heroProvLbl, it);
                                if (_zone == Zone.Details && _dtItem == it && _dtModal != null)
                                    UpdateDetailsProviderLine(it);
                            });
                        }
                    }
                }
                catch (OperationCanceledException) { }
                catch { }
            });

            float scrollX = -Math.Max(0, sel - 3) * 212f;
            if (Math.Abs(scrollX - _lastTrackX[_rowIdx]) > 0.5f)
            {
                _lastTrackX[_rowIdx] = scrollX;
                _trackXAnim[_rowIdx] = AnimateProp(_rowTracks[_rowIdx], "PositionX", scrollX, 145, _trackXAnim[_rowIdx]);
            }

            // O(1) focus update: only touch previous & new card (2 DALi updates instead of 56!)
            if (_lastFocusRow == -1)
            {
                for (int r = 0; r < RowCount; r++)
                    for (int i = 0; i < _rowCells[r].Count; i++)
                    {
                        var c = _rowCells[r][i].Card;
                        c.Scale = V_ONE;
                        c.BorderlineWidth = 0f;
                        c.BorderlineColor = C_TRANSPARENT;
                        c.Opacity = 0.72f;
                    }
            }
            else if (_lastFocusRow >= 0 && _lastFocusRow < RowCount && _lastFocusCol >= 0 && _lastFocusCol < _rowCells[_lastFocusRow].Count)
            {
                var prev = _rowCells[_lastFocusRow][_lastFocusCol].Card;
                prev.Scale = V_ONE;
                prev.BorderlineWidth = 0f;
                prev.BorderlineColor = C_TRANSPARENT;
                prev.Opacity = 0.72f;
            }
            if (sel < _rowCells[_rowIdx].Count)
            {
                var cur = _rowCells[_rowIdx][sel].Card;
                cur.Scale = V_SCALE_108;
                cur.BorderlineWidth = 3.5f;
                cur.BorderlineColor = C_WHITE;
                cur.Opacity = 1f;
            }
            bool rowChanged = _lastFocusRow != _rowIdx;
            _lastFocusRow = _rowIdx;
            _lastFocusCol = sel;
            // Instant cached-poster bind on keypress (0 ms!), plus debounced release + network prefetch so rapid scrolling never thrashes DALi
            HydrateRailPosters(_rowIdx, allowNetwork: false);
            int nextVisRow = NextNonEmptyRow(_rowIdx);
            if (nextVisRow >= 0) HydrateRailPosters(nextVisRow, allowNetwork: false);

            try { _railHydrateCts?.Cancel(); _railHydrateCts?.Dispose(); } catch { }
            var hydCts = new CancellationTokenSource();
            _railHydrateCts = hydCts;
            int hydRow = _rowIdx, hydNext = nextVisRow;
            bool doRelease = rowChanged;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(110, hydCts.Token);
                    if (hydCts.IsCancellationRequested) return;
                    OnUi(() =>
                    {
                        if (hydCts.IsCancellationRequested || _zone != Zone.Rail) return;
                        if (doRelease)
                        {
                            int freeMb = NativeRust.FreeMemMb();
                            if (freeMb is > 0 and < 160) ReleaseRailTextures(hydRow, -1);
                            else ReleaseRailTextures(hydRow, hydNext);
                        }
                        HydrateRailPosters(hydRow, allowNetwork: true, ct: hydCts.Token);
                        if (hydNext >= 0) HydrateRailPosters(hydNext, allowNetwork: true, ct: hydCts.Token);
                    });
                }
                catch (OperationCanceledException) { }
                catch { }
            });
        }

        /* ======================== MODALS ======================== */

        private void CloseAllModals()
        {
            CancelOkHold();
            try { _srchCts?.Cancel(); _srchCts?.Dispose(); _srchCts = null; } catch { }
            ClearImageSafe(_dtPoster);
            _dtItem = null;
            ReleaseSearchTextures();
            ReleaseAppsTextures();
            _dtModal?.Hide();
            _srchModal?.Hide();
            _appsModal?.Hide();
            _sheetModal?.Hide();
            _srcModal?.Hide();
            _ccModal?.Hide();
            _swModal?.Hide();
        }

        private static string BuildRichMeta(MediaItem item)
        {
            var parts = new List<string>(5) { item.Type == "tv" ? "Series" : "Movie" };
            if (!string.IsNullOrEmpty(item.Year)) parts.Add(item.Year);
            if (!string.IsNullOrEmpty(item.Certification)) parts.Add(item.Certification);
            if (item.RuntimeMins > 0) parts.Add(item.RuntimeMins >= 60 ? $"{item.RuntimeMins / 60}h {item.RuntimeMins % 60}m" : $"{item.RuntimeMins}m");
            if (item.Rating > 0) parts.Add($"★ {item.Rating:0.0}");
            if (!string.IsNullOrEmpty(item.Genres)) parts.Add(item.Genres);
            return string.Join("  ·  ", parts);
        }

        private void OpenDetails(MediaItem item, Zone returnTo)
        {
            if (item == null) return;
            EnsureDetailsModal();
            if (returnTo == Zone.Search) _srchModal?.Hide();
            _dtItem = item;
            _prevZone = returnTo;
            _dtSel = 0;
            _lastDtSel = -1;
            _zone = Zone.Details;
            _lastVisualZone = Zone.Details;
            _dtTitle.Text = item.Title;
            if (_dtTagline != null) _dtTagline.Text = string.IsNullOrEmpty(item.Tagline) ? "" : $"“{item.Tagline}”";
            _dtMeta.Text = BuildRichMeta(item);
            if (_dtCast != null) _dtCast.Text = string.IsNullOrEmpty(item.Cast) ? "" : $"Starring:  {item.Cast}";
            if (item.HasAccent && (item.AccentR + item.AccentG + item.AccentB) > 40)
                ApplyAdaptiveAccent(new Color(item.AccentR / 255f, item.AccentG / 255f, item.AccentB / 255f, 1f));
            else
                ApplyAdaptiveAccent(_wallAcc);
            UpdateDetailsProviderLine(item);
            _dtDesc.Text = string.IsNullOrEmpty(item.Overview) ? "No overview available." : item.Overview;
            var existingPoster = _svc.GetExistingPosterPath(item, preferLarge: true);
            AssignPosterSafe(_dtPoster, null, existingPoster);
            _homeScrim?.Hide(); _heroScrim?.Show();
            RequestBackdropForItem(item, immediateIfCached: true);
            UpdateDetailsButtons();
            ShowModalAnimated(_dtModal);
            _ = Task.Run(async () =>
            {
                var posterTask = _svc.EnsurePosterAsync(item, large: true);
                var provTask = _svc.EnsureWatchProvidersAsync(item, default, priority: true);
                var detTask = _svc.FetchItemDetailsAsync(item);
                var p = await posterTask;
                if (p != null && p != existingPoster) OnUi(() => { if (_dtItem == item && _dtPoster != null) AssignPosterSafe(_dtPoster, null, p); });
                if (!item.HasAccent && _svc.EnsureItemAccent(item))
                    OnUi(() => { if (_dtItem == item) ApplyAdaptiveAccent(new Color(item.AccentR / 255f, item.AccentG / 255f, item.AccentB / 255f, 1f)); });
                var det = await detTask;
                if (det != null)
                {
                    OnUi(() =>
                    {
                        if (_dtItem != item || _dtModal == null) return;
                        if (_dtTagline != null && !string.IsNullOrEmpty(item.Tagline)) _dtTagline.Text = $"“{item.Tagline}”";
                        _dtMeta.Text = BuildRichMeta(item);
                        if (_dtCast != null && !string.IsNullOrEmpty(item.Cast)) _dtCast.Text = $"Starring:  {item.Cast}";
                        UpdateDetailsButtons();
                    });
                }
                if (await provTask) OnUi(() => { if (_dtItem == item && _dtModal != null) UpdateDetailsProviderLine(item); });
            });
        }

        private void UpdateDetailsButtons()
        {
            bool inWl = _dtItem != null && _watchlistSet.Contains((_dtItem.Type, _dtItem.Tmdb));
            _dtBtnLbls[2].Text = inWl ? "✓  In Watchlist" : "+  Watchlist";
            if (_lastDtSel == -1)
            {
                for (int i = 0; i < 3; i++)
                {
                    bool on = i == _dtSel;
                    _dtBtns[i].BackgroundColor = on ? C_WHITE : C_BTN_OFF;
                    _dtBtnLbls[i].TextColor = on ? C_BG : C_T1;
                    _dtBtns[i].Scale = on ? V_SCALE_106 : V_ONE;
                }
            }
            else if (_lastDtSel != _dtSel)
            {
                if (_lastDtSel >= 0 && _lastDtSel < 3)
                {
                    _dtBtns[_lastDtSel].BackgroundColor = C_BTN_OFF;
                    _dtBtnLbls[_lastDtSel].TextColor = C_T1;
                    _dtBtns[_lastDtSel].Scale = V_ONE;
                }
                _dtBtns[_dtSel].BackgroundColor = C_WHITE;
                _dtBtnLbls[_dtSel].TextColor = C_BG;
                _dtBtns[_dtSel].Scale = V_SCALE_106;
            }
            _lastDtSel = _dtSel;
        }

        /* ======================== UNIFIED CINEMA SEARCH ======================== */

        private static readonly string[] SearchKeyLayout =
        {
            "A","B","C","D","E","F",
            "G","H","I","J","K","L",
            "M","N","O","P","Q","R",
            "S","T","U","V","W","X",
            "Y","Z","0","1","2","3",
            "4","5","6","7","8","9",
            "SPACE","⌫","CLEAR","GO"
        };

        private void EnsureSearchModal()
        {
            if (_srchModal != null) return;
            _srchModal = new View { Size2D = new Size2D(1920, 1080), BackgroundColor = C_MODAL_BG };
            _srchModal.Add(new TextLabel("Search Cinema") { Position2D = new Position2D(84, 44), Size2D = new Size2D(520, 56), PointSize = 44f, TextColor = C_T1 });

            // Left glass keyboard panel
            var left = new View
            {
                Position2D = new Position2D(84, 126),
                Size2D = new Size2D(520, 828),
                CornerRadius = 26f,
                BackgroundColor = C_PANEL_BG,
                BorderlineWidth = 1.5f,
                BorderlineColor = C_BORDER_DIM
            };
            var queryBox = new View
            {
                Position2D = new Position2D(22, 22),
                Size2D = new Size2D(476, 68),
                CornerRadius = 16f,
                BackgroundColor = C_ROW_OFF,
                BorderlineWidth = 1.2f,
                BorderlineColor = C_BORDER_DIM
            };
            _srchQueryLbl = new TextLabel("Type movie, series, or game…")
            {
                Position2D = new Position2D(18, 0),
                Size2D = new Size2D(440, 68),
                PointSize = 24f,
                TextColor = C_T3,
                VerticalAlignment = VerticalAlignment.Center,
                Ellipsis = true
            };
            queryBox.Add(_srchQueryLbl);
            left.Add(queryBox);

            _srchKeysWrap = new View { Position2D = new Position2D(22, 112), Size2D = new Size2D(476, 680) };
            for (int i = 0; i < 36; i++)
            {
                int r = i / 6, c = i % 6;
                var key = SearchKeyLayout[i];
                var btn = new View
                {
                    Position2D = new Position2D(c * 80, r * 84),
                    Size2D = new Size2D(72, 72),
                    CornerRadius = 14f,
                    BackgroundColor = C_ROW_OFF
                };
                var lbl = new TextLabel(key) { Size2D = new Size2D(72, 72), PointSize = 24f, TextColor = C_T1, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                btn.Add(lbl);
                _srchKeysWrap.Add(btn);
                _srchKeyBtns.Add((btn, lbl, key));
            }
            // Bottom action row (indices 36..39): SPACE, ⌫, CLEAR, GO
            int[] actW = { 152, 96, 112, 92 };
            int ax = 0;
            for (int i = 36; i < 40; i++)
            {
                int w = actW[i - 36];
                var key = SearchKeyLayout[i];
                var btn = new View
                {
                    Position2D = new Position2D(ax, 6 * 84 + 12),
                    Size2D = new Size2D(w, 68),
                    CornerRadius = 14f,
                    BackgroundColor = C_ROW_OFF
                };
                var lbl = new TextLabel(key == "SPACE" ? "␣ Space" : key) { Size2D = new Size2D(w, 68), PointSize = 19f, TextColor = C_T1, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                btn.Add(lbl);
                _srchKeysWrap.Add(btn);
                _srchKeyBtns.Add((btn, lbl, key));
                ax += w + 8;
            }
            left.Add(_srchKeysWrap);
            _srchModal.Add(left);

            // Right live results panel
            _srchStatusLbl = new TextLabel("Velvet + TMDB + Live Sports")
            {
                Position2D = new Position2D(644, 126),
                Size2D = new Size2D(1190, 42),
                PointSize = 24f,
                TextColor = C_T2
            };
            _srchModal.Add(_srchStatusLbl);
            _srchResWrap = new View { Position2D = new Position2D(644, 184), Size2D = new Size2D(1196, 780) };
            _srchModal.Add(_srchResWrap);
            // Pre-allocate reusable 8-card search pool once (0 View allocations/disposals per keystroke!)
            const int scw = 264, sch = 356, sgx = 32, sgy = 30;
            for (int i = 0; i < 8; i++)
            {
                int r = i / 4, c = i % 4;
                var card = new View
                {
                    Position2D = new Position2D(c * (scw + sgx), r * (sch + sgy)),
                    Size2D = new Size2D(scw, sch),
                    CornerRadius = 16f,
                    BackgroundColor = C_CARD_BG,
                    PivotPoint = PivotPoint.Center,
                    PositionUsesPivotPoint = false
                };
                var poster = new ImageView
                {
                    Position2D = new Position2D(0, 0),
                    Size2D = new Size2D(scw, 286),
                    DesiredWidth = 185,
                    DesiredHeight = 278,
                    SynchronousLoading = false,
                    CornerRadius = 14f,
                    FittingMode = FittingModeType.ScaleToFill
                };
                poster.Hide();
                var sPosterCap = poster;
                int slotCap = i;
                sPosterCap.ResourceReady += (_, __) =>
                {
                    if (string.IsNullOrEmpty(sPosterCap.ResourceUrl)) { sPosterCap.Opacity = 0f; sPosterCap.Hide(); return; }
                    if (sPosterCap.LoadingStatus == ImageView.LoadingStatusType.Ready) { sPosterCap.Show(); sPosterCap.Opacity = 1f; }
                    else if (sPosterCap.LoadingStatus == ImageView.LoadingStatusType.Failed)
                    {
                        var bad = sPosterCap.ResourceUrl;
                        sPosterCap.Opacity = 0f;
                        sPosterCap.Hide();
                        sPosterCap.ResourceUrl = "";
                        var slotItem = _srchSlotItems[slotCap];
                        if (slotItem != null) _svc.InvalidateCachedImage(slotItem, bad, isBackdrop: false);
                    }
                };
                var ttl = new TextLabel("") { Position2D = new Position2D(12, 292), Size2D = new Size2D(scw - 24, 30), PointSize = 18f, TextColor = C_T1, Ellipsis = true };
                var mt = new TextLabel("") { Position2D = new Position2D(12, 322), Size2D = new Size2D(scw - 24, 24), PointSize = 15f, TextColor = C_T2, Ellipsis = true };
                card.Add(poster); card.Add(ttl); card.Add(mt);
                card.Hide();
                _srchResWrap.Add(card);
                _srchResCards.Add((card, poster, ttl, mt));
            }

            _srchModal.Add(new TextLabel("D-Pad: Escribir / Elegir   ·   ▶ Ir a resultados   ·   OK: Abrir   ·   Back: Volver")
            {
                Position2D = new Position2D(84, 992), Size2D = new Size2D(1400, 34), PointSize = 20f, TextColor = C_T3
            });
            _srchModal.Hide();
            _stage.Add(_srchModal);
            _toastBox?.RaiseToTop();
        }

        private void PopulateSearchQuickPicks()
        {
            var picks = _svc.QuickPicks();
            _srchResults = picks;
            RenderSearchResults(picks.Count > 0 ? "Quick Picks  ·  Type to search Velvet, TMDB & Live" : "Type at least 2 letters — Velvet + TMDB + Live Sports");
        }

        private void OpenSearch()
        {
            CloseAllModals();
            EnsureSearchModal();
            _zone = Zone.Search;
            _srchInResults = false;
            _lastSrchKeySel = -1;
            _lastSrchResSel = -1;
            UpdateSearchQueryDisplay();
            if (string.IsNullOrWhiteSpace(_srchQuery)) PopulateSearchQuickPicks();
            else if (_srchResults.Count > 0) RenderSearchResults($"{_srchResults.Count} results for \"{_srchQuery.Trim()}\"");
            else TriggerSearchDebounced();
            UpdateSearchFocus();
            ShowModalAnimated(_srchModal);
        }

        private void UpdateSearchQueryDisplay()
        {
            if (_srchQueryLbl == null) return;
            if (string.IsNullOrEmpty(_srchQuery))
            {
                _srchQueryLbl.Text = "Type movie, series, or game…";
                _srchQueryLbl.TextColor = C_T3;
            }
            else
            {
                _srchQueryLbl.Text = _srchQuery + "▌";
                _srchQueryLbl.TextColor = C_T1;
            }
        }

        private void TriggerSearchDebounced()
        {
            try { _srchCts?.Cancel(); _srchCts?.Dispose(); } catch { }
            var q = _srchQuery.Trim();
            if (q.Length == 0)
            {
                PopulateSearchQuickPicks();
                return;
            }
            // Instant 0.2ms local Rust fuzzy match on very first character!
            var localHits = _svc.LocalFuzzySearch(q);
            if (localHits.Count > 0)
            {
                _srchResults = localHits;
                RenderSearchResults(q.Length < 2
                    ? $"Instant matches for \"{q}\" · Keep typing for Velvet & TMDB"
                    : $"Instant matches for \"{q}\" · Searching Velvet & TMDB…");
            }
            else if (q.Length < 2)
            {
                _srchStatusLbl.Text = $"Type 1 more letter to search \"{q}\" on Velvet & TMDB…";
                return;
            }
            if (q.Length < 2) return;

            var cts = new CancellationTokenSource();
            _srchCts = cts;
            if (localHits.Count == 0) _srchStatusLbl.Text = $"Searching \"{q}\"…";
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(220, cts.Token);
                    if (cts.IsCancellationRequested) return;
                    var hits = await _svc.SearchAllAsync(q, _rowItems[RowLive], cts.Token);
                    if (cts.IsCancellationRequested) return;
                    if (hits.Count > 0) _svc.RecordSearchHistory(q);
                    OnUi(() =>
                    {
                        if (_zone != Zone.Search && _prevZone != Zone.Search) return;
                        _srchResults = hits;
                        RenderSearchResults(hits.Count == 0 ? $"No results for \"{q}\"" : $"{hits.Count} results for \"{q}\"");
                    });
                }
                catch (OperationCanceledException) { }
                catch { }
            });
        }

        private void RenderSearchResults(string status)
        {
            if (_srchStatusLbl != null) _srchStatusLbl.Text = status;
            _srchResSel = 0;
            _lastSrchResSel = -1;

            int count = Math.Min(_srchResCards.Count, _srchResults.Count);
            _srchActiveCount = count;
            for (int i = 0; i < _srchResCards.Count; i++)
            {
                var slot = _srchResCards[i];
                if (i >= count)
                {
                    _srchSlotItems[i] = null;
                    ClearImageSafe(slot.Poster);
                    slot.Card.Hide();
                    continue;
                }
                var item = _srchResults[i];
                _srchSlotItems[i] = item;
                slot.Title.Text = item.Title;
                var metaStr = item.Type == "live" ? "● LIVE SPORTS" : $"{(item.Type == "tv" ? "Series" : "Movie")} · {item.Year}" + (item.Rating > 0 ? $" · ★{item.Rating:0.0}" : "");
                slot.Meta.Text = metaStr;
                slot.Meta.TextColor = item.Type == "live" ? C_LIVE_DOT : C_T2;
                slot.Card.Scale = V_ONE;
                slot.Card.BorderlineWidth = 0f;
                slot.Card.BorderlineColor = C_TRANSPARENT;
                slot.Card.Show();

                int idxCap = i;
                var existing = _svc.GetExistingPosterPath(item, preferLarge: false);
                if (existing != null) AssignPosterSafe(slot.Poster, null, existing);
                else
                {
                    ClearImageSafe(slot.Poster);
                    _ = Task.Run(async () =>
                    {
                        var p = await _svc.EnsurePosterAsync(item, large: false);
                        if (p != null) OnUi(() =>
                        {
                            if (idxCap < _srchActiveCount && idxCap < _srchResults.Count && _srchResults[idxCap] == item)
                                AssignPosterSafe(_srchResCards[idxCap].Poster, null, p);
                        });
                    });
                }
            }
            if (_srchActiveCount == 0 && _srchInResults) _srchInResults = false;
            UpdateSearchFocus();
        }

        private void UpdateSearchFocus()
        {
            if (_srchKeyBtns.Count == 0) return;
            _srchKeySel = Math.Clamp(_srchKeySel, 0, _srchKeyBtns.Count - 1);
            if (_lastSrchKeySel == -1)
            {
                for (int i = 0; i < _srchKeyBtns.Count; i++)
                {
                    bool on = !_srchInResults && i == _srchKeySel;
                    _srchKeyBtns[i].Btn.BackgroundColor = on ? C_WHITE : C_ROW_OFF;
                    _srchKeyBtns[i].Lbl.TextColor = on ? C_BG : C_T1;
                }
            }
            else
            {
                if (_lastSrchKeySel >= 0 && _lastSrchKeySel < _srchKeyBtns.Count)
                {
                    _srchKeyBtns[_lastSrchKeySel].Btn.BackgroundColor = C_ROW_OFF;
                    _srchKeyBtns[_lastSrchKeySel].Lbl.TextColor = C_T1;
                }
                if (!_srchInResults)
                {
                    _srchKeyBtns[_srchKeySel].Btn.BackgroundColor = C_WHITE;
                    _srchKeyBtns[_srchKeySel].Lbl.TextColor = C_BG;
                }
            }
            _lastSrchKeySel = _srchInResults ? -1 : _srchKeySel;

            if (_srchActiveCount > 0)
            {
                _srchResSel = Math.Clamp(_srchResSel, 0, _srchActiveCount - 1);
                if (_lastSrchResSel == -1)
                {
                    for (int i = 0; i < _srchActiveCount; i++)
                    {
                        bool on = _srchInResults && i == _srchResSel;
                        _srchResCards[i].Card.Scale = on ? V_SCALE_106 : V_ONE;
                        _srchResCards[i].Card.BorderlineWidth = on ? 3.5f : 0f;
                        _srchResCards[i].Card.BorderlineColor = on ? C_WHITE : C_TRANSPARENT;
                    }
                }
                else
                {
                    if (_lastSrchResSel >= 0 && _lastSrchResSel < _srchActiveCount)
                    {
                        _srchResCards[_lastSrchResSel].Card.Scale = V_ONE;
                        _srchResCards[_lastSrchResSel].Card.BorderlineWidth = 0f;
                        _srchResCards[_lastSrchResSel].Card.BorderlineColor = C_TRANSPARENT;
                    }
                    if (_srchInResults)
                    {
                        _srchResCards[_srchResSel].Card.Scale = V_SCALE_106;
                        _srchResCards[_srchResSel].Card.BorderlineWidth = 3.5f;
                        _srchResCards[_srchResSel].Card.BorderlineColor = C_WHITE;
                    }
                }
                _lastSrchResSel = _srchInResults ? _srchResSel : -1;
            }
        }

        private void HandleSearchKey(string k, string keyStr, bool isOk, bool isBack)
        {
            // BackSpace on hardware/Vetro phone keyboard deletes last char instead of closing Search
            if (k == "BackSpace" && !_srchInResults && _srchQuery.Length > 0)
            {
                _srchQuery = _srchQuery.Substring(0, _srchQuery.Length - 1);
                UpdateSearchQueryDisplay();
                TriggerSearchDebounced();
                return;
            }
            if (isBack)
            {
                if (_srchInResults) { _srchInResults = false; _lastSrchKeySel = -1; _lastSrchResSel = -1; UpdateSearchFocus(); return; }
                _srchModal?.Hide();
                ReleaseSearchTextures();
                _zone = Zone.Dock;
                UpdateVisualMode();
                return;
            }

            // Hardware / Vetro phone keyboard direct character typing!
            if (!string.IsNullOrEmpty(keyStr) && keyStr.Length == 1 && (char.IsLetterOrDigit(keyStr[0]) || keyStr[0] == ' '))
            {
                if (_srchQuery.Length < 36)
                {
                    _srchQuery += keyStr;
                    UpdateSearchQueryDisplay();
                    TriggerSearchDebounced();
                }
                return;
            }

            if (_srchInResults)
            {
                int col = _srchResSel % 4;
                if (k == "Left")
                {
                    if (col > 0) { _srchResSel--; UpdateSearchFocus(); }
                    else { _srchInResults = false; _lastSrchKeySel = -1; _lastSrchResSel = -1; UpdateSearchFocus(); }
                }
                else if (k == "Right" && _srchResSel + 1 < _srchActiveCount) { _srchResSel++; UpdateSearchFocus(); }
                else if (k == "Up" && _srchResSel >= 4) { _srchResSel -= 4; UpdateSearchFocus(); }
                else if (k == "Down" && _srchResSel + 4 < _srchActiveCount) { _srchResSel += 4; UpdateSearchFocus(); }
                else if (isOk && _srchResSel < _srchResults.Count)
                {
                    var picked = _srchResults[_srchResSel];
                    if (picked.Type == "live") { ShowToast($"Opening {picked.Title} in Velvet…"); _ = _cat.LaunchInVelvetAsync(picked); }
                    else OpenDetails(picked, Zone.Search);
                }
                return;
            }

            // Inside 6x6 + 4 action-key keyboard
            if (_srchKeySel < 36)
            {
                int r = _srchKeySel / 6, c = _srchKeySel % 6;
                if (k == "Left" && c > 0) { _srchKeySel--; UpdateSearchFocus(); }
                else if (k == "Right")
                {
                    if (c < 5) { _srchKeySel++; UpdateSearchFocus(); }
                    else if (_srchActiveCount > 0) { _srchInResults = true; _lastSrchKeySel = -1; _lastSrchResSel = -1; UpdateSearchFocus(); }
                }
                else if (k == "Up" && r > 0) { _srchKeySel -= 6; UpdateSearchFocus(); }
                else if (k == "Down") { _srchKeySel = r < 5 ? _srchKeySel + 6 : (c <= 1 ? 36 : (c == 2 ? 37 : (c <= 4 ? 38 : 39))); UpdateSearchFocus(); }
            }
            else
            {
                int aIdx = _srchKeySel - 36;
                if (k == "Left" && aIdx > 0) { _srchKeySel--; UpdateSearchFocus(); }
                else if (k == "Right")
                {
                    if (aIdx < 3) { _srchKeySel++; UpdateSearchFocus(); }
                    else if (_srchActiveCount > 0) { _srchInResults = true; _lastSrchKeySel = -1; _lastSrchResSel = -1; UpdateSearchFocus(); }
                }
                else if (k == "Up") { _srchKeySel = 30 + (aIdx == 0 ? 0 : (aIdx == 1 ? 2 : (aIdx == 2 ? 3 : 5))); UpdateSearchFocus(); }
            }

            if (isOk && _srchKeySel < _srchKeyBtns.Count)
            {
                var key = _srchKeyBtns[_srchKeySel].Key;
                if (key == "SPACE") { if (_srchQuery.Length > 0 && !_srchQuery.EndsWith(" ") && _srchQuery.Length < 36) _srchQuery += " "; }
                else if (key == "⌫") { if (_srchQuery.Length > 0) _srchQuery = _srchQuery.Substring(0, _srchQuery.Length - 1); }
                else if (key == "CLEAR") { _srchQuery = ""; }
                else if (key == "GO")
                {
                    if (_srchActiveCount > 0) { _srchInResults = true; _lastSrchKeySel = -1; _lastSrchResSel = -1; UpdateSearchFocus(); }
                    else TriggerSearchDebounced();
                    return;
                }
                else if (_srchQuery.Length < 36) { _srchQuery += key; }
                UpdateSearchQueryDisplay();
                TriggerSearchDebounced();
            }
        }

        private void HandleFullKey(string k, bool isOk, bool isBack)
        {
            if (isBack || k == "Down") { _zone = Zone.Dock; UpdateVisualMode(); return; }
            if (k == "Left" || k == "Right")
            {
                int delta = k == "Right" ? 1 : -1;
                var (wp, wm, needsFetch) = _svc.StepGalleryPhoto(delta);
                if (!needsFetch && wp != null)
                {
                    ApplyWallpaper(wp, wm, crossfade: true);
                    return;
                }
                ShowToast("Fetching new gallery art…");
                _ = Task.Run(async () =>
                {
                    var (nwp, nwm) = await _svc.RefreshWallpaperAsync(true);
                    OnUi(() => { if (nwp != null) ApplyWallpaper(nwp, nwm, crossfade: true); });
                });
                return;
            }
            if (isOk)
            {
                ShowToast("Loading fresh gallery wallpaper…");
                _ = Task.Run(async () =>
                {
                    var (nwp, nwm) = await _svc.RefreshWallpaperAsync(true);
                    OnUi(() => { if (nwp != null) ApplyWallpaper(nwp, nwm, crossfade: true); });
                });
                return;
            }
            _zone = Zone.Dock;
            UpdateVisualMode();
        }

        private void ReleaseAppsTextures()
        {
            foreach (var ic in _appIcons)
                if (!string.IsNullOrEmpty(ic.Img.ResourceUrl))
                    ic.Img.ResourceUrl = "";
        }

        private void RestoreAppsTextures()
        {
            foreach (var ic in _appIcons)
                if (string.IsNullOrEmpty(ic.Img.ResourceUrl) && !string.IsNullOrEmpty(ic.Path))
                    ic.Img.ResourceUrl = ic.Path;
        }

        private void OpenApps()
        {
            EnsureAppsModal();
            _zone = Zone.Apps;
            _appSel = 0;

            if (_appsBuiltVersion != _cat.AppsVersion)
            {
                _lastAppSel = -1;
                _lastAppsY = 154f;
                _appsGrid.PositionY = 154f;
                ClearChildren(_appsGrid);
                _appCells.Clear();
                _appIcons.Clear();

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
                        var img = new ImageView(app.IconPath)
                        {
                            Position2D = new Position2D(75, 18),
                            Size2D = new Size2D(100, 92),
                            DesiredWidth = 100,
                            DesiredHeight = 92,
                            SynchronousLoading = false,
                            FittingMode = FittingModeType.ScaleToFill
                        };
                        card.Add(img);
                        _appIcons.Add((img, app.IconPath));
                    }
                    card.Add(new TextLabel(app.Label) { Position2D = new Position2D(10, 122), Size2D = new Size2D(cw - 20, 40), PointSize = 21f, TextColor = C_T1, HorizontalAlignment = HorizontalAlignment.Center, Ellipsis = true });
                    var badge = new View { Position2D = new Position2D(cw - 32, 12), Size2D = new Size2D(20, 20), CornerRadius = 10f, BackgroundColor = C_ACC };
                    if (!_cat.IsOnDock(app.Id)) badge.Hide();
                    card.Add(badge);
                    _appsGrid.Add(card);
                    _appCells.Add((card, badge));
                }
                _appsBuiltVersion = _cat.AppsVersion;
            }
            else
            {
                RestoreAppsTextures();
                RefreshAppBadges();
            }

            UpdateAppsFocus();
            ShowModalAnimated(_appsModal);
        }

        private void UpdateAppsFocus()
        {
            if (_appCells.Count == 0) return;
            _appSel = Math.Clamp(_appSel, 0, _appCells.Count - 1);
            int row = _appSel / 6;
            float targetY = 154f - Math.Max(0, row - 2) * 212f;
            if (Math.Abs(targetY - _lastAppsY) > 0.5f)
            {
                _lastAppsY = targetY;
                _appsYAnim = AnimateProp(_appsGrid, "PositionY", targetY, 140, _appsYAnim);
            }
            if (_lastAppSel == -1)
            {
                for (int i = 0; i < _appCells.Count; i++)
                {
                    var c = _appCells[i].Card;
                    c.Scale = V_ONE;
                    c.BorderlineWidth = 0f;
                    c.BorderlineColor = C_TRANSPARENT;
                    c.Opacity = 0.78f;
                }
            }
            else if (_lastAppSel >= 0 && _lastAppSel < _appCells.Count)
            {
                var prev = _appCells[_lastAppSel].Card;
                prev.Scale = V_ONE;
                prev.BorderlineWidth = 0f;
                prev.BorderlineColor = C_TRANSPARENT;
                prev.Opacity = 0.78f;
            }
            var cur = _appCells[_appSel].Card;
            cur.Scale = V_SCALE_108;
            cur.BorderlineWidth = 3.5f;
            cur.BorderlineColor = C_WHITE;
            cur.Opacity = 1f;
            _lastAppSel = _appSel;
        }

        private void OpenSources()
        {
            EnsureSourcesModal();
            _zone = Zone.Sources;
            _srcSel = 0;
            if (!_srcBuilt)
            {
                ClearChildren(_srcList);
                _srcRows.Clear();
                var inputs = _cfg.ControlCenter.Inputs;
                for (int i = 0; i < inputs.Count; i++)
                {
                    var row = new View { Position2D = new Position2D(0, i * 84), Size2D = new Size2D(680, 70), CornerRadius = 12f, BackgroundColor = C_SRC_OFF };
                    row.Add(new TextLabel(inputs[i].Label) { Position2D = new Position2D(28, 0), Size2D = new Size2D(500, 70), PointSize = 26f, TextColor = C_T1, VerticalAlignment = VerticalAlignment.Center });
                    _srcList.Add(row);
                    _srcRows.Add(row);
                }
                _srcBuilt = true;
            }
            _lastSrcSel = -1;
            UpdateSourcesFocus();
            ShowModalAnimated(_srcModal);
        }

        private void UpdateSourcesFocus()
        {
            if (_srcRows.Count == 0) return;
            _srcSel = Math.Clamp(_srcSel, 0, _srcRows.Count - 1);
            if (_lastSrcSel == -1)
            {
                for (int i = 0; i < _srcRows.Count; i++)
                {
                    bool on = i == _srcSel;
                    _srcRows[i].BackgroundColor = on ? C_SRC_ON : C_SRC_OFF;
                    _srcRows[i].BorderlineWidth = on ? 3f : 0f;
                    _srcRows[i].BorderlineColor = on ? C_WHITE : C_TRANSPARENT;
                }
            }
            else if (_lastSrcSel != _srcSel)
            {
                if (_lastSrcSel >= 0 && _lastSrcSel < _srcRows.Count)
                {
                    _srcRows[_lastSrcSel].BackgroundColor = C_SRC_OFF;
                    _srcRows[_lastSrcSel].BorderlineWidth = 0f;
                    _srcRows[_lastSrcSel].BorderlineColor = C_TRANSPARENT;
                }
                _srcRows[_srcSel].BackgroundColor = C_SRC_ON;
                _srcRows[_srcSel].BorderlineWidth = 3f;
                _srcRows[_srcSel].BorderlineColor = C_WHITE;
            }
            _lastSrcSel = _srcSel;
        }

        private void OpenControlCenter()
        {
            EnsureControlCenterModal();
            _prevZone = _zone == Zone.ControlCenter ? Zone.Dock : _zone;
            _zone = Zone.ControlCenter;
            _ccSel = 0;
            _lastCcSel = -1;
            BuildCcRows();
            _ccModal.Show();
            if (_ccPanel != null)
            {
                _ccPanel.PositionX = 1240f;
                _ccPanel.Opacity = 0f;
                try { _ccSlideAnim?.Stop(); _ccSlideAnim?.Dispose(); } catch { }
                var a = new Animation(170);
                a.AnimateTo(_ccPanel, "PositionX", 1120f, AF_EASE_OUT);
                a.AnimateTo(_ccPanel, "Opacity", 1f, AF_EASE_OUT);
                a.Play();
                _ccSlideAnim = a;
            }
            _ = Task.Run(async () =>
            {
                long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                if (nowMs - _ccCacheStatsAtMs > 15_000)
                {
                    var cs = _svc.GetPosterCacheStats();
                    _ccCacheStats = cs;
                    _ccCacheStatsAtMs = nowMs;
                    OnUi(RefreshCcValues);
                }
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
            if (_ccRows.Count == 0)
            {
                string[] names =
                {
                    "Cinema Scene", "Sleep TV", "Brightness", "Picture Mode", "Sound Mode", "Input Source",
                    "Ad-free YouTube", "Open Apps (Switcher)", "New Wallpaper",
                    "Refresh Home & Velvet", "Default Home Launcher", "Open Samsung Home"
                };
                for (int i = 0; i < names.Length; i++)
                {
                    var row = new View { Position2D = new Position2D(0, i * 67), Size2D = new Size2D(684, 59), CornerRadius = 13f, BackgroundColor = C_ROW_OFF };
                    row.Add(new TextLabel(names[i]) { Position2D = new Position2D(22, 0), Size2D = new Size2D(310, 59), PointSize = 21f, TextColor = C_T1, VerticalAlignment = VerticalAlignment.Center });
                    if (i == 2)
                    {
                        // Real visual GPU brightness bar inside the Brightness row
                        _ccBriTrack = new View { Position2D = new Position2D(330, 26), Size2D = new Size2D(176, 8), CornerRadius = 4f, BackgroundColor = C_BORDER_DIM };
                        _ccBriFill = new View { Position2D = new Position2D(0, 0), Size2D = new Size2D(88, 8), CornerRadius = 4f, BackgroundColor = _themeAcc };
                        _ccBriTrack.Add(_ccBriFill);
                        row.Add(_ccBriTrack);
                    }
                    var val = new TextLabel("…") { Position2D = new Position2D(i == 2 ? 514 : 378, 0), Size2D = new Size2D(i == 2 ? 148 : 284, 59), PointSize = 19f, TextColor = C_ACC, HorizontalAlignment = HorizontalAlignment.End, VerticalAlignment = VerticalAlignment.Center, Ellipsis = true };
                    row.Add(val);
                    _ccList.Add(row);
                    _ccRows.Add((row, val));
                }
            }
            RefreshCcValues();
            UpdateCcFocus();
        }

        private void RefreshCcValues()
        {
            if (_ccRows.Count < 12) return;
            var pics = _cfg.ControlCenter.PictureModes;
            var snds = _cfg.ControlCenter.SoundModes;
            var inps = _cfg.ControlCenter.Inputs;
            var (rssMb, localFreeMb, socTempC, upMins) = NativeRust.SysStats();
            var cStats = _ccCacheStats;
            int freeMb = _ccState.FreeMemMb > 0 ? _ccState.FreeMemMb : localFreeMb;
            if (_ccTelemetryLbl != null)
            {
                var tParts = new List<string>(5) { $"RAM {rssMb:0.0} MB" };
                if (freeMb > 0) tParts.Add($"Free {freeMb} MB");
                if (socTempC > 0) tParts.Add($"SoC {socTempC:0.0}°C");
                if (upMins >= 0) tParts.Add(upMins >= 60 ? $"Up {upMins / 60}h {upMins % 60}m" : $"Up {upMins}m");
                if (cStats.FileCount > 0) tParts.Add($"Cache {cStats.TotalKb / 1024.0:0.1} MB");
                _ccTelemetryLbl.Text = string.Join("  ·  ", tParts);
            }
            var sc = CinemaScenes[_ccSceneIdx % CinemaScenes.Length];
            _ccRows[0].Val.Text = $"◀ {sc.Name} ▶";
            _ccRows[1].Val.Text = "OK: Now · ▶ 30m";
            int bri = _ccState.Brightness >= 0 ? Math.Clamp(_ccState.Brightness, 0, 50) : 25;
            if (_ccBriFill != null) _ccBriFill.Size2D = new Size2D(Math.Clamp((int)Math.Round(176.0 * bri / 50.0), 6, 176), 8);
            _ccRows[2].Val.Text = _ccState.Brightness >= 0 ? $"{bri} / 50" : "◀ / ▶";
            _ccRows[3].Val.Text = pics.Count > 0 ? $"◀ {pics[_ccPicIdx % pics.Count].Name} ▶" : "—";
            _ccRows[4].Val.Text = snds.Count > 0 ? $"◀ {snds[_ccSndIdx % snds.Count].Name} ▶" : "—";
            _ccRows[5].Val.Text = inps.Count > 0 ? $"◀ {inps[_ccInpIdx % inps.Count].Label} ▶" : "—";
            _ccRows[6].Val.Text = string.IsNullOrEmpty(_ccState.YouTubeLabel) ? "Checking…" : _ccState.YouTubeLabel;
            _ccRows[6].Val.TextColor = _ccState.YouTubeAdFree ? C_ETH_UP : C_ACC;
            _ccRows[7].Val.Text = freeMb > 0 ? $"Free {freeMb} MB" : "See open";
            _ccRows[8].Val.Text = "Fetch now";
            _ccRows[9].Val.Text = "Velvet + TMDB";
            bool isRustHome = _ccState.HomeAppId == VetroClient.NativeAppId;
            _ccRows[10].Val.Text = string.IsNullOrEmpty(_ccState.HomeAppId) ? "Set Settle Rust" : (isRustHome ? "Settle Rust ✓" : "Settle Web (OK→Rust)");
            _ccRows[11].Val.Text = "System UI";
        }

        private void UpdateCcFocus()
        {
            if (_ccRows.Count == 0) return;
            _ccSel = Math.Clamp(_ccSel, 0, _ccRows.Count - 1);
            if (_lastCcSel == -1)
            {
                for (int i = 0; i < _ccRows.Count; i++)
                {
                    bool on = i == _ccSel;
                    _ccRows[i].Row.BackgroundColor = on ? C_ROW_ON : C_ROW_OFF;
                    _ccRows[i].Row.BorderlineWidth = on ? 3f : 0f;
                    _ccRows[i].Row.BorderlineColor = on ? C_WHITE : C_TRANSPARENT;
                }
            }
            else if (_lastCcSel != _ccSel)
            {
                if (_lastCcSel >= 0 && _lastCcSel < _ccRows.Count)
                {
                    _ccRows[_lastCcSel].Row.BackgroundColor = C_ROW_OFF;
                    _ccRows[_lastCcSel].Row.BorderlineWidth = 0f;
                    _ccRows[_lastCcSel].Row.BorderlineColor = C_TRANSPARENT;
                }
                _ccRows[_ccSel].Row.BackgroundColor = C_ROW_ON;
                _ccRows[_ccSel].Row.BorderlineWidth = 3f;
                _ccRows[_ccSel].Row.BorderlineColor = C_WHITE;
            }
            _lastCcSel = _ccSel;
        }

        private void OpenSwitcher()
        {
            CloseAllModals();
            EnsureSwitcherModal();
            _zone = Zone.Switcher;
            _swSel = 0;
            _lastSwSel = -1;
            _lastSwX = 96f;
            try { _swXAnim?.Stop(); _swXAnim?.Dispose(); _swXAnim = null; } catch { }
            _swRow.PositionX = 96f;
            _swMem.Text = "Reading open apps…";
            ClearChildren(_swRow);
            _swCells.Clear();
            _swItems.Clear();
            ShowModalAnimated(_swModal);

            _ = Task.Run(async () =>
            {
                var (rssMb, freeMb) = NativeRust.MemStats();
                var ids = await _vetro.GetRunningAppIdsAsync();
                OnUi(() =>
                {
                    if (_zone != Zone.Switcher || _swModal == null) return;
                    _swMem.Text = freeMb > 0
                        ? $"Free memory: {freeMb} MB  ·  Settle RAM: {rssMb:0.0} MB"
                        : $"Settle RAM: {rssMb:0.0} MB";
                    _swItems = ids.Select(id => _cat.FindById(id) ?? new AppEntry { Id = id, Label = id }).ToList();
                    for (int i = 0; i < _swItems.Count; i++)
                    {
                        var app = _swItems[i];
                        var card = new View { Position2D = new Position2D(i * 340, 20), Size2D = new Size2D(304, 240), CornerRadius = 28f, BackgroundColor = app.Bg, PivotPoint = PivotPoint.Center, PositionUsesPivotPoint = false };
                        if (!string.IsNullOrEmpty(app.IconPath) && File.Exists(app.IconPath))
                        {
                            card.Add(new ImageView(app.IconPath)
                            {
                                Position2D = new Position2D(92, 30),
                                Size2D = new Size2D(120, 110),
                                DesiredWidth = 120,
                                DesiredHeight = 110,
                                SynchronousLoading = false,
                                FittingMode = FittingModeType.ScaleToFill
                            });
                        }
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
            float targetX = 96f - Math.Max(0, _swSel - 2) * 340f;
            if (Math.Abs(targetX - _lastSwX) > 0.5f)
            {
                _lastSwX = targetX;
                _swXAnim = AnimateProp(_swRow, "PositionX", targetX, 145, _swXAnim);
            }
            if (_lastSwSel == -1)
            {
                for (int i = 0; i < _swCells.Count; i++)
                {
                    bool on = i == _swSel;
                    _swCells[i].Scale = on ? V_SCALE_108 : V_ONE;
                    _swCells[i].BorderlineWidth = on ? 4f : 0f;
                    _swCells[i].BorderlineColor = on ? C_WHITE : C_TRANSPARENT;
                }
            }
            else if (_lastSwSel != _swSel)
            {
                if (_lastSwSel >= 0 && _lastSwSel < _swCells.Count)
                {
                    _swCells[_lastSwSel].Scale = V_ONE;
                    _swCells[_lastSwSel].BorderlineWidth = 0f;
                    _swCells[_lastSwSel].BorderlineColor = C_TRANSPARENT;
                }
                _swCells[_swSel].Scale = V_SCALE_108;
                _swCells[_swSel].BorderlineWidth = 4f;
                _swCells[_swSel].BorderlineColor = C_WHITE;
            }
            _lastSwSel = _swSel;
        }

        /* ======================== DOCK MOVE & APP OPTIONS SHEET ======================== */

        private int DockAppCount() => _dockEntries.Count(e => e.Kind == "app");

        private void StartMoveMode()
        {
            if (_di < 0 || _di >= DockAppCount()) return;
            _moveBackup = new List<string>(_cat.DockIds);
            _moveStartIdx = _di;
            _sheetModal?.Hide();
            _zone = Zone.Move;
            UpdateDockFocus();
            ShowToast("◀ / ▶ Mover   ·   OK Guardar   ·   Back Cancelar");
        }

        private void HandleMoveKey(string k, bool isOk, bool isBack)
        {
            int n = DockAppCount();
            if (k == "Left" && _di > 0)
            {
                if (_cat.MoveDockItem(_di, _di - 1))
                {
                    SwapDockNodes(_di, _di - 1);
                    _di--;
                    UpdateDockFocus();
                }
            }
            else if (k == "Right" && _di + 1 < n)
            {
                if (_cat.MoveDockItem(_di, _di + 1))
                {
                    SwapDockNodes(_di, _di + 1);
                    _di++;
                    UpdateDockFocus();
                }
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
                RebuildDock(force: true);
                UpdateDockFocus();
                ShowToast("Cambio cancelado");
            }
        }

        private void OpenAppSheet(AppEntry app, Zone returnTo)
        {
            if (app == null || app.Kind != "app") return;
            EnsureAppSheetModal();
            _sheetApp = app;
            _sheetReturn = returnTo;
            _sheetMode = "menu";
            _sheetSel = 0;
            _zone = Zone.Sheet;
            PaintAppSheet();
            ShowModalAnimated(_sheetModal);
        }

        private void CloseAppSheet()
        {
            _sheetModal?.Hide();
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
            ClearChildren(_sheetList);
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
                var row = new View { Position2D = new Position2D(0, i * 74), Size2D = new Size2D(696, 64), CornerRadius = 14f, BackgroundColor = C_ROW_OFF };
                row.Add(new TextLabel(opt.Label) { Position2D = new Position2D(24, 0), Size2D = new Size2D(460, 64), PointSize = 23f, TextColor = C_T1, VerticalAlignment = VerticalAlignment.Center, Ellipsis = true });
                if (!string.IsNullOrEmpty(opt.Right))
                    row.Add(new TextLabel(opt.Right) { Position2D = new Position2D(490, 0), Size2D = new Size2D(182, 64), PointSize = 19f, TextColor = C_ACC, HorizontalAlignment = HorizontalAlignment.End, VerticalAlignment = VerticalAlignment.Center });
                _sheetList.Add(row);
                _sheetRows.Add(row);
            }
            _sheetSel = Math.Clamp(_sheetSel, 0, Math.Max(0, _sheetRows.Count - 1));
            _lastSheetSel = -1;
            UpdateSheetFocus();
        }

        private void UpdateSheetFocus()
        {
            if (_sheetRows.Count == 0) return;
            _sheetSel = Math.Clamp(_sheetSel, 0, _sheetRows.Count - 1);
            if (_lastSheetSel == -1)
            {
                for (int i = 0; i < _sheetRows.Count; i++)
                {
                    bool on = i == _sheetSel;
                    _sheetRows[i].BackgroundColor = on ? C_ROW_ON : C_ROW_OFF;
                    _sheetRows[i].BorderlineWidth = on ? 3f : 0f;
                    _sheetRows[i].BorderlineColor = on ? C_WHITE : C_TRANSPARENT;
                }
            }
            else if (_lastSheetSel != _sheetSel)
            {
                if (_lastSheetSel >= 0 && _lastSheetSel < _sheetRows.Count)
                {
                    _sheetRows[_lastSheetSel].BackgroundColor = C_ROW_OFF;
                    _sheetRows[_lastSheetSel].BorderlineWidth = 0f;
                    _sheetRows[_lastSheetSel].BorderlineColor = C_TRANSPARENT;
                }
                _sheetRows[_sheetSel].BackgroundColor = C_ROW_ON;
                _sheetRows[_sheetSel].BorderlineWidth = 3f;
                _sheetRows[_sheetSel].BorderlineColor = C_WHITE;
            }
            _lastSheetSel = _sheetSel;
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
                    {
                        var openId = _sheetApp.Id;
                        CloseAppSheet();
                        LaunchAppEntry(openId);
                    }
                    break;
                case "move":
                    StartMoveMode();
                    break;
                case "add_pick":
                    _sheetModal?.Hide();
                    OpenApps();
                    ShowToast("Mantén OK en cualquier app para añadirla al Dock");
                    break;
                case "add":
                    if (_cat.AddToDock(_sheetApp.Id))
                    {
                        RebuildDock(force: false);
                        CloseAppSheet();
                        ShowToast($"{_sheetApp.Label} añadida al Dock");
                    }
                    else ShowToast($"El Dock ya tiene {AppCatalog.MaxDockApps} apps");
                    break;
                case "remove":
                    if (_cat.RemoveFromDock(_sheetApp.Id))
                    {
                        RebuildDock(force: false);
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
                        RebuildDock(force: false);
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
                    RebuildDock(force: false);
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
            bool stillInstalled = _cat.FindById(app.Id) != null;
            OnUi(() =>
            {
                if (!stillInstalled)
                {
                    if (_cat.IsOnDock(app.Id)) _cat.RemoveFromDock(app.Id);
                    RebuildDock(force: false);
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
                            _okHoldZone = _zone;
                            _okHoldTimer.Stop();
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
            ResetIdleTimer();

            // Global shortcuts: Red / double PlayPause -> Control Center; Green -> Switcher; Search -> Cinema Search
            if (k == "XF86Search")
            {
                if (_zone == Zone.Search) { _srchModal?.Hide(); ReleaseSearchTextures(); _zone = Zone.Dock; UpdateVisualMode(); }
                else OpenSearch();
                return;
            }
            if (k == "XF86Red" || k == "Menu")
            {
                if (_zone == Zone.ControlCenter) { _ccModal?.Hide(); _zone = _prevZone; UpdateVisualMode(); }
                else OpenControlCenter();
                return;
            }
            if (k == "XF86PlayPause" || k == "XF86AudioPlay" || k == "XF86AudioPause")
            {
                long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                if (now - _lastPlayPauseMs < 480)
                {
                    _lastPlayPauseMs = 0;
                    if (_zone == Zone.ControlCenter) { _ccModal?.Hide(); _zone = _prevZone; UpdateVisualMode(); }
                    else OpenControlCenter();
                }
                else
                {
                    _lastPlayPauseMs = now;
                    if (_zone == Zone.Rail && (_rowIdx == RowContinue || _rowIdx == RowLive) && _rowItems[_rowIdx].Count > 0)
                    {
                        var picked = _rowItems[_rowIdx][_railSel[_rowIdx]];
                        ShowToast($"Opening {picked.Title} in Velvet…");
                        _ = _cat.LaunchInVelvetAsync(picked);
                    }
                }
                return;
            }
            if (k == "XF86Green")
            {
                if (_zone == Zone.Switcher) { _swModal?.Hide(); _zone = Zone.Dock; UpdateVisualMode(); }
                else OpenSwitcher();
                return;
            }

            bool isBack = k == "XF86Back" || k == "Escape" || k == "BackSpace";

            switch (_zone)
            {
                case Zone.Dock: HandleDockKey(k, isOk, isBack); break;
                case Zone.Move: HandleMoveKey(k, isOk, isBack); break;
                case Zone.Sheet: HandleSheetKey(k, isOk, isBack); break;
                case Zone.Full: HandleFullKey(k, isOk, isBack); break;
                case Zone.Surprise: HandleSurpriseKey(k, isOk, isBack); break;
                case Zone.Rail: HandleRailKey(k, isOk, isBack); break;
                case Zone.Details: HandleDetailsKey(k, isOk, isBack); break;
                case Zone.Search: HandleSearchKey(k, e.Key.KeyString, isOk, isBack); break;
                case Zone.Apps: HandleAppsKey(k, isOk, isBack); break;
                case Zone.Sources: HandleSourcesKey(k, isOk, isBack); break;
                case Zone.ControlCenter: HandleCcKey(k, isOk, isBack); break;
                case Zone.Switcher: HandleSwitcherKey(k, isOk, isBack); break;
            }
        }

        private void LaunchAppEntry(string appId)
        {
            if (string.IsNullOrEmpty(appId)) return;
            if (VetroClient.IsYouTubeApp(appId))
            {
                ShowToast("Opening Ad-free YouTube…");
                _ = Task.Run(async () =>
                {
                    var (ok, note) = await _vetro.LaunchAdFreeYouTubeAsync();
                    if (ok)
                    {
                        if (!string.IsNullOrEmpty(note)) OnUi(() => ShowToast(note));
                        return;
                    }
                    OnUi(() =>
                    {
                        if (!_cat.Launch(appId)) _ = _vetro.LaunchAppAsync(appId);
                    });
                });
                return;
            }
            if (!_cat.Launch(appId)) _ = _vetro.LaunchAppAsync(appId);
        }

        private void HandleDockKey(string k, bool isOk, bool isBack)
        {
            if (k == "Left" && _di > 0) { _di--; UpdateDockFocus(); }
            else if (k == "Right" && _di + 1 < _dockEntries.Count) { _di++; UpdateDockFocus(); }
            else if (k == "Up") { _zone = _di == _dockEntries.Count - 1 ? Zone.Surprise : Zone.Full; UpdateVisualMode(); }
            else if (k == "Down")
            {
                EnsureRailsReady();
                int first = FirstNonEmptyRow();
                if (first >= 0) { _rowIdx = first; _zone = Zone.Rail; UpdateVisualMode(); }
            }
            else if (k == "XF86Yellow" || k == "XF86Guide")
            {
                EnsureRailsReady();
                int target = _rowItems[RowLive].Count > 0 ? RowLive : FirstNonEmptyRow();
                if (target >= 0) { _rowIdx = target; _zone = Zone.Rail; UpdateVisualMode(); }
            }
            else if ((k == "XF86Blue" || k == "XF86Info") && _di < _dockEntries.Count && _dockEntries[_di].Kind == "app")
            {
                OpenAppSheet(_dockEntries[_di], Zone.Dock);
            }
            else if (isOk && _di < _dockEntries.Count)
            {
                var entry = _dockEntries[_di];
                if (entry.Kind == "search") OpenSearch();
                else if (entry.Kind == "apps") OpenApps();
                else if (entry.Kind == "sources") OpenSources();
                else LaunchAppEntry(entry.Id);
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

        private int NextNonEmptyRow(int from) { for (int r = from + 1; r < RowCount; r++) if (_rowItems[r].Count > 0) return r; return -1; }

        private void HandleRailKey(string k, bool isOk, bool isBack)
        {
            var list = _rowItems[_rowIdx];
            if (k == "Left" && _railSel[_rowIdx] > 0) { _railSel[_rowIdx]--; UpdateRailFocus(); }
            else if (k == "Right" && _railSel[_rowIdx] + 1 < list.Count) { _railSel[_rowIdx]++; UpdateRailFocus(); }
            else if ((k == "XF86Rewind" || k == "Prior") && list.Count > 0) { _railSel[_rowIdx] = Math.Max(0, _railSel[_rowIdx] - 5); UpdateRailFocus(); }
            else if ((k == "XF86FastForward" || k == "Next") && list.Count > 0) { _railSel[_rowIdx] = Math.Min(list.Count - 1, _railSel[_rowIdx] + 5); UpdateRailFocus(); }
            else if (k == "Up")
            {
                int prev = -1;
                for (int r = _rowIdx - 1; r >= 0; r--) if (_rowItems[r].Count > 0) { prev = r; break; }
                if (prev >= 0) { _rowIdx = prev; UpdateRailRow(); }
                else { _zone = Zone.Dock; UpdateVisualMode(); }
            }
            else if (k == "Down")
            {
                for (int r = _rowIdx + 1; r < RowCount; r++) if (_rowItems[r].Count > 0) { _rowIdx = r; UpdateRailRow(); break; }
            }
            else if (isBack) { _zone = Zone.Dock; UpdateVisualMode(); }
            else if ((k == "XF86Blue" || k == "XF86Info" || k == "XF86Yellow") && list.Count > 0)
            {
                OpenDetails(list[_railSel[_rowIdx]], Zone.Rail);
            }
            else if (isOk && list.Count > 0)
            {
                var picked = list[_railSel[_rowIdx]];
                if (_rowIdx == RowContinue || picked.Type == "live")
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
            if (isBack)
            {
                ClearImageSafe(_dtPoster);
                _dtItem = null;
                _dtModal?.Hide();
                _zone = _prevZone;
                if (_zone == Zone.Search)
                {
                    _heroScrim?.Hide();
                    ClearBackdropImmediate();
                    ApplyAdaptiveAccent(_wallAcc);
                    ShowModalAnimated(_srchModal);
                    UpdateSearchFocus();
                }
                else UpdateVisualMode();
                return;
            }
            if (k == "Left" && _dtSel > 0) { _dtSel--; UpdateDetailsButtons(); }
            else if (k == "Right" && _dtSel < 2) { _dtSel++; UpdateDetailsButtons(); }
            else if (isOk && _dtItem != null)
            {
                if (_dtSel == 0) { ShowToast($"Opening {_dtItem.Title} in Velvet…"); _ = _cat.LaunchInVelvetAsync(_dtItem); }
                else if (_dtSel == 1) { ShowToast("Opening in Nuvio…"); _cat.LaunchInNuvio(_dtItem); }
                else
                {
                    EnsureRailsReady();
                    var wlDelta = _svc.ToggleWatchlistDelta(_dtItem);
                    if (wlDelta != null)
                    {
                        int idx = _watchlist.FindIndex(w => w.Tmdb == _dtItem.Tmdb && w.Type == _dtItem.Type);
                        if (wlDelta.Added)
                        {
                            if (idx >= 0) _watchlist.RemoveAt(idx);
                            _watchlist.Insert(0, wlDelta.Item ?? _dtItem);
                            ShowToast("Added to Watchlist");
                        }
                        else
                        {
                            if (idx >= 0) _watchlist.RemoveAt(idx);
                            ShowToast("Removed from Watchlist");
                        }
                    }
                    else
                    {
                        int idx = _watchlist.FindIndex(w => w.Tmdb == _dtItem.Tmdb && w.Type == _dtItem.Type);
                        if (idx >= 0) { _watchlist.RemoveAt(idx); ShowToast("Removed from Watchlist"); }
                        else { _watchlist.Insert(0, _dtItem); ShowToast("Added to Watchlist"); }
                        _svc.SaveWatchlist(_watchlist);
                    }
                    SyncWatchlistSet();
                    _rowItems[RowWatchlist] = new List<MediaItem>(_watchlist);
                    _rowBuilt[RowWatchlist] = false;
                    if (_zone == Zone.Rail || _prevZone == Zone.Rail) EnsureRailRowBuilt(RowWatchlist);
                    RepositionRailRows();
                    UpdateDetailsButtons();
                }
            }
        }

        private void HandleAppsKey(string k, bool isOk, bool isBack)
        {
            if (isBack) { _appsModal?.Hide(); ReleaseAppsTextures(); _zone = Zone.Dock; UpdateVisualMode(); return; }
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
                LaunchAppEntry(_cat.AllApps[_appSel].Id);
            }
        }

        private void HandleSourcesKey(string k, bool isOk, bool isBack)
        {
            if (isBack) { _srcModal?.Hide(); _zone = Zone.Dock; UpdateVisualMode(); return; }
            if (k == "Up" && _srcSel > 0) { _srcSel--; UpdateSourcesFocus(); }
            else if (k == "Down" && _srcSel + 1 < _srcRows.Count) { _srcSel++; UpdateSourcesFocus(); }
            else if (isOk && _srcSel < _cfg.ControlCenter.Inputs.Count)
            {
                var inp = _cfg.ControlCenter.Inputs[_srcSel];
                ShowToast($"Switching to {inp.Label}…");
                _ = _vetro.SwitchInputAsync(inp.Type, inp.Label);
            }
        }

        private static void DebounceCc(ref CancellationTokenSource slot, Func<Task> action)
        {
            try { slot?.Cancel(); slot?.Dispose(); } catch { }
            var cts = new CancellationTokenSource();
            slot = cts;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(120, cts.Token);
                    if (!cts.IsCancellationRequested) await action();
                }
                catch (OperationCanceledException) { }
                catch { }
            });
        }

        private void HandleCcKey(string k, bool isOk, bool isBack)
        {
            if (isBack) { _ccModal?.Hide(); _zone = _prevZone; UpdateVisualMode(); return; }
            if (k == "Up" && _ccSel > 0) { _ccSel--; UpdateCcFocus(); return; }
            if (k == "Down" && _ccSel + 1 < _ccRows.Count) { _ccSel++; UpdateCcFocus(); return; }

            int dir = k == "Right" ? 1 : (k == "Left" ? -1 : 0);
            if (_ccSel == 0 && (isOk || dir != 0))
            {
                int n = CinemaScenes.Length;
                if (dir != 0) { _ccSceneIdx = (_ccSceneIdx + (dir < 0 ? n - 1 : 1)) % n; RefreshCcValues(); }
                if (isOk)
                {
                    var sc = CinemaScenes[_ccSceneIdx % n];
                    _ccState.Brightness = sc.Backlight;
                    int pi = _cfg.ControlCenter.PictureModes.FindIndex(m => m.Code == sc.PicMode);
                    if (pi >= 0) _ccPicIdx = pi;
                    int si = _cfg.ControlCenter.SoundModes.FindIndex(m => m.Code == sc.SndMode);
                    if (si >= 0) _ccSndIdx = si;
                    RefreshCcValues();
                    ShowToast($"Scene: {sc.Name} (BL {sc.Backlight})");
                    _ = _vetro.ApplyCinemaSceneAsync(sc.Backlight, sc.PicMode, sc.SndMode);
                }
            }
            else if (_ccSel == 1 && (isOk || dir != 0))
            {
                if (dir > 0) { ShowToast("Sleep timer: 30 minutes"); _ = _vetro.SleepInMinutesAsync(30); }
                else { _ = _vetro.SleepNowAsync(); }
            }
            else if (_ccSel == 2 && dir != 0)
            {
                int next = Math.Clamp((_ccState.Brightness >= 0 ? _ccState.Brightness : 24) + dir * 2, 0, 50);
                _ccState.Brightness = next;
                RefreshCcValues();
                DebounceCc(ref _ccBriCts, () => _vetro.SetBrightnessAsync(next));
            }
            else if (_ccSel == 3 && (isOk || dir != 0) && _cfg.ControlCenter.PictureModes.Count > 0)
            {
                int n = _cfg.ControlCenter.PictureModes.Count;
                _ccPicIdx = (_ccPicIdx + (dir < 0 ? n - 1 : 1)) % n;
                var m = _cfg.ControlCenter.PictureModes[_ccPicIdx];
                RefreshCcValues();
                DebounceCc(ref _ccPicCts, () => _vetro.SetPictureModeAsync(m.Code));
            }
            else if (_ccSel == 4 && (isOk || dir != 0) && _cfg.ControlCenter.SoundModes.Count > 0)
            {
                int n = _cfg.ControlCenter.SoundModes.Count;
                _ccSndIdx = (_ccSndIdx + (dir < 0 ? n - 1 : 1)) % n;
                var m = _cfg.ControlCenter.SoundModes[_ccSndIdx];
                RefreshCcValues();
                DebounceCc(ref _ccSndCts, () => _vetro.SetSoundModeAsync(m.Code));
            }
            else if (_ccSel == 5 && (isOk || dir != 0) && _cfg.ControlCenter.Inputs.Count > 0)
            {
                int n = _cfg.ControlCenter.Inputs.Count;
                if (dir != 0) { _ccInpIdx = (_ccInpIdx + (dir < 0 ? n - 1 : 1)) % n; RefreshCcValues(); }
                if (isOk) { var inp = _cfg.ControlCenter.Inputs[_ccInpIdx]; ShowToast($"Switching to {inp.Label}…"); _ = _vetro.SwitchInputAsync(inp.Type, inp.Label); }
            }
            else if (_ccSel == 6 && isOk)
            {
                _ccModal?.Hide(); _zone = _prevZone; UpdateVisualMode();
                LaunchAppEntry("9Ur5IzDKqV.TizenYouTube");
            }
            else if (_ccSel == 7 && isOk) { OpenSwitcher(); }
            else if (_ccSel == 8 && isOk)
            {
                ShowToast("Fetching new wallpaper…");
                _ = Task.Run(async () =>
                {
                    var (wp, wm) = await _svc.RefreshWallpaperAsync(true);
                    OnUi(() => { ApplyWallpaper(wp, wm, crossfade: true); ShowToast(wp != null ? "Wallpaper updated!" : "Couldn't fetch wallpaper"); });
                });
            }
            else if (_ccSel == 9 && isOk)
            {
                ShowToast("Refreshing Velvet & TMDB…");
                _ = Task.Run(async () =>
                {
                    var cwTask = _svc.RefreshContinueWatchingAsync();
                    var sTask = _svc.RefreshTrendingAsync("tv", true);
                    var mTask = _svc.RefreshTrendingAsync("movie", true);
                    var lvTask = _svc.RefreshLiveEventsAsync();
                    await Task.WhenAll(cwTask, sTask, mTask, lvTask);
                    var cw = cwTask.Result;
                    var s = sTask.Result;
                    var m = mTask.Result;
                    var lv = lvTask.Result;
                    // Shows & movies are already enriched by Rust fetch_tmdb_trending; only refresh watchlist once
                    if (_watchlist.Count > 0) _svc.ApplyVelvetEnrichment(_watchlist);
                    OnUi(() =>
                    {
                        if (cw.Ok) { _rowItems[RowContinue] = cw.Items; _rowBuilt[RowContinue] = false; }
                        _rowItems[RowShows] = s; _rowBuilt[RowShows] = false;
                        _rowItems[RowMovies] = m; _rowBuilt[RowMovies] = false;
                        _rowItems[RowLive] = lv; _rowBuilt[RowLive] = false;
                        int first = FirstNonEmptyRow();
                        if (first >= 0) EnsureRailRowBuilt(first);
                        if (_zone == Zone.Rail || _prevZone == Zone.Rail)
                        {
                            for (int r = 0; r < RowCount; r++) EnsureRailRowBuilt(r);
                        }
                        RepositionRailRows();
                        UpdateLivePill();
                        ShowToast("Velvet, TMDB & Live Events refreshed!");
                    });
                });
            }
            else if (_ccSel == 10 && isOk)
            {
                var target = _ccState.HomeAppId == VetroClient.NativeAppId ? VetroClient.WebAppId : VetroClient.NativeAppId;
                ShowToast("Updating Vetro Home rule…");
                _ = Task.Run(async () =>
                {
                    var (ok, msg) = await _vetro.SetDefaultHomeAsync(target);
                    OnUi(() => { if (ok) _ccState.HomeAppId = target; RefreshCcValues(); ShowToast(msg); });
                });
            }
            else if (_ccSel == 11 && isOk && _cfg.SamsungHome.Count > 0)
            {
                _ccModal?.Hide(); _zone = Zone.Dock; UpdateVisualMode();
                _ = _vetro.LaunchAppAsync(_cfg.SamsungHome[0]);
            }
        }

        private void HandleSwitcherKey(string k, bool isOk, bool isBack)
        {
            if (isBack) { _swModal?.Hide(); _zone = Zone.Dock; UpdateVisualMode(); return; }
            if (_swItems.Count == 0) return;
            if (k == "Left" && _swSel > 0) { _swSel--; UpdateSwitcherFocus(); }
            else if (k == "Right" && _swSel + 1 < _swItems.Count) { _swSel++; UpdateSwitcherFocus(); }
            else if (isOk) { LaunchAppEntry(_swItems[_swSel].Id); }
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
