using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Core.Common;
using Glimbar.Core.Formatting;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Windowing;
using Glimbar.Core.Agents;
using Glimbar.Core.Integrations;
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
using Glimbar.App.Features.Wallpaper;
using Glimbar.App.Features.Panel;
using Glimbar.App.Features.Demo;
using Glimbar.App.Features.Focus;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Media;
using Glimbar.App.Features.Notifications;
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

	private readonly WifiService _wifiService = new WifiService();

	private readonly BluetoothAudioRouter _bluetoothAudioRouter = new BluetoothAudioRouter();

	private ControlListKind _controlListKind;

	private IReadOnlyList<(ControlListRow Row, Action? Click)> _controlListRows = [];

	private string _controlListMessage = "";

	private float _controlListScroll;

	private double _controlListOpenedAt;

	private double _nextWifiScanAt;

	private bool _wifiScanTakingLong;

	private WifiReading _wifiReading = new WifiReading(WifiAccess.Looking, Array.Empty<WifiNetwork>());

	private IReadOnlyList<PairedDevice> _pairedDevices = Array.Empty<PairedDevice>();

	private bool _bluetoothSearching;

	private (string Key, string Name, bool Connect, double Until)? _pair;

	private int? _nightLightStrength;

	private IReadOnlyList<PowerPlan> _powerPlans = Array.Empty<PowerPlan>();

	private Guid _activePowerPlanGuid;

	private double _nextPowerPlanRefreshAt;

	private PowerPlanRow? _selectedPowerPlanRow;

	private bool _controlListRadioOn;

	private string _lastPowerRowMode = "";

	private string? _powerRowOverride;

	internal static readonly bool IsLowEndHardware = Environment.GetEnvironmentVariable("GLIMBAR_LOW_END") == "1" || global::Glimbar.Core.Media.Lyrics.HardwareCapabilityGate.IsAllowed(Environment.ProcessorCount, System.GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);

	private double _nextPeriodicFrameAt;

	private volatile bool _settingsCleanupPending;

	private bool _loggedCleanupDeferral;

	private readonly IslandMetrics _islandMetrics = IslandMetrics.Default;

	private readonly List<IslandWindow> _islandWindows = new List<IslandWindow>();

	private readonly bool _profileStart = StartupProfiler.RecordCheckpointAndContinue("fields begin");

	private readonly TrayIconReader _trayIconReader = new TrayIconReader();

	private readonly AudioOutputService _audioOutputService = new AudioOutputService();

	private readonly VolumeFlyoutHider _volumeFlyoutHider = new VolumeFlyoutHider();

	private readonly TaskbarGuard _taskbarGuard = new TaskbarGuard();

	private PackageChangeMonitor? _packageChangeMonitor;

	private readonly PowerStatusMonitor _powerStatusMonitor = new PowerStatusMonitor();

	private readonly bool _profileShellServices = StartupProfiler.RecordCheckpointAndContinue("media, tray, audio, OSD, taskbar, power");

	private readonly DisplayBrightnessController _displayBrightnessController = new DisplayBrightnessController();

	private readonly BluetoothDeviceService _bluetoothDeviceService = new BluetoothDeviceService();

	private readonly ControllerBatteryService _controllerBatteryService = new ControllerBatteryService();

	private readonly RadioController _bluetoothRadioController = new RadioController(RadioKind.Bluetooth);

	private readonly RadioController _wifiRadioController = new RadioController(RadioKind.WiFi);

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
	private readonly WallpaperCoordinator _wallpaper;
	private readonly HudCoordinator _hud;
	private readonly NotificationCoordinator _notifications;
	private readonly FocusTimerCoordinator _focus;
	private readonly PanelCoordinator _panelCoordinator;
	private readonly PanelClickRouter _panelClicks;
	private readonly PanelContentCache _panelContent;
	private readonly CardWarmUpCoordinator _cardWarmUp;
	private readonly MediaCoordinator _media;

	private readonly bool _profileWidgetServices = StartupProfiler.RecordCheckpointAndContinue("shelf, clipboard, hotkeys, calendar, weather, ping, sites, rates");

	private readonly ScreenTimeTracker _screenTimeTracker = new ScreenTimeTracker(Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "screen-time.json"));

	private readonly SystemStatsReader _systemStatsReader = new SystemStatsReader();

	private readonly FpsCounterPermission _fpsCounterPermission = new FpsCounterPermission();

	private readonly AudioSessionMonitor _audioSessionMonitor = new AudioSessionMonitor();

	private readonly MicrophoneTest _microphoneTest = new MicrophoneTest();

	private double _micTestUntil;

	private IReadOnlyList<CalendarEvent> _calendarEvents = Array.Empty<CalendarEvent>();

	private readonly bool _profileSystemServices = StartupProfiler.RecordCheckpointAndContinue("screen time, lyrics, stats, fps, mic, sound check");

	private readonly DownloadFolderWatcher _downloadFolderWatcher = new DownloadFolderWatcher();

	private readonly PrivacyConsentMonitor _privacyConsentMonitor = new PrivacyConsentMonitor();

	private readonly CameraCaptureService _cameraCaptureService = new CameraCaptureService();

	private readonly ShareSheetService _shareSheetService = new ShareSheetService();

	private readonly ActiveDurationTracker _activeDurationTracker = new ActiveDurationTracker();

	private readonly Stopwatch _uptimeStopwatch = Stopwatch.StartNew();

	private AppSettings _settings => _settingsStore.Current;

	// Other domains still use these names through the controller; the Media coordinator owns them.
	private MediaSession _mediaSession => _media.Session;
	private LyricsService _lyricsService => _media.Lyrics;
	private LyricsDrawerWidget? _lyricsDrawer => _media.LyricsDrawer;
	private SKImage? _mediaArtwork => _media.Artwork;
	private int _mediaArtworkVersion => _media.ArtworkVersion;

	private ConcurrentQueue<Func<AppSettings, AppSettings>> _pendingSettingsUpdates => _settingsStore.PendingEdits;

	private readonly ConcurrentQueue<Action> _pendingUiActions = new ConcurrentQueue<Action>();

	private bool _displayRebuildPending;

	private double _monitorRecheckAt = -1.0;

	private double _nextAnimatedFrameAt;

	private BluetoothDeviceInfo _connectedBluetoothDevice;

	private double _hudDurationSeconds = 14.0;

	private double _nextIdleTrimAt;

	private double _lastInteractionAt;

	private float _clipboardScroll;

	private volatile ShelfSelection _shelfSelection = global::Glimbar.Core.Widgets.Data.ShelfSelection.Empty;

	private string? _copiedClipboardText;

	private double _clipboardFeedbackUntil;

	private ClipFilter _clipFilter;

	private readonly bool _profileActivityServices = StartupProfiler.RecordCheckpointAndContinue("downloads, privacy, camera, share, call, timer and the rest to here");

	private bool _hiddenByUser;

	private bool _fullscreenHintActive;

	private bool _exclusiveHintShown;

	private volatile bool _defaultAudioDeviceChanged;

	private volatile bool _audioDevicesChanged;

	private volatile bool _audioRefreshRequested;

	private bool? _previousMicMuted;

	private readonly bool _profileNoticeServices = StartupProfiler.RecordCheckpointAndContinue("notices and widgets");

	private readonly ShelfThumbnailCache _shelfThumbnailCache = new ShelfThumbnailCache();

	private readonly RedrawRequest _redraw = new();

	private volatile bool _renderLoopRunning = true;

	private string _shutdownReason = "";

	public bool OpenSettingsOnStartup { get; set; }

	private double _displayRebuildAt;

	private double _displayRetryDelay;

	private int _displayRebuildFailures;

	private readonly ScreenLayoutCache _islandScreenFacts = new ScreenLayoutCache();

	private VolumeKeyHook? _volumeKeyHook;

	private readonly bool _profileMediaServices = StartupProfiler.RecordCheckpointAndContinue("music app, thumbnails and the rest to here");

	private double _nextLayoutRefreshAt;

	private ProcessRuleSet _processRuleSet = global::Glimbar.Core.Security.ProcessRuleSet.Empty;

	private IReadOnlyList<AppRule>? _appRules;

	private CardPanel _lastCardPanel;

	private readonly RuntimeSettingsStore _settingsStore;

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

	private bool _captureWarningShown;

	private ScreenColor _screenColour;

	private string _lastNightLightWarningApp = "";

	private double _nextNightLightWarningAt;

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

	private bool _nightLightEnabled;

	private bool _nightLightAvailable;

	private bool _controlsFocusAssist;

	private bool _focusAssistAvailable;

	private string _powerModeText = "";

	private bool _callPreview;

	private string _audioOutputName = "";

	private double _nextAudioRefreshAt;

	private double _nextControlRefreshAt;

	private DevicePickerState _devicePickerState = DevicePickerState.Empty;

	private CardPanel _devicePickerCardPanel = CardPanel.Call;

	private double _nextBrightnessRefreshAt;

	private IslandWindow? _brightnessDragWindow;

	private double _nextClipboardPruneAt;

	private string _audioInputName = "";

	private IReadOnlyList<AudioOutput> _currentAudioOutputs = Array.Empty<AudioOutput>();

	private IReadOnlyList<AudioOutput> _availableAudioOutputs = Array.Empty<AudioOutput>();

	private int _audioOutputRefreshPending;

	private (bool On, double Fps, bool Frozen) _fpsCounterState;

	private static readonly bool CaptureGlassSnapshot = Environment.GetEnvironmentVariable("GLIMBAR_GLASS_SNAPSHOT") == "1";

	private double _nextOverlayModuleCheckAt;

	private int _overlayModuleScanPending;

	private readonly HashSet<string> _detectedOverlayModules = new HashSet<string>();

	private static readonly AppDirectories AppLocations;

	private LockState? _lastLockState;

	private double _nextLockKeyCheckAt;

	private readonly byte[] _keyboardStateBuffer = new byte[256];

	private LockChange _lastLockChange;

	private static readonly bool TraceMemory;

	private double _nextMemoryDiagnosticAt;

	private int _previousGen0Collections;

	private int _previousGen2Collections;

	private long _previousCaptureFrames;

	private volatile int _selectedHudNoticeIndex = -1;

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

	private ((long Keyboard, string Language) Key, string Text)? _keyboardLayoutCache;

	private static readonly int QuickSettingsWindowsBuild;

	private int _quickVolumeWheelRemainder;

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

	private bool _focusAssistEnabled;

	private double _focusAssistCheckedAt = double.NegativeInfinity;

	private long _keyboardLayoutId;
	private bool _keyboardShowInputRegion = true;
	private bool? _keyboardInputChineseMode;

	private double _keyboardLayoutCheckedAt = double.NegativeInfinity;

	private long[] _keyboardLoadedLayouts = Array.Empty<long>();

	private double _nextKeyboardLayoutsRefreshAt = double.NegativeInfinity;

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

	private bool _hasRenderedIsland;

	private bool _hasRenderedPrimaryTaskbar;

	private static readonly bool TraceRenderLoop;

	private bool _cardWarmUpWindowReady
	{
		get => _cardWarmUp.WindowReady;
		set => _cardWarmUp.WindowReady = value;
	}

	private bool _panelWidgetExtrasValid;
	private AppSettings? _panelWidgetExtrasSettings;
	private TimeSpan _panelWidgetExtrasOffset;
	private SKImage? _panelWidgetExtrasPhoto;
	private string _panelWidgetExtrasPhotoStatus = "";
	private IReadOnlyList<BluetoothDeviceInfo>? _panelWidgetExtrasDevices;
	private RatesSnapshot? _panelWidgetExtrasRates;
	private IReadOnlyList<SiteStatus>? _panelWidgetExtrasSites;
	private PingStats? _panelWidgetExtrasPing;
	private string _panelWidgetExtrasPingHost = "";
	private AppTimeLog? _panelWidgetExtrasScreen;
	private WidgetExtras _panelWidgetExtras;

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

	private TaskbarScene? ActiveTaskbarScene => GetTaskbarScene(ActiveTaskbarOverlay);

	private TaskbarOverlayController? ActiveTaskbarOverlay => _lastTaskbarOverlay ?? _primaryTaskbarOverlay;

	public IslandController()
	{
		DemoCoordinator demo = null!;
		_settingsStore = new RuntimeSettingsStore(RuntimeSettingsStore.LoadStartupSettings(), OnSettingsSaveFailed);
		_hud = new HudCoordinator(
			() => _settings,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			InvalidateIsland,
			() => _redraw.Request(),
			PostToMainThread);
		_focus = new FocusTimerCoordinator(
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			ForEachCardPanel,
			InvalidateWidgetTileCache,
			InvalidateIsland,
			_hud.Show,
			QueueSettingsEdit,
			_islandMetrics.BatteryHudSeconds);
		_notifications = new NotificationCoordinator(
			() => _settings,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			_islandMetrics.HudSeconds,
			_islandMetrics.NotificationSeconds,
			() => _islandWindows,
			_hud,
			InvalidateIsland,
			AddIncomingShelfFile,
			() => OpenRecordingLauncher(IslandWindow),
			GetCaptureGlassWarning,
			PostToMainThread);
		_snowSimulation = new SnowSimulation(() => WindowServices.Widgets.RefreshWidgetTopmost(), hwnd => WindowServices.Widgets.IsOwnedTileWindow(hwnd));
		_media = new MediaCoordinator(
			() => _settings,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			() => _islandWindows,
			() => _redraw.Request(),
			InvalidateIsland,
			QueueSettingsEdit,
			UpdateIdleMediaState,
			() =>
			{
				if (_taskbarScene is { } scene) scene.Extras.Artwork = null;
				foreach (var secondary in _taskbarScenesByOverlay.Values) secondary.Extras.Artwork = null;
			},
			HasOpenMediaPanel,
			() => _focus.IsActive(),
			() => _audioOutputService.VolumeSnapshot,
			() => _audioOutputService.QueueMuteToggle(),
			ScheduleSettledRedraw,
			() => _notifications.GetHoveredNotice() is not null,
			enabled => _globalHotkeyService.SetDeleteHotkeyEnabled(enabled));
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
			(title, message, glyph) => _notifications.Show(title, message, null, 0f, glyph),
			notification => _notifications.Enqueue(notification),
			(seconds, title) => _hud.Show(HudKind.Reminder, seconds, title),
			nowSeconds => _hud.CanShowReminder(nowSeconds),
			_hud.ClearReminder,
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
			(title, body, action) => _notifications.Show(title, body, action, 8f, NoticeGlyph.Download),
			OpenSettingsSection);
		_onboarding = new OnboardingCoordinator(
			() => _settings,
			() => OpenSettingsOnStartup,
			() => demo.Mode,
			() =>
			{
				_settingsStore.Replace(_settings with { HasSeenWelcome = true });
			},
			action => _hud.RunAfterDelay(1500, action),
			PostToMainThread,
			CreateSettingsContext,
			QueueSettingsEdit,
			() =>
			{
				foreach (IslandWindow window in _islandWindows)
					window.SetHidden(true);
				foreach (TaskbarOverlayController bar in GetTaskbarOverlays())
					bar.SetTourHidden(true);
				_hud.Hide();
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
			(title, message, glyph) => _notifications.Show(title, message, null, 0f, glyph),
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
			_focus.Toggle,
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
			item => _notifications.Enqueue(item),
			(item, onClick) => _notifications.EnqueueHudNotice(item, onClick),
			device => _connectedBluetoothDevice = device,
			_hud.Show,
			_hud.RunAfterDelay,
			PostToMainThread);
		_demo = demo;
		_agents = new AgentsCoordinator(
			() => _settings,
			() => _demo.Mode == "agents",
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			() => _islandMetrics.NotificationSeconds,
			PostToMainThread,
			InvalidateIsland,
			(title, body, onClick, seconds, glyph) => _notifications.Show(title, body, onClick, seconds, glyph),
			WindowServices.TextEditor.ShowTextInputDialog);
		_wallpaper = new WallpaperCoordinator(
			() => _settings,
			HasVisibleFullscreenIsland,
			HasForegroundFullscreenContent,
			() => _hasRenderedIsland,
			() => _primaryTaskbarOverlay is { } taskbar && !taskbar.IsHidden() && !_hasRenderedPrimaryTaskbar,
			() => IsCardWarmUpStarted,
			TrimWorkingSet,
			InvalidateIsland,
			text => WindowServices.Settings.WallpaperStatusText = text,
			TraceRenderLoop);
		_panelContent = new PanelContentCache(
			_clipboardHistoryStore,
			_calendarSubscriptionService,
			_shelfThumbnailCache,
			_pinnedAppLauncher,
			_screenRecorder,
			_captureLibraryWatcher,
			CreateDemoCalendarEvents);
		_panelCoordinator = new PanelCoordinator(
			() => _settings,
			_islandWindows,
			_shelfService,
			_audioOutputService,
			_displayBrightnessController,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			() => _redraw.Request(),
			InvalidateIsland,
			_ => _media.NoteMusicVolumeActivity(),
			_notifications,
			() => _clipboardScroll,
			offset => _clipboardScroll = offset,
			SetNightLightStrength,
			window => _brightnessDragWindow = window,
			() => _hud.IsShowing(HudKind.Notification),
			_proxyCoordinator.HandleWheel,
			_proxyCoordinator.ResetNodeList,
			_proxyCoordinator.ScrollNodes,
			ScrollControlList,
			AccumulateCaptureWheel,
			_agents.ScrollPanel,
			() => _selectedHudNoticeIndex,
			index => _selectedHudNoticeIndex = index,
			() => _tileBoard.Count > 0,
			enabled => ForEachCardPanel(cardPanel => cardPanel.SetTilesEnabled(enabled)),
			panel => IslandWindow.PanelController.SelectPanel(panel),
			() => _demo.Mode,
			() => { _callPreview = true; },
			seconds => IslandWindow.SetOpenWithGracePeriod(true, seconds, "the demo"));
		var controlClicks = new PanelControlClickHandler(
			OpenControlList,
			ActivateControlRow,
			CloseControlList,
			OpenControlSettings,
			SelectPowerPlanRow,
			enabled => _nightLightEnabled = enabled,
			enabled => _controlsFocusAssist = enabled,
			_audioOutputService.QueueMuteToggle,
			_bluetoothRadioController.TogglePower,
			_wifiRadioController.TogglePower,
			text => _powerModeText = text,
			_notifications.Show,
			InvalidateIsland);
		var callClicks = new PanelCallClickHandler(
			reason => _audioSessionMonitor.RequestMuteToggle(reason),
			panel => _devicePickerCardPanel = panel,
			ToggleDevicePicker,
			SelectAudioDevice,
			() => _devicePickerState = DevicePickerState.Empty,
			() => _callPreview,
			preview => _callPreview = preview,
			InvalidateIsland,
			() => _calendarEvents,
			OpenPath,
			_microphoneTest,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			until => _micTestUntil = until,
			_notifications.Show);
		_panelClicks = new PanelClickRouter(
			_panelCoordinator,
			() => _uptimeStopwatch.Elapsed.TotalSeconds,
			() => _redraw.Request(),
			_proxyCoordinator.ResetNodeList,
			_proxyCoordinator.ScrollNodes,
			_proxyCoordinator.HandleClick,
			OpenSettingsSection,
			_media.HandleClick,
			HandleShelfClick,
			HandleClipboardClick,
			_notifications.ActivateHudNotice,
			_notifications.HandleClick,
			_notifications.Clear,
			HandleTimerClick,
			HandleWidgetClick,
			hit => _reminders.HandleClick(hit),
			_agents.HandlePanelHit,
			SetPinnedAppSlot,
			HandleCapturePanelHit,
			controlClicks.HandleControlClick,
			callClicks.HandleCallClick,
			SwitchCaptureKind,
			() => _screenRecorder.IsRecording(),
			ToggleScreenRecording,
			window => OpenRecordingLauncher(window));
		_cardWarmUp = new CardWarmUpCoordinator(
			() => _settings,
			IsLowEndHardware,
			IsWallpaperRevealBlocked,
			() => _hud.VisibleUntil,
			_islandWindows,
			CollectGarbageNow,
			TrimWorkingSet,
			GetEnabledWidgetTiles,
			_islandMetrics,
			BuildPanelContent,
			() => new HudContent(_hud.Kind, _audioOutputService.VolumeSnapshot, _powerStatusMonitor.Snapshot,
				_displayBrightnessController.Snapshot, _connectedBluetoothDevice, _notifications.CurrentHudNotification, _hud.Message, _screenColour),
			() => _mediaSession.Snapshot,
			() => _mediaArtwork,
			photosFolder => PhotoFolderLoader.LoadNextPhotoIfDue(true, photosFolder),
			TraceRenderLoop);
	}

	private static void OpenPath(string path) => NotificationCoordinator.OpenPath(path);
	private bool IsCardWarmUpStarted => _cardWarmUp.Started;

	private bool IsWallpaperRevealBlocked(double nowSeconds) => _wallpaper.IsRevealBlocked(nowSeconds);

	private PanelContent BuildPanelContent(double nowSeconds)
	{
		_proxyCoordinator.RefreshRelevance();
		var now = DateTimeOffset.Now;
		var shelfItems = _shelfService.Items;
		if (!ReferenceEquals(shelfItems, _shelfItems))
			_shelfItems = shelfItems;
		_clipboardEntries = _panelContent.EnsureClipboardSnapshot(GetVisibleClipboardEntries(), _clipboardEntries);
		var notices = _notifications.UpdatePanelNotices();
		_calendarEvents = _panelContent.GetCalendarEvents(now, _demo.Mode, _calendarEvents);
		bool fullscreen = false;
		foreach (IslandWindow window in _islandWindows)
		{
			if (window.IsFullscreenOrGame)
			{
				fullscreen = true;
				break;
			}
		}
		var call = BuildCallState(nowSeconds);
		var quotes = _priceTicker?.GetQuotes() ?? Array.Empty<Quote>();
		bool recording = _screenRecorder.IsRecording();
		return _panelContent.Build(new PanelContentInputs
		{
			NowSeconds = nowSeconds,
			Now = now,
			Settings = _settings,
			DemoMode = _demo.Mode,
			Timer = _focus.Timer,
			ShelfItems = _shelfItems,
			ShelfDragOver = _shelfService.IsDragOver,
			ShelfScroll = _panelCoordinator.ShelfScroll,
			ClipboardEntries = _clipboardEntries,
			ClipboardScroll = _clipboardScroll,
			ClipboardCurrent = _clipboardHistoryStore.CurrentEntryKey,
			ClipboardCopied = nowSeconds < _clipboardFeedbackUntil ? _copiedClipboardText : null,
			ClipboardFilter = _clipFilter,
			Notices = notices,
			NoticesScroll = _notifications.ScrollOffset,
			NoticeFronts = _notifications.NoticeFronts,
			NoticeExpanded = _notifications.NoticeExpanded,
			SelectedNotice = _notifications.SelectedNotice,
			Events = _calendarEvents,
			Weather = _weatherService.WeatherSnapshot,
			Reminders = _reminders.GetPanelState(now),
			Stats = _systemStatsReader.Current,
			Widgets = GetEnabledWidgetTiles(_settings),
			Fps = fullscreen ? _fpsCounterPermission.GetSmoothedFps() : null,
			FrameTimes = fullscreen && _settings.OverlayFrametime ? _fpsCounterPermission.FrameTimes : null,
			OverlayItems = _settings.OverlayItems,
			Call = call,
			RecordingActive = recording || DemoEnvironment.Recording,
			RecordingStartedSeconds = recording ? _screenRecorder.StartTimeSeconds : 0,
			Ticker = quotes,
			PriceTicker = _priceTicker,
			Tiles = _tileBoard.Tiles,
			Phone = _demo.Mode == "phone" ? _phoneShare.DemoState with { Receiving = _phoneShare.Receiving } : _phoneShare.GetShareState(),
			Controls = BuildControlsState(),
			Downloads = _downloadFolderWatcher.ActiveDownloads,
			DownloadsActive = _downloadFolderWatcher.HasActiveDownloads(),
			TaskbarWindows = _taskbarShellHost?.ShellState.Windows,
			Exports = _exportFolderWatcher.ActiveExports,
			Privacy = _privacyConsentMonitor.Snapshot,
			PrivacyApps = _settings.ShowPrivacyIndicator ? _privacyConsentMonitor.FilteredSensorUses : null,
			CameraFrame = _cameraCaptureService.CameraFrame,
			CameraState = _cameraCaptureService.State,
			CallPreview = _callPreview,
			Picker = _devicePickerState,
			ControlListKind = _controlListKind,
			ControlListRows = _controlDisplayRows,
			ControlListMessage = _controlListMessage,
			ControlListScroll = _controlListScroll,
			Agents = _agents.GetPanelState(),
			Extras = BuildWidgetExtras(now),
			ShelfSelect = _shelfSelection,
			Proxy = _demo.Mode == "proxy" ? ProxyCoordinator.CreateDemoSnapshot(nowSeconds) : _proxyCoordinator.Snapshot,
			ProxyListOpen = _proxyCoordinator.NodeListOpen,
			ProxyScroll = _proxyCoordinator.NodeScroll
		});
	}

	private ControlsState BuildControlsState() => new(
		Brightness: _displayBrightnessController.Snapshot,
		Volume: _audioOutputService.VolumeSnapshot,
		NightLight: _nightLightEnabled,
		NightLightAvailable: _nightLightAvailable,
		Bluetooth: _bluetoothRadioController.IsOn,
		BluetoothAvailable: _bluetoothRadioController.IsAvailable,
		WiFi: _wifiRadioController.IsOn,
		WiFiAvailable: _wifiRadioController.IsAvailable,
		FocusAssist: _controlsFocusAssist,
		FocusAssistAvailable: _focusAssistAvailable,
		Power: _powerStatusMonitor.Snapshot,
		PowerMode: _powerModeText,
		BatteryDetail: GetBatteryTimeText(),
		Tiles: BuildControlTiles(),
		OutputName: _audioOutputName,
		InputName: _audioInputName,
		Mic: _audioSessionMonitor.MicSnapshot,
		NightLightStrength: _nightLightStrength,
		Plans: _selectedPowerPlanRow);

	private void HandleIslandClick(IslandWindow window, Hit hit, float x, float y) => _panelClicks.HandleIslandClick(window, hit, x, y);

	private void HandlePointerDrag(IslandWindow window, Hit hit, float x, float y) => _panelCoordinator.HandlePointerDrag(window, hit, x, y);

	private void HandleIslandMouseWheel(IslandWindow window, int delta) => _panelCoordinator.HandleIslandMouseWheel(window, delta);

	private void HandleIslandWheelScroll(IslandWindow window, int delta) => _panelCoordinator.HandleIslandWheelScroll(window, delta);

	private void ScheduleSettledRedraw() => _panelCoordinator.ScheduleSettledRedraw();

	private void EnsureIslandOnTop(IslandWindow window) => PanelCoordinator.EnsureIslandOnTop(window);

	private void OpenPendingCardPanel() => _panelCoordinator.OpenPendingCardPanel();

	private bool IsCardWarmUpActive(double nowSeconds) => _cardWarmUp.IsActive(nowSeconds);

	private void WarmUpCardPanels(double nowSeconds, bool anyWindowDirty, bool anyWindowBusy) => _cardWarmUp.WarmUpCardPanels(nowSeconds, anyWindowDirty, anyWindowBusy);

	private void WarmUpSingleCardPanel(double nowSeconds, IslandWindow? window) => _cardWarmUp.WarmUpSingleCardPanel(nowSeconds, window);

	private void ReleaseWarmUpSessions() => _cardWarmUp.Dispose();

	private DateOnly? GetPanelCountdownDate(AppSettings settings) => _panelContent.GetCountdownDate(settings);

	static IslandController()
	{
		AppLocations = new AppDirectories(Environment.GetFolderPath(Environment.SpecialFolder.Windows), AppContext.BaseDirectory, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
		TraceMemory = Environment.GetEnvironmentVariable("GLIMBAR_MEM_DEBUG") == "1";
		QuickSettingsWindowsBuild = ((Environment.GetEnvironmentVariable("GLIMBAR_TEST_WINDOWS10_QUICK") == "1") ? 19045 : Environment.OSVersion.Version.Build);
		WindowTitleBuffer = new char[64];
		WindowClassBuffer = new char[32];
		TraceRenderLoop = Environment.GetEnvironmentVariable("GLIMBAR_LOOP_DEBUG") == "1";
		_widgetBaseScale = ((float.TryParse(Environment.GetEnvironmentVariable("GLIMBAR_DESKTOP_ZOOM"), NumberStyles.Float, CultureInfo.InvariantCulture, out var result) && result > 0.5f && result < 4f) ? result : 1.25f);
	}
}
