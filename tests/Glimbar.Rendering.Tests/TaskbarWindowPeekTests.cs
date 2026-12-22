using System;
using System.Collections.Generic;
using System.IO;
using Glimbar.Shell.Taskbar;
using Xunit;

namespace Glimbar.Tests;

public sealed class TaskbarWindowPeekTests
{
	private const uint AsyncWindowPosition = 0x4000u;
	private static readonly nint Topmost = -1;
	private static readonly nint NotTopmost = -2;

	[Fact]
	public void TargetIsRaisedAsynchronouslyBehindPreviewAndKeepsMinimizedState()
	{
		const nint target = 0x100;
		const nint predecessor = 0x200;
		const nint preview = 0x300;
		var windows = new FakePeekWindows();
		windows.Add(target, minimized: true, above: predecessor);
		windows.Add(predecessor);
		windows.Add(preview, topmost: true);
		var peek = new TaskbarWindowPeek(windows);

		Assert.True(peek.SetTarget(target, preview));

		Assert.True(peek.IsHoldingMinimized(target));
		Assert.True(peek.IsBusyWith(target));
		ShowCall show = Assert.Single(windows.Shows);
		Assert.Equal((target, 4), (show.Handle, show.Command));
		PositionCall position = Assert.Single(windows.Positions);
		Assert.Equal((target, preview), (position.Handle, position.After));
		Assert.All(windows.Positions, call => Assert.True((call.Flags & AsyncWindowPosition) != 0));
	}

	[Fact]
	public void PendingRestoreDefersReentryUntilAsyncCommandsHaveLanded()
	{
		const nint target = 0x100;
		const nint preview = 0x300;
		var windows = new FakePeekWindows();
		windows.Add(target, minimized: true);
		windows.Add(preview, topmost: true);
		var peek = new TaskbarWindowPeek(windows);
		Assert.True(peek.SetTarget(target, preview));
		windows.ApplyAll();
		windows.ClearCalls();

		Assert.True(peek.SetTarget(0, preview));
		Assert.True(peek.IsBusyWith(target));
		Assert.True(peek.IsPendingMinimized(target));
		int posted = windows.Positions.Count;
		Assert.False(peek.SetTarget(target, preview));
		Assert.Equal(posted, windows.Positions.Count);

		windows.ApplyAll();
		Assert.Contains(target, windows.Minimized);
		Assert.False(peek.IsBusyWith(target));
		Assert.True(peek.SetTarget(target, preview));
		windows.ApplyAll();
		Assert.DoesNotContain(target, windows.Minimized);
		Assert.True(peek.IsHoldingMinimized(target));

		Assert.True(peek.SetTarget(0, preview));
		windows.ApplyAll();
		Assert.Contains(target, windows.Minimized);
	}

	[Fact]
	public void RestoreReusesNearestSurvivingSameBandPredecessor()
	{
		const nint target = 0x100;
		const nint first = 0x200;
		const nint second = 0x300;
		const nint preview = 0x400;
		var windows = new FakePeekWindows();
		windows.Add(target, above: first);
		windows.Add(first, above: second);
		windows.Add(second);
		windows.Add(preview, topmost: true);
		var peek = new TaskbarWindowPeek(windows);
		Assert.True(peek.SetTarget(target, preview));
		windows.ApplyAll();
		windows.ClearCalls();
		windows.Existing.Remove(first);

		peek.Restore();

		Assert.Equal(new[] { NotTopmost, second }, windows.Positions.Select(call => call.After).ToArray());
		windows.ApplyAll();
		Assert.Equal(second, windows.GetWindowAbove(target));
		Assert.False(windows.IsTopmost(target));
	}

	[Fact]
	public void RestoreIgnoresPredecessorsThatLeftTheirBand()
	{
		const nint target = 0x100;
		const nint predecessor = 0x200;
		const nint preview = 0x300;
		var windows = new FakePeekWindows();
		windows.Add(target, above: predecessor);
		windows.Add(predecessor);
		windows.Add(preview, topmost: true);
		var peek = new TaskbarWindowPeek(windows);
		Assert.True(peek.SetTarget(target, preview));
		windows.ApplyAll();
		windows.ClearCalls();
		windows.SetTopmost(predecessor, true);

		peek.Restore();

		Assert.Equal(new[] { NotTopmost }, windows.Positions.Select(call => call.After).ToArray());
	}

