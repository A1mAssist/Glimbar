using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Windowing;
using Glimbar.Core.Agents;
using Glimbar.Core.Integrations;
using Glimbar.Core.Wallpaper;
using Glimbar.Platform;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Rendering;
using Glimbar.Platform.Windows;
using Glimbar.Core.Security;
using SkiaSharp;
using Vortice.DXGI;
using Windows.Devices.Radios;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Protocol;
using Glimbar.Platform.Graphics;
using Glimbar.Shell.Taskbar;
using Glimbar.Services.Integrations;
using Glimbar.Core.UiSupport;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.App.Features.Proxy;
using Glimbar.App.Features.Onboarding;
using Glimbar.App.Features.PhoneShare;
using Glimbar.App.Features.Reminders;
using Glimbar.App.Features.Updates;
using Glimbar.App.Features.AltTab;
using Glimbar.App.Features.Agents;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Demo;
using Glimbar.App.Runtime;
using Glimbar.Platform.Interop;
using Glimbar.Widgets;
using AppDirectories = Glimbar.Core.UiSupport.WellKnownPlaces.WellKnownPlacesValue;

namespace Glimbar.App;

internal sealed partial class IslandController : IDisposable
{ private WindowServiceComposition WindowServices { get; } = new();

	private readonly AltTabRingCoordinator _altTabRing;

	private readonly CaptureLibraryWatcher _captureLibraryWatcher = new CaptureLibraryWatcher();

	private int _captureWheelRemainder;

	private readonly CardRecorderService _cardRecorder = new CardRecorderService();

	private bool _cardRecorderActive;

	private double _recorderActiveUntil;

	private int _captureExclusionActive;

	private double _captureExclusionReleaseAt;

	private bool _offeredInstantReplay;

	private bool _simulatedAdapterChange;

	private double _nextAdapterCheckAt;

	private bool _adapterRecheckRequested;

	private IDXGIFactory1? _dxgiFactory;

	private bool _adapterWatcherUnavailable;

	private int _index;

	private double _lastAdapterWarningAt = double.NegativeInfinity;

	private bool _chromaActive;

	private bool _chromaOnIslandOrBar;

	private bool _chromaOnDesktopWidgets;

	private double _nextChromaFrameAt;

	private double _nextChromaPauseCheckAt;

	private bool _chromaPaused;

	internal static readonly bool IsLowEndHardware = Environment.GetEnvironmentVariable("GLIMBAR_LOW_END") == "1" || global::Glimbar.Core.Media.Lyrics.HardwareCapabilityGate.IsAllowed(Environment.ProcessorCount, System.GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);

	private double _nextPeriodicFrameAt;

	private volatile bool _settingsCleanupPending;

	private bool _loggedCleanupDeferral;

	private readonly IslandMetrics _islandMetrics = IslandMetrics.Default;

	private readonly List<IslandWindow> _islandWindows = new List<IslandWindow>();

	private readonly bool _profileStart = StartupProfiler.RecordCheckpointAndContinue("fields begin");

	private readonly MediaSession _mediaSession = new MediaSession();

	private readonly TrayIconReader _trayIconReader = new TrayIconReader();

	private readonly TaskbarGuard _taskbarGuard = new TaskbarGuard();

	private PackageChangeMonitor? _packageChangeMonitor;

	private readonly bool _profileShellServices = StartupProfiler.RecordCheckpointAndContinue("media, tray, audio, OSD, taskbar, power");

	private readonly DisplayBrightnessController _displayBrightnessController = new DisplayBrightnessController();

	private readonly bool _profileDeviceServices = StartupProfiler.RecordCheckpointAndContinue("brightness, bluetooth, dongles, radios");

	private readonly bool _profileNotificationServices = StartupProfiler.RecordCheckpointAndContinue("notifications");

	private readonly ShelfService _shelfService = new ShelfService();

	private readonly ClipboardHistoryStore _clipboardHistoryStore = new ClipboardHistoryStore();

	private readonly GlobalHotkeyService _globalHotkeyService = new GlobalHotkeyService();

	private readonly CalendarSubscriptionService _calendarSubscriptionService = new CalendarSubscriptionService();

	private readonly WeatherService _weatherService = new WeatherService();

	private readonly ConnectivityMonitor _connectivityMonitor = new ConnectivityMonitor();

	private readonly WebsiteWidgetService _websiteWidgetService = new WebsiteWidgetService();

	private readonly CurrencyRateService _currencyRateService = new CurrencyRateService();

	private readonly ProxyCoordinator _proxyCoordinator;
	private readonly RemindersCoordinator _reminders;
	private readonly OnboardingCoordinator _onboarding;
	private readonly PhoneShareCoordinator _phoneShare;
	private readonly UpdateCoordinator _updates;
	private readonly DemoCoordinator _demo;
	private readonly AgentsCoordinator _agents;
	private readonly DeviceConnectivityCoordinator _connectivity;
	private readonly PowerCoordinator _power;
	private readonly AudioCoordinator _audio;
	private readonly QuickSettingsCoordinator _quickSettings;
	private readonly ControlListCoordinator _controlList;

