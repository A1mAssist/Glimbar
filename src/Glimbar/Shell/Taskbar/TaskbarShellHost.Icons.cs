using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;
using ManagedShell.WindowsTasks;
using Glimbar.App;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class TaskbarShellHost
{
	private const uint DriveRemote = 4u;
	private const double IconBatchMilliseconds = 12.0;
	private const int MaxBlankIconAttempts = 10;
	private static readonly TimeSpan SlowBlankIconRetryDelay = TimeSpan.FromMinutes(5L);

	internal void SetIconSize(int size) => PostToShellDispatcher(() =>
	{
		if (_stopped || size == _iconSize) return;
		_iconSize = size;
		_icons.Clear();
		_largeIcons.Clear();
		_pendingIcons = new();
		_pendingLargeIcons = new();
		_iconsToRefresh = new();
		_extractedSources.Clear();
		_iconRetryGate.Reset();
		_blankIconRetries.Clear();
		_nextIconRetryAt = long.MaxValue;
		_trayHighResolutionCandidates.Clear();
		_iconVersion++;
		_windowsDirty = _trayDirty = true;
		if (!_suspended) RefreshShellState();
	});

	private void QueuePinnedIcons()
	{
		foreach (PinnedApp item in _pinnedApps)
		{
			string key = TrayAppResolver.NormalizeAppKey(item.AppKey);
			if (NeedsAppIcon(key))
				EnsureAppIcon(key, item.LaunchPath);
		}
	}

	private bool NeedsAppIcon(string key) => !_pendingNetworkIcons.Contains(key) &&
		((_icons.GetValueOrDefault(key) == null && !_pendingIcons.Contains(key)) ||
			(_largeIcons.GetValueOrDefault(key) == null && !_pendingLargeIcons.Contains(key)));

	private void EnsureAppIcon(string key, string? source)
	{
		DateTime now = DateTime.UtcNow;
		EnsureLargeIcon(key, source, now);
		if (_icons.GetValueOrDefault(key) != null || _pendingIcons.Contains(key) ||
			_iconRetryGate.IsBlocked(key, source, large: false, now))
		{
			return;
		}
		if (string.IsNullOrEmpty(source))
		{
			RecordIconRetryFailure(key, source, large: false, now + IconRetryDelay);
			SetSmallIcon(key, (SKImage?)null);
			return;
		}
		SKImage? image = LoadCachedIcon(source, _iconSize);
		if (image != null)
		{
			_iconRetryGate.Clear(key, large: false);
			_blankIconRetries.Remove(key);
			_diskIconCount++;
			SetSmallIcon(key, image);
			if (!_extractedSources.Contains(source))
			{
				_iconsToRefresh.TryAdd(key, source);
			}
		}
		else
		{
			_pendingIcons.TryAdd(key, source);
		}
	}

	/// <summary>
	/// Unpinned file-backed windows can publish a per-window icon (WinRAR shows its archive theme icon this way).
	/// Pinned apps keep their pinned shortcut icon and Shell entries keep their Shell lookup instead.
	/// </summary>
	private bool TryUseWindowIcon(string key, ApplicationWindow window)
	{
		SKImage? small = WindowIconExtractor.GetWindowIcon(window.Handle, _iconSize);
		if (small == null)
		{
			return false;
		}
		SKImage? large = WindowIconExtractor.GetWindowIcon(window.Handle, GetLargeIconSize());
		_iconRetryGate.Clear(key, large: false);
		_iconRetryGate.Clear(key, large: true);
		_icons[key] = small;
		_largeIcons[key] = large ?? small;
		_iconVersion++;
		AppLogger.Log($"Taskbar: {GetAppDisplayName(window)} draws the icon its window publishes ({small.Width} px)");
		return true;
	}

	private static SKImage? LoadCachedIcon(string source, int size)
	{
		SKImage? image = TaskbarIconCache.LoadIcon(source, size);
		if (image == null)
		{
			return null;
		}
		if (!ShellIconExtractor.IsBlankShortcutIcon(source, image))
		{
			return image;
		}
		image.Dispose();
		return null;
	}

	private static SKImage? ExtractAppIcon(string source, int size, out bool blank)
	{
		blank = false;
		SKImage? image = ShellIconExtractor.GetShellIcon(source, size);
		if (image == null || !ShellIconExtractor.IsBlankShortcutIcon(source, image))
		{
			return image;
		}
		image.Dispose();
		string? target = GetStoreShortcutTarget(source);
		if (target != null)
		{
			SKImage? fallback = ShellIconExtractor.GetShellIcon(target, size);
			if (fallback != null)
			{
				if (!ShellIconExtractor.IsBlankShortcutIcon(target, fallback))
				{
					AppLogger.Log($"Taskbar: the shortcut {Path.GetFileName(source)} gave Windows' blank file; its Store app's own icon is drawn ({size} px)");
					return fallback;
				}
				fallback.Dispose();
			}
		}
		blank = true;
		return null;
	}

	private static string? GetStoreShortcutTarget(string source)
	{
		if (!source.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		string appId = ShortcutResolver.ResolveShortcut(source).AppId;
		if (!appId.Contains('!'))
		{
			return null;
		}
		return "shell:AppsFolder\\" + appId;
	}

	private void SetSmallIcon(string key, SKImage? image)
	{
		_icons[key] = image;
		_iconVersion++;
	}

	private void EnsureLargeIcon(string key, string? source, DateTime now)
	{
		if (string.IsNullOrEmpty(source) || _largeIcons.GetValueOrDefault(key) != null ||
			_pendingLargeIcons.Contains(key) || _iconRetryGate.IsBlocked(key, source, large: true, now))
		{
			return;
		}
		SKImage? image = LoadCachedIcon(source, GetLargeIconSize());
		if (image != null)
		{
			_iconRetryGate.Clear(key, large: true);
			_largeIcons[key] = image;
			_iconVersion++;
		}
		else
		{
			_pendingLargeIcons.TryAdd(key, source);
		}
	}

	private int GetLargeIconSize()
	{
		return (int)MathF.Ceiling((float)(_iconSize * 170) / 100f);
	}

	private Dictionary<string, SKImage> CopyLoadedIcons(Dictionary<string, SKImage?> loaded,
		WallpaperImageCache pending, IReadOnlyDictionary<string, SKImage>? previous)
	{
		var icons = new Dictionary<string, SKImage>(loaded.Count);
		foreach (var (key, image) in loaded)
		{
			if (image != null)
			{
				icons[key] = image;
			}
		}
		// Keep the published image visible while its replacement is being extracted at the new size.
		if (previous != null && (pending.GetEntryCount() != 0 || _pendingNetworkIcons.Count != 0))
		{
			foreach (var (key, image) in previous)
				if (pending.Contains(key) || _pendingNetworkIcons.Contains(key)) icons.TryAdd(key, image);
		}
		return icons;
	}

	private void ScheduleIconLoad()
	{
		if (_iconLoadScheduled)
		{
			return;
		}
		_iconLoadScheduled = true;
		try
		{
			_dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(LoadIconBatch));
		}
		catch (InvalidOperationException)
		{
			_iconLoadScheduled = false;
		}
	}

	private void LoadIconBatch()
	{
		_iconLoadScheduled = false;
		if (_stopped)
		{
			return;
		}
		long startedAt = Stopwatch.GetTimestamp();
		_pendingIcons.EvictUntil((string appId, string iconPath) =>
		{
			if (IsNetworkIcon(iconPath))
			{
				QueueNetworkIcon(appId, iconPath);
			}
			else
			{
				SKImage? image = ExtractAppIcon(iconPath, _iconSize, out var blank);
				_shellIconCount++;
				_extractedSources.Add(iconPath);
				if (blank)
				{
					ScheduleBlankIconRetry(appId, iconPath);
				}
				if (image != null)
				{
					_iconRetryGate.Clear(appId, large: false);
					_blankIconRetries.Remove(appId);
					TaskbarIconCache.SaveIcon(iconPath, _iconSize, image);
				}
				else if (!blank)
				{
					RecordIconRetryFailure(appId, iconPath, large: false, DateTime.UtcNow + IconRetryDelay);
				}
				SetSmallIcon(appId, image);
			}
		}, () => Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds, IconBatchMilliseconds);
		if (_pendingIcons.GetEntryCount() == 0 && Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds < IconBatchMilliseconds)
		{
			_pendingLargeIcons.EvictUntil((string appId, string iconPath) =>
			{
				if (_pendingNetworkIcons.Contains(appId) || _largeIcons.GetValueOrDefault(appId) != null ||
					_iconRetryGate.IsBlocked(appId, iconPath, large: true, DateTime.UtcNow))
					return;
				if (IsNetworkIcon(iconPath))
				{
					QueueNetworkIcon(appId, iconPath);
				}
				else
				{
					SKImage? image = ExtractAppIcon(iconPath, GetLargeIconSize(), out var _);
					if (image != null)
					{
						_iconRetryGate.Clear(appId, large: true);
						TaskbarIconCache.SaveIcon(iconPath, GetLargeIconSize(), image);
					}
					else
					{
						RecordIconRetryFailure(appId, iconPath, large: true, DateTime.UtcNow + IconRetryDelay);
					}
					_largeIcons[appId] = image;
					_iconVersion++;
				}
			}, () => Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds, IconBatchMilliseconds);
		}
		RefreshShellState();
	}

	private void RefreshCachedIcons()
	{
		long startedAt = Stopwatch.GetTimestamp();
		TaskbarIconCache.CleanupStaleIcons();
		_iconsToRefresh.EvictUntil((string appId, string iconPath) =>
		{
			_extractedSources.Add(iconPath);
			if (!IsNetworkIcon(iconPath))
			{
				SKImage? image = ExtractAppIcon(iconPath, _iconSize, out var blank);
				if (image == null)
				{
					if (blank)
					{
						_extractedSources.Remove(iconPath);
					}
				}
				else if (TaskbarIconCache.SaveIcon(iconPath, _iconSize, image))
				{
					SetSmallIcon(appId, image);
					SKImage? largeImage = ExtractAppIcon(iconPath, GetLargeIconSize(), out var _);
					if (largeImage != null)
					{
						TaskbarIconCache.SaveIcon(iconPath, GetLargeIconSize(), largeImage);
						_largeIcons[appId] = largeImage;
					}
				}
				else
				{
					image.Dispose();
				}
			}
		}, () => Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds, IconBatchMilliseconds);
		if (_iconsToRefresh.GetEntryCount() > 0)
		{
			ScheduleShellRefresh();
		}
	}

	private void ScheduleBlankIconRetry(string key, string source)
	{
		int attempt = ((!_blankIconRetries.TryGetValue(key, out var previous)) ? 1 : (previous + 1));
		_blankIconRetries[key] = attempt;
		TimeSpan retryDelay = attempt >= MaxBlankIconAttempts ? SlowBlankIconRetryDelay : IconRetryDelay;
		string nextStep = attempt >= MaxBlankIconAttempts
			? $"asked again in {retryDelay.TotalSeconds:0} s"
			: $"asked again in {retryDelay.TotalSeconds:0} s ({attempt} of {MaxBlankIconAttempts})";
		AppLogger.Log($"Taskbar: Windows gave {key}'s icon as a blank file (the Store may be updating it); {nextStep}");
		// The shell timer revisits only pinned and running apps. Closed apps need no callbacks.
		RecordIconRetryFailure(key, source, large: false, DateTime.UtcNow + retryDelay);
	}

	private void RecordIconRetryFailure(string key, string? source, bool large, DateTime retryAfterUtc)
	{
		_iconRetryGate.RecordFailure(key, source, large, retryAfterUtc);
		double remainingMs = Math.Max(0.0, (retryAfterUtc - DateTime.UtcNow).TotalMilliseconds);
		long nowMs = Environment.TickCount64;
		long dueAt = nowMs + Math.Max(1L, (long)Math.Ceiling(remainingMs));
		if (_nextIconRetryAt <= nowMs || dueAt < _nextIconRetryAt)
		{
			_nextIconRetryAt = dueAt;
		}
	}

	private bool IsNetworkIcon(string path)
	{
		if (_networkPathCache.TryGetValue(path, out var value))
		{
			return value;
		}
		bool isNetwork = PathNormalizer.IsNetworkPath(path, IsNetworkDrive);
		if (!isNetwork && path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
		{
			isNetwork = PathNormalizer.IsNetworkPath(ShortcutResolver.ResolveShortcut(path).Target, IsNetworkDrive);
		}
		_networkPathCache[path] = isNetwork;
		if (isNetwork)
		{
			AppLogger.Log("Taskbar: an icon on the network is read apart from the bar (" + Path.GetFileName(path) + ")");
		}
		return isNetwork;
	}

	private static bool IsNetworkDrive(char driveLetter)
	{
		return GetDriveTypeW(driveLetter + ":\\") == DriveRemote;
	}

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetDriveTypeW")]
	private static extern uint GetDriveTypeW(string path);

	private void QueueNetworkIcon(string key, string source)
	{
		if (!_pendingNetworkIcons.Add(key))
		{
			return;
		}
		var queue = _networkIconQueue ??= new BlockingCollection<(string Key, string Source, int Small, int Large)>();
		if (_networkIconWorker == null)
		{
			_networkIconWorker = new Thread(() => LoadNetworkIcons(queue))
			{
				IsBackground = true,
				Name = "Taskbar network icons"
			};
			_networkIconWorker.SetApartmentState(ApartmentState.STA);
			_networkIconWorker.Start();
		}
		queue.Add((key, source, _icons.GetValueOrDefault(key) == null ? _iconSize : 0,
			_largeIcons.GetValueOrDefault(key) == null ? GetLargeIconSize() : 0));
	}

	private void LoadNetworkIcons(BlockingCollection<(string Key, string Source, int Small, int Large)> queue)
	{
		foreach (var item in queue.GetConsumingEnumerable())
		{
			long timestamp = Stopwatch.GetTimestamp();
			SKImage? small = item.Small > 0 ? ShellIconExtractor.GetShellIcon(item.Source, item.Small) : null;
			SKImage? large = item.Large > 0 && (item.Small == 0 || small != null)
				? ShellIconExtractor.GetShellIcon(item.Source, item.Large) : null;
			double totalMilliseconds = Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds;
			if (totalMilliseconds > 2000.0)
			{
				AppLogger.Log($"Taskbar: the icon of {Path.GetFileName(item.Source)} took {totalMilliseconds / 1000.0:0.0} s from the network");
			}
			try
			{
				_dispatcher.BeginInvoke(DispatcherPriority.Normal, () => PublishNetworkIcons(item.Key, item.Source, item.Small, item.Large, small, large));
			}
			catch (InvalidOperationException)
			{
				small?.Dispose();
				large?.Dispose();
			}
		}
	}

	private void PublishNetworkIcons(string key, string source, int smallSize, int largeSize, SKImage? small, SKImage? large)
	{
		_pendingNetworkIcons.Remove(key);
		if (_stopped || (smallSize != 0 && smallSize != _iconSize) || (largeSize != 0 && largeSize != GetLargeIconSize()))
		{
			small?.Dispose();
			large?.Dispose();
			_windowsDirty = true;
			if (!_stopped && !_suspended) RefreshShellState();
			return;
		}
		_shellIconCount++;
		_extractedSources.Add(source);
		if (small != null)
		{
			TaskbarIconCache.SaveIcon(source, smallSize, small);
		}
		if (large != null)
		{
			TaskbarIconCache.SaveIcon(source, largeSize, large);
		}
		if (smallSize > 0)
		{
			SetSmallIcon(key, small);
			if (small == null)
				RecordIconRetryFailure(key, source, large: false, DateTime.UtcNow + IconRetryDelay);
			else
			{
				_iconRetryGate.Clear(key, large: false);
				_blankIconRetries.Remove(key);
			}
		}
		if (largeSize > 0)
		{
			_largeIcons[key] = large;
			_iconVersion++;
			if (large == null)
				RecordIconRetryFailure(key, source, large: true, DateTime.UtcNow + IconRetryDelay);
			else
				_iconRetryGate.Clear(key, large: true);
		}
		RefreshShellState();
	}

	private void StopNetworkIconWorker()
	{
		_networkIconQueue?.CompleteAdding();
	}
}

internal sealed class TaskbarIconRetryGate
{
	// A pin and its running windows can supply different sources for the same key.
	private readonly Dictionary<(string Key, bool Large), Dictionary<string, DateTime>> _failures = new();

	internal void Reset() => _failures.Clear();

	public bool IsBlocked(string key, string? source, bool large, DateTime nowUtc)
	{
		return _failures.TryGetValue((key, large), out var failures)
			&& failures.TryGetValue(source ?? string.Empty, out var retryAfter) && nowUtc < retryAfter;
	}

	public void RecordFailure(string key, string? source, bool large, DateTime retryAfterUtc)
	{
		if (!_failures.TryGetValue((key, large), out var failures))
			_failures[(key, large)] = failures = new(StringComparer.OrdinalIgnoreCase);
		failures[source ?? string.Empty] = retryAfterUtc;
	}

	public void Clear(string key, bool large)
	{
		_failures.Remove((key, large));
	}

	public long NextRetryAtMs(DateTime nowUtc, long nowMs)
	{
		DateTime? earliest = null;
		foreach (var failures in _failures.Values)
		{
			foreach (DateTime retryAfter in failures.Values)
			{
				if (retryAfter > nowUtc && (earliest is null || retryAfter < earliest))
					earliest = retryAfter;
			}
		}
		if (earliest is not DateTime retryAt)
			return long.MaxValue;
		return nowMs + Math.Max(1L, (long)Math.Ceiling((retryAt - nowUtc).TotalMilliseconds));
	}
}
