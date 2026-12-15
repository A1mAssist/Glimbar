using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;
using Glimbar.App;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Shell.Taskbar;

internal sealed class StoreBadgeReader
{
	private const int OpenReadOnly = 1;
	private const int SqliteRow = 100;
	private const int SqliteDone = 101;
	private const string BadgeQuery = "select h.PrimaryId, n.Payload, n.ExpiryTime from Notification n join NotificationHandler h on h.RecordId = n.HandlerId where n.Type = 'badge'";

	private static readonly string DatabasePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
		"Microsoft", "Windows", "Notifications", "wpndatabase.db");
	private static readonly IReadOnlyDictionary<string, AppBadge> Empty = new Dictionary<string, AppBadge>();
	private IReadOnlyDictionary<string, AppBadge> _badges = Empty;
	private (DateTime Db, DateTime Wal)? _lastWrite;
	private DateTime _lastCheck;
	private bool _reportedError;

	public IReadOnlyDictionary<string, AppBadge> ReadBadges()
	{
		try
		{
			if (!AreBadgesEnabled()) return Empty;
			DateTime now = DateTime.UtcNow;
			if (now - _lastCheck < TimeSpan.FromSeconds(2)) return _badges;
			_lastCheck = now;
			var write = (File.GetLastWriteTimeUtc(DatabasePath), File.GetLastWriteTimeUtc(DatabasePath + "-wal"));
			if (write != _lastWrite)
			{
				_badges = ReadSnapshot(now);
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
		}
		return _badges;
	}

	private static bool AreBadgesEnabled()
	{
		using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
		return key?.GetValue("TaskbarBadges") is not 0;
	}

	private static IReadOnlyDictionary<string, AppBadge> ReadSnapshot(DateTime now)
	{
		if (!File.Exists(DatabasePath)) return Empty;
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
				int status;
				while ((status = Sqlite3_step(statement)) == SqliteRow)
				{
					string? appId = ReadColumn(statement, 0);
					if (string.IsNullOrWhiteSpace(appId) || AppBadge.IsExpired(Sqlite3_column_int64(statement, 2), now)) continue;
					AppBadge badge = AppBadge.Parse(ReadColumn(statement, 1));
					if (!badge.IsEmpty) badges[TrayAppResolver.GetAppKey(appId, null)] = badge;
				}
				if (status != SqliteDone) throw new InvalidOperationException($"reading badges failed ({status})");
				return badges;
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
