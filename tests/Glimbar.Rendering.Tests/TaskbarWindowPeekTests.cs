using System.IO;
using Glimbar.Shell.Taskbar;
using SkiaSharp;
using Xunit;

namespace Glimbar.Tests;

public sealed class TaskbarWindowPeekTests
{
	[Fact]
	public void RestoredWindowUsesPhysicalCoordinatesOnANegativeOriginDisplay()
	{
		var monitor = SKRectI.Create(-2560, -360, 2560, 1440);
		var work = SKRectI.Create(-2488, -300, 2488, 1380);
		var normal = SKRectI.Create(-2260, -140, 1251, 701);

		Assert.Equal(SKRectI.Create(-2188, -80, 1251, 701),
			MonitorWorkAreaQuery.RestoredBounds(normal, monitor, work, false, false));
		Assert.Equal(normal, MonitorWorkAreaQuery.RestoredBounds(normal, monitor, work, false, true));
		Assert.Equal(work, MonitorWorkAreaQuery.RestoredBounds(normal, monitor, work, true, false));
	}

	[Fact]
	public void SpanningWindowKeepsItsFullSizeAndMissingMonitorFallsBackToWorkArea()
	{
		var monitor = SKRectI.Create(1920, 0, 1920, 1080);
		var work = SKRectI.Create(1920, 0, 1920, 1020);
		var spanning = SKRectI.Create(1400, 100, 1080, 720);
		Assert.Equal(spanning, MonitorWorkAreaQuery.RestoredBounds(spanning, monitor, work, false, false));
		var missing = SKRectI.Create(-1500, 100, 1080, 720);
		Assert.Equal(SKRectI.Create(1920, 0, 1080, 720),
			MonitorWorkAreaQuery.RestoredBounds(missing, monitor, work, false, false));
	}

	[Theory]
	[InlineData(260, 166, 242, 157, 9, 0)]
	[InlineData(260, 166, 242, 148, 9, 9)]
	[InlineData(260, 166, 260, 166, 0, 0)]
	public void RestoredDwmFramePreservesNativePixels(int outerW, int outerH, int w, int h, int left, int top)
	{
		var bounds = SKRectI.Create(-347, 42, outerW, outerH);
		Assert.Equal(SKRectI.Create(-347 + left, 42 + top, w, h),
			MonitorWorkAreaQuery.FitSource(bounds, w, h, restored: true));
	}

	[Fact]
	public void DifferentAspectRatiosAreCenteredWithoutStretching()
	{
		var bounds = SKRectI.Create(-1920, -100, 1920, 1080);
		Assert.Equal(SKRectI.Create(-1680, -100, 1440, 1080), MonitorWorkAreaQuery.FitSource(bounds, 480, 360));
		Assert.Equal(SKRectI.Create(-1920, 40, 1920, 800), MonitorWorkAreaQuery.FitSource(bounds, 480, 200));
	}

	[Fact]
	public void PeekFrameKeepsNativeDetailInsteadOfEnlargingACard()
	{
		using var bitmap = new SKBitmap(1641, 1412);
		bitmap.Erase(SKColors.Black);
		bitmap.SetPixel(800, 700, SKColors.White);
		using var source = SKImage.FromBitmap(bitmap);
		var frame = SKRectI.Create(90, 74, bitmap.Width, bitmap.Height);
		var crop = SKRectI.Create(source.Width, source.Height);
		using var peek = AltTabRingController.ResizeWindowPicture(source, crop, int.MaxValue, TaskbarThumbnailCache.CaptureMaxPixels)!;
		using var card = AltTabRingController.ResizeWindowPicture(peek, crop, 480)!;
		using var pixels = peek.PeekPixels();
		Assert.Equal(SKColors.White, pixels.GetPixelColor(800, 700));
		Assert.Equal(SKColors.Black, pixels.GetPixelColor(801, 700));
		Assert.Equal(frame, MonitorWorkAreaQuery.FitSource(frame, peek.Width, peek.Height, allowUpscale: false));
		Assert.Equal(SKRectI.Create(670, 573, 480, 413),
			MonitorWorkAreaQuery.FitSource(frame, card.Width, card.Height, allowUpscale: false));
	}

	[Fact]
	public void LargeSnapshotFitsThePixelBudgetWithoutStretching()
	{
		using var bitmap = new SKBitmap(1920, 1440);
		using var source = SKImage.FromBitmap(bitmap);
		using var peek = AltTabRingController.ResizeWindowPicture(source, SKRectI.Create(source.Width, source.Height),
			int.MaxValue, TaskbarThumbnailCache.CaptureMaxPixels)!;
		Assert.InRange(peek.Width * peek.Height, 2_490_000, TaskbarThumbnailCache.CaptureMaxPixels);
		Assert.Equal(4d / 3, (double)peek.Width / peek.Height, 3);
	}

	[Fact]
	public void ClearingAndDisposingAnInvalidPeekIsIdempotent()
	{
		using var peek = new TaskbarWindowPeek();
		peek.Update(123, 0, null);
		Assert.Equal(0, peek.Target);
		peek.Update(123, 123, null);
		Assert.Equal(0, peek.Target);
		peek.Hide();
		peek.Dispose();
	}
}

