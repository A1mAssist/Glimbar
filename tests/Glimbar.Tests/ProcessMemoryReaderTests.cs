using System.Runtime.InteropServices;
using Glimbar.App;
using Glimbar.Shell.Taskbar;
using Counters = Glimbar.App.ProcessMemoryReader.ProcessMemoryCountersEx2;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class ProcessMemoryReaderTests
{
	[Fact]
	public void ExtendedCountersMatchWindowsX64Layout()
	{
		Assert.Equal(96, Marshal.SizeOf<Counters>());
		Assert.Equal(16, Marshal.OffsetOf<Counters>(nameof(Counters.WorkingSetSize)).ToInt32());
		Assert.Equal(72, Marshal.OffsetOf<Counters>(nameof(Counters.PrivateUsage)).ToInt32());
		Assert.Equal(80, Marshal.OffsetOf<Counters>(nameof(Counters.PrivateWorkingSetSize)).ToInt32());
		Assert.Equal(88, Marshal.OffsetOf<Counters>(nameof(Counters.SharedCommitUsage)).ToInt32());
	}

	[Fact]
	public void CurrentProcessReturnsCommittedAndResidentBytes()
	{
		Assert.True(ProcessMemoryReader.TryReadCurrent(out var counters));
		Assert.Equal(96u, counters.Size);
		Assert.True(counters.PrivateUsage > 0);
		Assert.InRange(counters.PrivateWorkingSetSize, (nuint)1, counters.WorkingSetSize);
		Assert.True(ProcessMemoryReader.GetPrivateWorkingSetBytes() > 0);
	}

	[Fact]
	public void InvalidProcessHandleReportsFailure()
	{
		Assert.False(ProcessMemoryReader.TryRead(0, out _));
	}

	[Fact]
	public void WallpaperDecodeLogsBeforeNotifyingThePlayerOnlyWhenDebugging()
	{
		bool enabled = Environment.GetEnvironmentVariable("GLIMBAR_MEM_DEBUG") == "1";
		Assert.Equal(enabled, ProcessMemoryReader.DebugEnabled);
		var previousSink = AppLogger.Sink;
		var previousCallback = LiveWallpaperPlayer.DiagnosticSink;
		var events = new List<(string Source, string Message)>();
		try
		{
			AppLogger.Sink = message => events.Add(("log", message));
			LiveWallpaperPlayer.DiagnosticSink = message => events.Add(("callback", message));
			ProcessMemoryReader.LogWallpaperDecodeMemory("frame #3");
		}
		finally
		{
			AppLogger.Sink = previousSink;
			LiveWallpaperPlayer.DiagnosticSink = previousCallback;
		}

		if (!enabled)
		{
			Assert.Empty(events);
			return;
		}
		Assert.Collection(events,
			entry => Assert.Equal("log", entry.Source),
			entry => Assert.Equal("callback", entry.Source));
		Assert.Matches(@"^wall decode: frame #3: committed \d+ MB, in RAM \d+ MB$", events[0].Message);
		Assert.Equal(events[0].Message, events[1].Message);
	}

	[Fact]
	public void DesktopWidgetPreservesDefaultsAndDeconstructsTheUpdatedCopy()
	{
		var original = new DesktopWidget("Clock", -24, 72);
		var copy = original with { Size = 140 };
		copy.Text = "Local";
		var (tile, x, y, size, text) = copy;

		Assert.Null(original.Size);
		Assert.Null(original.Text);
		Assert.Equal("Clock", tile);
		Assert.Equal(-24d, x);
		Assert.Equal(72d, y);
		Assert.Equal(140, size);
		Assert.Equal("Local", text);
	}
}
