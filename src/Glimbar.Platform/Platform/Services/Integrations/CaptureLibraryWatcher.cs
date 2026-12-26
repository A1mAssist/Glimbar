using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Glimbar.Core.Integrations;
using Glimbar.Platform.Windows;
using SkiaSharp;
using Glimbar.Core.Clipboard;

namespace Glimbar.Services.Integrations;

internal sealed class CaptureLibraryWatcher : IDisposable
{
	private const int ItemsPerKind = 60;

	private const int ThumbnailWidth = 360;

	private const int ThumbnailHeight = 202;

	private const int RescanDelayMs = 400;

	private const int MaxLoadedThumbnails = 24;

	private const long MinimumIdleMs = 2000L;

	private readonly object _syncRoot = new object();

	private readonly Dictionary<string, (SKImage? Image, DateTime Written)> _thumbnails = new(StringComparer.OrdinalIgnoreCase);

	private readonly Dictionary<string, long> _lastUsedAt = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

	private readonly List<SKImage> _retiredImages = new List<SKImage>();

	private readonly Queue<string> _pendingPaths = new Queue<string>();

	private readonly HashSet<string> _requestedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private readonly Func<(string Screenshots, string Recordings)> _resolveFolders;
	private List<FileSystemWatcher>? _watchers;
	private bool _scanRunning;
	private bool _scanPending;

	private IReadOnlyDictionary<CaptureKind, IReadOnlyList<CaptureItem>> _captures = new Dictionary<CaptureKind, IReadOnlyList<CaptureItem>>();

