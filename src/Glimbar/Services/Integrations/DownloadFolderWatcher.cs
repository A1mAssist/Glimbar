using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.IO.Enumeration;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Platform.Interop;

namespace Glimbar.Services.Integrations;

internal sealed class DownloadFolderWatcher : IDisposable
{
	private const double MinScanIntervalSeconds = 0.9;

	private const double IdleRescanSeconds = 30.0;

	private readonly PartialFileMonitor _monitor = new PartialFileMonitor();

	private readonly Stopwatch _clock = Stopwatch.StartNew();

	private readonly ConcurrentQueue<(string From, string To)> _renames = new ConcurrentQueue<(string, string)>();

	private FileSystemWatcher? _watcher;

	private string? _downloadsFolder;

	private volatile bool _refreshPending;

	private volatile bool _watchSizeChanges;

	private double _lastScanSeconds = -10.0;

	private Task<List<PartialFile>?>? _scanTask;

	private double _scanStartedAt;

	public event Action? RefreshRequested;

	public event Action<string>? DownloadCompleted;

	public IReadOnlyList<DownloadProgress> ActiveDownloads => _monitor.Downloads;

	public bool HasActiveDownloads()
	{
		return _monitor.HasActiveDownloads();
	}

	public bool NeedsPolling()
	{
		if (!_refreshPending && !_monitor.HasActiveDownloads())
		{
			return _scanTask != null;
		}
		return true;
	}

	public void StartWatching()
	{
		_downloadsFolder = KnownFolderResolver.GetDownloadsPath();
		if (_downloadsFolder == null || !Directory.Exists(_downloadsFolder))
		{
			AppLogger.Log("Downloads folder not found; download activity is off.");
			return;
		}
		try
		{
			_watcher = new FileSystemWatcher(_downloadsFolder)
			{
				NotifyFilter = (NotifyFilters.FileName | NotifyFilters.Size),
				IncludeSubdirectories = false
			};
			_watcher.Created += OnFileChanged;
			_watcher.Deleted += OnFileChanged;
			_watcher.Renamed += OnFileChanged;
			_watcher.Changed += OnSizeChanged;
			_watcher.Error += (object sender, ErrorEventArgs errorEvent) =>
			{
				AppLogger.Log("Download watcher failed: " + errorEvent.GetException().Message);
			};
			_watcher.EnableRaisingEvents = true;
			_refreshPending = true;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Download watcher unavailable: " + exception.Message);
		}
	}

	private void OnFileChanged(object sender, FileSystemEventArgs e)
	{
		if (TryGetPartialRename(e, out RenamedEventArgs? renamed))
		{
			_renames.Enqueue((renamed.OldFullPath, renamed.FullPath));
		}
		else if (!PartialFileMonitor.HasTempSuffix(e.FullPath))
		{
			return;
		}
		_refreshPending = true;
		RefreshRequested?.Invoke();
	}

	private void OnSizeChanged(object sender, FileSystemEventArgs e)
	{
		if (_watchSizeChanges && !_refreshPending && PartialFileMonitor.HasTempSuffix(e.FullPath))
		{
			_refreshPending = true;
		}
	}

	private static bool TryGetPartialRename(FileSystemEventArgs e, [NotNullWhen(true)] out RenamedEventArgs? renamed)
	{
		renamed = e as RenamedEventArgs;
		if (renamed != null)
		{
			return PartialFileMonitor.HasTempSuffix(renamed.OldFullPath);
		}
		return false;
	}

	public void PollDownloads()
	{
		if (_downloadsFolder == null)
		{
			return;
		}
		if (_scanTask is { IsCompleted: true } task)
		{
			_scanTask = null;
			while (_renames.TryDequeue(out var rename))
			{
				_monitor.HandleRenamed(rename.From, rename.To);
			}
			if (task.Result is { } partialFiles)
			{
				foreach (string completedPath in _monitor.Track(partialFiles, _scanStartedAt))
				{
					DownloadCompleted?.Invoke(completedPath);
				}
			}
			_watchSizeChanges = _monitor.HasStalledDownloads();
		}
		if (_scanTask != null)
		{
			return;
		}
		double nowSeconds = _clock.Elapsed.TotalSeconds;
		bool stalledRescanDue = _monitor.HasStalledDownloads() && nowSeconds - _lastScanSeconds >= IdleRescanSeconds;
		if (((_refreshPending || _monitor.HasActiveDownloads()) | stalledRescanDue) && nowSeconds - _lastScanSeconds >= MinScanIntervalSeconds)
		{
			_lastScanSeconds = nowSeconds;
			_refreshPending = false;
			_scanStartedAt = nowSeconds;
			string folder = _downloadsFolder;
			_scanTask = Task.Run(() => ScanPartialFiles(folder));
			_scanTask.ContinueWith((Task<List<PartialFile>?> _) =>
			{
				RefreshRequested?.Invoke();
			}, TaskScheduler.Default);
		}
	}

	private static List<PartialFile>? ScanPartialFiles(string folder)
	{
		List<PartialFile> partialFiles = new List<PartialFile>();
		try
		{
			// Filter before allocating the full path. Still query matching files directly:
			// directory metadata may lag behind an active writer or a rename.
			var files = new FileSystemEnumerable<string>(folder, static (ref FileSystemEntry entry) => entry.ToSpecifiedFullPath(),
				new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false })
			{
				ShouldIncludePredicate = static (ref FileSystemEntry entry) =>
					!entry.IsDirectory && PartialFileMonitor.HasTempSuffix(entry.FileName)
			};
			foreach (string path in files)
			{
				try
				{
					partialFiles.Add(new PartialFile(path, new FileInfo(path).Length, GetEmptyDestinationName(path)));
				}
				catch (Exception error) when (error is IOException or UnauthorizedAccessException)
				{
					// Renamed or locked between enumeration and stat.
				}
			}
			return partialFiles;
		}
		catch (Exception scanError)
		{
			AppLogger.Log("Downloads folder could not be read: " + scanError.Message);
			return null;
		}
	}

	private static string? GetEmptyDestinationName(string partialPath)
	{
		string? destinationPath = PartialFileMonitor.GetDownloadedPath(partialPath);
		if (destinationPath != null)
		{
			FileInfo fileInfo = new FileInfo(destinationPath);
			if (fileInfo.Exists && fileInfo.Length == 0L)
			{
				return fileInfo.Name;
			}
		}
		return null;
	}

	public void Dispose()
	{
		if (_watcher is not { } watcher)
		{
			return;
		}
		try
		{
			watcher.EnableRaisingEvents = false;
			watcher.Dispose();
		}
		catch (Exception error)
		{
			AppLogger.Log($"Download watcher disposal failed (0x{error.HResult:X8}).");
		}
		finally
		{
			_watcher = null;
		}
	}
}
