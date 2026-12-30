using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ManagedShell.WindowsTasks;
using ManagedShell.WindowsTray;
using Glimbar.App;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class TaskbarShellHost
{
	private const long FullShellRefreshIntervalMs = 300000L;
	private const long WindowLivenessCheckIntervalMs = 1000L;
	// Tray collection changes and the registry watch drive refreshes; these are fallbacks.
	private const long TrayReconcileIntervalMs = 300000L;
	private const long TrayVisibilityWatchIntervalMs = 300000L;
	private const long TrayVisibilityFallbackIntervalMs = 5000L;
	private const int MetadataCacheLimit = 512;
	private const int ChangeDelayMilliseconds = 40;
	private int _bitmapReadFailures;
	private bool _windowsDirty = true;
	private bool _trayDirty = true;
	private bool _reconcileTrayDue = true;
	private long _nextFullShellRefreshAt;
	private long _nextWindowLivenessCheckAt;
	private long _nextTrayReconcileAt;
	private long _nextIconRetryAt = long.MaxValue;
	private long _refreshDueAt = long.MaxValue;
	private bool _badgeDirty = true;
	private static readonly IReadOnlyDictionary<string, AppBadge> EmptyAppBadges = new Dictionary<string, AppBadge>();

	private void OnTaskbarCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
	{
		if (_stopped || _suspended)
		{
			return;
		}
		if (_notificationArea != null && ReferenceEquals(sender, _notificationArea.TrayIcons))
		{
			_trayDirty = true;
			if (!_reconcilingTray) _reconcileTrayDue = true;
			// A burst of NIM_ADD messages shouldn't rescan every application window for each icon.
			if (e.Action == NotifyCollectionChangedAction.Reset)
			{
				_restoredTrayIcons.Clear();
				_trayReregisterTimes.Clear();
				_unknownTrayProcesses.Clear();
				UpdateSubscriptions();
			}
			else if (e.Action != NotifyCollectionChangedAction.Move)
			{
				if (e.OldItems != null)
					foreach (NotifyIcon removed in e.OldItems)
					{
						_restoredTrayIcons.Remove(removed);
						_trayReregisterTimes.Remove(removed.HWnd);
						_unknownTrayProcesses.Remove(removed.HWnd);
						if (_observedItems.Remove(removed)) removed.PropertyChanged -= OnItemPropertyChanged;
					}
				if (e.NewItems != null)
					foreach (NotifyIcon added in e.NewItems)
						if (_observedItems.Add(added)) added.PropertyChanged += OnItemPropertyChanged;
			}
			ScheduleShellRefresh();
			return;
		}
		if (ShellTasks != null && ReferenceEquals(sender, ShellTasks.GroupedWindows))
		{
			_windowsDirty = true;
			if (e.Action == NotifyCollectionChangedAction.Reset)
			{
				_windowTitles.Clear();
				_processAppIds.Clear();
			}
			else if (e.OldItems != null && e.Action != NotifyCollectionChangedAction.Move)
				foreach (ApplicationWindow old in e.OldItems)
				{
					_windowTitles.Remove(old.Handle);
					if (old.ProcId is uint id) _processAppIds.Remove(id);
				}
		}
		else
		{
			_windowsDirty = true;
			_trayDirty = true;
		}
		UpdateSubscriptions();
		RefreshTaskbarWindowPlacement();
		ScheduleShellRefresh();
	}

	private void RefreshTaskbarWindowPlacement()
	{
		if (NativeTaskbar || _stopped || ShellTasks == null)
		{
			return;
		}
		try
		{
			_services.MinimizePlacement.UpdateWindowSet(ShellTasks.GroupedWindows.Cast<ApplicationWindow>());
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: where windows minimize to: " + exception.Message);
		}
	}

	public void SetPinnedApps(IReadOnlyList<PinnedApp> pinnedApps)
	{
		if (pinnedApps != _pinnedApps)
		{
			_pinnedApps = pinnedApps;
			_pinsReceived = true;
			_windowsDirty = true;
			PostToShellDispatcher(RefreshShellState);
		}
	}

	private void ScheduleRefreshTimer()
	{
		if (_stopped || _suspended || _dispatcher.HasShutdownStarted)
		{
			StopRefreshTimer();
			return;
		}
		long nowMs = Environment.TickCount64;
		long nextAt = ComputeNextRefreshAt(nowMs);
		if (nextAt == long.MaxValue)
		{
			StopRefreshTimer();
			return;
		}
		if (_refreshTimer is { IsEnabled: true } && _refreshDueAt <= nextAt)
		{
			return;
		}
		if (_refreshTimer == null)
		{
			_refreshTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher);
			_refreshTimer.Tick += OnRefreshTimerTick;
		}
		_refreshTimer.Stop();
		_refreshDueAt = nextAt;
		_refreshTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(nextAt - nowMs, 1L, int.MaxValue));
		_refreshTimer.Start();
	}

	private void OnRefreshTimerTick(object? sender, EventArgs e)
	{
		_refreshTimer?.Stop();
		_refreshDueAt = long.MaxValue;
		RefreshShellState();
	}

	private void StopRefreshTimer()
	{
		_refreshTimer?.Stop();
		_refreshDueAt = long.MaxValue;
	}

	private long ComputeNextRefreshAt(long nowMs)
	{
		if (NativeTaskbar && _notificationArea == null) return long.MaxValue;
		long nextAt = Math.Min(_nextTrayReconcileAt, _nextFullShellRefreshAt);
		if (!NativeTaskbar) nextAt = Math.Min(nextAt, _nextWindowLivenessCheckAt);
		long trayVisibilityDue = _lastTrayVisibilityRefreshMs + (_trayVisibilityWatchAvailable ? TrayVisibilityWatchIntervalMs : TrayVisibilityFallbackIntervalMs);
		nextAt = Math.Min(nextAt, trayVisibilityDue);
		if (_storeBadgeReader == null) return nextAt;
		nextAt = Math.Min(nextAt, _storeBadgeReader.NextCheckAtMs);
		nextAt = Math.Min(nextAt, _nextIconRetryAt);
		if (Volatile.Read(ref _badgeDirty))
		{
			long badgeAt = _storeBadgeReader.NextCheckAtMs;
			if (badgeAt != long.MaxValue)
			{
				nextAt = Math.Min(nextAt, Math.Max(badgeAt, nowMs + 1));
			}
		}
		return nextAt;
	}

	private void StartTrayVisibilityWatch()
	{
		if (_trayVisibilityWatches.Count > 0)
		{
			return;
		}
		_trayVisibilityWatches.AddRange(TrayIconVisibilityReader.Watch(OnTrayVisibilityChanged));
		_trayVisibilityWatchAvailable = _trayVisibilityWatches.Count > 0;
		_trayVisibility = TrayIconVisibilityReader.Read();
		_lastTrayVisibilityRefreshMs = Environment.TickCount64;
	}

	private void StopTrayVisibilityWatch()
	{
		foreach (var watch in _trayVisibilityWatches) watch.Dispose();
		_trayVisibilityWatches.Clear();
	}

	private void OnTrayVisibilityChanged()
	{
		_trayVisibilityDirty = true;
		ScheduleShellRefresh();
	}

	private void OnStoreBadgesChanged()
	{
		Volatile.Write(ref _badgeDirty, true);
		ScheduleShellRefresh();
	}

	private void RefreshTrayVisibilityIfNeeded(long nowMs)
	{
		if (NativeTaskbar && _notificationArea == null) return;
		long interval = _trayVisibilityWatchAvailable ? TrayVisibilityWatchIntervalMs : TrayVisibilityFallbackIntervalMs;
		if (!_trayVisibilityDirty && nowMs - _lastTrayVisibilityRefreshMs < interval)
		{
			return;
		}
		_trayVisibilityDirty = false;
		_lastTrayVisibilityRefreshMs = nowMs;
		TrayIconVisibilitySnapshot snapshot = TrayIconVisibilityReader.Read();
		if (!HaveSameTrayVisibility(_trayVisibility, snapshot))
		{
			_trayVisibility = snapshot;
			_trayDirty = true;
			if (NativeTaskbar && _notificationArea != null) FindMissingTrayIcons(_notificationArea);
		}
	}

	private static bool HaveSameTrayVisibility(TrayIconVisibilitySnapshot previous, TrayIconVisibilitySnapshot current)
	{
		if (ReferenceEquals(previous, current))
		{
			return true;
		}
		if (previous.VisibleKeys.Count != current.VisibleKeys.Count || previous.OrderByKey.Count != current.OrderByKey.Count)
		{
			return false;
		}
		foreach (string key in previous.VisibleKeys)
		{
			if (!current.VisibleKeys.Contains(key))
			{
				return false;
			}
		}
		foreach (KeyValuePair<string, int> pair in previous.OrderByKey)
		{
			if (!current.OrderByKey.TryGetValue(pair.Key, out int order) || order != pair.Value)
			{
				return false;
			}
		}
		return true;
	}

	private void RefreshShellState()
	{
		if (_stopped)
		{
			return;
		}
		try
		{
			RefreshShellStateCore();
		}
		finally
		{
			ScheduleRefreshTimer();
		}
	}

	private void RefreshShellStateCore()
	{
		long nowMs = Environment.TickCount64;
		if (!NativeTaskbar && nowMs >= _nextWindowLivenessCheckAt)
		{
			_nextWindowLivenessCheckAt = nowMs + WindowLivenessCheckIntervalMs;
			if (RemoveClosedTaskWindows())
			{
				_windowsDirty = true;
			}
		}
		if (nowMs >= _nextTrayReconcileAt)
		{
			_nextTrayReconcileAt = nowMs + TrayReconcileIntervalMs;
			_reconcileTrayDue = true;
		}
		if (nowMs >= _nextFullShellRefreshAt)
		{
			_nextFullShellRefreshAt = nowMs + FullShellRefreshIntervalMs;
			_windowsDirty = true;
			_trayDirty = true;
			_reconcileTrayDue = true;
			Volatile.Write(ref _badgeDirty, true);
			_storeBadgeReader?.RequestRefresh();
		}
		RefreshTrayVisibilityIfNeeded(nowMs);
		ShellState previous = _state;
		long badgeDueAt = _storeBadgeReader?.NextCheckAtMs ?? long.MaxValue;
		bool badgeCheckDue = badgeDueAt != long.MaxValue && nowMs >= badgeDueAt;
		bool iconRetryDue = nowMs >= _nextIconRetryAt;
		if (iconRetryDue)
		{
			DateTime nowUtc = DateTime.UtcNow;
			_nextIconRetryAt = _iconRetryGate.NextRetryAtMs(nowUtc, nowMs);
			_windowsDirty = true;
		}
		bool windowsScanned = _windowsDirty || ShellTasks == null;
		bool trayScanned = _trayDirty || _notificationArea == null;
		bool iconsChanged = _publishedIconVersion != _iconVersion;
		bool pinsChanged = _publishedPins != _pinnedApps;
		bool loadingChanged = previous.AllIconsLoading != !_pinsReceived || previous.IconsLoading.Count != _pendingIcons.GetEntryCount();
		bool pendingIconWork = _pendingIcons.GetEntryCount() > 0 || _pendingLargeIcons.GetEntryCount() > 0 ||
			(!_suspended && _iconsToRefresh.GetEntryCount() > 0);
		if (!windowsScanned && !trayScanned && !_reconcileTrayDue && !badgeCheckDue && !iconRetryDue &&
			!iconsChanged && !pinsChanged && !loadingChanged && !pendingIconWork)
		{
			return;
		}
		if (windowsScanned || pinsChanged || iconsChanged || pendingIconWork) QueuePinnedIcons();
		IReadOnlyList<TaskWindow> windows;
		IReadOnlyDictionary<nint, SKImage> badges;
		if (windowsScanned)
		{
			windows = ShellTasks == null ? Array.Empty<TaskWindow>() : ReadTaskWindows(ShellTasks);
			badges = ShellTasks == null ? EmptyWindowBadges : ReadWindowBadges(ShellTasks);
			_windowsDirty = false;
		}
		else
		{
			windows = previous.Windows;
			badges = previous.Badges ?? EmptyWindowBadges;
		}
		if (_reconcileTrayDue)
		{
			_reconcileTrayDue = false;
			ReconcileTrayIcons();
			TaskbandRelay?.RefreshTaskband();
		}
		IReadOnlyDictionary<string, AppBadge> appBadges;
		if (badgeCheckDue && _storeBadgeReader != null)
		{
			Volatile.Write(ref _badgeDirty, false);
			appBadges = _storeBadgeReader.ReadBadges();
		}
		else
		{
			appBadges = previous.AppBadges ?? EmptyAppBadges;
		}
		trayScanned |= _trayDirty;
		IReadOnlyList<TrayIconState> tray = trayScanned
			? (_notificationArea == null ? Array.Empty<TrayIconState>() : ReadTrayIcons(_notificationArea))
			: previous.Tray;
		if (trayScanned)
		{
			_trayDirty = false;
		}
		iconsChanged = _publishedIconVersion != _iconVersion;
		pinsChanged = _publishedPins != _pinnedApps;
		loadingChanged = previous.AllIconsLoading != !_pinsReceived || previous.IconsLoading.Count != _pendingIcons.GetEntryCount()
			|| (_pendingIcons.GetEntryCount() > 0 && !previous.IconsLoading.SetEquals(_pendingIcons.Keys));
		if (windowsScanned && previous.Windows.SequenceEqual(windows)) windows = previous.Windows;
		if (trayScanned && previous.Tray.SequenceEqual(tray)) tray = previous.Tray;
		bool badgesChanged = !HaveSameEntries(previous.Badges, badges);
		bool appBadgesChanged = !HaveSameEntries(previous.AppBadges, appBadges);
		if (!ReferenceEquals(previous.Windows, windows) || !ReferenceEquals(previous.Tray, tray)
			|| iconsChanged || pinsChanged || loadingChanged || badgesChanged || appBadgesChanged)
		{
			_publishedPins = _pinnedApps;
			_publishedIconVersion = _iconVersion;
			IReadOnlyDictionary<string, SKImage> icons = iconsChanged || ReferenceEquals(previous, ShellState.Empty)
				? CopyLoadedIcons(_icons, _pendingIcons, previous.AppIcons) : previous.AppIcons;
			IReadOnlyDictionary<string, SKImage>? largeIcons = iconsChanged || ReferenceEquals(previous, ShellState.Empty)
				? CopyLoadedIcons(_largeIcons, _pendingLargeIcons, previous.LargeIcons) : previous.LargeIcons;
			var running = previous.Running;
			if (windowsScanned && ShellTasks != null)
			{
				var current = ReadRunningApps(ShellTasks);
				if (!HaveSameEntries(running, current)) running = current;
			}
			IReadOnlySet<string> loading = _pendingIcons.GetEntryCount() == 0 ? ShellState.EmptyIconKeys
				: (!loadingChanged && previous.IconsLoading.Count > 0 ? previous.IconsLoading : _pendingIcons.Keys.ToHashSet());
			_state = new ShellState(windows, tray, icons, running, loading, !_pinsReceived,
				badgesChanged ? badges : previous.Badges, largeIcons, appBadgesChanged ? appBadges : previous.AppBadges);
			ShellStateChanged?.Invoke();
		}
		if (_pendingIcons.GetEntryCount() > 0)
		{
			ScheduleIconLoad();
			return;
		}
		LogInitialIconLoad();
		if (_pendingLargeIcons.GetEntryCount() > 0)
		{
			ScheduleIconLoad();
		}
		else if (_iconsToRefresh.GetEntryCount() > 0 && !_suspended)
		{
			RefreshCachedIcons();
		}
	}

	private bool RemoveClosedTaskWindows()
	{
		Tasks? tasks = ShellTasks;
		if (tasks == null || tasks.GroupedWindows.SourceCollection is not ObservableCollection<ApplicationWindow> windows || windows.Count == 0)
		{
			return false;
		}
		try
		{
			List<ApplicationWindow>? stale = null;
			foreach (ApplicationWindow window in windows)
			{
				nint handle = window.Handle;
				bool windowExists = handle != 0 && ShellWin32Interop.IsWindow(handle);
				uint? processId = windowExists ? window.ProcId : null;
				uint ownerProcessId = 0;
				if (processId is > 0)
				{
					Win32NativeApi.GetWindowThreadProcessId(handle, out ownerProcessId);
				}
				if (IsStaleTaskWindow(handle, processId, windowExists, ownerProcessId))
				{
					(stale ??= new List<ApplicationWindow>()).Add(window);
				}
			}
			if (stale == null)
			{
				return false;
			}
			foreach (ApplicationWindow window in stale)
			{
				windows.Remove(window);
			}
			UpdateSubscriptions();
			RefreshTaskbarWindowPlacement();
			foreach (ApplicationWindow window in stale)
			{
				window.Dispose();
			}
			AppLogger.Log($"Taskbar: dropped {stale.Count} closed window(s) ManagedShell left behind");
			return true;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: checking closed windows: " + exception.Message);
			return false;
		}
	}

	internal static bool IsStaleTaskWindow(nint handle, uint? processId, bool windowExists, uint ownerProcessId)
	{
		if (handle == 0 || !windowExists)
		{
			return true;
		}
		return processId is uint expected && expected != 0 && ownerProcessId != expected;
	}

	private void LogInitialIconLoad()
	{
		if (!_loggedInitialLoad && ShellTasks != null && _pinsReceived)
		{
			_loggedInitialLoad = true;
			AppLogger.Log($"Taskbar: every icon in {Stopwatch.GetElapsedTime(_startedAt).TotalMilliseconds:0} ms after the bar was made ({_diskIconCount} from the disk cache, {_shellIconCount} asked of Windows)");
		}
	}

	private Dictionary<string, RunningApp> ReadRunningApps(Tasks tasks)
	{
		Dictionary<string, RunningApp> apps = new Dictionary<string, RunningApp>();
		foreach (ApplicationWindow groupedWindow in tasks.GroupedWindows)
		{
			string key = GetAppKey(groupedWindow);
			if (!apps.ContainsKey(key))
			{
				string? iconSource = ResolveIconSource(groupedWindow);
				if (iconSource != null && iconSource.Length > 0)
				{
					string launchPath = (iconSource.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) ? iconSource : PinCommandBuilder.ResolvePinLaunchPath(iconSource, GetCachedWindowTitle(groupedWindow.Handle), FileExistsCached));
					apps[key] = new RunningApp(launchPath, GetAppDisplayName(groupedWindow), iconSource);
				}
			}
		}
		return apps;
	}

	private string GetCachedWindowTitle(nint handle)
	{
		if (_windowTitles.TryGetValue(handle, out string? value))
		{
			return value;
		}
		if (_windowTitles.Count >= MetadataCacheLimit)
		{
			_windowTitles.Clear();
		}
		return _windowTitles[handle] = WindowPropertyStore.GetWindowTitle(handle);
	}

	private bool FileExistsCached(string path)
	{
		if (!_fileExistence.TryGetValue(path, out var value))
		{
			if (_fileExistence.Count >= MetadataCacheLimit)
			{
				_fileExistence.Clear();
			}
			value = (_fileExistence[path] = File.Exists(path));
		}
		return value;
	}

	private List<TaskWindow> ReadTaskWindows(Tasks tasks)
	{
		List<TaskWindow> windows = new List<TaskWindow>();
		foreach (ApplicationWindow groupedWindow in tasks.GroupedWindows)
		{
			string key = GetAppKey(groupedWindow);
			if (!NativeTaskbar && NeedsAppIcon(key) && _pinsReceived)
			{
				PinnedApp? pinned = FindPinnedApp(_pinnedApps, key);
				string? iconSource = pinned?.LaunchPath ?? ResolveIconSource(groupedWindow);
				if (!CanUseWindowPublishedIcon(iconSource, pinned) || !TryUseWindowIcon(key, groupedWindow))
				{
					EnsureAppIcon(key, iconSource);
				}
			}
			windows.Add(new TaskWindow(groupedWindow.Handle, key, groupedWindow.Title ?? "", groupedWindow.State == ApplicationWindow.WindowState.Active, groupedWindow.IsMinimized, groupedWindow.State == ApplicationWindow.WindowState.Flashing, TaskProgress.FromShellProgress((int)groupedWindow.ProgressState, groupedWindow.ProgressValue)));
		}
		if (TraceActiveWindow)
		{
			nint? activeWindow = windows.Find((TaskWindow taskWindow) => taskWindow.IsActive)?.Handle;
			if (activeWindow.GetValueOrDefault() != _lastLoggedActiveWindow)
			{
				_lastLoggedActiveWindow = activeWindow.GetValueOrDefault();
				AppLogger.Log($"Taskbar: marks 0x{_lastLoggedActiveWindow:X} as in front");
			}
		}
		return windows;
	}

	private IReadOnlyDictionary<nint, SKImage> ReadWindowBadges(Tasks tasks)
	{
		Dictionary<nint, SKImage>? badges = null;
		foreach (ApplicationWindow groupedWindow in tasks.GroupedWindows)
		{
			SKImage? badge = GetBitmapImage(groupedWindow.OverlayIcon);
			if (badge != null)
			{
				(badges ??= new())[groupedWindow.Handle] = badge;
			}
		}
		if (badges != null && !_loggedOverlayIcons)
		{
			_loggedOverlayIcons = true;
			AppLogger.Log($"Taskbar: saw {badges.Count} windows with an overlay icon (Windows' taskbar overlay bitmaps are the badge source)");
		}
		return badges ?? EmptyWindowBadges;
	}

	private static bool HaveSameEntries<TKey, TValue>(IReadOnlyDictionary<TKey, TValue>? previous, IReadOnlyDictionary<TKey, TValue> current)
		where TKey : notnull
	{
		if (ReferenceEquals(previous, current)) return true;
		if (previous == null) return current.Count == 0;
		if (previous.Count != current.Count) return false;
		foreach (var (key, value) in previous)
			if (!current.TryGetValue(key, out var next) || !EqualityComparer<TValue>.Default.Equals(value, next)) return false;
		return true;
	}

	private static string GetDisplayFileName(string? path)
	{
		string fileName = Path.GetFileName(path ?? "");
		if (fileName == null || fileName.Length <= 0)
		{
			return "a program";
		}
		return fileName;
	}

	private static int GetSystemScalePercent()
	{
		return (int)(GetDpiForSystem() * 100 / 96);
	}

	[DllImport("user32.dll", EntryPoint = "GetDpiForSystem")]
	private static extern uint GetDpiForSystem();

	// ManagedShell can update an existing NotifyIcon in place. The preference key and callback ID
	// have different lifetimes; re-check all their inputs before reusing either one.
	internal sealed class TrayEntry(nint window, uint uid, Guid guid, string? path)
	{
		internal readonly string Key = TaskbarAppKeyParser.BuildTrayIconKey(path, guid, uid);
		internal readonly string Id = guid == Guid.Empty ? $"{(long)window:x}:{uid}" : guid.ToString();
		private readonly string? _programKey = TaskbarAppKeyParser.BuildProgramKey(path);
		private TrayIconState? _state;
		private SKImage? _source;
		private int _owner;
		private string _executablePath = "";
		internal bool PictureSaved;
		internal (int Width, bool Visible)? Diagnostic;

		internal bool Matches(nint hwnd, uint number, Guid id, string? program) =>
			window == hwnd && uid == number && guid == id && path == program;

		internal bool Visible(IReadOnlySet<string> keys) => TaskbarAppKeyParser.IsTrayIconVisible(keys, Key, _programKey);

		internal string ResolvePath(SKImage source, int processId)
		{
			if (_owner != processId || !ReferenceEquals(source, _source))
			{
				_owner = processId;
				_source = source;
				PictureSaved = false;
				_executablePath = processId > 0 ? HiddenTrayIconResolver.GetCanonicalProcessExecutablePath(processId) : "";
			}
			return _executablePath;
		}

		internal TrayIconState State(string? title, SKImage? image, bool visible, int processId)
		{
			string name = TrayIconTitleResolver.Resolve(title, path);
			if (_state is { } current && current.Title == name && ReferenceEquals(image, current.Icon)
				&& current.Shown == visible && current.ProcessId == processId) return current;
			return _state = new TrayIconState(Id, name, image, visible, processId) { PreferenceKey = Key };
		}
	}

	private TrayEntry GetTrayEntry(NotifyIcon icon)
	{
		if (_trayEntries.TryGetValue(icon, out var entry) && entry.Matches(icon.HWnd, icon.UID, icon.GUID, icon.Path))
			return entry;
		entry = new TrayEntry(icon.HWnd, icon.UID, icon.GUID, icon.Path);
		_trayEntries.AddOrUpdate(icon, entry);
		return entry;
	}

	private List<TrayIconState> ReadTrayIcons(NotificationArea area)
	{
		List<TrayIconState> icons = new List<TrayIconState>(area.TrayIcons.Count);
		foreach (NotifyIcon trayIcon in area.TrayIcons)
		{
			if (trayIcon.IsHidden || QuickSettingsIconIds.Contains(trayIcon.GUID)
				|| (NativeTaskbar && !TrayIconCache.IsUsableClick(new(trayIcon.CallbackMessage, trayIcon.Version))))
			{
				continue;
			}
			TrayEntry entry = GetTrayEntry(trayIcon);
			if (!NativeTaskbar) TrayClickSettings.SaveClickBehavior(trayIcon, entry.Key);
			bool visible = entry.Visible(_trayVisibility.VisibleKeys);
			SKImage? liveImage = GetBitmapImage(trayIcon.Icon);
			if (TaskbarActivator.LoopDebugEnabled && liveImage != null && entry.Diagnostic != (liveImage.Width, visible))
			{
				entry.Diagnostic = (liveImage.Width, visible);
				AppLogger.Log($"Taskbar: tray icon '{trayIcon.Title}' ({Path.GetFileName(trayIcon.Path ?? "")}) is {liveImage.Width}x{liveImage.Height} px, {entry.Key}, {(visible ? "on the bar" : "behind the arrow")}");
			}
			else if (liveImage != null)
			{
				if (_loggedTraySizes.Count < MaxTraySizeLogs && _loggedTraySizes.Add((trayIcon.Path, liveImage.Width, liveImage.Height)))
				{
					AppLogger.Log($"Taskbar: the tray icon of {GetDisplayFileName(trayIcon.Path)} comes at {liveImage.Width}x{liveImage.Height} px (system scale {GetSystemScalePercent()} %)");
				}
			}
			Win32NativeApi.GetWindowThreadProcessId(trayIcon.HWnd, out uint processId);
			int trayProcessId = (int)processId;
			// Keep the actual tray picture for recovery; the display may use matching high-resolution artwork.
			SKImage? artwork = null;
			if (liveImage != null)
			{
				string executable = entry.ResolvePath(liveImage, trayProcessId);
				artwork = ResolveTrayArtwork(liveImage, executable);
				if (!NativeTaskbar && !entry.PictureSaved && !_restoredTrayIcons.ContainsKey(trayIcon))
					entry.PictureSaved = _trayIconPictures.RememberLive(entry.Key, liveImage,
						executable.Length > 0 ? executable : HiddenTrayIconResolver.NormalizeExecutablePath(trayIcon.Path));
			}
			icons.Add(entry.State(trayIcon.Title, artwork, visible, trayProcessId));
		}
		TrayIconVisibilityReader.SortByWindowsOrder(icons, _trayVisibility.OrderByKey, static icon => icon.PreferenceKey);
		return icons;
	}

	private SKImage? GetBitmapImage(ImageSource? imageSource)
	{
		if (imageSource is not BitmapSource source)
		{
			return null;
		}
		if (_bitmapCache.TryGetValue(imageSource, out SKImage? value))
		{
			return value;
		}
		try
		{
			var image = CopyShellBitmap(source);
			if (image != null) _bitmapCache.AddOrUpdate(imageSource, image);
			return image;
		}
		catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or NotSupportedException
			or COMException or OverflowException or OutOfMemoryException)
		{
			if (_bitmapReadFailures++ < 3)
			{
				AppLogger.Log("Taskbar: an icon could not be read: " + exception.Message);
			}
			return null;
		}
	}

	internal static SKImage? CopyShellBitmap(BitmapSource source)
	{
		if (source.PixelWidth <= 0 || source.PixelHeight <= 0) return null;
		var converted = source.Format == PixelFormats.Pbgra32
			? source : new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0.0);
		using var bitmap = new SKBitmap(converted.PixelWidth, converted.PixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
		converted.CopyPixels(System.Windows.Int32Rect.Empty, bitmap.GetPixels(), bitmap.ByteCount, bitmap.RowBytes);
		// SKImage can retain the finished pixels without a second copy or a pinned managed array.
		bitmap.SetImmutable();
		return SKImage.FromBitmap(bitmap);
	}

	private void UpdateSubscriptions()
	{
		if (_stopped || _suspended)
		{
			return;
		}
		HashSet<INotifyPropertyChanged> current = new(ReferenceEqualityComparer.Instance);
		if (ShellTasks != null)
		{
			foreach (object groupedWindow in ShellTasks.GroupedWindows)
			{
				if (groupedWindow is INotifyPropertyChanged item)
				{
					current.Add(item);
				}
			}
		}
		if (_notificationArea != null)
		{
			foreach (NotifyIcon trayIcon in _notificationArea.TrayIcons)
			{
				if (trayIcon != null)
				{
					current.Add(trayIcon);
				}
			}
		}
		INotifyPropertyChanged[] removed = _observedItems.Where((INotifyPropertyChanged propertyChangedSource) => !current.Contains(propertyChangedSource)).ToArray();
		foreach (INotifyPropertyChanged subscription in removed)
		{
			subscription.PropertyChanged -= OnItemPropertyChanged;
			_observedItems.Remove(subscription);
		}
		foreach (INotifyPropertyChanged added in current)
		{
			if (_observedItems.Add(added))
			{
				added.PropertyChanged += OnItemPropertyChanged;
			}
		}
	}

	private void ClearSubscriptions()
	{
		foreach (INotifyPropertyChanged item in _observedItems)
		{
			item.PropertyChanged -= OnItemPropertyChanged;
		}
		_observedItems.Clear();
		_windowTitles.Clear();
		_processAppIds.Clear();
		_changeTimer?.Stop();
		_changeRefreshGate.Cancel();
	}

	private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (sender is NotifyIcon)
		{
			_trayDirty = true;
			if (e.PropertyName is null or "" or nameof(NotifyIcon.HWnd) or nameof(NotifyIcon.Path) or nameof(NotifyIcon.GUID) or nameof(NotifyIcon.UID))
				_reconcileTrayDue = true;
		}
		else if (sender is ApplicationWindow)
		{
			_windowsDirty = true;
		}
		else
		{
			_windowsDirty = true;
			_trayDirty = true;
		}
		ScheduleShellRefresh();
	}

	private void ScheduleShellRefresh()
	{
		if (!_dispatcher.CheckAccess())
		{
			PostToShellDispatcher(ScheduleShellRefresh);
			return;
		}
		if (_stopped || _suspended)
		{
			return;
		}
		if (_changeTimer == null)
		{
			_changeTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher)
			{
				Interval = TimeSpan.FromMilliseconds(ChangeDelayMilliseconds)
			};
			_changeTimer.Tick += delegate
			{
				_changeTimer.Stop();
				_changeRefreshGate.Complete();
				RefreshShellState();
			};
		}
		if (_changeRefreshGate.TrySchedule())
		{
			_changeTimer.Start();
		}
	}
}

internal sealed class TaskbarShellRefreshGate
{
	private bool _scheduled;

	public bool TrySchedule()
	{
		if (_scheduled)
		{
			return false;
		}
		_scheduled = true;
		return true;
	}

	public void Complete()
	{
		_scheduled = false;
	}

	public void Cancel()
	{
		_scheduled = false;
	}
}
