using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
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
	private const double RefreshIntervalSeconds = 1.0;
	private const int MetadataCacheLimit = 512;
	private const int ChangeDelayMilliseconds = 40;
	private int _bitmapReadFailures;

	private void OnTaskbarCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
	{
		UpdateSubscriptions();
		RefreshTaskbarWindowPlacement();
		ScheduleShellRefresh();
	}

	private void RefreshTaskbarWindowPlacement()
	{
		if (_stopped || s_tasks == null)
		{
			return;
		}
		try
		{
			BarPlacementCalculator.UpdateWindowSet(s_tasks.GroupedWindows.Cast<ApplicationWindow>());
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
			PostToShellDispatcher(RefreshShellState);
		}
	}

	private void StartRefreshTimer()
	{
		_refreshTimer = new DispatcherTimer(DispatcherPriority.Background)
		{
			Interval = TimeSpan.FromSeconds(RefreshIntervalSeconds)
		};
		_refreshTimer.Tick += delegate
		{
			RefreshShellState();
		};
		_refreshTimer.Start();
	}

	private void RefreshShellState()
	{
		if (_stopped)
		{
			return;
		}
		if (DateTime.UtcNow - _lastTrayVisibilityRefresh > TimeSpan.FromSeconds(5L))
		{
			_trayVisibility = TrayIconVisibilityReader.Read();
			_lastTrayVisibilityRefresh = DateTime.UtcNow;
		}
		QueuePinnedIcons();
		List<TaskWindow> windows = s_tasks == null ? new() : ReadTaskWindows(s_tasks);
		IReadOnlyDictionary<nint, SKImage> badges = s_tasks == null ? EmptyWindowBadges : ReadWindowBadges(s_tasks);
		IReadOnlyDictionary<string, AppBadge> appBadges = _storeBadgeReader.ReadBadges();
		if (_badgeReader is { } badgeReader && s_tasks != null)
		{
			badgeReader.SetProcessIds(s_tasks.GroupedWindows.Cast<ApplicationWindow>()
				.Select(window => window.ProcId)
				.Where(id => id.HasValue)
				.Select(id => (int)id.GetValueOrDefault())
				.Distinct().ToArray());
		}
		IReadOnlySet<string> explorerBadged = _badgeReader?.BadgedAppKeys ?? EmptyExplorerBadges;
		ReconcileTrayIcons();
		s_taskbandRelay?.RefreshTaskband();
		List<TrayIconState> tray = _notificationArea == null ? new() : ReadTrayIcons(_notificationArea);
		ShellState previous = _state;
		if (!previous.Windows.SequenceEqual(windows) || !previous.Tray.SequenceEqual(tray)
			|| _publishedIconVersion != _iconVersion || _publishedPins != _pinnedApps || previous.AllIconsLoading != !_pinsReceived
			|| previous.IconsLoading.Count != _pendingIcons.GetEntryCount() || !HaveSameWindowBadges(previous.Badges ?? EmptyWindowBadges, badges)
			|| !HaveSameAppBadges(previous.AppBadges, appBadges) || !(previous.ExplorerBadged ?? EmptyExplorerBadges).SetEquals(explorerBadged))
		{
			_publishedPins = _pinnedApps;
			_publishedIconVersion = _iconVersion;
			Dictionary<string, SKImage> icons = CopyLoadedIcons(_icons);
			Dictionary<string, RunningApp> running = s_tasks == null ? new() : ReadRunningApps(s_tasks);
			IReadOnlySet<string> loading = _pendingIcons.GetEntryCount() != 0 ? _pendingIcons.Keys.ToHashSet() : ShellState.EmptyIconKeys;
			_state = new ShellState(windows, tray, icons, running, loading, !_pinsReceived, badges, CopyLoadedIcons(_largeIcons), appBadges, explorerBadged);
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

	private void LogInitialIconLoad()
	{
		if (!_loggedInitialLoad && s_tasks != null && _pinsReceived)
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
			if (NeedsAppIcon(key))
				EnsureAppIcon(key, ResolveIconSource(groupedWindow));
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
		List<(TrayIconState State, string Key)> icons = new List<(TrayIconState State, string Key)>();
		foreach (NotifyIcon trayIcon in area.TrayIcons)
		{
			if (trayIcon.IsHidden || QuickSettingsIconIds.Contains(trayIcon.GUID))
			{
				continue;
			}
			string key = TaskbarAppKeyParser.BuildTrayIconKey(trayIcon.Path, trayIcon.GUID, trayIcon.UID);
			TrayClickSettings.SaveClickBehavior(trayIcon, key);
			bool visible = TaskbarAppKeyParser.IsTrayIconVisible(_trayVisibility.VisibleKeys, trayIcon.Path, trayIcon.GUID, trayIcon.UID);
			SKImage? image = GetBitmapImage(trayIcon.Icon);
			if (TaskbarActivator.LoopDebugEnabled && image != null && HasTrayDiagnosticChanged(GetTrayIconId(trayIcon), image.Width + "|" + visible))
			{
				AppLogger.Log($"Taskbar: tray icon '{trayIcon.Title}' ({Path.GetFileName(trayIcon.Path ?? "")}) is {image.Width}x{image.Height} px, {key}, {(visible ? "on the bar" : "behind the arrow")}");
			}
			else if (image != null)
			{
				if (_loggedTraySizes.Add($"{trayIcon.Path}|{image.Width}x{image.Height}") && _loggedTraySizes.Count <= MaxTraySizeLogs)
				{
					AppLogger.Log($"Taskbar: the tray icon of {GetDisplayFileName(trayIcon.Path)} comes at {image.Width}x{image.Height} px (system scale {GetSystemScalePercent()} %)");
				}
			}
			Win32NativeApi.GetWindowThreadProcessId(trayIcon.HWnd, out uint trayProcessId);
			icons.Add((new TrayIconState(GetTrayIconId(trayIcon), TrayIconTitleResolver.Resolve(trayIcon.Title, trayIcon.Path), image, visible, (int)trayProcessId), key));
		}
		return TrayIconVisibilityReader.SortByWindowsOrder(icons, _trayVisibility.OrderByKey, icon => icon.Key)
			.Select(icon => icon.State)
			.ToList();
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
		if (_stopped)
		{
			return;
		}
		HashSet<INotifyPropertyChanged> current = new HashSet<INotifyPropertyChanged>();
		if (s_tasks != null)
		{
			foreach (object groupedWindow in s_tasks.GroupedWindows)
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
