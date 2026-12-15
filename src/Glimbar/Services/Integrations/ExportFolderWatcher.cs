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

	private readonly GrowingFileMonitor _monitor = new GrowingFileMonitor();

	private readonly List<FileSystemWatcher> _watchers = new List<FileSystemWatcher>();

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

	public void SetWatchFolders(IEnumerable<string> folders)
	{
		ResetWatchers();
		foreach (string item in (from text in folders
								 select text.Trim() into text
								 where text.Length > 0
								 select text).Distinct(StringComparer.OrdinalIgnoreCase))
		{
			if (!Directory.Exists(item))
			{
				AppLogger.Log("Export folder not found: " + item);
				continue;
			}
			try
			{
				FileSystemWatcher fileSystemWatcher = new FileSystemWatcher(item)
				{
					NotifyFilter = (NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite),
					IncludeSubdirectories = true
				};
				fileSystemWatcher.Created += OnFileChanged;
				fileSystemWatcher.Changed += OnFileChanged;
				fileSystemWatcher.Renamed += OnFileChanged;
				fileSystemWatcher.Error += (object sender, ErrorEventArgs errorEvent) =>
				{
					AppLogger.Log("Export watcher failed: " + errorEvent.GetException().Message);
				};
				fileSystemWatcher.EnableRaisingEvents = true;
				_watchers.Add(fileSystemWatcher);
			}
			catch (Exception exception)
			{
				AppLogger.Log("Export watcher unavailable for " + item + ": " + exception.Message);
			}
		}
	}

	private void OnFileChanged(object sender, FileSystemEventArgs e)
	{
		if (GrowingFileMonitor.IsSupportedFile(e.FullPath))
		{
			bool newPath;
			lock (_syncRoot)
			{
				newPath = _changedPaths.Add(e.FullPath);
			}
			bool wasPending = _refreshPending;
			_refreshPending = true;
			if (newPath || !wasPending)
			{
				RefreshRequested?.Invoke();
			}
		}
	}

	public void PollExports()
	{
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
			_refreshPending = false;
			string[] paths;
			lock (_syncRoot)
			{
				paths = _changedPaths.ToArray();
			}
			_scanStartedAt = totalSeconds;
			_scanTask = Task.Run(() => (paths: paths, ReadGrowingFiles(paths)));
			_scanTask.ContinueWith((Task<(string[] Paths, List<GrowingFile> Files)> _) =>
			{
				RefreshRequested?.Invoke();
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
		foreach (FileSystemWatcher fileSystemWatcher in _watchers)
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
		_watchers.Clear();
		lock (_syncRoot)
		{
			_changedPaths.Clear();
		}
		_scanTask = null;
	}

	public void Dispose()
	{
		ResetWatchers();
	}
}