public sealed class LegacyPeekRecoveryTests : IDisposable
{
	private const nint Target = 0x100;
	private const nint Above = 0x200;
	private static readonly nint NotTopmost = -2;
	private readonly string _path = Path.Combine(Path.GetTempPath(), $"Glimbar.Peek-{Guid.NewGuid():N}.json");
	private readonly FakePeekWindows _windows = new();
	private readonly List<string> _logs = new();

	public void Dispose() => File.Delete(_path);

	private LegacyPeekRecovery Recover(bool topmost = false, bool minimized = false, uint pid = 1234)
	{
		File.WriteAllText(_path, System.Text.Json.JsonSerializer.Serialize(new
		{
			Version = 1,
			Targets = new[] { new { Handle = (long)Target, ProcessId = pid, WasTopmost = topmost,
				WasMinimized = minimized, Predecessors = new long[] { 0x199, Above } } }
		}));
		return new LegacyPeekRecovery(_windows, _path, _logs.Add);
	}

	[Fact]
	public void OldJournalIsConsumedOnlyAfterTheAsyncCommandsLand()
	{
		_windows.Add(Target, topmost: true);
		_windows.Add(Above);
		var recovery = Recover(minimized: true);
		Assert.Equal(new[] { NotTopmost, Above }, _windows.Positions.Select(call => call.After));
		Assert.All(_windows.Positions, call => Assert.Equal(0x4010u, call.Flags & 0x4010u));
		Assert.Equal(new ShowCall(Target, 7), Assert.Single(_windows.Shows));
		_windows.ApplyOne();
		recovery.Maintain();
		Assert.True(File.Exists(_path));
		_windows.ApplyAll();
		recovery.Maintain();
		Assert.False(_windows.IsTopmost(Target));
		Assert.Equal(Above, _windows.GetWindowAbove(Target));
		Assert.True(_windows.IsMinimized(Target));
		Assert.False(File.Exists(_path));
	}

	[Theory]
	[InlineData(true, true)]
	[InlineData(true, false)]
	[InlineData(false, true)]
	public void UserTopmostChoiceAndBandArePreserved(bool originalTopmost, bool nowTopmost)
	{
		_windows.Add(Target, topmost: nowTopmost);
		_windows.Add(Above, topmost: true);
		var recovery = Recover(topmost: originalTopmost);
		if (!originalTopmost)
			Assert.Equal(NotTopmost, Assert.Single(_windows.Positions).After);
		else if (nowTopmost)
			Assert.Equal(Above, Assert.Single(_windows.Positions).After);
		else
			Assert.Empty(_windows.Positions);
		_windows.ApplyAll();
		recovery.Maintain();
		Assert.Equal(originalTopmost && nowTopmost, _windows.IsTopmost(Target));
		Assert.False(File.Exists(_path));
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void ForegroundOrHiddenWindowIsNeverMinimizedOrReordered(bool foreground)
	{
		_windows.Add(Target, topmost: true);
		_windows.Add(Above);
		if (foreground) _windows.Foreground.Add(Target);
		else _windows.Visible.Remove(Target);
		Recover(minimized: true);
		Assert.Empty(_windows.Shows);
		Assert.Equal(NotTopmost, Assert.Single(_windows.Positions).After);
	}

	[Theory]
	[InlineData(0)]
	[InlineData(4321)]
	public void UnidentifiedOrReusedWindowIsNeverTouched(uint pid)
	{
		_windows.Add(Target, topmost: true);
		Recover(minimized: true, pid: pid);
		Assert.Empty(_windows.Shows);
		Assert.Empty(_windows.Positions);
		Assert.False(File.Exists(_path));
	}

	[Fact]
	public void ClosedWindowDoesNotLeavePendingRecovery()
	{
		_windows.Add(Target, topmost: true);
		var recovery = Recover();
		_windows.Existing.Remove(Target);
		recovery.Maintain();
		Assert.False(File.Exists(_path));
	}

	[Fact]
	public void CorruptJournalIsDiscardedWithoutBlockingStartup()
	{
		File.WriteAllText(_path, "{bad-json");
		_ = new LegacyPeekRecovery(_windows, _path, _logs.Add);
		Assert.Empty(_windows.Positions);
		Assert.Empty(_windows.Shows);
		Assert.False(File.Exists(_path));
		Assert.NotEmpty(_logs);
	}

	private sealed class FakePeekWindows : ILegacyPeekRecoveryApi
	{
		private readonly HashSet<nint> _existing = new();
		private readonly HashSet<nint> _visible = new();
		private readonly HashSet<nint> _minimized = new();
		private readonly HashSet<nint> _topmost = new();
		private readonly Dictionary<nint, nint> _above = new();
		private readonly Queue<Action> _pending = new();

		public List<PositionCall> Positions { get; } = new();
		public List<ShowCall> Shows { get; } = new();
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
			if (insertAfter == NotTopmost)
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
