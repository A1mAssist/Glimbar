using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Glimbar.App;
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

	private readonly List<FileSystemWatcher> _watchers = new List<FileSystemWatcher>();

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

	public static string GetScreenshotsFolder()
	{
		return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
	}

	public static string GetRecordingsFolder()
	{
		return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Glimbar");
	}

	public void StartWatching()
	{
		TryRescan();
		string[] folders = new string[2]
		{
			GetScreenshotsFolder(),
			GetRecordingsFolder()
		};
		foreach (string folder in folders)
		{
			try
			{
				Directory.CreateDirectory(folder);
				FileSystemWatcher watcher = new FileSystemWatcher(folder)
				{
					IncludeSubdirectories = false,
					NotifyFilter = (NotifyFilters.FileName | NotifyFilters.LastWrite)
				};
				watcher.Created += delegate
				{
					ScheduleRescan();
				};
				watcher.Deleted += delegate
				{
					ScheduleRescan();
				};
				watcher.Renamed += delegate
				{
					ScheduleRescan();
				};
				watcher.Changed += delegate
				{
					ScheduleRescan();
				};
				watcher.EnableRaisingEvents = true;
				_watchers.Add(watcher);
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
			{
				AppLogger.Log("Captures: cannot watch " + folder + ": " + exception.Message);
			}
		}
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
			if (_disposed)
			{
				return;
			}
		}
		ThreadPool.QueueUserWorkItem(_ => TryRescan());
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
			if (_disposed)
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

	private void ScheduleRescan()
	{
		lock (_syncRoot)
		{
			if (_disposed)
			{
				return;
			}
			if (_rescanTimer == null)
			{
				_rescanTimer = new Timer(delegate
				{
					TryRescan();
				}, null, RescanDelayMs, Timeout.Infinite);
			}
			else
			{
				_rescanTimer.Change(RescanDelayMs, Timeout.Infinite);
			}
		}
	}

	private void TryRescan()
	{
		try
		{
			Rescan();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Captures: rescan failed: " + exception.Message);
		}
	}

	private void Rescan()
	{
		List<(string Path, DateTime Written)> screenshotFiles = ListFiles(GetScreenshotsFolder());
		List<(string Path, DateTime Written)> recordingFiles = ListFiles(GetRecordingsFolder());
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
			if (_disposed)
			{
				return;
			}
			pathsChanged = !timestamps.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(_timestamps.Keys);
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
			AppLogger.Log("Captures: cannot list " + folder + ": " + exception.Message);
			return new List<(string, DateTime)>();
		}
	}

	private void LoadThumbnails()
	{
		while (true)
		{
			string path;
			DateTime written;
			lock (_syncRoot)
			{
				while (_pendingPaths.Count == 0 && !_disposed)
				{
					Monitor.Wait(_syncRoot);
				}
				if (_disposed)
				{
					break;
				}
				path = _pendingPaths.Dequeue();
				written = _timestamps.GetValueOrDefault(path);
			}
			var extraction = ShellIconExtractor.GetShellImageWithTimeout(path, ThumbnailWidth, ThumbnailHeight, thumbnailOnly: false, ThumbnailExtractionTimeoutMs);
			SKImage? thumbnail = extraction.Image;
			if (extraction.TimedOut)
			{
				AppLogger.Log($"Thumbnail: Windows did not answer for {Path.GetFileName(path)} within {ThumbnailExtractionTimeoutMs} ms");
			}
			else if (extraction.Error is { } extractionError)
			{
				AppLogger.Log("Thumbnail: " + extractionError.Message);
			}
			lock (_syncRoot)
			{
				if (_disposed)
				{
					thumbnail?.Dispose();
					break;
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
				AppLogger.Log("Thumbnail handler: " + handlerError.Message);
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
			_rescanTimer?.Dispose();
			_rescanTimer = null;
			Monitor.PulseAll(_syncRoot);
			foreach (var value in _thumbnails.Values)
			{
				value.Image?.Dispose();
			}
			foreach (SKImage retiredImage in _retiredImages)
			{
				retiredImage.Dispose();
			}
			_thumbnails.Clear();
			_lastUsedAt.Clear();
			_retiredImages.Clear();
		}
		foreach (FileSystemWatcher watcher in _watchers)
		{
			watcher.Dispose();
		}
	}
}