	[Fact]
	public void OriginallyTopmostWindowFallsBackBehindPreviewInsteadOfCoveringIt()
	{
		const nint target = 0x100;
		const nint oldPredecessor = 0x200;
		const nint preview = 0x300;
		var windows = new FakePeekWindows();
		windows.Add(oldPredecessor, topmost: true);
		windows.Add(target, topmost: true, above: oldPredecessor);
		windows.Add(preview, topmost: true);
		var peek = new TaskbarWindowPeek(windows);
		Assert.True(peek.SetTarget(target, preview));
		windows.ApplyAll();
		windows.ClearCalls();
		windows.Existing.Remove(oldPredecessor);

		peek.Restore();
		windows.ApplyAll();

		Assert.DoesNotContain(windows.Positions, call => call.After == Topmost);
		Assert.Equal(preview, windows.GetWindowAbove(target));
		Assert.True(windows.IsTopmost(target));
	}

	[Fact]
	public void RestoreSkipsMinimizingHiddenWindowButStillRemovesInjectedTopmost()
	{
		const nint target = 0x100;
		const nint preview = 0x300;
		var windows = new FakePeekWindows();
		windows.Add(target, minimized: true);
		windows.Add(preview, topmost: true);
		var peek = new TaskbarWindowPeek(windows);
		Assert.True(peek.SetTarget(target, preview));
		windows.ApplyAll();
		windows.ClearCalls();
		windows.Visible.Remove(target);

		peek.Restore();

		Assert.Equal(new[] { NotTopmost }, windows.Positions.Select(call => call.After).ToArray());
		Assert.Empty(windows.Shows);
	}

	[Fact]
	public void RestoreDoesNotMinimizeWindowThatBecameForeground()
	{
		const nint target = 0x100;
		const nint preview = 0x300;
		var windows = new FakePeekWindows();
		windows.Add(target, minimized: true);
		windows.Add(preview, topmost: true);
		var peek = new TaskbarWindowPeek(windows);
		Assert.True(peek.SetTarget(target, preview));
		windows.ApplyAll();
		windows.ClearCalls();
		windows.Foreground.Add(target);

		peek.Restore();

		Assert.Equal(new[] { NotTopmost }, windows.Positions.Select(call => call.After).ToArray());
		Assert.Empty(windows.Shows);
		Assert.False(peek.IsHoldingMinimized(target));
	}

	[Fact]
	public void CommitDemotesOnlyWindowsThatWereNotTopmost()
	{
		const nint normal = 0x100;
		const nint topmost = 0x110;
		const nint preview = 0x300;
		var windows = new FakePeekWindows();
		windows.Add(normal);
		windows.Add(topmost, topmost: true);
		windows.Add(preview, topmost: true);
		var peek = new TaskbarWindowPeek(windows);
		Assert.True(peek.SetTarget(normal, preview));
		windows.ApplyAll();
		windows.ClearCalls();
		peek.Commit();
		Assert.Equal(new[] { NotTopmost }, windows.Positions.Select(call => call.After).ToArray());
		Assert.True(peek.IsBusyWith(normal));
		windows.ApplyAll();
		Assert.False(peek.IsBusyWith(normal));

		Assert.True(peek.SetTarget(topmost, preview));
		windows.ApplyAll();
		windows.ClearCalls();
		peek.Commit();
		Assert.Empty(windows.Positions);
		Assert.False(peek.IsBusyWith(topmost));
	}

	[Fact]
	public void RestoreBeforePromotionLandsStillReturnsWindowToItsNormalBandSlot()
	{
		const nint target = 0x100;
		const nint predecessor = 0x200;
		const nint preview = 0x300;
		var windows = new FakePeekWindows();
		windows.Add(target, above: predecessor);
		windows.Add(predecessor);
		windows.Add(preview, topmost: true);
		var peek = new TaskbarWindowPeek(windows);
		Assert.True(peek.SetTarget(target, preview));

		Assert.True(peek.SetTarget(0, preview));
		windows.ApplyAll();

		Assert.False(windows.IsTopmost(target));
		Assert.Equal(predecessor, windows.GetWindowAbove(target));
		Assert.False(peek.IsBusyWith(target));
	}

	[Fact]
	public void CommitBeforePromotionLandsStillDemotesWindow()
	{
		const nint target = 0x100;
		const nint preview = 0x300;
		var windows = new FakePeekWindows();
		windows.Add(target);
		windows.Add(preview, topmost: true);
		var peek = new TaskbarWindowPeek(windows);
		Assert.True(peek.SetTarget(target, preview));
		Assert.False(windows.IsTopmost(target));

		peek.Commit();
		windows.ApplyAll();

		Assert.False(windows.IsTopmost(target));
		Assert.False(peek.IsBusyWith(target));
	}

