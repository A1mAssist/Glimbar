using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Glimbar.App;

namespace Glimbar.Services.Integrations;

internal sealed class ExportFolderWatcher : IDisposable
{
	private const double MinScanIntervalSeconds = 0.9;

	private readonly Stopwatch _clock;

	private GrowingFileMonitor _monitor = new();

	private volatile List<FileSystemWatcher>? _watchers;
	private bool _disposed;

	private readonly HashSet<string> _changedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private readonly object _syncRoot = new object();

	private double _lastScanSeconds = -10.0;

	private volatile bool _refreshPending;

	private Task<(string[] Paths, List<GrowingFile> Files)>? _scanTask;

	private double _scanStartedAt;

	public event Action? RefreshRequested;

	public event Action<ExportDone>? ExportCompleted;

	public ExportFolderWatcher(Stopwatch clock)
	{
		_clock = clock;
	}

	public IReadOnlyList<ExportProgress> ActiveExports => _monitor.Progress;

	public bool HasActiveExports()
	{
		return _monitor.HasActiveExports();
	}

	public bool NeedsPolling()
	{
		if (_watchers is null) return false;
		if (!_refreshPending && !_monitor.HasActiveExports() && _scanTask == null)
		{
			return CountPendingPaths() > 0;
		}
		return true;
	}

	private int CountPendingPaths()
	{
		lock (_syncRoot)
		{
			return _changedPaths.Count;
		}
	}

	public Task SetWatchFoldersAsync(IEnumerable<string> folders)
	{
		if (_disposed) return Task.CompletedTask;
		ResetWatchers();
		var paths = folders.Select(path => path.Trim()).Where(path => path.Length != 0)
			.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
		if (paths.Length == 0) return Task.CompletedTask;
		var active = _watchers = new List<FileSystemWatcher>();
		// Opening a redirected export directory can block for the network timeout.
		return Task.Run(() => WatchFolders(active, paths));
	}

	private void WatchFolders(List<FileSystemWatcher> active, string[] paths)
	{
		void Changed(object sender, FileSystemEventArgs e) => OnFileChanged(active, e);
		foreach (string item in paths)
		{
			if (active != _watchers) return;
			if (!Directory.Exists(item))
			{
				AppLogger.Log("Export folder not found: " + item);
				continue;
			}
			FileSystemWatcher? watcher = null;
			try
			{
				watcher = new FileSystemWatcher(item)
				{
					NotifyFilter = (NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite),
					IncludeSubdirectories = true
				};
				watcher.Created += Changed;
				watcher.Changed += Changed;
				watcher.Renamed += Changed;
				watcher.Error += (object sender, ErrorEventArgs errorEvent) =>
				{
					AppLogger.Log("Export watcher failed: " + errorEvent.GetException().Message);
				};
				watcher.EnableRaisingEvents = true;
				lock (_syncRoot)
				{
					if (active != _watchers) return;
					active.Add(watcher);
					watcher = null;
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("Export watcher unavailable for " + item + ": " + exception.Message);
			}
			finally { watcher?.Dispose(); }
		}
	}

	private void OnFileChanged(List<FileSystemWatcher> active, FileSystemEventArgs e)
	{
		if (!GrowingFileMonitor.IsSupportedFile(e.FullPath)) return;
		lock (_syncRoot)
		{
			if (active != _watchers) return;
			_changedPaths.Add(e.FullPath);
			if (_refreshPending) return;
			_refreshPending = true;
		}
		RefreshRequested?.Invoke();
	}

	public void PollExports()
	{
		if (_watchers is not { } active) return;
		if (_scanTask is { IsCompleted: true } task)
		{
			_scanTask = null;
			if (task.IsCompletedSuccessfully)
			{
				ApplyScan(task.Result.Paths, task.Result.Files, _scanStartedAt);
			}
		}
		if (_scanTask != null || !NeedsPolling())
		{
			return;
		}
		double totalSeconds = _clock.Elapsed.TotalSeconds;
		if (totalSeconds - _lastScanSeconds >= MinScanIntervalSeconds)
		{
			_lastScanSeconds = totalSeconds;
			string[] paths;
			lock (_syncRoot)
			{
				_refreshPending = false;
				paths = _changedPaths.ToArray();
			}
			_scanStartedAt = totalSeconds;
			_scanTask = Task.Run(() => (paths: paths, ReadGrowingFiles(paths)));
			_scanTask.ContinueWith((Task<(string[] Paths, List<GrowingFile> Files)> _) =>
			{
				if (active == _watchers) RefreshRequested?.Invoke();
			}, TaskScheduler.Default);
		}
	}

	private static List<GrowingFile> ReadGrowingFiles(string[] paths)
	{
		List<GrowingFile> files = new List<GrowingFile>(paths.Length);
		foreach (string path in paths)
		{
			try
			{
				FileInfo fileInfo = new FileInfo(path);
				if (fileInfo.Exists)
				{
					files.Add(new GrowingFile(path, fileInfo.Length));
				}
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
			{
				continue;
			}
		}
		return files;
	}

	private void ApplyScan(string[] paths, List<GrowingFile> files, double scanStartedAtSeconds)
	{
		IReadOnlyList<ExportDone> completed = _monitor.Track(files, scanStartedAtSeconds);
		HashSet<string> scannedPaths = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
		lock (_syncRoot)
		{
			_changedPaths.RemoveWhere((string path) => !_monitor.IsTracking(path) && scannedPaths.Contains(path));
		}
		foreach (ExportDone export in completed)
		{
			ExportCompleted?.Invoke(export);
		}
	}

	private void ResetWatchers()
	{
		if (_watchers is not { } previous) return;
		lock (_syncRoot)
		{
			_watchers = null;
			_changedPaths.Clear();
			_refreshPending = false;
		}
		_scanTask = null;
		_monitor = new();
		_lastScanSeconds = -10;
		foreach (FileSystemWatcher fileSystemWatcher in previous)
		{
			try
			{
				fileSystemWatcher.EnableRaisingEvents = false;
				fileSystemWatcher.Dispose();
			}
			catch (Exception error)
			{
				AppLogger.Log($"Export watcher disposal failed (0x{error.HResult:X8}).");
			}
		}
	}

	public void Dispose()
	{
		_disposed = true;
		ResetWatchers();
	}
}
