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
	private static readonly object DispatcherLock = new object();
	private static Dispatcher? s_shellDispatcher;
	private static Tasks? s_tasks;
	private static TaskbandCallRelay? s_taskbandRelay;

	private readonly Dispatcher _dispatcher;
	private readonly int _iconSize;
	private NotificationArea? _notificationArea;
	private AppBarManager? _appBarManager;
	private bool _stopped;

	private volatile ShellState _state = ShellState.Empty;
	private volatile IReadOnlyList<PinnedApp> _pinnedApps = Array.Empty<PinnedApp>();
	private volatile bool _pinsReceived;

	private static readonly object TrayAnnouncementLock = new object();
	private static double? s_lastAnnouncementSeconds;
	private static bool s_announcementLoaded;
	private TrayService? _trayService;
	private DispatcherTimer? _trayStartTimer;
	private (SKRectI Rect, IslandSide Edge)? _trayPlacement;
	private bool _suspended;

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
	private readonly WallpaperImageCache _pendingIcons = new WallpaperImageCache();
	private readonly WallpaperImageCache _iconsToRefresh = new WallpaperImageCache();
	private readonly Dictionary<string, SKImage?> _largeIcons = new();
	private readonly WallpaperImageCache _pendingLargeIcons = new WallpaperImageCache();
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
	private TrayIconVisibilitySnapshot _trayVisibility = TrayIconVisibilityReader.Read();
	private long _lastTrayVisibilityRefreshMs = Environment.TickCount64;
	private readonly List<RegistryWatch> _trayVisibilityWatches = new();
	private volatile bool _trayVisibilityDirty;
	private bool _trayVisibilityWatchAvailable;
	private readonly Dictionary<nint, string> _windowTitles = new Dictionary<nint, string>();
	private readonly Dictionary<string, bool> _fileExistence = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

	private static readonly bool TraceActiveWindow = Environment.GetEnvironmentVariable("GLIMBAR_TEST_RING_INJECTED") == "1";
	private nint _lastLoggedActiveWindow;
	private static readonly IReadOnlyDictionary<nint, SKImage> EmptyWindowBadges = new Dictionary<nint, SKImage>();
	private readonly StoreBadgeReader _storeBadgeReader = new StoreBadgeReader();
	private bool _loggedOverlayIcons;
	private readonly HashSet<string> _loggedTraySizes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
	private const int MaxTraySizeLogs = 60;
	private readonly Dictionary<string, string> _trayDiagnostics = new Dictionary<string, string>();

	private readonly Dictionary<string, int> _blankIconRetries = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
	private static readonly TimeSpan IconRetryDelay = TimeSpan.FromSeconds(30L);
	private readonly Dictionary<string, string> _resolvedLaunchPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
	private readonly Dictionary<string, bool> _shellIconAvailability = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
	private readonly Dictionary<uint, string?> _processAppIds = new();

	private DispatcherTimer? _trayCheckTimer;
	private int _trayCheckAttempt;
	private DispatcherTimer? _missingIconsTimer;
	private int _missingIconsAttempt;
	private static readonly TrayClickSettingsStore TrayClickSettings = new TrayClickSettingsStore();
	private static readonly TimeSpan TrayReregisterInterval = TimeSpan.FromSeconds(2L);
	private static readonly TimeSpan TrayClickRetryDelay = TimeSpan.FromMilliseconds(600L);
	private readonly Dictionary<nint, DateTime> _trayReregisterTimes = new Dictionary<nint, DateTime>();
	private bool _reconcilingTray;
	private readonly HashSet<nint> _unknownTrayProcesses = new HashSet<nint>();

	private readonly HashSet<INotifyPropertyChanged> _observedItems = new HashSet<INotifyPropertyChanged>();
	private DispatcherTimer? _changeTimer;
	private readonly TaskbarShellRefreshGate _changeRefreshGate = new();

	public event Action? ShellStateChanged;
	public event Action<string>? TrayAppLaunchRequested;
	public ShellState ShellState => _state;

	public TaskbarShellHost(int iconSize)
	{
		_iconSize = iconSize;
		_dispatcher = GetOrCreateShellDispatcher();
		_storeBadgeReader.Changed += OnStoreBadgesChanged;
		_dispatcher.BeginInvoke(new Action(ScheduleShellInitialization));
	}

	private static Dispatcher GetOrCreateShellDispatcher()
	{
		lock (DispatcherLock)
		{
			if (s_shellDispatcher != null)
			{
				return s_shellDispatcher;
			}
			var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
			Thread thread = new Thread(() =>
			{
				Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
				dispatcher.UnhandledException += static (_, unhandledException) =>
				{
					AppLogger.Log("Shell thread: " + unhandledException.Exception);
					unhandledException.Handled = true;
				};
				ready.SetResult(dispatcher);
				Dispatcher.Run();
			});
			thread.IsBackground = true;
			thread.Name = "Glimbar shell";
			thread.SetApartmentState(ApartmentState.STA);
			thread.Start();
			return s_shellDispatcher = ready.Task.GetAwaiter().GetResult();
		}
	}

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
			if (s_tasks == null)
			{
				s_tasks = CreateInitializedTasks();
			}
			if (s_taskbandRelay == null)
			{
				s_taskbandRelay = TaskbandCallRelay.Create();
			}
			s_taskbandRelay?.RefreshTaskband();
			s_tasks.GroupedWindows.CollectionChanged += OnTaskbarCollectionChanged;
			UpdateSubscriptions();
			RefreshTaskbarWindowPlacement();
			StartTrayVisibilityWatch();
			RefreshShellState();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: ManagedShell would not start: " + exception);
			return;
		}
		ScheduleNotificationAreaStart();
	}

	public int GetIconSize()
	{
		return _iconSize;
	}

	private static Tasks CreateInitializedTasks()
	{
		Tasks tasks = new Tasks(new TasksService());
		tasks.Initialize();
		return tasks;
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
		_storeBadgeReader.Changed -= OnStoreBadgesChanged;
		_storeBadgeReader.Dispose();
		StopRefreshTimer();
		_refreshTimer = null;
		_trayStartTimer?.Stop();
		_trayStartTimer = null;
		StopTrayCheck();
		StopMissingIconScan();
		foreach (RegistryWatch watch in _trayVisibilityWatches)
		{
			watch.Dispose();
		}
		_trayVisibilityWatches.Clear();
		if (s_tasks != null)
		{
			s_tasks.GroupedWindows.CollectionChanged -= OnTaskbarCollectionChanged;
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
	}
}
