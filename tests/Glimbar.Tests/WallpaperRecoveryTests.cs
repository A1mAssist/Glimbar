using Glimbar.App;
using Glimbar.Core.Common;
using Glimbar.Core.Wallpaper;
using Glimbar.Platform.Graphics;

namespace Glimbar.Tests;

public sealed class WallpaperRecoveryTests
{
	[Fact]
	public void UnchangedBlackFrame_ExpiresEvenWhenTheBackendSkipsDuplicates()
	{
		var hold = new ScreenCaptureService.BlackFrameHold();
		Assert.False(hold.NeedsRead(0));
		Assert.True(hold.ShouldHold(0.8f, 0, 0));
		for (int ms = 1; ms < 1500; ms++) Assert.False(hold.NeedsRead(ms));
		Assert.True(hold.NeedsRead(1500));
		Assert.False(hold.ShouldHold(0.8f, 0, 1500));
		Assert.False(hold.NeedsRead(3000));
		Assert.False(hold.ShouldHold(0, 0, 3000));
	}

	[Fact]
	public void BriefBlackFrame_RecoveryAndSourceResetCancelThePreviousDeadline()
	{
		var hold = new ScreenCaptureService.BlackFrameHold();
		Assert.True(hold.ShouldHold(0.8f, 0, 0));
		Assert.True(hold.ShouldHold(0.8f, 0, 100));
		Assert.False(hold.ShouldHold(0.8f, 0.7f, 125));
		Assert.False(hold.NeedsRead(1500));
		Assert.True(hold.ShouldHold(0.7f, 0, 2000));
		hold.CancelDeadline();
		Assert.False(hold.NeedsRead(3500));
		Assert.True(hold.ShouldHold(0.7f, 0, 3500));
		Assert.True(hold.ShouldHold(0.7f, 0, 4999));
		Assert.True(hold.NeedsRead(5000));
	}

	[Fact]
	public void Resume_DropsTheOldDeadlineAndAcceptsTheFirstAvailableFrame()
	{
		var hold = new ScreenCaptureService.BlackFrameHold();
		Assert.True(hold.ShouldHold(0.8f, 0, 0));
		hold.Resume();
		// The backend is invalidated and may have no data on its first few reads.
		hold.CancelDeadline();
		Assert.False(hold.NeedsRead(1600));
		Assert.False(hold.NeedsRead(1800));
		Assert.False(hold.ShouldHold(0.8f, 0, 2000));
		Assert.False(hold.ShouldHold(0, 0.8f, 2100));
		Assert.True(hold.ShouldHold(0.8f, 0, 2200));
	}

	[Fact]
	public void ContinuousQueries_RetryFailedWindowOnFixedDeadlineAndKeepSuccessAlive()
	{
		int attempts = 0;
		var cache = new WindowCaptureService.SessionCache<Probe>(_ => ++attempts == 1 ? null : new Probe());
		for (int ms = 0; ms < 1000; ms += 10) Assert.Null(cache.Get(1, ms));
		Assert.Equal(1, attempts);
		Assert.Equal(0, cache.ActiveCount);
		var recovered = cache.Get(1, 1000);
		Assert.NotNull(recovered);
		for (int ms = 1010; ms <= 6000; ms += 10) Assert.Same(recovered, cache.Get(1, ms));
		Assert.Equal(2, attempts);
		Assert.Equal(1, cache.ActiveCount);
		cache.Expire(9999, _ => true);
		Assert.Equal(0, recovered.Disposals);
		cache.Expire(10000, _ => true);
		Assert.Equal(1, recovered.Disposals);
		Assert.True(cache.IsEmpty);
	}

	[Fact]
	public void WindowDisappearanceAndDeviceReset_ReleaseEachSessionOnce()
	{
		var cache = new WindowCaptureService.SessionCache<Probe>(hwnd => hwnd == 3 ? null : new Probe());
		var closed = cache.Get(1, 0);
		var active = cache.Get(2, 0);
		Assert.Null(cache.Get(3, 0));
		cache.Expire(100, hwnd => hwnd == 2);
		Assert.Equal(1, closed!.Disposals);
		Assert.Equal(0, active!.Disposals);
		cache.Clear();
		Assert.True(cache.IsEmpty);
		Assert.Equal(1, closed.Disposals);
		Assert.Equal(1, active.Disposals);
	}

	[Theory]
	[InlineData(256, 1)]
	[InlineData(128, 2)]
	public void StagingAllocationFailure_RetainsOldStripAndRetriesSameRequest(int width, int generation)
	{
		int attempts = 0;
		using var strip = new SeeThroughWindowCapture.StagingStrip<Probe>((_, _) =>
			++attempts == 2 ? throw new InvalidOperationException() : new Probe());
		var initial = strip.Get(128, 32, 1);
		Assert.Throws<InvalidOperationException>(() => strip.Get(width, 32, generation));
		Assert.Equal(0, initial.Disposals);
		Assert.Same(initial, strip.Get(128, 32, 1));
		var recovered = strip.Get(width, 32, generation);
		Assert.NotSame(initial, recovered);
		Assert.Same(recovered, strip.Get(width, 32, generation));
		Assert.Equal(3, attempts);
		Assert.Equal(1, initial.Disposals);
		strip.Dispose();
		Assert.Equal(1, recovered.Disposals);
	}

	[Theory]
	[InlineData(true, false)]
	[InlineData(false, true)]
	public void FirstFrame_OnlyCountsAllowedPlaybackAndUsesStartupBackoff(bool locked, bool displayOff)
	{
		var watch = new IslandController.FirstFrameWatch();
		var facts = new WallpaperFacts(true, true, false, true, false, locked, displayOff, 0);
		Assert.False(watch.TimedOut(0, WallpaperAction.Play, true));
		Assert.False(watch.TimedOut(9, WallpaperActionPlanner.ChooseAction(facts), true));
		Assert.False(watch.TimedOut(609, WallpaperActionPlanner.ChooseAction(facts with { SecondsUnseen = 600 }), true));
		Assert.False(watch.TimedOut(610, WallpaperAction.Play, false));
		Assert.False(watch.TimedOut(630, WallpaperAction.Play, true));
		Assert.False(watch.TimedOut(639.999, WallpaperAction.Play, true));
		Assert.True(watch.TimedOut(640, WallpaperAction.Play, true));
		var backoff = new WallpaperRetryBackoff();
		backoff.RecordFailure("video", "no first frame", 640);
		watch.Reset();
		Assert.False(backoff.ShouldAttempt(669.999));
		Assert.True(backoff.ShouldAttempt(670));
		Assert.False(watch.TimedOut(670, WallpaperAction.Play, true));
	}

	[Fact]
	public void PresentedFrame_CancelsStartupTimeoutAndLeavesExistingStandstillRecoveryActive()
	{
		var watch = new IslandController.FirstFrameWatch();
		var playing = new StandstillDetector();
		Assert.False(watch.TimedOut(0, WallpaperAction.Play, true));
		Assert.False(watch.TimedOut(9, WallpaperAction.Play, false));
		Assert.Equal(StandstillStep.None, playing.Observe(9, true, true, 0, 30).Step);
		Assert.Equal(StandstillStep.None, playing.Observe(10, true, false, 0, 30).Step);
		Assert.False(watch.TimedOut(20, WallpaperAction.Play, false));
		Assert.Equal(StandstillStep.Restart, playing.Observe(20, true, false, 0, 30).Step);
	}

	private sealed class Probe : IDisposable
	{
		internal int Disposals { get; private set; }
		public void Dispose() => Disposals++;
	}
}