	private readonly bool _profileWidgetServices = StartupProfiler.RecordCheckpointAndContinue("shelf, clipboard, hotkeys, calendar, weather, ping, sites, rates");

	private readonly ScreenTimeTracker _screenTimeTracker = new ScreenTimeTracker(Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "screen-time.json"));

	private readonly LyricsService _lyricsService = new LyricsService();

	private readonly SystemStatsReader _systemStatsReader = new SystemStatsReader();

	private readonly FpsCounterPermission _fpsCounterPermission = new FpsCounterPermission();

	private IReadOnlyList<CalendarEvent> _calendarEvents = Array.Empty<CalendarEvent>();

	private readonly bool _profileSystemServices = StartupProfiler.RecordCheckpointAndContinue("screen time, lyrics, stats, fps, mic, sound check");

	private readonly DownloadFolderWatcher _downloadFolderWatcher = new DownloadFolderWatcher();

	private readonly StickyValue _stickyValue = new StickyValue();

	private readonly PrivacyConsentMonitor _privacyConsentMonitor = new PrivacyConsentMonitor();

	private readonly CameraCaptureService _cameraCaptureService = new CameraCaptureService();

	private readonly ShareSheetService _shareSheetService = new ShareSheetService();

	private readonly FocusTimer _focusTimer = new FocusTimer();

	private readonly Stopwatch _uptimeStopwatch = Stopwatch.StartNew();

	private AppSettings _settings => _settingsStore.Current;

	private static readonly bool DisableSourceBadge = Environment.GetEnvironmentVariable("GLIMBAR_NO_SOURCE_BADGE") == "1";

	private ConcurrentQueue<Func<AppSettings, AppSettings>> _pendingSettingsUpdates => _settingsStore.PendingEdits;

	private readonly ConcurrentQueue<Action> _pendingUiActions = new ConcurrentQueue<Action>();

	private bool _displayRebuildPending;

	private double _monitorRecheckAt = -1.0;

	private double _nextAnimatedFrameAt;

	private HudKind _hudKind;

	private string _hudMessage = "";

	private double _hudVisibleUntil = -1.0;

	private HudRequest? _hudRequest;

	private readonly List<Timer> _hudTimers = new List<Timer>();

	private double _hudDurationSeconds = 14.0;

	private double _nextIdleTrimAt;

	private double _lastInteractionAt;

	private float _clipboardScroll;

	private float _shelfScroll;

	private volatile ShelfSelection _shelfSelection = global::Glimbar.Core.Widgets.Data.ShelfSelection.Empty;

	private int _panelWheelRemainder;

	private string? _copiedClipboardText;

	private double _clipboardFeedbackUntil;

	private ClipFilter _clipFilter;

	private float _noticeScrollOffset;

	private NoticeEntry? _selectedNotice;

	private (SKPoint Press, float From)? _noticePressState;

	private readonly bool _profileActivityServices = StartupProfiler.RecordCheckpointAndContinue("downloads, privacy, camera, share, call, timer and the rest to here");

	private readonly NoticeQueue _noticeQueue = new NoticeQueue();

	private readonly NoticeGroupState _noticeGroups = new();

	private bool _hiddenByUser;

	private bool _fullscreenHintActive;

	private bool _exclusiveHintShown;

	private bool? _previousMicMuted;

	private SKImage? _mediaArtwork;

	private int _mediaArtworkVersion;

	private readonly bool _profileNoticeServices = StartupProfiler.RecordCheckpointAndContinue("notices and widgets");

	private readonly MusicSessionMonitor _musicSessionMonitor = new MusicSessionMonitor();

	private readonly ShelfThumbnailCache _shelfThumbnailCache = new ShelfThumbnailCache();

	private double _musicVolumeVisibleUntil = double.NegativeInfinity;

	private VolumeSnapshot _lastAudioOutputVolume = new(-1f, false);

	private int _musicWheelRemainder;

	private string _lastMediaTitle = "";

	private readonly RedrawRequest _redraw = new();

	private volatile bool _renderLoopRunning = true;

	private string _shutdownReason = "";

	public bool OpenSettingsOnStartup { get; set; }

	private double _displayRebuildAt;

	private double _displayRetryDelay;

	private int _displayRebuildFailures;

	private readonly ScreenLayoutCache _islandScreenFacts = new ScreenLayoutCache();

	private readonly HudLogWindow _hudLog = new();


	private readonly bool _profileMediaServices = StartupProfiler.RecordCheckpointAndContinue("music app, thumbnails and the rest to here");

	private double _nextLayoutRefreshAt;

	private ProcessRuleSet _processRuleSet = global::Glimbar.Core.Security.ProcessRuleSet.Empty;

	private IReadOnlyList<AppRule>? _appRules;

	private CardPanel _lastCardPanel;

	private readonly RuntimeSettingsStore _settingsStore;

	private MediaPresence _mediaPresence;

	private LyricsDrawerWidget? _lyricsDrawer;

	private string? _lyricsTitle;

	private string _lyricsAlbum = "";


	private volatile bool _trustLyricsSource = true;

	private string _lastLyricsTrack = "";

	private TimeSpan _lastLyricsDuration;

	private MediaSnapshot? _lastMediaSnapshot;

	private string _mediaTrackKey = "";

	private double _lastCleanupDiagnosticAt = double.NegativeInfinity;

	private IReadOnlyList<ClipboardEntry> _clipboardEntries = Array.Empty<ClipboardEntry>();

	private IReadOnlyList<ShelfItem> _shelfItems = Array.Empty<ShelfItem>();

	private bool _mutedMicNoticeShown;

	private static readonly bool TrackMemoryGrowth = ProcessMemoryReader.DebugEnabled;

	private long _lastProcessMemoryBytes;

	private double _idleMediaStartedAt = -1.0;

	private readonly NotifyEndpointServer _notifyEndpoint = new NotifyEndpointServer();

	private PriceTicker? _priceTicker;

	private readonly ExportFolderWatcher _exportFolderWatcher;

	private readonly ScreenRecorder _screenRecorder;

	private readonly PinnedAppLauncher _pinnedAppLauncher = new PinnedAppLauncher();

	private int _captureInProgress;

	private bool _captureExclusionEnabled;

	private IslandCaptureState _captureState = IslandCaptureState.CreateInitialState();

	private IslandCaptureInput _captureInput;

	private CaptureKind? _lastCaptureKind;

	private double _captureRequestedAt;

	private volatile bool _showCaptureWarning;

	private bool _captureWarningShown;

	private ScreenColor _screenColour;

	private readonly ConcurrentQueue<string> _incomingPhoneFiles = new ConcurrentQueue<string>();

	private readonly ConcurrentQueue<string> _droppedFiles = new ConcurrentQueue<string>();

	private readonly ConcurrentQueue<(string Path, string Kind, string Folder)> _pendingCaptureNotices = new ConcurrentQueue<(string, string, string)>();

	private readonly HashSet<string> _shelfPathsBeingAdded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private readonly ConcurrentQueue<string> _incomingClipboardTexts = new ConcurrentQueue<string>();

	private readonly object _tileBoardLock = new object();

	private volatile TileBoard _tileBoard = TileBoard.Empty;

	private volatile ShelfItem[] _shelfItemsSnapshot = Array.Empty<ShelfItem>();

	private string _currentEventRemaining = "";

	private double _nextEventRefreshAt;

	private double _nextTileExpiryAt;

	private double _nextBrightnessRefreshAt;

	private IslandWindow? _brightnessDragWindow;

	private double _nextClipboardPruneAt;

	private (bool On, double Fps, bool Frozen) _fpsCounterState;

	private static readonly bool CaptureGlassSnapshot = Environment.GetEnvironmentVariable("GLIMBAR_GLASS_SNAPSHOT") == "1";

	private double _nextOverlayModuleCheckAt;

	private int _overlayModuleScanPending;

	private readonly HashSet<string> _detectedOverlayModules = new HashSet<string>();

	private static readonly AppDirectories AppLocations;

	private static readonly bool TraceMemory;

	private double _nextMemoryDiagnosticAt;

	private int _previousGen0Collections;

	private int _previousGen2Collections;

	private long _previousCaptureFrames;

	private volatile int _selectedHudNoticeIndex = -1;

	private readonly ConcurrentQueue<HudNotice> _pendingHudNotices = new ConcurrentQueue<HudNotice>();

	private SelectableList<HudNotice> _visibleHudNotices = SelectableList<HudNotice>.Empty;

	private int _hudWheelRemainder;

	private double _lastHudNoticeSelectionAt = double.NegativeInfinity;

	private Func<SKImage, bool>? _isHudNoticeImage;

	private double _lastHudNoticeArrivalAt = double.NegativeInfinity;

	private double _noticeHoverStartedAt = -1.0;

	private readonly StallRescuePolicy _stallRescuePolicy = new StallRescuePolicy(RestartHandoffService.RestartCount);

	private int _lastStallCount;

	private readonly HoverRepeatGate _hoverRepeatGate = new HoverRepeatGate();

	private readonly FootprintLogThrottle _footprintLogThrottle = new FootprintLogThrottle();

	private int _requestedCapturePhase;

	private int _acknowledgedCapturePhase;

	private int _currentCapturePhase;

	private volatile bool _screenshotHookEnabled;

	private ScreenshotKeyHook? _screenshotKeyHook;

	private readonly SnowSimulation _snowSimulation;

	private StartLaunch? _pendingStartLaunch;

	private nint _lastStartForegroundWindow;

	private bool _lastStartForegroundWasTaskbar;

	private string _lastTaskbarLaunchName = "";

	private long _lastTaskbarLaunchTicks;

	private long _pendingTaskbarNumberKey = -1L;

	private bool _taskbarNumberKeyWindowHooked;

	private volatile bool _taskbarHookActive;

	private volatile bool _taskbarNumberKeysEnabled;

	private volatile bool _startMenuClickTrackingEnabled;

	private long _startMenuClickTick = -1L;

	private bool _startMenuEscapeSent;

	private int _startMenuActivationRetries;

	private readonly List<ExpectedWindow> _expectedTaskbarWindows = new List<ExpectedWindow>();

	private bool _taskbarMenuOpen;

	private TaskbarOverlayController? _primaryTaskbarOverlay;

	private readonly List<TaskbarOverlayController> _secondaryTaskbarOverlays = new List<TaskbarOverlayController>();

	private readonly Dictionary<TaskbarOverlayController, TaskbarScene> _taskbarScenesByOverlay = new Dictionary<TaskbarOverlayController, TaskbarScene>();

	private int _taskbarProgressMode;

	private bool _taskbarAllMonitorsEnabled;

	private bool _taskbarTopmost;

	private IslandSide _taskbarSide = IslandSide.Bottom;

	private IslandPosition _taskbarPosition;

	private TaskbarOverlayController? _lastTaskbarOverlay;

	private TaskbarShellHost? _taskbarShellHost;

	private NetworkStatusMonitor? _networkStatusMonitor;

	private volatile bool _taskbarNeedsRebuild;

	private BarPins? _barPins;

	private FileSystemWatcher? _taskbarPinWatcher;

	private volatile bool _taskbarPinsDirty = true;

	private double _nextTaskbarPinCheckAt;

	private TaskbarScene? _taskbarScene;

	private BarInputs? _barInputs;

	private double _nextBarPlacementUpdateAt;

	private readonly TaskbarWorkAreaBroker _taskbarWorkAreaBroker = new TaskbarWorkAreaBroker();

	private readonly List<(NativeRect Screen, int Height)> _taskbarExclusionRects = new List<(NativeRect, int)>();

	private readonly List<(NativeRect Screen, int Height)> _appliedTaskbarExclusionRects = new List<(NativeRect, int)>();

	private bool _taskbarExclusionStateReady;

	private bool _taskbarExclusionForce;

	private double _nextTaskbarExclusionCheckAt;

	private TaskbarNumberKeyHook? _taskbarNumberKeyHook;

	private nint _lastTaskbarForegroundWindow;

	private bool _taskbarFlyoutVisible;

	private (int X, int Y)? _taskbarFlyoutAnchor;

	private long _taskbarFlyoutAnchorAt;

	private readonly TaskbarWindowPlacer _quickSettingsWindowPlacer = new TaskbarWindowPlacer("Quick settings", "quick slot", (nint windowHandle) => IsWindowTitleMatch(windowHandle, "ControlCenterWindow"), true);

	private readonly TaskbarWindowPlacer _notificationCenterWindowPlacer = new TaskbarWindowPlacer("Notification centre", "clock or bell", (nint windowHandle) => IsWindowTitleMatch(windowHandle, "Windows.UI.Core.CoreWindow") && TaskbarActivator.GetProcessName(windowHandle).Equals("ShellExperienceHost", StringComparison.OrdinalIgnoreCase), false, true);

	private static readonly char[] WindowTitleBuffer;

	private (int X, int Y)? _taskbarFlyoutPoint;

	private static readonly char[] WindowClassBuffer;

	private int _taskbarFrameErrorCount;

	private int _taskbarPlacementErrorCount;

	private double _nextTaskbarRebuildAt;

	private readonly ScreenLayoutCache _taskbarScreenFacts = new ScreenLayoutCache();

	private double _lastTaskbarGuardTick = double.NegativeInfinity;

	private int _taskbarGuardChangeCount;

	private nint _lastTaskbarGuardHandle;

	private TaskbarShellHost? _retiredTaskbarShellHost;

	private PixelPoint _loopCursor;

	private bool _loopCursorValid;

	private bool _loopLeftDown;

	private bool _loopCursorVisible;

	private nint _loopForegroundWindow;

	private nint _loopForeignForegroundWindow;

	private bool _loopForeignForegroundResolved;

	private IReadOnlyList<TaskWindow>? _windowScreenSignatureSource;

	private double _nextWindowScreenCheckAt;

	private (BarPins Pins, ShellState Shell, IReadOnlyDictionary<string, string> Aliases)? _startMenuLaunchMapCache;

	private readonly HashSet<string> _resolvedPinCommands = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private IReadOnlyDictionary<string, RunningApp>? _lastRunningApps;

	private int _openIconFlyoutCount;

	private OpenFlyout? _openIconFlyout;

	private readonly HysteresisLabel _hoverLabel = new HysteresisLabel();

	private TaskbarPreviewController? _taskbarPreviewController;

	private TaskbarThumbnailCache? _taskbarThumbnailCache;

	private PreviewTarget? _activePreviewTarget;

	private int _previewErrorCount;

	private double _previewRetryAt;

	private double _wallpaperRevealGraceUntil;

	private bool _hasRenderedIsland;

	private bool _hasRenderedPrimaryTaskbar;

	private bool _wallpaperStartDecisionMade;

	private double _wallpaperRevealDetectedAt = -1.0;

	private bool _wallpaperFirstFrameLogged;

	private WallpaperStartGuard? _wallpaperStartGuard;

	private readonly WallpaperMomentGate _wallpaperMomentGate = new WallpaperMomentGate();

	private bool _wallpaperSafetyGuardActive;

	private WallpaperSignalWindow? _wallpaperSignalWindow;

	private WallpaperWindow? _wallpaperWindow;

	private LiveWallpaperPlayer? _liveWallpaperPlayer;

	private bool _wallpaperLayerVisible;

	private double _wallpaperPlayingSince = -1.0;

	private bool _wallpaperWindowCreationFailed;

	private string _wallpaperVideoPath = "";

	private bool _wallpaperRevealPending;

	private double _wallpaperRevealPendingSince = -1.0;

	private double _wallpaperResumePosition;

	private double _nextWallpaperActionAt;

	private double _nextBackdropCaptureAt;

	private bool _hasBackdropWindows;

	private double _wallpaperOutOfSightSince = -1.0;

	private readonly WallpaperRetryBackoff _wallpaperRetryBackoff = new WallpaperRetryBackoff();

	private long _lastWallpaperFrameCount = -1L;

	private WallpaperAction _lastWallpaperAction;

	private static readonly bool DisableWallpaperPlayback;

	private IReadOnlyList<ScreenRect> _overlayScreenRects = Array.Empty<ScreenRect>();

	private volatile bool _forceWallpaperRefresh;

	private static readonly bool TraceWallpaperLoop;

	private double _nextWallpaperStatsAt;

	private long _lastRenderedFrameCount;

	private long _lastDroppedFrameCount;

	private static readonly bool AllowWallpaperOverOthers;

	private WallpaperColour _lastWallpaperColour = global::Glimbar.Core.Common.WallpaperColour.Default;

	private bool _loggedWallpaperStall;

	private double _wallpaperRevealSince = -1.0;

	private bool _wallpaperRevealBecameVisible;

	private readonly WallpaperPauseGate _wallpaperPauseGate = new WallpaperPauseGate();

	private readonly StandstillDetector _standstillDetector = new StandstillDetector();

	private static readonly bool TraceRenderLoop;

	private readonly Dictionary<IslandWindow, CardWarmUpSession> _cardWarmUpSessions = new Dictionary<IslandWindow, CardWarmUpSession>();

	private bool _cardWarmUpComplete;

	private bool _cardWarmUpStarted;

	private volatile bool _cardWarmUpWindowReady;

	private double _nextCardWarmUpCheckAt = double.PositiveInfinity;

	private static readonly float _widgetBaseScale;

	private readonly Dictionary<string, float> _widgetRenderScaleByWidget = new Dictionary<string, float>(StringComparer.Ordinal);

	private PhotoFolderLoader? _photoFolderLoader;

	private Timer? _widgetRefreshTimer;

	private readonly Dictionary<string, double> _widgetLastRenderedAt = new Dictionary<string, double>(StringComparer.Ordinal);

	private GlassBackdrop? _desktopWidgetGlassBackdrop;

	private readonly Dictionary<string, GlassBackdrop> _desktopWidgetBackdrops = new Dictionary<string, GlassBackdrop>(StringComparer.Ordinal);

	private readonly HashSet<string> _freshDesktopWidgetBackdrops = new HashSet<string>(StringComparer.Ordinal);

	private readonly Dictionary<string, (double At, bool Seen)> _desktopWidgetVisibilityCache = new Dictionary<string, (double, bool)>(StringComparer.Ordinal);

	private readonly HashSet<string> _hiddenDesktopWidgets = new HashSet<string>(StringComparer.Ordinal);

	private readonly Dictionary<string, int> _desktopWidgetRowCounts = new Dictionary<string, int>(StringComparer.Ordinal);

	private readonly Dictionary<string, int> _desktopWidgetResizeSizes = new Dictionary<string, int>(StringComparer.Ordinal);

	private readonly Dictionary<string, string> _desktopWidgetContentSignatures = new Dictionary<string, string>(StringComparer.Ordinal);

	private bool _widgetMediaPlaying;

	private readonly ConcurrentDictionary<string, SKPoint> _desktopWidgetPressPositions = new ConcurrentDictionary<string, SKPoint>();

	private readonly ConcurrentQueue<string> _desktopWidgetInvalidationQueue = new ConcurrentQueue<string>();

	private readonly Dictionary<string, string> _desktopWidgetRenderSignatures = new Dictionary<string, string>(StringComparer.Ordinal);

	private NotificationItem? CurrentHudNotification => Volatile.Read(in _visibleHudNotices).Current?.Item;

	private TaskbarScene? ActiveTaskbarScene => GetTaskbarScene(ActiveTaskbarOverlay);

	private TaskbarOverlayController? ActiveTaskbarOverlay => _lastTaskbarOverlay ?? _primaryTaskbarOverlay;

	private static bool IsWindowUnderCursor(nint window)
	{
		if (Win32NativeApi.GetCursorPos(out PixelPoint cursorPosition))
			return Win32NativeApi.MonitorFromPoint(cursorPosition, 2u) == window;
		return false;
	}

	private void EnsureTaskbarShellHost(nint? targetWindow = null)
	{
		nint? foregroundWindow = targetWindow ?? ActiveTaskbarOverlay?.LastPolledForegroundWindow;
		if (!foregroundWindow.HasValue) return;
		nint window = foregroundWindow.GetValueOrDefault();
		if (window != 0 && !TaskbarActivator.IsMinimized(window))
			TaskbarActivator.ActivateWindow(window);
	}

	private bool IsCardPanelExpanded(CardPanel panel)
	{
		foreach (IslandWindow window in _islandWindows)
			if (!window.IsHidden && window.PanelController.Mode == IslandMode.Expanded && window.PanelController.CurrentPanel == panel)
				return true;
		return false;
	}

	private bool IsCardPanelVisible(CardPanel panel)
	{
		foreach (IslandWindow window in _islandWindows)
			if (!window.IsHidden && (window.PanelController.Mode == IslandMode.Expanded || window.PanelController.IsFadingOutPanel) && window.PanelController.CurrentPanel == panel)
				return true;
		return false;
	}

	private bool HasOpenControlsPanel()
	{
		foreach (IslandWindow window in _islandWindows)
			if (IsControlsPanelOpen(window))
				return true;
		return false;
	}

	private bool HasOpenVolumeControl()
	{
		foreach (IslandWindow window in _islandWindows)
			if (IsControlsPanelOpen(window) || IsMediaPanelOpen(window))
				return true;
		return false;
	}

	private bool HasOpenMediaPanel()
	{
		foreach (IslandWindow window in _islandWindows)
			if (IsMediaPanelOpen(window))
				return true;
		return false;
	}

	private static bool IsControlsPanelOpen(IslandWindow window) =>
		!window.IsHidden && window.PanelController.Mode == IslandMode.Expanded && window.PanelController.CurrentPanel == CardPanel.Controls;

	private static bool IsMediaPanelOpen(IslandWindow window) =>
		!window.IsHidden && window.PanelController.Mode == IslandMode.Expanded && window.PanelController.CurrentPanel == CardPanel.Media;

	private bool IsVolumeHudActive(double nowSeconds)
	{
		if (Volatile.Read(ref _hudRequest)?.Kind == HudKind.Volume) return true;
		if (_hudKind != HudKind.Volume) return false;
		if (_hudVisibleUntil > nowSeconds) return true;
		foreach (IslandWindow window in _islandWindows)
			if (window.PanelController.HudProgress > 0.001f)
				return true;
		return false;
	}

	private void CloseControlListIfOpen() => _controlList.CloseIfOpen();

	public IslandController()
	{
		DemoCoordinator demo = null!;
		_settingsStore = new RuntimeSettingsStore(RuntimeSettingsStore.LoadStartupSettings(), OnSettingsSaveFailed);
		_connectivity = new DeviceConnectivityCoordinator(
			_settingsStore,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			PostToMainThread,
			InvalidateIsland,
			(title, body, glyph) => ShowNotification(title, body, null, 0f, glyph),
			ShowHud,
			OpenPath,
			_islandMetrics.BatteryHudSeconds);
		_power = new PowerCoordinator(
			_settingsStore,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			PostToMainThread,
			InvalidateIsland,
			(title, body, glyph) => ShowNotification(title, body, null, 0f, glyph),
			(notification, onClick) => _noticeQueue.Enqueue(notification, onClick),
			(notification, onClick) => EnqueueHudNotice(notification, onClick),
			ShowHud,
			row => WindowServices.Settings.SelectPowerPlanRow(row),
			_islandMetrics.HudSeconds,
			_islandMetrics.BatteryHudSeconds);
		_audio = new AudioCoordinator(
			_settingsStore,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			PostToMainThread,
			InvalidateIsland,
			() => _redraw.Request(),
			ShowHud,
			ShowNotification,
			(notification, onClick) => _noticeQueue.Enqueue(notification, onClick),
			(notification, onClick) => EnqueueHudNotice(notification, onClick),
			OpenPath,
			IsCardPanelVisible,
			IsCardPanelExpanded,
			() => _privacyConsentMonitor.Snapshot,
			() => demo.Mode,
			HasOpenVolumeControl,
			CloseControlListIfOpen,
			HandleMicMuteChanged,
			_islandMetrics.HudSeconds);
		_quickSettings = new QuickSettingsCoordinator(
			_settingsStore,
			_connectivity,
			_power,
			_audio,
			InvalidateIsland,
			ShowHud,
			(notification, onClick) => _noticeQueue.Enqueue(notification, onClick),
			(notification, onClick) => EnqueueHudNotice(notification, onClick),
			PostToMainThread,
			IsOverlayStripVisible,
			() => ActiveTaskbarOverlay,
			() => _taskbarShellHost,
			GetTaskbarScene,
			(bar, bounds) => _quickSettingsWindowPlacer.BeginPlacement(bar, bounds),
			(bar, bounds) => _notificationCenterWindowPlacer.BeginPlacement(bar, bounds),
			ShowTaskbarPopupMenu,
			() => ActiveTaskbarOverlay?.LastPolledForegroundWindow ?? 0,
			EnsureTaskbarShellHost,
			GetLoopForeignForegroundWindow,
			() => _primaryTaskbarOverlay?.LastPolledForegroundWindow ?? 0,
			() => IslandWindow.ForegroundWatcher.ForegroundProcessName,
			_islandMetrics.HudSeconds);
		_controlList = new ControlListCoordinator(
			_connectivity,
			_power,
			_quickSettings,
			IsCardPanelVisible,
			InvalidateIsland,
			OpenPath,
			_audio.CloseDevicePicker,
			() => _uptimeStopwatch.Elapsed.TotalSeconds);
		_connectivity.AttachListContext(() => _controlList.Kind);
		_snowSimulation = new SnowSimulation(() => WindowServices.Widgets.RefreshWidgetTopmost(), hwnd => WindowServices.Widgets.IsOwnedTileWindow(hwnd));
		StartupProfiler.RecordCheckpoint("App's fields made");
		_altTabRing = new AltTabRingCoordinator(
			() => _settings,
			() => _islandWindows,
			() => ProcessRuleSet,
			HasVisibleFullscreenIsland,
			HasForegroundFullscreenContent,
			InvalidateIsland);
		_exportFolderWatcher = new ExportFolderWatcher(_uptimeStopwatch);
		_screenRecorder = new ScreenRecorder(() => _uptimeStopwatch.Elapsed.TotalSeconds);
		_proxyCoordinator = new ProxyCoordinator(
			() => new ProxySurfaceState(
				IsCardPanelVisible(CardPanel.Proxy),
				IsWidgetPanelVisible() && (_widgetSelection.Resolve(_settings).Flags & WidgetTiles.Proxy) != 0,
				(_desktopLayout.Visible & WidgetTiles.Proxy) != 0),
			PostToMainThread,
			InvalidateIsland,
			widgetName =>
			{
				_desktopSchedule = default;
				_desktopWidgetInvalidationQueue.Enqueue(widgetName);
				InvalidateIsland();
			},
			() =>
			{
				QueueWidgetRefresh(_settings.DesktopWidgets, WidgetTiles.Proxy, _desktopWidgetInvalidationQueue);
				_desktopSchedule = default;
			},
			OpenSettingsSection,
			() => _redraw.Request());
		_reminders = new RemindersCoordinator(
			() => _settings,
			GetEnabledWidgetTiles,
			columnCount => ForEachCardPanel(panel => panel.UpdateWidgetColumnCount(columnCount)),
			QueueSettingsEdit,
			PostToMainThread,
			(title, message, glyph) => ShowNotification(title, message, null, 0f, glyph),
			notification => _noticeQueue.Enqueue(notification),
			(seconds, title) => ShowHud(HudKind.Reminder, seconds, title),
			nowSeconds => _hudKind != HudKind.Reminder && _hudVisibleUntil <= nowSeconds && Volatile.Read(in _hudRequest) is null,
			() =>
			{
				if (_hudKind == HudKind.Reminder)
					_hudVisibleUntil = -1.0;
			},
			subtitle => _islandWindows.ForEach(window => window.Renderer.ReminderSubtitle = subtitle),
			() => _redraw.Request(),
			InvalidateIsland,
			() => _hiddenByUser = false,
			() => ForEachCardPanel(panel => panel.SetForceSlim(false)),
			() => _islandWindows.Exists(window => window.PanelController.Mode == IslandMode.Expanded || window.PanelController.IsFadingOutPanel),
			WindowServices.ReminderDialog.ShowReminderEditor);
		_updates = new UpdateCoordinator(
			() => _settings,
			() => _shutdownReason,
			() => demo.Mode is not null,
			PostToMainThread,
			(title, body, action) => ShowNotification(title, body, action, 8f, NoticeGlyph.Download),
			OpenSettingsSection);
		_onboarding = new OnboardingCoordinator(
			() => _settings,
			() => OpenSettingsOnStartup,
			() => demo.Mode,
			() =>
			{
				_settingsStore.Replace(_settings with { HasSeenWelcome = true });
			},
			action => RunAfterDelay(1500, action),
			PostToMainThread,
			CreateSettingsContext,
			QueueSettingsEdit,
			() =>
			{
				foreach (IslandWindow window in _islandWindows)
					window.SetHidden(true);
				foreach (TaskbarOverlayController bar in GetTaskbarOverlays())
					bar.SetTourHidden(true);
				_hudVisibleUntil = 0.0;
			},
			() =>
			{
				foreach (TaskbarOverlayController bar in GetTaskbarOverlays())
					bar.SetTourHidden(false);
				InvalidateIsland();
			},
			() => _taskbarScene, WindowServices.WelcomeTour, WindowServices.Settings);
		_phoneShare = new PhoneShareCoordinator(
			() => _settings,
			() => demo.Mode,
			() => _shelfItemsSnapshot,
			() => _clipboardHistoryStore.Entries,
			() => _clipboardHistoryStore.CurrentEntryKey,
			_islandMetrics.ExpandedWidth,
			OpenPath,
			PostToMainThread,
			InvalidateIsland,
			ReplaceSettings,
			(title, message, glyph) => ShowNotification(title, message, null, 0f, glyph),
			drawer =>
			{
				AppSettings settings = _settingsStore.Current;
				drawer.ApplyTheme(ThemePalette.Resolve(ResolveEffectiveSurface(settings), settings.Accent, settings.AccentCustom),
					ComputeRevealWidth(settings, 0.6f));
				drawer.SetGlassEffect(_fpsCounterState.On, _fpsCounterState.Fps);
			},
			path => _incomingPhoneFiles.Enqueue(path),
			text => _incomingClipboardTexts.Enqueue(text));
		demo = new DemoCoordinator(
			() => _settings,
			settings => _settingsStore.Set(settings),
			ApplySettings,
			() => _reminders.ApplyLayout(),
			OpenSettingsWindow,
			target => WindowServices.Settings.PendingSettingsTarget = target,
			() => _onboarding.StartTour(),
			text => _reminders.ShowNewReminderInput(text),
			reminder => _reminders.AddReminder(reminder),
			on => WindowServices.Widgets.UseWpfTopmostForWidgets = on,
			RestoreDesktopWidgets,
			ForEachCardPanel,
			ToggleFocusTimer,
			InvalidateIsland,
			index => _selectedHudNoticeIndex = index,
			seconds => _phoneShare.Open(IslandWindow, false, seconds),
			() => _phoneShare.ShowCloseConfirm(),
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			paths => _shelfPathsBeingAdded.UnionWith(paths),
			paths => _shelfPathsBeingAdded.ExceptWith(paths),
			paths => _shelfService.AddPaths(paths),
			items => _clipboardHistoryStore.SeedTexts(items),
			(path, width, height) => _clipboardHistoryStore.SeedImage(path, width, height),
			paths => _clipboardHistoryStore.SeedFiles(paths),
			filter => _clipFilter = filter,
			(tiles, now) =>
			{
				foreach (TilePayload tile in tiles)
					_tileBoard = _tileBoard.Upsert(tile, now);
			},
			item => _noticeQueue.Enqueue(item),
			(item, onClick) => EnqueueHudNotice(item, onClick),
			device => _connectivity.SetConnectedBluetoothDevice(device),
			ShowHud,
			RunAfterDelay,
			PostToMainThread);
		_demo = demo;
		_agents = new AgentsCoordinator(
			() => _settings,
			() => _demo.Mode == "agents",
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			() => _islandMetrics.NotificationSeconds,
			PostToMainThread,
			InvalidateIsland,
			(title, body, onClick, seconds, glyph) => ShowNotification(title, body, onClick, seconds, glyph),
			WindowServices.TextEditor.ShowTextInputDialog);
	}

	static IslandController()
	{
		AppLocations = new AppDirectories(Environment.GetFolderPath(Environment.SpecialFolder.Windows), AppContext.BaseDirectory, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
		TraceMemory = Environment.GetEnvironmentVariable("GLIMBAR_MEM_DEBUG") == "1";
		WindowTitleBuffer = new char[64];
		WindowClassBuffer = new char[32];
		DisableWallpaperPlayback = Environment.GetEnvironmentVariable("GLIMBAR_NO_WALLPAPER_PLAY") == "1";
		TraceWallpaperLoop = Environment.GetEnvironmentVariable("GLIMBAR_LOOP_DEBUG") == "1";
		AllowWallpaperOverOthers = Environment.GetEnvironmentVariable("GLIMBAR_WALLPAPER_OVER_OTHERS") == "1";
		TraceRenderLoop = Environment.GetEnvironmentVariable("GLIMBAR_LOOP_DEBUG") == "1";
		_widgetBaseScale = ((float.TryParse(Environment.GetEnvironmentVariable("GLIMBAR_DESKTOP_ZOOM"), NumberStyles.Float, CultureInfo.InvariantCulture, out var result) && result > 0.5f && result < 4f) ? result : 1.25f);
	}
}
