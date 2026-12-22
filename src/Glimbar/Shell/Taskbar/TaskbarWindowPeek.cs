using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Glimbar.App;
using Glimbar.Windowing;

namespace Glimbar.Shell.Taskbar;

// Windows peeks the real window behind a hovered taskbar preview without activating it.
// Z-order and show commands are posted asynchronously so a busy target can never stall the UI thread.
internal sealed class TaskbarWindowPeek : IDisposable
{
	internal const uint GwHwndPrev = 3u;
	private const int SwShowNoActivate = 4;
	private const int SwShowMinNoActive = 7;
	private const uint SwpNoSize = 0x0001u;
	private const uint SwpNoMove = 0x0002u;
	private const uint SwpNoActivate = 0x0010u;
	private const uint SwpNoOwnerZOrder = 0x0200u;
	private const uint SwpAsyncWindowPos = 0x4000u;
	private const uint ZOrderFlags = SwpNoMove | SwpNoSize | SwpNoActivate | SwpNoOwnerZOrder | SwpAsyncWindowPos;
	private static readonly nint HwndNotTopmost = -2;
	private const int MaxPredecessors = 64;
	// A hung target must not block re-peeking forever if its queued restore never lands.
	private const long PendingRestoreTimeoutMs = 2000;
	private const int JournalVersion = 1;

	private sealed record WindowBaseline(bool WasMinimized, bool WasTopmost, nint[] Predecessors, uint ProcessId);

	private sealed record ActivePeek(nint Handle, nint Behind, WindowBaseline Baseline);

	private sealed record PendingRestore(WindowBaseline Baseline, nint Behind, bool FullRestore, bool ExpectMinimized,
		bool ExpectTopmost, nint ExpectedAbove, long ExpiresAt);

	private readonly ITaskbarWindowPeekApi _windows;
	private readonly string? _journalPath;
	private readonly Action<string> _log;
	private readonly Dictionary<nint, PendingRestore> _pendingRestores = new();
	private readonly Dictionary<nint, WindowBaseline> _outstanding = new();
	private ActivePeek? _active;

