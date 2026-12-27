using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Threading;
using ManagedShell.AppBar;
using ManagedShell.WindowsTasks;
using ManagedShell.WindowsTray;
using Glimbar.App;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class TaskbarShellHost : IDisposable
{
	private readonly TaskbarShellServices _services;
	private readonly Dispatcher _dispatcher;
	private int _iconSize;
	private NotificationArea? _notificationArea;
	private AppBarManager? _appBarManager;
	private bool _stopped;

	private volatile ShellState _state = ShellState.Empty;
	private volatile IReadOnlyList<PinnedApp> _pinnedApps = Array.Empty<PinnedApp>();
	private volatile bool _pinsReceived;

	private TrayService? _trayService;
	private ExplorerTrayService? _explorerTrayService;
	private DispatcherTimer? _trayStartTimer;
	private (SKRectI Rect, IslandSide Edge)? _trayPlacement;
	private bool _suspended;
	private (nint Window, bool ShowTray) _lastMenuInput;

	private static readonly string WindowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
	private static readonly Dictionary<string, string> TrayLaunchOverrides = new(StringComparer.OrdinalIgnoreCase)
	{
		["SecurityHealthSystray.exe"] = "windowsdefender:"
	};

	private bool _disposeRequested;
	private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(3L);

	private readonly Dictionary<string, bool> _networkPathCache = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
	private readonly HashSet<string> _pendingNetworkIcons = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
	private BlockingCollection<(string Key, string Source, int Small, int Large)>? _networkIconQueue;
	private Thread? _networkIconWorker;

	private static readonly HashSet<Guid> QuickSettingsIconIds = new HashSet<Guid>
	{
		new Guid("7820ae74-23e3-4229-82c1-e41cb67d5b9c"),
		new Guid("7820ae73-23e3-4229-82c1-e41cb67d5b9c"),
		new Guid("7820ae75-23e3-4229-82c1-e41cb67d5b9c")
	};

	private readonly Dictionary<string, SKImage?> _icons = new();
	private WallpaperImageCache _pendingIcons = new();
	private WallpaperImageCache _iconsToRefresh = new();
	private readonly Dictionary<string, SKImage?> _largeIcons = new();
	private WallpaperImageCache _pendingLargeIcons = new();
	private readonly TaskbarIconRetryGate _iconRetryGate = new();
	private readonly HashSet<string> _extractedSources = new HashSet<string>();
	private int _iconVersion;
	private int _publishedIconVersion = -1;
	private readonly long _startedAt = Stopwatch.GetTimestamp();
	private int _diskIconCount;
	private int _shellIconCount;
	private bool _loggedInitialLoad;
	private bool _iconLoadScheduled;
	private readonly ConditionalWeakTable<ImageSource, SKImage> _bitmapCache = new();

	private DispatcherTimer? _refreshTimer;
	private IReadOnlyList<PinnedApp>? _publishedPins;
	private TrayIconVisibilitySnapshot _trayVisibility = new(new HashSet<string>(), new Dictionary<string, int>());
	private long _lastTrayVisibilityRefreshMs = Environment.TickCount64;
	private readonly List<RegistryWatch> _trayVisibilityWatches = new();
	private volatile bool _trayVisibilityDirty;
	private bool _trayVisibilityWatchAvailable;
	private readonly Dictionary<nint, string> _windowTitles = new Dictionary<nint, string>();
	private readonly Dictionary<string, bool> _fileExistence = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

	private static readonly bool TraceActiveWindow = Environment.GetEnvironmentVariable("GLIMBAR_TEST_RING_INJECTED") == "1";
	private nint _lastLoggedActiveWindow;
	private static readonly IReadOnlyDictionary<nint, SKImage> EmptyWindowBadges = new Dictionary<nint, SKImage>();
	private readonly StoreBadgeReader? _storeBadgeReader;
	private bool _loggedOverlayIcons;
	private readonly HashSet<(string? Path, int Width, int Height)> _loggedTraySizes = new();
	private const int MaxTraySizeLogs = 60;
	private readonly ConditionalWeakTable<NotifyIcon, TrayEntry> _trayEntries = new();

	private readonly Dictionary<string, int> _blankIconRetries = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
	private static readonly TimeSpan IconRetryDelay = TimeSpan.FromSeconds(30L);
	private readonly Dictionary<string, string> _resolvedLaunchPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
	private readonly Dictionary<string, bool> _shellIconAvailability = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
	private readonly Dictionary<uint, string?> _processAppIds = new();

	private DispatcherTimer? _trayCheckTimer;
	private int _trayCheckAttempt;
	private DispatcherTimer? _missingIconsTimer;
	private int _missingIconsAttempt;
	private DispatcherTimer? _explorerTrayRefreshTimer;
	private int _explorerTrayRefreshAttempt;
	private int _explorerImportSeen;
	private bool _explorerImportChanged;
	private readonly Dictionary<string, (nint Icon, string Title, uint Callback, uint Version, int State)> _explorerTraySnapshots = new(StringComparer.Ordinal);
	private readonly HashSet<string> _explorerImportSeenKeys = new(StringComparer.Ordinal);
	private static readonly TrayClickSettingsStore TrayClickSettings = new TrayClickSettingsStore();
	private static readonly TimeSpan TrayReregisterInterval = TimeSpan.FromSeconds(2L);
	private static readonly TimeSpan TrayClickRetryDelay = TimeSpan.FromMilliseconds(600L);
	private readonly Dictionary<nint, DateTime> _trayReregisterTimes = new Dictionary<nint, DateTime>();
	private readonly Dictionary<NotifyIcon, byte[]> _restoredTrayIcons = new(ReferenceEqualityComparer.Instance);
	private bool _reconcilingTray;
	private readonly HashSet<nint> _unknownTrayProcesses = new HashSet<nint>();

	private readonly HashSet<INotifyPropertyChanged> _observedItems = new(ReferenceEqualityComparer.Instance);
	private DispatcherTimer? _changeTimer;
	private readonly TaskbarShellRefreshGate _changeRefreshGate = new();

	public event Action? ShellStateChanged;
	public event Action<string>? TrayAppLaunchRequested;
	public ShellState ShellState => _state;
	internal bool NativeTaskbar { get; }

	public TaskbarShellHost(int iconSize, TaskbarShellServices services, bool nativeTaskbar = false)
	{
		_iconSize = iconSize;
		_services = services;
		_dispatcher = services.Dispatcher;
		NativeTaskbar = nativeTaskbar;
		if (nativeTaskbar)
		{
			_pinsReceived = true;
			PostToShellDispatcher(InitializeShellIntegration);
		}
		else
		{
			_storeBadgeReader = new StoreBadgeReader();
			_storeBadgeReader.Changed += OnStoreBadgesChanged;
			PostToShellDispatcher(ScheduleShellInitialization);
		}
	}

	// The frame loop already tracks focus. Publish only transitions, never a second
	// task-window enumeration or foreground polling loop for a standalone menu.
	internal void SetForegroundWindow(nint hwnd, bool showTray)
	{
		if (!NativeTaskbar || _lastMenuInput == (hwnd, showTray)) return;
		if (hwnd != _lastMenuInput.Window) QueueMenuForeground(hwnd);
		if (showTray != _lastMenuInput.ShowTray)
			PostToShellDispatcher(showTray ? StartMenuTray : StopMenuTray);
		_lastMenuInput = (hwnd, showTray);
	}

	private void QueueMenuForeground(nint hwnd)
	{
		PostToShellDispatcher(() =>
		{
			if (_stopped) return;
			// The foreground slot also exposes window actions. Never offer them for
			// Explorer's desktop, system surfaces, or Glimbar's own popup windows.
			bool app = hwnd != 0 && !IsOwnWindow(hwnd) && !TaskbarDesktopMinimizer.IsDesktopShellWindow(hwnd);
			_services.SetMenuForeground(app ? hwnd : 0);
		});
	}

	private Tasks? ShellTasks => _services.Tasks;
	private TaskbandCallRelay? TaskbandRelay => _services.TaskbandRelay;

	private void ScheduleShellInitialization()
	{
		if (_stopped)
		{
			return;
		}
		RefreshShellState();
		PostToShellDispatcher(InitializeShellIntegration);
	}

	private void InitializeShellIntegration()
	{
		if (_stopped)
		{
			return;
		}
		try
		{
			_services.InitializeShellIntegration(NativeTaskbar).GroupedWindows.CollectionChanged += OnTaskbarCollectionChanged;
			// Tasks enumerated the windows that were already open while it started, before its
			// collection could be watched. The refresh that ran ahead of Tasks saw none of them
			// and cleared the window flag, so read the window list again now that it exists.
			_windowsDirty = true;
			UpdateSubscriptions();
			RefreshTaskbarWindowPlacement();
			if (!NativeTaskbar) StartTrayVisibilityWatch();
			RefreshShellState();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: ManagedShell would not start: " + exception);
			return;
		}
		if (!NativeTaskbar) ScheduleNotificationAreaStart();
	}

	private void PostToShellDispatcher(Action callback, DispatcherPriority priority = DispatcherPriority.Normal)
	{
		if (_dispatcher.HasShutdownStarted) return;
		try
		{
			_dispatcher.BeginInvoke(priority, callback);
		}
		catch (InvalidOperationException exception)
		{
			// Shutdown can race the post. Shell callbacks must stay on the shell thread.
			if (!_dispatcher.HasShutdownStarted)
				AppLogger.Log($"Taskbar: could not queue shell work: {exception.Message}");
		}
	}

	public void Dispose()
	{
		if (_disposeRequested)
		{
			return;
		}
		_disposeRequested = true;
		try
		{
			if (_dispatcher.InvokeAsync(DisposeShellResources).Wait(ShutdownTimeout) != DispatcherOperationStatus.Completed)
			{
				AppLogger.Log("Taskbar: the shell thread did not let the tray go in time");
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: letting the tray go: " + exception.Message);
		}
	}

	private void DisposeShellResources()
	{
		_stopped = true;
		StopNetworkIconWorker();
		if (_storeBadgeReader != null)
		{
			_storeBadgeReader.Changed -= OnStoreBadgesChanged;
			_storeBadgeReader.Dispose();
		}
		StopRefreshTimer();
		_refreshTimer = null;
		_trayStartTimer?.Stop();
		_trayStartTimer = null;
		StopTrayCheck();
		StopMissingIconScan();
		StopExplorerTrayRefresh();
		StopTrayVisibilityWatch();
		if (ShellTasks != null)
		{
			ShellTasks.GroupedWindows.CollectionChanged -= OnTaskbarCollectionChanged;
		}
		if (_notificationArea != null)
		{
			_notificationArea.TrayIcons.CollectionChanged -= OnTaskbarCollectionChanged;
		}
		ClearSubscriptions();
		_appBarManager?.Dispose();
		if (_notificationArea != null)
		{
			ReleaseNotificationArea(_notificationArea);
		}
		_appBarManager = null;
		_notificationArea = null;
		_trayService = null;
		_explorerTrayService = null;
		_restoredTrayIcons.Clear();
		_explorerTraySnapshots.Clear();
		_explorerImportSeenKeys.Clear();
		_services.ReleaseShellIntegration(NativeTaskbar);
	}
}
