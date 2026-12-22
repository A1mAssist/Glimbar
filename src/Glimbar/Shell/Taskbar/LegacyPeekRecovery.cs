using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Glimbar.App;
using Glimbar.Windowing;

namespace Glimbar.Shell.Taskbar;

// Upgrade only: consume v1 records left by builds that moved the actual window. Never record new peeks.
internal sealed class LegacyPeekRecovery
{
	private const uint RestoreFlags = 0x0001 | 0x0002 | 0x0010 | 0x0200 | 0x4000; // Async, no move/size/activation/owner reorder.
	private const int RetryDelayMs = 2000;
	private const int MinimizeWithoutActivation = 7;
	private static readonly nint NotTopmost = -2;
	private sealed record Journal(int Version, Entry?[]? Targets);
	private sealed record Entry(long Handle, uint ProcessId, bool WasMinimized, bool WasTopmost, long[]? Predecessors);

	private readonly ILegacyPeekRecoveryApi _windows;
	private readonly string _path;
	private readonly Action<string> _log;
	private readonly List<Entry> _pending = new();
	private long _retryAt;
	private bool _retried;

	internal LegacyPeekRecovery() : this(new Win32LegacyPeekRecoveryApi(),
		Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "taskbar-peek.json"), AppLogger.Log) { }

	internal LegacyPeekRecovery(ILegacyPeekRecoveryApi windows, string path, Action<string> log)
	{
		_windows = windows;
		_path = path;
		_log = log;
		if (!File.Exists(path))
			return;
		try
		{
			var journal = JsonSerializer.Deserialize<Journal>(File.ReadAllText(path));
			if (journal is not { Version: 1 })
				return;
			foreach (var entry in journal.Targets ?? [])
			{
				if (entry == null || !NeedsRecovery(entry, out nint above, out bool minimize))
					continue;
				Restore(entry, above, minimize);
				_pending.Add(entry);
			}
			if (_pending.Count == 0)
				ClearJournal();
			_retryAt = Environment.TickCount64 + RetryDelayMs;
		}
		catch (JsonException error)
		{
			_log("Taskbar previews: invalid legacy peek record: " + error.Message);
			ClearJournal();
		}
		catch (Exception error) when (IsStorageFailure(error))
		{
			_log("Taskbar previews: could not read legacy peek record: " + error.Message);
		}
	}

	internal void Maintain()
	{
		if (_pending.Count == 0)
			return;
		long now = Environment.TickCount64;
		for (int i = _pending.Count - 1; i >= 0; i--)
		{
			var entry = _pending[i];
			if (!NeedsRecovery(entry, out _, out _))
				_pending.RemoveAt(i);
			else if (now >= _retryAt)
			{
				// A user may already have moved or activated the window; never replay its Z-order.
				if (!_retried && !entry.WasTopmost && _windows.IsTopmost((nint)entry.Handle))
					Restore(entry, 0, false);
				else
					_pending.RemoveAt(i);
			}
		}
		if (_pending.Count == 0)
			ClearJournal();
		else if (now >= _retryAt)
		{
			_retried = true;
			_retryAt = now + RetryDelayMs;
		}
	}

	private bool NeedsRecovery(Entry entry, out nint above, out bool minimize)
	{
		above = 0;
		minimize = false;
		nint handle = (nint)entry.Handle;
		if (handle == 0 || entry.ProcessId == 0 || entry.ProcessId == (uint)Environment.ProcessId
			|| !_windows.IsWindow(handle) || !_windows.TryGetProcessId(handle, out uint pid) || pid != entry.ProcessId)
			return false;
		bool topmost = _windows.IsTopmost(handle);
		if (_windows.IsWindowVisible(handle) && !_windows.IsForegroundOrOwned(handle))
		{
			minimize = entry.WasMinimized && !_windows.IsMinimized(handle);
			if (!entry.WasTopmost || topmost)
			{
				foreach (long value in entry.Predecessors ?? [])
				{
					nint candidate = (nint)value;
					if (candidate == handle || !_windows.IsWindow(candidate) || _windows.IsTopmost(candidate) != entry.WasTopmost)
						continue;
					if (candidate != _windows.GetWindowAbove(handle))
						above = candidate;
					break;
				}
			}
		}
		return (!entry.WasTopmost && topmost) || minimize || above != 0;
	}

	private void Restore(Entry entry, nint above, bool minimize)
	{
		nint handle = (nint)entry.Handle;
		if (!entry.WasTopmost && _windows.IsTopmost(handle))
			_windows.SetWindowPos(handle, NotTopmost, RestoreFlags);
		if (above != 0)
			_windows.SetWindowPos(handle, above, RestoreFlags);
		if (minimize)
			_windows.ShowWindowAsync(handle, MinimizeWithoutActivation);
		_log($"Taskbar previews: queued legacy peek recovery for 0x{handle:X}");
	}

	private void ClearJournal()
	{
		try { File.Delete(_path); }
		catch (Exception error) when (IsStorageFailure(error))
		{
			_log("Taskbar previews: could not clear legacy peek record: " + error.Message);
		}
	}

	private static bool IsStorageFailure(Exception error) => error is IOException or UnauthorizedAccessException
		or System.Security.SecurityException or NotSupportedException or ArgumentException;
}
