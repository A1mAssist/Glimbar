using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;

namespace Glimbar.Windowing;

internal sealed class LaunchpadCatalog(AppLauncherCatalog catalog)
{
	private const int IconCapacity = 128;
	private const int MaxWorkers = 3;
	private readonly record struct IconKey(string Path, int Size);

	private readonly Lock _gate = new();
	private readonly Func<string, int, ImageSource?> _readIcon = ReadIcon;
	private Queue<(string? Path, Action Run)> _work = new();
	private readonly Dictionary<IconKey, Task<ImageSource?>> _icons = new();
	private readonly LruCacheIndex<IconKey> _recent = new();
	private int _workers;
	private Task<IReadOnlyList<InstalledApp>>? _snapshot;
	private Task<IReadOnlyList<InstalledApp>>? _refresh;
	private volatile IReadOnlyList<StartFolderShortcut> _shortcuts = [];
	private long _refreshedAt;

	internal LaunchpadCatalog(AppLauncherCatalog catalog, Func<string, int, ImageSource?> readIcon) : this(catalog) => _readIcon = readIcon;

	internal Task<IReadOnlyList<InstalledApp>> GetAppsAsync()
	{
		// Start publishes apps before shortcuts. Wait for both, but not the icon prefetch.
		if (catalog.InventoryReady is { IsCompleted: false } ready) return AfterWarmUpAsync(ready);
		lock (_gate)
		{
			// Keep the visible grid stable during a refresh; adopt the new inventory on the next open.
			if (_refresh is { IsCompleted: true })
			{
				_snapshot = _refresh;
				_refresh = null;
			}
			if (_refresh != null)
				return _snapshot ?? _refresh;

			long startTick = Math.Min(Volatile.Read(ref catalog.AppsRefreshedAt), Volatile.Read(ref catalog.ShortcutsRefreshedAt));
			var apps = catalog.Apps ?? [];
			var shortcuts = catalog.Shortcuts;
			if (startTick != 0 && (_snapshot == null || startTick > _refreshedAt) && (apps.Count > 0 || shortcuts.Count > 0))
			{
				_snapshot = QueueWork(() => Merge(apps, shortcuts), apps);
				_refreshedAt = startTick;
			}
			if (_snapshot != null && IsFresh(_refreshedAt, AppLauncherCatalog.AppsRefreshInterval))
				return _snapshot;

			_refreshedAt = Environment.TickCount64;
			var fallback = _snapshot is { IsCompleted: true } ? _snapshot.Result : apps;
			_refresh = QueueWork(ReadApps, fallback);
			return _snapshot ?? _refresh;
		}
	}

	private async Task<IReadOnlyList<InstalledApp>> AfterWarmUpAsync(Task ready)
	{
		await ready.ConfigureAwait(false);
		return await GetAppsAsync().ConfigureAwait(false);
	}

	private static bool IsFresh(long tick, TimeSpan interval) => tick != 0 && Environment.TickCount64 - tick < interval.TotalMilliseconds;

	private IReadOnlyList<InstalledApp> ReadApps()
	{
		// Reuse Start's warm-up, but never advance its refresh clocks behind the panel's back.
		bool freshApps = IsFresh(Volatile.Read(ref catalog.AppsRefreshedAt), AppLauncherCatalog.AppsRefreshInterval);
		var apps = catalog.Apps ?? [];
		bool freshShortcuts = IsFresh(Volatile.Read(ref catalog.ShortcutsRefreshedAt), AppLauncherCatalog.ShortcutsRefreshInterval);
		var shortcuts = catalog.Shortcuts;
		try
		{
			if ((!freshApps || apps.Count == 0) && InstalledAppCatalog.GetInstalledApps() is { Count: > 0 } updated)
				apps = updated;
			if (!freshShortcuts)
				shortcuts = RecentShortcutScanner.ScanStartMenuShortcuts();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Launchpad: catalog refresh failed: " + exception.Message);
		}

		return Merge(apps, shortcuts);
	}

	internal StartFolderShortcut? FindShortcut(string path) => _shortcuts.FirstOrDefault(link => !link.HasArguments &&
		(link.Path.Equals(path, StringComparison.OrdinalIgnoreCase) || link.Program.Equals(path, StringComparison.OrdinalIgnoreCase)));