	[Fact]
	public void RestoreBeforeShowLandsStillMinimizesWindow()
	{
		const nint target = 0x100;
		const nint preview = 0x300;
		var windows = new FakePeekWindows();
		windows.Add(target, minimized: true);
		windows.Add(preview, topmost: true);
		var peek = new TaskbarWindowPeek(windows);
		Assert.True(peek.SetTarget(target, preview));
		Assert.Contains(target, windows.Minimized);

		Assert.True(peek.SetTarget(0, preview));
		windows.ApplyAll();

		Assert.Contains(target, windows.Minimized);
		Assert.False(windows.IsTopmost(target));
		Assert.False(peek.IsBusyWith(target));
	}

	[Fact]
	public void RestoreBeforeTopmostPeekMoveLandsStillReturnsBehindOriginalPredecessor()
	{
		const nint target = 0x100;
		const nint oldPredecessor = 0x200;
		const nint preview = 0x300;
		var windows = new FakePeekWindows();
		windows.Add(oldPredecessor, topmost: true);
		windows.Add(target, topmost: true, above: oldPredecessor);
		windows.Add(preview, topmost: true);
		var peek = new TaskbarWindowPeek(windows);
		Assert.True(peek.SetTarget(target, preview));

		Assert.True(peek.SetTarget(0, preview));
		windows.ApplyAll();

		Assert.True(windows.IsTopmost(target));
		Assert.Equal(oldPredecessor, windows.GetWindowAbove(target));
		Assert.False(peek.IsBusyWith(target));
	}

	[Fact]
	public void PendingRestoreWaitsForOriginalSlotBeforeAllowingReentry()
	{
		const nint target = 0x100;
		const nint predecessor = 0x200;
		const nint preview = 0x300;
		var windows = new FakePeekWindows();
		windows.Add(target, above: predecessor);
		windows.Add(predecessor);
		windows.Add(preview, topmost: true);
		var peek = new TaskbarWindowPeek(windows);
		Assert.True(peek.SetTarget(target, preview));
		windows.ApplyAll();

		Assert.True(peek.SetTarget(0, preview));
		windows.ApplyOne();
		Assert.False(windows.IsTopmost(target));
		Assert.True(peek.IsBusyWith(target));

		windows.ApplyOne();
		Assert.Equal(predecessor, windows.GetWindowAbove(target));
		Assert.False(peek.IsBusyWith(target));
	}

	[Fact]
	public void NormalRestoreKeepsJournalUntilQueuedCommandsSettle()
	{
		const nint target = 0x100;
		const nint predecessor = 0x200;
		const nint preview = 0x300;
		var windows = new FakePeekWindows();
		windows.Add(target, above: predecessor);
		windows.Add(predecessor);
		windows.Add(preview, topmost: true);
		string directory = NewJournalDirectory();
		string path = Path.Combine(directory, "taskbar-peek.json");
		try
		{
			var peek = new TaskbarWindowPeek(windows, path);
			Assert.True(peek.SetTarget(target, preview));
			Assert.True(File.Exists(path));
			windows.ApplyAll();
			windows.ClearCalls();

			peek.Restore();
			Assert.True(File.Exists(path));
			windows.ApplyOne();
			Assert.True(peek.IsBusyWith(target));
			Assert.True(File.Exists(path));

			windows.ApplyOne();
			Assert.False(peek.IsBusyWith(target));
			Assert.False(File.Exists(path));
		}
		finally
		{
			Directory.Delete(directory, recursive: true);
		}
	}

