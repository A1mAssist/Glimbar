using System.Collections.Concurrent;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Windowing;
using Xunit;

namespace Glimbar.Tests;

public sealed class TaskbarAppBarTests
{
	private static readonly NativeRect Screen = new() { Right = 1920, Bottom = 1080 };

	[Theory]
	[InlineData(0u)] // ABM_NEW
	[InlineData(2u)] // ABM_QUERYPOS
	[InlineData(3u)] // ABM_SETPOS
	public void RejectedShellMessagesCannotLookLikeAReservedStrip(uint rejected)
	{
		var calls = new ConcurrentQueue<uint>();
		using var bar = new TaskbarAppBar(0, (uint message, ref TaskbarAppBar.TaskbarAppBarData data) =>
		{
			calls.Enqueue(message);
			return message == rejected ? 0u : 1u;
		});
		Assert.False(bar.TryReserveWorkArea(Screen, 54, IslandSide.Top, out var bounds));
		Assert.Equal(default, bounds);
		Assert.Equal(rejected == 0 ? new uint[] { 0 } : rejected == 2 ? [0, 2] : [0, 2, 3], calls.ToArray());
	}

	[Fact]
	public void UsesShellAdjustedBoundsAndCanReserveAgainAfterAutoHideIsDisabled()
	{
		var calls = new ConcurrentQueue<uint>();
		using var bar = new TaskbarAppBar(0, (uint message, ref TaskbarAppBar.TaskbarAppBarData data) =>
		{
			calls.Enqueue(message);
			if (message == 2) data.Bounds.Top = 40;
			if (message == 3) data.Bounds.Left = 20;
			return 1;
		});
		Assert.True(bar.TryReserveWorkArea(Screen, 54, IslandSide.Top, out var bounds));
		Assert.Equal((20, 40, 1920, 94), (bounds.Left, bounds.Top, bounds.Right, bounds.Bottom));
		bar.Dispose();
		Assert.True(bar.TryReserveWorkArea(Screen, 54, IslandSide.Bottom, out bounds));
		Assert.Equal((20, 1026, 1920, 1080), (bounds.Left, bounds.Top, bounds.Right, bounds.Bottom));
		Assert.Equal(new uint[] { 0, 2, 3, 1, 0, 2, 3 }, calls.ToArray());
	}

	[Fact]
	public void DockCallersKeepTheirFallbackGeometryWhenExplorerRefusesRegistration()
	{
		using var bar = new TaskbarAppBar(0, (uint message, ref TaskbarAppBar.TaskbarAppBarData data) => 0);
		var bounds = bar.ReserveWorkArea(Screen, 81, IslandSide.Bottom);
		Assert.Equal((0, 999, 1920, 1080), (bounds.Left, bounds.Top, bounds.Right, bounds.Bottom));
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void ClosingCancelsTimedOutReservationsBeforeTheyCanClaimScreenSpace(bool closeWhileQueued)
	{
		using var entered = new ManualResetEventSlim();
		using var release = new ManualResetEventSlim();
		var calls = new ConcurrentQueue<uint>();
		using var blocker = new TaskbarAppBar(0, (uint message, ref TaskbarAppBar.TaskbarAppBarData data) =>
		{
			if (!closeWhileQueued) calls.Enqueue(message);
			if (message == 0)
			{
				entered.Set();
				if (!release.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
			}
			return 1;
		});
		using var queued = new TaskbarAppBar(0, (uint message, ref TaskbarAppBar.TaskbarAppBarData data) =>
		{
			calls.Enqueue(message);
			return 1;
		});
		try
		{
			Assert.False(blocker.TryReserveWorkArea(Screen, 54, IslandSide.Top, out var bounds));
			Assert.Equal(default, bounds);
			Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
			var closing = closeWhileQueued ? queued : blocker;
			if (closeWhileQueued) Assert.False(queued.TryReserveWorkArea(Screen, 54, IslandSide.Top, out _));
			closing.Dispose();
		}
		finally
		{
			release.Set();
			Assert.True(ExplorerCallThrottle.TryInvokeAction("drain simulated appbar messages", () => { }, true, 5000));
		}
		Assert.Equal(closeWhileQueued ? Array.Empty<uint>() : [0u, 1u], calls.ToArray());
	}
}
