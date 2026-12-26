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

	private readonly Func<string?> _resolveFolder;
	private readonly object _gate = new();
	private volatile PartialFileMonitor? _monitor;
	private bool _disposed;

	private readonly Stopwatch _clock = Stopwatch.StartNew();

	private readonly ConcurrentQueue<(string From, string To)> _renames = new ConcurrentQueue<(string, string)>();

	private FileSystemWatcher? _watcher;

	private volatile string? _downloadsFolder;

	private volatile bool _refreshPending;

	private volatile bool _watchSizeChanges;

	private double _lastScanSeconds = -10.0;

	private Task<List<PartialFile>?>? _scanTask;

	private double _scanStartedAt;

	public event Action? RefreshRequested;

	public event Action<string>? DownloadCompleted;

	internal DownloadFolderWatcher(Func<string?>? resolveFolder = null)
	{
		_resolveFolder = resolveFolder ?? KnownFolderResolver.GetDownloadsPath;
	}

	public IReadOnlyList<DownloadProgress> ActiveDownloads => _monitor?.Downloads ?? [];

	public bool HasActiveDownloads() => _monitor?.HasActiveDownloads() == true;

	public bool NeedsPolling() => _refreshPending || _scanTask != null || HasActiveDownloads();

	public void SetEnabled(bool enabled)
	{
		lock (_gate)
		{
			if (_disposed || enabled == (_monitor != null)) return;
			if (!enabled)
			{
				StopWatching();
				return;
			}
			var monitor = _monitor = new PartialFileMonitor();
			_ = Task.Run(() => StartWatching(monitor));
		}
	}

	private void StartWatching(PartialFileMonitor monitor)
	{
		if (_monitor != monitor) return;
		FileSystemWatcher? watcher = null;
		try
		{
			string? folder = _resolveFolder();
			if (_monitor != monitor) return;
			if (folder == null || !Directory.Exists(folder))
			{
				AppLogger.Log("Downloads folder not found; download activity is off.");
				return;
			}
			watcher = new FileSystemWatcher(folder)
			{
				NotifyFilter = (NotifyFilters.FileName | NotifyFilters.Size),
				IncludeSubdirectories = false
			};
			watcher.Created += OnFileChanged;
			watcher.Deleted += OnFileChanged;
			watcher.Renamed += OnFileChanged;
			watcher.Changed += OnSizeChanged;
			watcher.Error += (object sender, ErrorEventArgs errorEvent) =>
			{
				AppLogger.Log("Download watcher failed: " + errorEvent.GetException().Message);
			};
			watcher.EnableRaisingEvents = true;
			lock (_gate)
			{
				if (_monitor != monitor) return;
				_watcher = watcher;
				watcher = null;
				_refreshPending = true;
				_downloadsFolder = folder;
			}
			RefreshRequested?.Invoke();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Download watcher unavailable: " + exception.Message);
		}
		finally { watcher?.Dispose(); }
	}

	private void OnFileChanged(object sender, FileSystemEventArgs e)
	{
		lock (_gate)
		{
			if (sender != _watcher) return;
			if (TryGetPartialRename(e, out RenamedEventArgs? renamed))
				_renames.Enqueue((renamed.OldFullPath, renamed.FullPath));
			else if (!PartialFileMonitor.HasTempSuffix(e.FullPath))
				return;
			if (_refreshPending) return;
			_refreshPending = true;
		}
		RefreshRequested?.Invoke();
	}

	private void OnSizeChanged(object sender, FileSystemEventArgs e)
	{
		if (_watchSizeChanges && !_refreshPending) OnFileChanged(sender, e);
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
		if (_downloadsFolder is not { } folder || _monitor is not { } monitor)
		{
			return;
		}
		if (_scanTask is { IsCompleted: true } task)
		{
			_scanTask = null;
			while (_renames.TryDequeue(out var rename))
			{
				monitor.HandleRenamed(rename.From, rename.To);
			}
			if (task.Result is { } partialFiles)
			{
				foreach (string completedPath in monitor.Track(partialFiles, _scanStartedAt))
				{
					DownloadCompleted?.Invoke(completedPath);
				}
			}
			_watchSizeChanges = monitor.HasStalledDownloads();
		}
		if (_scanTask != null)
		{
			return;
		}
		double nowSeconds = _clock.Elapsed.TotalSeconds;
		bool stalledRescanDue = monitor.HasStalledDownloads() && nowSeconds - _lastScanSeconds >= IdleRescanSeconds;
		if ((_refreshPending || monitor.HasActiveDownloads() || stalledRescanDue) && nowSeconds - _lastScanSeconds >= MinScanIntervalSeconds)
		{
			_lastScanSeconds = nowSeconds;
			_refreshPending = false;
			_scanStartedAt = nowSeconds;
			_scanTask = Task.Run(() => ScanPartialFiles(folder));
			_scanTask.ContinueWith((Task<List<PartialFile>?> _) =>
			{
				if (_monitor == monitor) RefreshRequested?.Invoke();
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
		lock (_gate)
		{
			_disposed = true;
			StopWatching();
		}
	}

	private void StopWatching()
	{
		_monitor = null;
		_downloadsFolder = null;
		_scanTask = null;
		_refreshPending = _watchSizeChanges = false;
		_lastScanSeconds = -10.0;
		_renames.Clear();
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
