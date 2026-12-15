using Glimbar.Core.Deck.Protocol;

namespace Glimbar.Tests;

public sealed class DeckInputTimingTests
{
	private readonly List<Action> _timers = [];

	private IDisposable Schedule(TimeSpan delay, Action fire)
	{
		Assert.Equal(DeckPollDispatcher.PollInterval, delay);
		_timers.Add(fire);
		return new CancellationTokenSource();
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void OldReleaseBatchCannotReleaseANewPressOfTheSameButton(bool timed)
	{
		List<string> released = [];
		DeckPollDispatcher dispatcher = null!;
		dispatcher = new DeckPollDispatcher(button =>
		{
			released.Add(button);
			if (button == "left")
			{
				dispatcher.Flush("right");
				dispatcher.Refresh("right");
			}
		}, Schedule);
		dispatcher.Refresh("left");
		dispatcher.Refresh("right");
		var old = _timers[^1];
		if (timed) old();
		else dispatcher.DispatchPendingTargets();
		old();
		Assert.Equal(["left"], released);
		_timers[^1]();
		dispatcher.DispatchPendingTargets();
		Assert.Equal(["left", "right"], released);
	}

	[Fact]
	public void MovementResetsIdleTimeoutAndExplicitReleaseCancelsDelivery()
	{
		List<string> released = [];
		var dispatcher = new DeckPollDispatcher(released.Add, Schedule);
		dispatcher.Refresh("left");
		dispatcher.Refresh("middle");
		dispatcher.RestartTimerIfPending();
		_timers[0]();
		_timers[1]();
		Assert.Empty(released);
		dispatcher.Flush("left");
		_timers[2]();
		dispatcher.RestartTimerIfPending();
		Assert.Equal(3, _timers.Count);
		Assert.Equal(["middle"], released);
	}
}