	private Dictionary<string, DateTime> _timestamps = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);

	private Thread? _thumbnailThread;

	private Timer? _rescanTimer;

	private Func<string?>? _inProgressPathProvider;

	private bool _disposed;

	public event Action? Changed;

	public event Action? FilesChanged;

	private const long IdleLifetimeMs = 60000L;

	private const long CleanupIntervalMs = 5000L;

	private const int ThumbnailExtractionTimeoutMs = 5000;

	private long _lastCleanupAt;

	internal CaptureLibraryWatcher(Func<(string Screenshots, string Recordings)>? resolveFolders = null)
	{
		_resolveFolders = resolveFolders ?? (() => (GetScreenshotsFolder(), GetRecordingsFolder()));
	}

	public static string GetScreenshotsFolder()
	{
		return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
	}

	public static string GetRecordingsFolder()
	{
		return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Glimbar");
	}

	public void SetEnabled(bool enabled)
	{
		lock (_syncRoot)
		{
			if (_disposed || enabled == (_watchers != null)) return;
			if (!enabled)
			{
				StopWatching();
				return;
			}
			_watchers = [];
			Refresh();
		}
	}

	private void StopWatching()
	{
		_rescanTimer?.Dispose();
		_rescanTimer = null;
		if (_watchers is not null)
			foreach (var watcher in _watchers) watcher.Dispose();
		_watchers = null;
		_scanPending = false;
		_pendingPaths.Clear();
		_requestedPaths.Clear();
		_captures = new Dictionary<CaptureKind, IReadOnlyList<CaptureItem>>();
		_timestamps.Clear();
		foreach (var cached in _thumbnails.Values)
			if (cached.Image != null) _retiredImages.Add(cached.Image);
		_thumbnails.Clear();
		_lastUsedAt.Clear();
		Monitor.PulseAll(_syncRoot);
	}

	private void Watch(List<FileSystemWatcher> active, string folder)
	{
		lock (_syncRoot)
		{
			if (active != _watchers || active.Any(w => string.Equals(w.Path, folder, StringComparison.OrdinalIgnoreCase))) return;
		}
		FileSystemWatcher? watcher = null;
		try
		{
			Directory.CreateDirectory(folder);
			watcher = new FileSystemWatcher(folder)
			{
				NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite
			};
			watcher.Created += ScheduleRescan;
			watcher.Deleted += ScheduleRescan;
			watcher.Renamed += ScheduleRescan;
			watcher.Changed += ScheduleRescan;
			watcher.EnableRaisingEvents = true;
			lock (_syncRoot)
			{
				if (active != _watchers) return;
				active.Add(watcher);
				watcher = null;
			}
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
		{
			PlatformLog.Log("Captures: cannot watch " + folder + ": " + exception.Message);
		}
		finally { watcher?.Dispose(); }
	}

	public void SetInProgressPathProvider(Func<string?>? provider)
	{
		lock (_syncRoot)
		{
			_inProgressPathProvider = provider;
		}
	}

	public void Refresh()
	{
		lock (_syncRoot)
		{
			if (_watchers is null) return;
			_scanPending = true;
			if (_scanRunning) return;
			_scanRunning = true;
		}
		ThreadPool.QueueUserWorkItem(_ => ScanPendingFolders());
	}

	public IReadOnlyList<CaptureItem> GetCaptures(CaptureKind kind)
	{
		lock (_syncRoot)
		{
			return _captures.GetValueOrDefault(kind) ?? Array.Empty<CaptureItem>();
		}
	}

	public SKImage? GetOrQueueThumbnail(string path)
	{
		lock (_syncRoot)
		{
			if (_watchers is null)
			{
				return null;
			}
			if (_thumbnails.TryGetValue(path, out var thumbnail))
			{
				if (thumbnail.Image != null)
				{
					_lastUsedAt[path] = Environment.TickCount64;
				}
				return thumbnail.Image;
			}
			if (_requestedPaths.Add(path))
			{
				_pendingPaths.Enqueue(path);
			}
			if (_thumbnailThread == null)
			{
				_thumbnailThread = new Thread(LoadThumbnails)
				{
					IsBackground = true,
					Name = "Glimbar thumbnails",
					Priority = ThreadPriority.BelowNormal
				};
				_thumbnailThread.SetApartmentState(ApartmentState.STA);
				_thumbnailThread.Start();
			}
			else
			{
				Monitor.PulseAll(_syncRoot);
			}
			return null;
		}
	}

	private void ScheduleRescan(object sender, FileSystemEventArgs args)
	{
		// A rename away from a supported extension is also a removal.
		if (!IsCapture(args.Name) && !(args is RenamedEventArgs renamed && IsCapture(renamed.OldName))) return;
		lock (_syncRoot)
		{
			if (_watchers is null || !_watchers.Contains((FileSystemWatcher)sender)) return;
			_rescanTimer ??= new Timer(_ => Refresh());
			_rescanTimer.Change(RescanDelayMs, Timeout.Infinite);
		}

		static bool IsCapture(string? name) => name != null &&
			(CaptureLibraryScanner.ClassifyFileName(name, false) != null || CaptureLibraryScanner.ClassifyFileName(name, true) != null);
	}

	private void ScanPendingFolders()
	{
		while (true)
		{
			List<FileSystemWatcher> active;
			lock (_syncRoot)
			{
				if (!_scanPending || _watchers is null)
				{
					_scanRunning = false;
					return;
				}
				active = _watchers;
				_scanPending = false;
			}
			try
			{
				var (screenshots, recordings) = _resolveFolders();
				// Subscribe before enumerating so a save during a slow first scan is not lost.
				Watch(active, screenshots);
				Watch(active, recordings);
				lock (_syncRoot) if (active != _watchers) continue;
				Rescan(active, screenshots, recordings);
			}
			catch (Exception exception)
			{
				PlatformLog.Log("Captures: rescan failed: " + exception.Message);
			}
		}
	}

	private void Rescan(List<FileSystemWatcher> active, string screenshots, string recordings)
	{
		List<(string Path, DateTime Written)> screenshotFiles = ListFiles(screenshots);
		List<(string Path, DateTime Written)> recordingFiles = ListFiles(recordings);
		string? inProgressPath = _inProgressPathProvider?.Invoke();
		if (!string.IsNullOrEmpty(inProgressPath))
		{
			recordingFiles.RemoveAll(file => string.Equals(file.Path, inProgressPath, StringComparison.OrdinalIgnoreCase));
		}
		Dictionary<CaptureKind, IReadOnlyList<CaptureItem>> captures = new Dictionary<CaptureKind, IReadOnlyList<CaptureItem>>
		{
			[CaptureKind.Screenshot] = CaptureLibraryScanner.SelectRecentCaptures(CaptureKind.Screenshot, screenshotFiles, ItemsPerKind),
			[CaptureKind.Snip] = CaptureLibraryScanner.SelectRecentCaptures(CaptureKind.Snip, screenshotFiles, ItemsPerKind),
			[CaptureKind.Recording] = CaptureLibraryScanner.SelectRecentCaptures(CaptureKind.Recording, recordingFiles, ItemsPerKind)
		};
		Dictionary<string, DateTime> timestamps = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
		foreach (CaptureItem capture in captures.Values.SelectMany((IReadOnlyList<CaptureItem> captureItems) => captureItems))
		{
			timestamps.TryAdd(capture.Path, capture.Taken);
		}
		bool pathsChanged;
		lock (_syncRoot)
		{
			if (active != _watchers)
			{
				return;
			}
			pathsChanged = timestamps.Count != _timestamps.Count || timestamps.Keys.Any(path => !_timestamps.ContainsKey(path));
			if (!pathsChanged && timestamps.All(file => file.Value == _timestamps[file.Key]) &&
				!_thumbnails.Values.Any(entry => entry.Image is null)) return;
			_captures = captures;
			_timestamps = timestamps;
			foreach (var (path, cached) in _thumbnails.ToList())
			{
				if (!timestamps.TryGetValue(path, out var written) || written != cached.Written || cached.Image is null)
				{
					if (cached.Image is not null)
					{
						_retiredImages.Add(cached.Image);
					}
					_thumbnails.Remove(path);
					_lastUsedAt.Remove(path);
					_requestedPaths.Remove(path);
				}
			}
		}
		if (pathsChanged)
		{
			FilesChanged?.Invoke();
		}
		Changed?.Invoke();
	}

	private void TrimThumbnailCache()
	{
		int loaded = _thumbnails.Count(entry => entry.Value.Image is not null);
		long now = Environment.TickCount64;
		while (loaded > MaxLoadedThumbnails)
		{
			string? oldestPath = null;
			SKImage? oldestImage = null;
			long oldestUse = long.MaxValue;
			foreach (var (path, entry) in _thumbnails)
			{
				if (entry.Image is null)
				{
					continue;
				}
				long lastUsed = _lastUsedAt.GetValueOrDefault(path);
				if (lastUsed < oldestUse)
				{
					oldestPath = path;
					oldestImage = entry.Image;
					oldestUse = lastUsed;
				}
			}
			if (oldestPath is null || oldestImage is null || now - oldestUse < MinimumIdleMs)
			{
				break;
			}

			// Defer disposal until the render thread has finished using this frame.
			_retiredImages.Add(oldestImage);
			_thumbnails.Remove(oldestPath);
			_lastUsedAt.Remove(oldestPath);
			_requestedPaths.Remove(oldestPath);
			loaded--;
		}
	}

	private static List<(string Path, DateTime Written)> ListFiles(string folder)
	{
		try
		{
			if (!Directory.Exists(folder))
			{
				return new List<(string, DateTime)>();
			}
			return (from fileInfo in new DirectoryInfo(folder).EnumerateFiles()
					where fileInfo.Length > 0
					select (FullName: fileInfo.FullName, LastWriteTime: fileInfo.LastWriteTime)).ToList();
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			PlatformLog.Log("Captures: cannot list " + folder + ": " + exception.Message);
			return new List<(string, DateTime)>();
		}
	}

	private void LoadThumbnails()
	{
		while (true)
		{
			string path;
			DateTime written;
			List<FileSystemWatcher> active;
			lock (_syncRoot)
			{
				while (_pendingPaths.Count == 0 && _watchers != null)
				{
					Monitor.Wait(_syncRoot);
				}
				if (_watchers is null)
				{
					_thumbnailThread = null;
					break;
				}
				active = _watchers;
				path = _pendingPaths.Dequeue();
				written = _timestamps.GetValueOrDefault(path);
			}
			var extraction = ShellIconExtractor.GetShellImageWithTimeout(path, ThumbnailWidth, ThumbnailHeight, thumbnailOnly: false, ThumbnailExtractionTimeoutMs);
			SKImage? thumbnail = extraction.Image;
			if (extraction.TimedOut)
			{
				PlatformLog.Log($"Thumbnail: Windows did not answer for {Path.GetFileName(path)} within {ThumbnailExtractionTimeoutMs} ms");
			}
			else if (extraction.Error is { } extractionError)
			{
				PlatformLog.Log("Thumbnail: " + extractionError.Message);
			}
			lock (_syncRoot)
			{
				if (active != _watchers || !_timestamps.TryGetValue(path, out var current) || current != written)
				{
					thumbnail?.Dispose();
					if (active == _watchers) _requestedPaths.Remove(path);
					continue;
				}
				if (_thumbnails.TryGetValue(path, out var cached) && cached.Image != null)
				{
					_retiredImages.Add(cached.Image);
				}
				_thumbnails[path] = (thumbnail, written);
				if (thumbnail != null)
				{
					_lastUsedAt[path] = Environment.TickCount64;
					TrimThumbnailCache();
				}
			}
			try
			{
				Changed?.Invoke();
			}
			catch (Exception handlerError)
			{
				PlatformLog.Log("Thumbnail handler: " + handlerError.Message);
			}
		}
	}

	public void ReleaseUnusedThumbnails()
	{
		lock (_syncRoot)
		{
			long nowTicks = Environment.TickCount64;
			if (_lastUsedAt.Count > 0 && nowTicks - _lastCleanupAt >= CleanupIntervalMs)
			{
				_lastCleanupAt = nowTicks;
				foreach (var (path, lastUsedTicks) in _lastUsedAt.ToList())
				{
					if (nowTicks - lastUsedTicks >= IdleLifetimeMs)
					{
						if (_thumbnails.Remove(path, out var value) && value.Image != null)
						{
							_retiredImages.Add(value.Image);
						}
						_lastUsedAt.Remove(path);
						_requestedPaths.Remove(path);
					}
				}
			}
			foreach (SKImage retiredImage in _retiredImages)
			{
				retiredImage.Dispose();
			}
			_retiredImages.Clear();
		}
	}

	public void Dispose()
	{
		lock (_syncRoot)
		{
			_disposed = true;
			StopWatching();
			foreach (SKImage retiredImage in _retiredImages)
			{
				retiredImage.Dispose();
			}
			_retiredImages.Clear();
		}
	}
}