	[Fact]
	public void InterruptedPeekJournalRestoresWindowAndMinimizedStateOnNextStart()
	{
		const nint target = 0x100;
		const nint predecessor = 0x200;
		const nint preview = 0x300;
		var windows = new FakePeekWindows();
		windows.Add(target, minimized: true, above: predecessor);
		windows.Add(predecessor);
		windows.Add(preview, topmost: true);
		string directory = NewJournalDirectory();
		string path = Path.Combine(directory, "taskbar-peek.json");
		try
		{
			var interrupted = new TaskbarWindowPeek(windows, path);
			Assert.True(interrupted.SetTarget(target, preview));
			windows.ApplyAll();
			Assert.True(windows.IsTopmost(target));
			Assert.DoesNotContain(target, windows.Minimized);
			Assert.True(File.Exists(path));
			windows.Existing.Remove(preview);
			windows.ClearCalls();

			var recovered = new TaskbarWindowPeek(windows, path, _ => { });

			Assert.Equal(new[] { NotTopmost, predecessor },
				windows.Positions.Select(call => call.After).ToArray());
			Assert.Single(windows.Shows);
			windows.ApplyAll();
			Assert.False(windows.IsTopmost(target));
			Assert.Equal(predecessor, windows.GetWindowAbove(target));
			Assert.Contains(target, windows.Minimized);
			Assert.False(recovered.IsBusyWith(target));
			Assert.False(File.Exists(path));
		}
		finally
		{
			Directory.Delete(directory, recursive: true);
		}
	}

	[Fact]
	public void InterruptedTopmostPeekRecoveryKeepsWindowTopmost()
	{
		const nint target = 0x100;
		const nint oldPredecessor = 0x200;
		const nint preview = 0x300;
		var windows = new FakePeekWindows();
		windows.Add(oldPredecessor, topmost: true);
		windows.Add(target, topmost: true, above: oldPredecessor);
		windows.Add(preview, topmost: true);
		string directory = NewJournalDirectory();
		string path = Path.Combine(directory, "taskbar-peek.json");
		try
		{
			var interrupted = new TaskbarWindowPeek(windows, path);
			Assert.True(interrupted.SetTarget(target, preview));
			windows.ApplyAll();
			windows.Existing.Remove(preview);
			windows.ClearCalls();

			var recovered = new TaskbarWindowPeek(windows, path, _ => { });

			Assert.Equal(new[] { oldPredecessor }, windows.Positions.Select(call => call.After).ToArray());
			Assert.DoesNotContain(windows.Positions, call => call.After == NotTopmost);
			windows.ApplyAll();
			Assert.True(windows.IsTopmost(target));
			Assert.Equal(oldPredecessor, windows.GetWindowAbove(target));
			Assert.False(recovered.IsBusyWith(target));
			Assert.False(File.Exists(path));
		}
		finally
		{
			Directory.Delete(directory, recursive: true);
		}
	}

	[Fact]
	public void InterruptedMinimizedTopmostPeekRecoveryKeepsWindowTopmost()
	{
		const nint target = 0x100;
		const nint preview = 0x300;
		var windows = new FakePeekWindows();
		windows.Add(target, topmost: true, minimized: true);
		windows.Add(preview, topmost: true);
		string directory = NewJournalDirectory();
		string path = Path.Combine(directory, "taskbar-peek.json");
		try
		{
			var interrupted = new TaskbarWindowPeek(windows, path);
			Assert.True(interrupted.SetTarget(target, preview));
			windows.ApplyAll();
			Assert.True(windows.IsTopmost(target));
			Assert.DoesNotContain(target, windows.Minimized);
			windows.Existing.Remove(preview);
			windows.ClearCalls();

			var recovered = new TaskbarWindowPeek(windows, path, _ => { });

			Assert.Empty(windows.Positions);
			ShowCall show = Assert.Single(windows.Shows);
			Assert.Equal((target, 7), (show.Handle, show.Command));
			windows.ApplyAll();
			Assert.True(windows.IsTopmost(target));
			Assert.Contains(target, windows.Minimized);
			Assert.False(recovered.IsBusyWith(target));
			Assert.False(File.Exists(path));
		}
		finally
		{
			Directory.Delete(directory, recursive: true);
		}
	}

	[Fact]
	public void CorruptJournalIsDiscardedWithoutBlockingStartup()
	{
		const nint target = 0x100;
		const nint preview = 0x300;
		var windows = new FakePeekWindows();
		windows.Add(target);
		windows.Add(preview, topmost: true);
		string directory = NewJournalDirectory();
		Directory.CreateDirectory(directory);
		string path = Path.Combine(directory, "taskbar-peek.json");
		var logs = new List<string>();
		try
		{
			File.WriteAllText(path, "{not-json");

			var recovered = new TaskbarWindowPeek(windows, path, logs.Add);

			Assert.Empty(windows.Positions);
			Assert.Empty(windows.Shows);
			Assert.False(File.Exists(path));
			Assert.NotEmpty(logs);
		}
		finally
		{
			Directory.Delete(directory, recursive: true);
		}
	}

