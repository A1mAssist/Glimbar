using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Glimbar.App;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;

namespace Glimbar.Shell.Taskbar;

internal sealed class StoreBadgeReader : IDisposable
{
	private const int OpenReadOnly = 1;
	private const int SqliteRow = 100;
	private const int SqliteDone = 101;
	private const string BadgeQuery = "select h.PrimaryId, n.Payload, n.ExpiryTime from Notification n join NotificationHandler h on h.RecordId = n.HandlerId where n.Type = 'badge'";
	internal const long FallbackPollIntervalMs = 2000L;
	private const long MinimumSnapshotIntervalMs = 2000L;

	private static readonly string DatabasePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
		"Microsoft", "Windows", "Notifications", "wpndatabase.db");
	private static readonly IReadOnlyDictionary<string, AppBadge> Empty = new Dictionary<string, AppBadge>();
	private IReadOnlyDictionary<string, AppBadge> _badges = Empty;
	private (DateTime Db, DateTime Wal)? _lastWrite;
	private bool _reportedError;
	private RegistryWatch? _settingsWatch;
	private int _settingsChanged = 1;
	private bool? _badgesEnabled;
	private long _nextSettingsCheck;
	private FileSystemWatcher? _databaseWatch;
	private int _databaseWatchFailed;
	private int _databaseWatchErrorLogged;
	private int _databaseChanged = 1;
	private int _changeSignaled;
	private long _nextSnapshotReadAt;
	private long _nextFallbackCheck;
	private long _nextExpiryCheckAt = long.MaxValue;
	private int _disposed;

	public event Action? Changed;

	public bool IsWatchingDatabase => Volatile.Read(ref _disposed) == 0 && Volatile.Read(ref _databaseWatchFailed) == 0 && _databaseWatch != null;

	public void RequestRefresh()
	{
		Volatile.Write(ref _databaseChanged, 1);
	}

	public long NextCheckAtMs
	{
		get
		{
			if (Volatile.Read(ref _disposed) != 0)
			{
				return long.MaxValue;
			}
			long next = Volatile.Read(ref _databaseChanged) != 0 ? Volatile.Read(ref _nextSnapshotReadAt) : long.MaxValue;
			if (!IsWatchingDatabase)
			{
				next = Math.Min(next, Volatile.Read(ref _nextFallbackCheck));
			}
			next = Math.Min(next, Volatile.Read(ref _nextExpiryCheckAt));
			if (_settingsWatch?.IsOpen() != true)
			{
				next = Math.Min(next, Volatile.Read(ref _nextSettingsCheck));
			}
			return next;
		}
	}

	public StoreBadgeReader()
	{
		try
		{
			RegistryWatch watch = new RegistryWatch(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
			if (watch.IsOpen())
			{
				watch.Changed += OnSettingsChanged;
				_settingsWatch = watch;
			}
			else
			{
				watch.Dispose();
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: badge setting watch could not start: " + exception.Message);
		}
		StartDatabaseWatch();
	}

	private void StartDatabaseWatch()
	{
		FileSystemWatcher? watcher = null;
		try
		{
			string? directory = Path.GetDirectoryName(DatabasePath);
			if (string.IsNullOrEmpty(directory))
			{
				return;
			}
			watcher = new FileSystemWatcher(directory, Path.GetFileName(DatabasePath) + "*")
			{
				NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName | NotifyFilters.CreationTime,
				IncludeSubdirectories = false
			};
			watcher.Changed += OnDatabaseFileChanged;
			watcher.Created += OnDatabaseFileChanged;
			watcher.Deleted += OnDatabaseFileChanged;
			watcher.Renamed += OnDatabaseFileRenamed;
			watcher.Error += OnDatabaseWatchError;
			_databaseWatch = watcher;
			watcher.EnableRaisingEvents = true;
		}
		catch (Exception exception)
		{
			watcher?.Dispose();
			_databaseWatch = null;
			AppLogger.Log("Taskbar: badge file watch could not start: " + exception.Message);
		}
	}

	private void OnSettingsChanged()
	{
		Volatile.Write(ref _settingsChanged, 1);
		SignalChange();
	}

	private void OnDatabaseFileChanged(object sender, FileSystemEventArgs e)
	{
		if (IsBadgeStoreFile(e.Name))
		{
			SignalChange();
		}
	}

	private void OnDatabaseFileRenamed(object sender, RenamedEventArgs e)
	{
		if (IsBadgeStoreFile(e.Name) || IsBadgeStoreFile(e.OldName))
		{
			SignalChange();
		}
	}

	private static bool IsBadgeStoreFile(string? name) =>
		string.Equals(name, "wpndatabase.db", StringComparison.OrdinalIgnoreCase)
		|| string.Equals(name, "wpndatabase.db-wal", StringComparison.OrdinalIgnoreCase);

	private void OnDatabaseWatchError(object sender, ErrorEventArgs e)
	{
		Volatile.Write(ref _databaseWatchFailed, 1);
		if (Interlocked.Exchange(ref _databaseWatchErrorLogged, 1) == 0)
		{
			AppLogger.Log("Taskbar: badge file watch failed; falling back to polling: " + (e.GetException()?.Message ?? "unknown error"));
		}
		SignalChange();
	}

	private void SignalChange()
	{
		Volatile.Write(ref _databaseChanged, 1);
		if (Volatile.Read(ref _disposed) != 0 || Interlocked.Exchange(ref _changeSignaled, 1) != 0)
		{
			return;
		}
		try
		{
			Changed?.Invoke();
		}
		catch (Exception exception)
		{
			Interlocked.Exchange(ref _changeSignaled, 0);
			AppLogger.Log("Taskbar: badge change handler failed: " + exception.Message);
		}
	}

	public IReadOnlyDictionary<string, AppBadge> ReadBadges()
	{
		if (Volatile.Read(ref _disposed) != 0)
		{
			return Empty;
		}
		Volatile.Write(ref _changeSignaled, 0);
		CloseFailedDatabaseWatch();
		long nowMs = Environment.TickCount64;
		bool watching = IsWatchingDatabase;
		bool changed = Volatile.Read(ref _databaseChanged) != 0;
		bool settingsDue = _settingsWatch?.IsOpen() != true && nowMs >= Volatile.Read(ref _nextSettingsCheck);
		bool expiryDue = nowMs >= Volatile.Read(ref _nextExpiryCheckAt);
		bool due = changed || settingsDue || expiryDue || (!watching && nowMs >= Volatile.Read(ref _nextFallbackCheck));
		if (!due)
		{
			return _badges;
		}
		if (nowMs < Volatile.Read(ref _nextSnapshotReadAt))
		{
			if (expiryDue)
			{
				Volatile.Write(ref _nextExpiryCheckAt, Volatile.Read(ref _nextSnapshotReadAt));
			}
			return AreBadgesEnabled() ? _badges : Empty;
		}
		Interlocked.Exchange(ref _databaseChanged, 0);
		Volatile.Write(ref _nextSnapshotReadAt, nowMs + MinimumSnapshotIntervalMs);
		Volatile.Write(ref _nextFallbackCheck, nowMs + FallbackPollIntervalMs);
		try
		{
			if (!AreBadgesEnabled())
			{
				Volatile.Write(ref _nextExpiryCheckAt, long.MaxValue);
				return Empty;
			}
			var write = (File.GetLastWriteTimeUtc(DatabasePath), File.GetLastWriteTimeUtc(DatabasePath + "-wal"));
			if (expiryDue || write != _lastWrite)
			{
				var (badges, nextExpiry) = ReadSnapshot(DateTime.UtcNow, nowMs);
				_badges = badges;
				Volatile.Write(ref _nextExpiryCheckAt, nextExpiry);
				_lastWrite = write;
				_reportedError = false;
			}
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException or DllNotFoundException
			or EntryPointNotFoundException or InvalidOperationException or System.Security.SecurityException)
		{
			if (!_reportedError) AppLogger.Log("Taskbar: Store apps' badges could not be read: " + error.Message);
			_reportedError = true;
			_lastWrite = null;
			_badges = Empty;
			Volatile.Write(ref _nextExpiryCheckAt, long.MaxValue);
			Volatile.Write(ref _databaseChanged, 1);
			Volatile.Write(ref _nextSnapshotReadAt, nowMs + FallbackPollIntervalMs);
		}
		return _badges;
	}

	private void CloseFailedDatabaseWatch()
	{
		if (Volatile.Read(ref _databaseWatchFailed) != 0)
		{
			StopDatabaseWatch();
		}
	}

	private void StopDatabaseWatch()
	{
		FileSystemWatcher? watcher = _databaseWatch;
		_databaseWatch = null;
		if (watcher == null)
		{
			return;
		}
		watcher.Changed -= OnDatabaseFileChanged;
		watcher.Created -= OnDatabaseFileChanged;
		watcher.Deleted -= OnDatabaseFileChanged;
		watcher.Renamed -= OnDatabaseFileRenamed;
		watcher.Error -= OnDatabaseWatchError;
		watcher.Dispose();
	}

	private bool AreBadgesEnabled()
	{
		bool changed = Interlocked.Exchange(ref _settingsChanged, 0) != 0;
		bool watchOpen = _settingsWatch?.IsOpen() == true;
		if (_badgesEnabled is bool cached && !changed && (watchOpen || Environment.TickCount64 < _nextSettingsCheck))
		{
			return cached;
		}
		if (!watchOpen)
		{
			_nextSettingsCheck = Environment.TickCount64 + 30000;
		}
		using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
		bool enabled = key?.GetValue("TaskbarBadges") is not 0;
		_badgesEnabled = enabled;
		return enabled;
	}

	public void Dispose()
	{
		if (Interlocked.Exchange(ref _disposed, 1) != 0)
		{
			return;
		}
		StopDatabaseWatch();
		RegistryWatch? settingsWatch = Interlocked.Exchange(ref _settingsWatch, null);
		if (settingsWatch != null)
		{
			settingsWatch.Changed -= OnSettingsChanged;
			settingsWatch.Dispose();
		}
		Changed = null;
	}

	private static (IReadOnlyDictionary<string, AppBadge> Badges, long NextExpiryAtMs) ReadSnapshot(DateTime now, long nowMs)
	{
		if (!File.Exists(DatabasePath)) return (Empty, long.MaxValue);
		if (Sqlite3_open_v2(EncodeUtf8NullTerminated(DatabasePath), out var database, OpenReadOnly, 0) != 0)
		{
			if (database != 0) Sqlite3_close(database);
			throw new InvalidOperationException("the notification store would not open");
		}
		try
		{
			Sqlite3_busy_timeout(database, 200);
			if (Sqlite3_prepare_v2(database, EncodeUtf8NullTerminated(BadgeQuery), -1, out var statement, 0) != 0)
				throw new InvalidOperationException("the notification store has another shape");
			try
			{
				Dictionary<string, AppBadge> badges = new();
				long nowFileTime = now.ToFileTimeUtc();
				long nextExpiryAtMs = long.MaxValue;
				int status;
				while ((status = Sqlite3_step(statement)) == SqliteRow)
				{
					string? appId = ReadColumn(statement, 0);
					long expiryFileTime = Sqlite3_column_int64(statement, 2);
					if (string.IsNullOrWhiteSpace(appId) || AppBadge.IsExpired(expiryFileTime, now)) continue;
					if (expiryFileTime > 0)
					{
						long remainingMs = Math.Max(1L, (expiryFileTime - nowFileTime + 9999L) / 10000L);
						long dueAtMs = nowMs > long.MaxValue - remainingMs ? long.MaxValue : nowMs + remainingMs;
						if (dueAtMs < nextExpiryAtMs) nextExpiryAtMs = dueAtMs;
					}
					AppBadge badge = AppBadge.Parse(ReadColumn(statement, 1));
					if (!badge.IsEmpty) badges[TrayAppResolver.GetAppKey(appId, null)] = badge;
				}
				if (status != SqliteDone) throw new InvalidOperationException($"reading badges failed ({status})");
				return (badges, nextExpiryAtMs);
			}
			finally
			{
				Sqlite3_finalize(statement);
			}
		}
		finally
		{
			Sqlite3_close(database);
		}
	}

	private static string? ReadColumn(nint statement, int column)
	{
		nint data = Sqlite3_column_blob(statement, column);
		int length = Sqlite3_column_bytes(statement, column);
		return data != 0 && length > 0 ? Marshal.PtrToStringUTF8(data, length) : null;
	}

	private static byte[] EncodeUtf8NullTerminated(string value) => Encoding.UTF8.GetBytes(value + "\0");

	[DllImport("winsqlite3.dll", EntryPoint = "sqlite3_open_v2")]
	private static extern int Sqlite3_open_v2(byte[] path, out nint database, int flags, nint vfs);

	[DllImport("winsqlite3.dll", EntryPoint = "sqlite3_close")]
	private static extern int Sqlite3_close(nint database);

	[DllImport("winsqlite3.dll", EntryPoint = "sqlite3_busy_timeout")]
	private static extern int Sqlite3_busy_timeout(nint database, int milliseconds);

	[DllImport("winsqlite3.dll", EntryPoint = "sqlite3_prepare_v2")]
	private static extern int Sqlite3_prepare_v2(nint database, byte[] query, int length, out nint statement, nint tail);

	[DllImport("winsqlite3.dll", EntryPoint = "sqlite3_step")]
	private static extern int Sqlite3_step(nint statement);

	[DllImport("winsqlite3.dll", EntryPoint = "sqlite3_finalize")]
	private static extern int Sqlite3_finalize(nint statement);

	[DllImport("winsqlite3.dll", EntryPoint = "sqlite3_column_blob")]
	private static extern nint Sqlite3_column_blob(nint statement, int column);

	[DllImport("winsqlite3.dll", EntryPoint = "sqlite3_column_bytes")]
	private static extern int Sqlite3_column_bytes(nint statement, int column);

	[DllImport("winsqlite3.dll", EntryPoint = "sqlite3_column_int64")]
	private static extern long Sqlite3_column_int64(nint statement, int column);
}