	private IReadOnlyList<InstalledApp> Merge(IReadOnlyList<InstalledApp> apps, IReadOnlyList<StartFolderShortcut> shortcuts)
	{
		_shortcuts = shortcuts;
		var listed = apps.Select(app => (app.Name, app.ShellPath)).ToArray();
		var extras = StartMenuShortcutFilter.SelectUnlistedShortcuts(listed, shortcuts)
			.Select(shortcut => new InstalledApp(shortcut.Name, shortcut.Path));
		var unique = apps.Concat(extras).DistinctBy(app => app.ShellPath, StringComparer.OrdinalIgnoreCase);
		// Keep installers' secondary tools behind top-level apps. Never export or edit Windows Start here.
		var tools = shortcuts.Where(link => link.Folder.Length > 0).Select(link => link.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
		var sorted = StartMenuAppAlphabet.Sort(unique, app => app.Name).OrderBy(app => tools.Contains(app.Name)).ToArray();
		if (WindowsStartPinsStore.Read()?.Apps is not { Count: > 0 } pinned) return sorted;
		// Desktop pins can point to a .lnk while AppsFolder supplies an AppUserModelID.
		var order = pinned.Select(pin => sorted.FirstOrDefault(app => app.ShellPath.Equals(pin.ShellPath, StringComparison.OrdinalIgnoreCase))
			?? sorted.FirstOrDefault(app => app.Name.Equals(pin.Name, StringComparison.OrdinalIgnoreCase)))
			.OfType<InstalledApp>().Select(app => app.ShellPath).ToArray();
		return TaskbarSlotSorter.OrderByKeySequence(sorted, app => app.ShellPath, order);
	}

	internal Task<ImageSource?> GetIconAsync(string path, int pixelSize)
	{
		if (string.IsNullOrWhiteSpace(path))
			return Task.FromResult<ImageSource?>(null);
		var key = new IconKey(path, Math.Clamp(pixelSize, 16, 256));
		lock (_gate)
		{
			if (_icons.TryGetValue(key, out var cached))
			{
				_recent.Touch(key);
				return cached;
			}
			return _icons[key] = LoadIconAsync(key);
		}
	}

	internal void PrioritizeIcons(IReadOnlyList<string> entries, int first, int count)
	{
		lock (_gate)
		{
			if (_work.Count == 0) return;
			// A cold swipe can leave several offscreen pages ahead of the visible icons.
			var visible = entries.Skip(first).Take(count).SelectMany(PinnedFolderLayout.ExpandPin).ToHashSet(StringComparer.OrdinalIgnoreCase);
			_work = new(_work.OrderByDescending(job => job.Path == null || visible.Contains(job.Path)));
		}
	}

	private async Task<ImageSource?> LoadIconAsync(IconKey key)
	{
		// Only completed images count towards the LRU. A fast swipe can revisit an in-flight tile.
		var image = await QueueWork(() => _readIcon(key.Path, key.Size), null, key.Path).ConfigureAwait(false);
		lock (_gate)
		{
			if (image == null) _icons.Remove(key);
			else
			{
				_recent.Add(key);
				if (_recent.EvictOldestIfOver(IconCapacity, out var oldest)) _icons.Remove(oldest);
			}
		}
		return image;
	}

	private static ImageSource? ReadIcon(string path, int size)
	{
		using var image = ShellIconExtractor.GetShellIcon(StartMenuPinPath.Expand(path), size);
		using var pixels = image?.PeekPixels();
		if (pixels == null)
			return null;
		var bitmap = BitmapSource.Create(pixels.Width, pixels.Height, 96, 96, PixelFormats.Pbgra32,
			null, pixels.GetPixels(), pixels.RowBytes * pixels.Height, pixels.RowBytes);
		bitmap.Freeze();
		return bitmap;
	}

	// Shell extensions need STA. Drain a page in parallel without holding threads while hidden.
	private Task<T> QueueWork<T>(Func<T> load, T fallback, string? path = null)
	{
		var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
		void Run()
		{
			try
			{
				completion.TrySetResult(load());
			}
			catch (Exception exception)
			{
				AppLogger.Log("Launchpad: shell read failed: " + exception.Message);
				completion.TrySetResult(fallback);
			}
		}
		_work.Enqueue((path, Run));
		if (_workers < MaxWorkers)
		{
			var thread = new Thread(DrainQueue) { IsBackground = true, Name = "Glimbar launchpad shell" };
			thread.SetApartmentState(ApartmentState.STA);
			thread.Start();
			_workers++;
		}
		return completion.Task;
	}

	private void DrainQueue()
	{
		while (true)
		{
			(string? Path, Action Run) next;
			lock (_gate)
			{
				if (!_work.TryDequeue(out next))
				{
					_workers--;
					return;
				}
			}
			next.Run();
		}
	}
}