	[Fact]
	public void TargetIsNotRaisedWhenRecoveryRecordCannotBeWritten()
	{
		const nint target = 0x100;
		const nint preview = 0x300;
		var windows = new FakePeekWindows();
		windows.Add(target);
		windows.Add(preview, topmost: true);
		string directory = NewJournalDirectory();
		Directory.CreateDirectory(directory);
		string blocker = Path.Combine(directory, "not-a-directory");
		File.WriteAllText(blocker, "blocked");
		string path = Path.Combine(blocker, "taskbar-peek.json");
		var logs = new List<string>();
		try
		{
			var peek = new TaskbarWindowPeek(windows, path, logs.Add);

			Assert.False(peek.SetTarget(target, preview));
			Assert.Empty(windows.Positions);
			Assert.Empty(windows.Shows);
			Assert.False(peek.IsBusyWith(target));
			Assert.NotEmpty(logs);
		}
		finally
		{
			Directory.Delete(directory, recursive: true);
		}
	}

	private static string NewJournalDirectory() =>
		Path.Combine(Path.GetTempPath(), "Glimbar.PeekTests", Guid.NewGuid().ToString("N"));

	private sealed class FakePeekWindows : ITaskbarWindowPeekApi
	{
		private readonly HashSet<nint> _existing = new();
		private readonly HashSet<nint> _visible = new();
		private readonly HashSet<nint> _minimized = new();
		private readonly HashSet<nint> _topmost = new();
		private readonly Dictionary<nint, nint> _above = new();
		private readonly Queue<Action> _pending = new();

		public List<PositionCall> Positions { get; } = new();
		public List<ShowCall> Shows { get; } = new();
		public HashSet<nint> Minimized => _minimized;
		public HashSet<nint> Visible => _visible;
		public HashSet<nint> Existing => _existing;
		public HashSet<nint> Foreground { get; } = new();

		public void Add(nint handle, bool topmost = false, bool minimized = false, nint above = 0)
		{
			_existing.Add(handle);
			_visible.Add(handle);
			if (topmost)
				_topmost.Add(handle);
			if (minimized)
				_minimized.Add(handle);
			if (above != 0)
				_above[handle] = above;
		}

		public void SetTopmost(nint handle, bool topmost)
		{
			if (topmost)
				_topmost.Add(handle);
			else
				_topmost.Remove(handle);
		}

		public void ClearCalls()
		{
			Positions.Clear();
			Shows.Clear();
		}

		public void ApplyAll()
		{
			while (_pending.Count > 0)
				_pending.Dequeue()();
		}

		public void ApplyOne()
		{
			if (_pending.Count > 0)
				_pending.Dequeue()();
		}

		public bool IsWindow(nint handle) => _existing.Contains(handle);
		public bool IsWindowVisible(nint handle) => _existing.Contains(handle) && _visible.Contains(handle);
		public bool IsMinimized(nint handle) => _minimized.Contains(handle);
		public bool IsTopmost(nint handle) => _topmost.Contains(handle);
		public bool IsForegroundOrOwned(nint handle) => Foreground.Contains(handle);
		public nint GetWindowAbove(nint handle) => _above.GetValueOrDefault(handle);

		public bool TryGetProcessId(nint handle, out uint processId)
		{
			processId = _existing.Contains(handle) ? 1234u : 0u;
			return _existing.Contains(handle);
		}

		public bool SetWindowPos(nint handle, nint insertAfter, uint flags)
		{
			Positions.Add(new PositionCall(handle, insertAfter, flags));
			_pending.Enqueue(() => ApplyPosition(handle, insertAfter));
			return true;
		}

		public bool ShowWindowAsync(nint handle, int command)
		{
			Shows.Add(new ShowCall(handle, command));
			_pending.Enqueue(() =>
			{
				if (command == 7)
					_minimized.Add(handle);
				else if (command == 4)
					_minimized.Remove(handle);
			});
			return true;
		}

		private void ApplyPosition(nint handle, nint insertAfter)
		{
			if (insertAfter == Topmost)
			{
				_topmost.Add(handle);
				_above[handle] = 0;
			}
			else if (insertAfter == NotTopmost)
			{
				_topmost.Remove(handle);
				_above[handle] = 0;
			}
			else
			{
				if (_topmost.Contains(insertAfter))
					_topmost.Add(handle);
				else
					_topmost.Remove(handle);
				_above[handle] = insertAfter;
			}
		}
	}

	private sealed record PositionCall(nint Handle, nint After, uint Flags);

	private sealed record ShowCall(nint Handle, int Command);
}