	public TaskbarWindowPeek() : this(new Win32TaskbarWindowPeekApi(),
		Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "taskbar-peek.json"), AppLogger.Log)
	{
	}

	internal TaskbarWindowPeek(ITaskbarWindowPeekApi windows, string? journalPath = null, Action<string>? log = null)
	{
		_windows = windows;
		_journalPath = journalPath;
		_log = log ?? (_ => { });
		RecoverInterrupted();
	}

	public bool IsHoldingMinimized(nint handle) =>
		_active is { Baseline.WasMinimized: true } active && active.Handle == handle;

	public bool IsPendingMinimized(nint handle)
	{
		ObservePending(handle);
		return _pendingRestores.TryGetValue(handle, out PendingRestore? pending) && pending.ExpectMinimized;
	}

	public bool IsBusyWith(nint handle)
	{
		if (_active is { } active && active.Handle == handle)
			return true;
		ObservePending(handle);
		return _pendingRestores.ContainsKey(handle) || _outstanding.ContainsKey(handle);
	}

	public void Maintain() => PrunePending();

	public bool SetTarget(nint handle, nint behind)
	{
		if (_active is { } active && active.Handle == handle)
			return true;
		Restore();
		if (handle == 0)
			return true;
		if (behind == 0 || handle == behind || !_windows.IsWindow(handle)
			|| !_windows.IsWindowVisible(handle) || !_windows.IsWindow(behind))
		{
			return false;
		}
		if (_windows.TryGetProcessId(handle, out uint processId) && processId == (uint)Environment.ProcessId)
			return false;
		ObservePending(handle);
		if (_pendingRestores.ContainsKey(handle) || _outstanding.ContainsKey(handle))
			return false;

		bool wasMinimized = _windows.IsMinimized(handle);
		bool wasTopmost = _windows.IsTopmost(handle);
		uint ownerProcessId = _windows.TryGetProcessId(handle, out uint owner) ? owner : 0u;
		var baseline = new WindowBaseline(wasMinimized, wasTopmost,
			CapturePredecessors(handle, wasTopmost, behind), ownerProcessId);
		if (!TryRemember(handle, baseline))
			return false;
		_active = new ActivePeek(handle, behind, baseline);
		if (wasMinimized)
			_windows.ShowWindowAsync(handle, SwShowNoActivate);
		// Inserting behind the topmost preview moves the target into the topmost band directly below it.
		// One queued request also means a normal target never sits above the preview in between.
		_windows.SetWindowPos(handle, behind, ZOrderFlags);
		return true;
	}

	public void Restore()
	{
		PrunePending();
		if (_active is not { } active)
			return;
		_active = null;
		QueueRestore(active.Handle, active.Baseline, active.Behind, fullRestore: true, previewFallback: true);
	}

	public void Commit()
	{
		PrunePending();
		if (_active is not { } active)
			return;
		_active = null;
		ReleaseForActivation(active);
	}

	private void ReleaseForActivation(ActivePeek active)
	{
		QueueRestore(active.Handle, active.Baseline, 0, fullRestore: false, previewFallback: false);
	}

	private bool QueueRestore(nint handle, WindowBaseline baseline, nint behind, bool fullRestore, bool previewFallback)
	{
		if (handle == 0)
			return false;
		if (!_windows.IsWindow(handle))
		{
			Forget(handle);
			return false;
		}
		bool foreground = _windows.IsForegroundOrOwned(handle);
		bool visible = _windows.IsWindowVisible(handle);
		bool posted = false;
		bool expectTopmost = false;
		bool topmostPlacementPending = false;
		bool expectMinimized = false;
		nint expectedAbove = 0;
		if (baseline.WasTopmost)
		{
			// An originally topmost window may have been demoted by its owner meanwhile; leave that choice alone.
			if (!foreground && _windows.IsTopmost(handle))
			{
				expectTopmost = true;
				nint after = fullRestore ? SelectPredecessor(baseline) : 0;
				if (after == 0 && previewFallback && behind != 0 && _windows.IsWindow(behind) && _windows.IsTopmost(behind))
					after = behind;
				if (after != 0)
				{
					topmostPlacementPending = true;
					// Reposition unconditionally when a destination is known: a peek move may still be queued,
					// so the window's current neighbours cannot prove it will stay behind its original predecessor.
					if (_windows.SetWindowPos(handle, after, ZOrderFlags))
					{
						posted = true;
						expectedAbove = after;
					}
				}
			}
		}
		else
		{
			// Queue the normal-band result unconditionally: the peek's promotion may still be in flight,
			// so checking IsTopmost now would race with it and leave the window stuck above everything.
			posted = _windows.SetWindowPos(handle, HwndNotTopmost, ZOrderFlags);
			if (fullRestore && !foreground)
			{
				nint predecessor = SelectPredecessor(baseline);
				if (predecessor != 0 && _windows.SetWindowPos(handle, predecessor, ZOrderFlags))
				{
					posted = true;
					expectedAbove = predecessor;
				}
			}
		}
		bool wantsMinimized = fullRestore && baseline.WasMinimized && visible && !foreground;
		if (wantsMinimized)
		{
			// Same race: the peek's ShowWindowAsync may not have arrived yet, so request the minimized state regardless.
			expectMinimized = _windows.ShowWindowAsync(handle, SwShowMinNoActive);
			posted |= expectMinimized;
		}
		bool observe = posted || !baseline.WasTopmost || topmostPlacementPending || wantsMinimized;
		if (!observe)
		{
			Forget(handle);
			return false;
		}
		TrackPending(handle, baseline, behind, fullRestore, expectMinimized, expectTopmost, expectedAbove);
		return true;
	}

	private void TrackPending(nint handle, WindowBaseline baseline, nint behind, bool fullRestore,
		bool expectMinimized, bool expectTopmost, nint expectedAbove) =>
		_pendingRestores[handle] = new PendingRestore(baseline, behind, fullRestore, expectMinimized, expectTopmost,
			expectedAbove, Environment.TickCount64 + PendingRestoreTimeoutMs);

	private void PrunePending()
	{
		if (_pendingRestores.Count == 0)
			return;
		foreach (nint handle in new List<nint>(_pendingRestores.Keys))
			ObservePending(handle);
	}

	private void ObservePending(nint handle)
	{
		if (!_pendingRestores.TryGetValue(handle, out PendingRestore? pending))
			return;
		if (PendingSettled(handle, pending))
		{
			_pendingRestores.Remove(handle);
			Forget(handle);
			return;
		}
		if (Environment.TickCount64 < pending.ExpiresAt)
			return;
		_pendingRestores.Remove(handle);
		QueueRestore(handle, pending.Baseline, pending.Behind, pending.FullRestore, previewFallback: false);
	}

	private bool PendingSettled(nint handle, PendingRestore pending)
	{
		if (!_windows.IsWindow(handle))
			return true;
		if (_windows.IsTopmost(handle) != pending.ExpectTopmost)
			return false;
		if (pending.ExpectMinimized && _windows.IsWindowVisible(handle) && !_windows.IsMinimized(handle))
			return false;
		return pending.ExpectedAbove == 0 || !_windows.IsWindow(pending.ExpectedAbove)
			|| _windows.GetWindowAbove(handle) == pending.ExpectedAbove;
	}

	private nint[] CapturePredecessors(nint handle, bool wasTopmost, nint behind)
	{
		var predecessors = new List<nint>();
		for (nint above = _windows.GetWindowAbove(handle); above != 0 && predecessors.Count < MaxPredecessors;
			above = _windows.GetWindowAbove(above))
		{
			if (above == behind)
				continue;
			if (_windows.IsTopmost(above) != wasTopmost)
				break;
			predecessors.Add(above);
		}
		return predecessors.Count == 0 ? Array.Empty<nint>() : predecessors.ToArray();
	}

	private nint SelectPredecessor(WindowBaseline baseline)
	{
		foreach (nint candidate in baseline.Predecessors)
			if (_windows.IsWindow(candidate) && _windows.IsTopmost(candidate) == baseline.WasTopmost)
				return candidate;
		return 0;
	}

	private void RecoverInterrupted()
	{
		if (_journalPath is null || !File.Exists(_journalPath))
			return;
		TaskbarWindowPeekJournal? journal = LoadJournal();
		if (journal is null)
			return;
		foreach (TaskbarWindowPeekEntry entry in journal.Targets ?? new List<TaskbarWindowPeekEntry>())
		{
			nint handle = (nint)entry.Handle;
			if (handle == 0)
				continue;
			if (!_windows.IsWindow(handle))
			{
				_log($"Taskbar previews: forgot an interrupted peek of closed window 0x{handle:X}");
				continue;
			}
			if (entry.ProcessId != 0
				&& (!_windows.TryGetProcessId(handle, out uint processId) || processId != entry.ProcessId))
			{
				_log($"Taskbar previews: ignored saved peek state for reused window handle 0x{handle:X}");
				continue;
			}
			long[] predecessors = entry.Predecessors ?? Array.Empty<long>();
			var baseline = new WindowBaseline(entry.WasMinimized, entry.WasTopmost,
				predecessors.Select(value => (nint)value).ToArray(), entry.ProcessId);
			_outstanding[handle] = baseline;
			bool pending = QueueRestore(handle, baseline, 0, fullRestore: true, previewFallback: false);
			_log($"Taskbar previews: recovered an interrupted peek of 0x{handle:X} "
				+ $"(wasTopmost={baseline.WasTopmost}, wasMinimized={baseline.WasMinimized}, "
				+ (pending ? "restore queued)" : "already restored)"));
		}
		SaveJournal();
	}

	private bool TryRemember(nint handle, WindowBaseline baseline)
	{
		_outstanding.TryGetValue(handle, out WindowBaseline? previous);
		_outstanding[handle] = baseline;
		if (SaveJournal())
			return true;
		if (previous is null)
			_outstanding.Remove(handle);
		else
			_outstanding[handle] = previous;
		return false;
	}

	private void Forget(nint handle)
	{
		if (handle == 0 || (_active is { } active && active.Handle == handle) || _pendingRestores.ContainsKey(handle))
			return;
		if (_outstanding.Remove(handle))
			SaveJournal();
	}

	private TaskbarWindowPeekJournal? LoadJournal()
	{
		try
		{
			TaskbarWindowPeekJournal? journal = JsonSerializer.Deserialize<TaskbarWindowPeekJournal>(
				File.ReadAllText(_journalPath!));
			if (journal is { Version: JournalVersion })
				return journal;
			_log("Taskbar previews: ignored an unknown saved peek state");
		}
		catch (Exception exception) when (IsStorageFailure(exception))
		{
			_log("Taskbar previews: could not read saved peek state: " + exception.Message);
		}
		TryDeleteJournal();
		return null;
	}

	private bool SaveJournal()
	{
		if (_journalPath is null)
			return true;
		if (_outstanding.Count == 0)
			return TryDeleteJournal();
		string temporary = _journalPath + ".tmp";
		try
		{
			string? directory = Path.GetDirectoryName(_journalPath);
			if (!string.IsNullOrEmpty(directory))
				Directory.CreateDirectory(directory);
			var journal = new TaskbarWindowPeekJournal
			{
				Version = JournalVersion,
				Targets = _outstanding.Select(pair => new TaskbarWindowPeekEntry
				{
					Handle = (long)pair.Key,
					ProcessId = pair.Value.ProcessId,
					WasMinimized = pair.Value.WasMinimized,
					WasTopmost = pair.Value.WasTopmost,
					Predecessors = pair.Value.Predecessors.Select(value => (long)value).ToArray()
				}).ToList()
			};
			byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(journal);
			using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
			{
				stream.Write(bytes, 0, bytes.Length);
				stream.Flush(flushToDisk: true);
			}
			File.Move(temporary, _journalPath, overwrite: true);
			return true;
		}
		catch (Exception exception) when (IsStorageFailure(exception))
		{
			_log("Taskbar previews: could not save peek recovery state: " + exception.Message);
			return false;
		}
		finally
		{
			try
			{
				if (File.Exists(temporary))
					File.Delete(temporary);
			}
			catch (Exception exception) when (IsStorageFailure(exception))
			{
			}
		}
	}

	private bool TryDeleteJournal()
	{
		if (_journalPath is null || !File.Exists(_journalPath))
			return true;
		try
		{
			File.Delete(_journalPath);
			return true;
		}
		catch (Exception exception) when (IsStorageFailure(exception))
		{
			_log("Taskbar previews: could not clear saved peek state: " + exception.Message);
			return false;
		}
	}

	private static bool IsStorageFailure(Exception exception) =>
		exception is IOException or UnauthorizedAccessException or System.Security.SecurityException
			or NotSupportedException or ArgumentException or JsonException;

	public void Dispose()
	{
		Restore();
		_pendingRestores.Clear();
	}
}

internal sealed class TaskbarWindowPeekJournal
{
	public int Version { get; set; }
	public List<TaskbarWindowPeekEntry> Targets { get; set; } = new();
}

internal sealed class TaskbarWindowPeekEntry
{
	public long Handle { get; set; }
	public uint ProcessId { get; set; }
	public bool WasMinimized { get; set; }
	public bool WasTopmost { get; set; }
	public long[] Predecessors { get; set; } = Array.Empty<long>();
}
