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
	private readonly Dictionary<nint, (string Key, int ProcessId)> _trayProcessIds = new();

	private void OnTaskbarCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
	{
		if (_stopped || _suspended)
		{
			return;
		}
		if (_notificationArea != null && ReferenceEquals(sender, _notificationArea.TrayIcons))
		{
			_trayDirty = true;
			_reconcileTrayDue = true;
		}
		else if (ShellTasks != null && ReferenceEquals(sender, ShellTasks.GroupedWindows))
		{
			_windowsDirty = true;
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
		if (_stopped || ShellTasks == null)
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
		long nextAt = Math.Min(_nextTrayReconcileAt, _nextFullShellRefreshAt);
		nextAt = Math.Min(nextAt, _nextWindowLivenessCheckAt);
		long trayVisibilityDue = _lastTrayVisibilityRefreshMs + (_trayVisibilityWatchAvailable ? TrayVisibilityWatchIntervalMs : TrayVisibilityFallbackIntervalMs);
		nextAt = Math.Min(nextAt, trayVisibilityDue);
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
		_lastTrayVisibilityRefreshMs = Environment.TickCount64;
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
		if (nowMs >= _nextWindowLivenessCheckAt)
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
			_storeBadgeReader.RequestRefresh();
		}
		RefreshTrayVisibilityIfNeeded(nowMs);
		ShellState previous = _state;
		long badgeDueAt = _storeBadgeReader.NextCheckAtMs;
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
		QueuePinnedIcons();
		loadingChanged = previous.AllIconsLoading != !_pinsReceived || previous.IconsLoading.Count != _pendingIcons.GetEntryCount();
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
		if (badgeCheckDue)
		{
			Volatile.Write(ref _badgeDirty, false);
			appBadges = _storeBadgeReader.ReadBadges();
		}
		else
		{
			appBadges = previous.AppBadges ?? EmptyAppBadges;
		}
		IReadOnlyList<TrayIconState> tray = trayScanned
			? (_notificationArea == null ? Array.Empty<TrayIconState>() : ReadTrayIcons(_notificationArea))
			: previous.Tray;
		if (trayScanned)
		{
			_trayDirty = false;
		}
		iconsChanged = _publishedIconVersion != _iconVersion;
		pinsChanged = _publishedPins != _pinnedApps;
		loadingChanged = previous.AllIconsLoading != !_pinsReceived || previous.IconsLoading.Count != _pendingIcons.GetEntryCount();
		if (windowsScanned && !previous.Windows.SequenceEqual(windows) || trayScanned && !previous.Tray.SequenceEqual(tray)
			|| iconsChanged || pinsChanged || loadingChanged || !HaveSameWindowBadges(previous.Badges ?? EmptyWindowBadges, badges)
			|| !HaveSameAppBadges(previous.AppBadges, appBadges))
		{
			_publishedPins = _pinnedApps;
			_publishedIconVersion = _iconVersion;
			IReadOnlyDictionary<string, SKImage> icons = iconsChanged || ReferenceEquals(previous, ShellState.Empty)
				? CopyLoadedIcons(_icons) : previous.AppIcons;
			IReadOnlyDictionary<string, SKImage>? largeIcons = iconsChanged || ReferenceEquals(previous, ShellState.Empty)
				? CopyLoadedIcons(_largeIcons) : previous.LargeIcons;
			IReadOnlyDictionary<string, RunningApp> running = windowsScanned || iconsChanged || pinsChanged || ReferenceEquals(previous, ShellState.Empty)
				? (ShellTasks == null ? new Dictionary<string, RunningApp>() : ReadRunningApps(ShellTasks)) : previous.Running;
			IReadOnlySet<string> loading = _pendingIcons.GetEntryCount() == 0 ? ShellState.EmptyIconKeys
				: (!loadingChanged && previous.IconsLoading.Count > 0 ? previous.IconsLoading : _pendingIcons.Keys.ToHashSet());
			_state = new ShellState(windows, tray, icons, running, loading, !_pinsReceived, badges, largeIcons, appBadges);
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
			if (NeedsAppIcon(key) && _pinsReceived)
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

	private static bool HaveSameWindowBadges(IReadOnlyDictionary<nint, SKImage> previous, IReadOnlyDictionary<nint, SKImage> current)
	{
		if (previous.Count == current.Count)
		{
			return previous.All((KeyValuePair<nint, SKImage> pair) => current.TryGetValue(pair.Key, out SKImage? value) && pair.Value == value);
		}
		return false;
	}

	private static bool HaveSameAppBadges(IReadOnlyDictionary<string, AppBadge>? previous, IReadOnlyDictionary<string, AppBadge> current)
	{
		if (previous == current)
		{
			return true;
		}
		if (previous == null)
		{
			return current.Count == 0;
		}
		return previous.Count == current.Count
			&& previous.All(pair => current.TryGetValue(pair.Key, out var value) && value == pair.Value);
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

	private List<TrayIconState> ReadTrayIcons(NotificationArea area)
	{
		DropRestoredIconsReplacedByLive(area);
		List<TrayIconState> icons = new List<TrayIconState>(area.TrayIcons.Count);
		foreach (NotifyIcon trayIcon in area.TrayIcons)
		{
			if (trayIcon.IsHidden || QuickSettingsIconIds.Contains(trayIcon.GUID))
			{
				continue;
			}
			string key = TaskbarAppKeyParser.BuildTrayIconKey(trayIcon.Path, trayIcon.GUID, trayIcon.UID);
			TrayClickSettings.SaveClickBehavior(trayIcon, key);
			bool visible = TaskbarAppKeyParser.IsTrayIconVisible(_trayVisibility.VisibleKeys, trayIcon.Path, trayIcon.GUID, trayIcon.UID);
			SKImage? liveImage = GetBitmapImage(trayIcon.Icon);
			if (TaskbarActivator.LoopDebugEnabled && liveImage != null && HasTrayDiagnosticChanged(GetTrayIconId(trayIcon), liveImage.Width + "|" + visible))
			{
				AppLogger.Log($"Taskbar: tray icon '{trayIcon.Title}' ({Path.GetFileName(trayIcon.Path ?? "")}) is {liveImage.Width}x{liveImage.Height} px, {key}, {(visible ? "on the bar" : "behind the arrow")}");
			}
			else if (liveImage != null)
			{
				if (_loggedTraySizes.Add($"{trayIcon.Path}|{liveImage.Width}x{liveImage.Height}") && _loggedTraySizes.Count <= MaxTraySizeLogs)
				{
					AppLogger.Log($"Taskbar: the tray icon of {GetDisplayFileName(trayIcon.Path)} comes at {liveImage.Width}x{liveImage.Height} px (system scale {GetSystemScalePercent()} %)");
				}
			}
			int trayProcessId;
			if (!_trayProcessIds.TryGetValue(trayIcon.HWnd, out var cachedProcess) || cachedProcess.Key != key)
			{
				if (_trayProcessIds.Count >= 128)
				{
					_trayProcessIds.Clear();
				}
				Win32NativeApi.GetWindowThreadProcessId(trayIcon.HWnd, out uint processId);
				trayProcessId = (int)processId;
				_trayProcessIds[trayIcon.HWnd] = (key, trayProcessId);
			}
			else
			{
				trayProcessId = cachedProcess.ProcessId;
			}
			// Keep the actual tray picture for recovery; the display may use matching high-resolution artwork.
			SKImage? artwork = liveImage == null ? null : ResolveTrayArtwork(liveImage, trayProcessId);
			if (liveImage != null && !_restoredTrayIcons.Contains(trayIcon))
				_trayIconPictures.RememberLive(trayIcon, liveImage, trayProcessId);
			icons.Add(new TrayIconState(GetTrayIconId(trayIcon), TrayIconTitleResolver.Resolve(trayIcon.Title, trayIcon.Path), artwork, visible, trayProcessId) { PreferenceKey = key });
		}
		TrayIconVisibilityReader.SortByWindowsOrder(icons, _trayVisibility.OrderByKey, static icon => icon.PreferenceKey);
		return icons;
	}

	private bool HasTrayDiagnosticChanged(string iconId, string diagnostic)
	{
		if (_trayDiagnostics.TryGetValue(iconId, out string? value) && value == diagnostic)
		{
			return false;
		}
		_trayDiagnostics[iconId] = diagnostic;
		return true;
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
			FormatConvertedBitmap converted = new FormatConvertedBitmap(source, PixelFormats.Pbgra32, null, 0.0);
			int pixelWidth = converted.PixelWidth;
			int pixelHeight = converted.PixelHeight;
			if (pixelWidth <= 0 || pixelHeight <= 0)
			{
				return null;
			}
			byte[] pixels = new byte[pixelWidth * pixelHeight * 4];
			converted.CopyPixels(pixels, pixelWidth * 4, 0);
			GCHandle pinnedPixels = GCHandle.Alloc(pixels, GCHandleType.Pinned);
			try
			{
				SKImage image = SKImage.FromPixelCopy(new SKImageInfo(pixelWidth, pixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul), pinnedPixels.AddrOfPinnedObject(), pixelWidth * 4);
				if (image != null)
				{
					_bitmapCache.AddOrUpdate(imageSource, image);
				}
				return image;
			}
			finally
			{
				pinnedPixels.Free();
			}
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

	private void UpdateSubscriptions()
	{
		if (_stopped || _suspended)
		{
			return;
		}
		HashSet<INotifyPropertyChanged> current = new HashSet<INotifyPropertyChanged>();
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
		_changeTimer?.Stop();
		_changeRefreshGate.Cancel();
	}

	private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e)
	{
		if (sender is NotifyIcon)
		{
			_trayDirty = true;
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
