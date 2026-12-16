using Glimbar.Platform.Interop;

namespace Glimbar.Tests;

public sealed class KeyboardInputModeCacheTests
{
	private const long ChineseLayout = 0x08040804;

	[Fact]
	public void FocusChangesKeepThePublishedModeAndPinyinMarkerWhileReadingTheNewTarget()
	{
		var cache = new KeyboardInputModeCache();
		cache.SelectTarget((nint)1, ChineseLayout, 0);
		cache.CompleteRead(cache.BeginRead(7)!, false, true, 10);

		cache.SelectTarget((nint)2, ChineseLayout, 100);
		Assert.Equal(((bool?)false, true), cache.Get(ChineseLayout, 100));
		var request = Assert.IsType<KeyboardInputModeCache.Request>(cache.BeginRead(8));
		Assert.Equal(((bool?)false, true), cache.Get(ChineseLayout, 200));
		cache.CompleteRead(request, true, true, 210);
		Assert.Equal(((bool?)true, true), cache.Get(ChineseLayout, 210));

		cache.SelectTarget((nint)1, ChineseLayout, 300);
		Assert.Equal(((bool?)false, true), cache.Get(ChineseLayout, 300));
	}

	[Fact]
	public void SwitchingLayoutsDoesNotReuseAnotherLayoutsMode()
	{
		var cache = new KeyboardInputModeCache();
		cache.SelectTarget((nint)1, ChineseLayout, 0);
		cache.CompleteRead(cache.BeginRead(7)!, true, true, 10);

		cache.SelectTarget((nint)1, 0x10041004, 100);
		Assert.Equal(((bool?)null, false), cache.Get(0x10041004, 100));
		Assert.Equal(((bool?)null, false), cache.Get(ChineseLayout, 100));
		cache.SelectTarget((nint)1, ChineseLayout, 200);
		Assert.Equal(((bool?)true, true), cache.Get(ChineseLayout, 200));
	}

	[Fact]
	public void ResultsFromAnOldFocusCannotReplaceTheCurrentModeOrFinishItsRead()
	{
		var cache = new KeyboardInputModeCache();
		cache.SelectTarget((nint)1, ChineseLayout, 0);
		var oldRead = cache.BeginRead(7)!;
		cache.SelectTarget((nint)2, ChineseLayout, 100);
		var currentRead = cache.BeginRead(8)!;

		cache.CompleteRead(oldRead, true, false, 110);
		Assert.Null(cache.BeginRead(8));
		Assert.Equal(((bool?)null, false), cache.Get(ChineseLayout, 110));
		cache.CompleteRead(currentRead, false, true, 120);
		cache.CompleteRead(oldRead, true, false, 130);
		Assert.Equal(((bool?)false, true), cache.Get(ChineseLayout, 130));
	}

	[Fact]
	public void ConfirmedToggleSupersedesAnOutstandingRead()
	{
		var cache = new KeyboardInputModeCache();
		cache.SelectTarget((nint)1, ChineseLayout, 0);
		cache.CompleteRead(cache.BeginRead(7)!, true, true, 10);
		var oldRead = cache.BeginRead(7)!;

		cache.PublishToggle((nint)2, ChineseLayout, false, 20);
		Assert.Equal(((bool?)true, true), cache.Get(ChineseLayout, 20));
		cache.PublishToggle((nint)1, ChineseLayout, false, 30);
		cache.CompleteRead(oldRead, true, false, 40);
		Assert.Equal(((bool?)false, true), cache.Get(ChineseLayout, 40));
		Assert.NotNull(cache.BeginRead(7));
	}

	[Fact]
	public void FailedQueriesPreserveTheProfileButDoNotExtendAnOldModesLifetime()
	{
		var cache = new KeyboardInputModeCache();
		cache.SelectTarget((nint)1, ChineseLayout, 0);
		cache.CompleteRead(cache.BeginRead(7)!, true, true, 10);
		cache.CompleteRead(cache.BeginRead(7)!, null, null, 1400);
		Assert.Equal(((bool?)true, true), cache.Get(ChineseLayout, 1509));
		Assert.Equal(((bool?)null, true), cache.Get(ChineseLayout, 1510));

		cache.CompleteRead(cache.BeginRead(7)!, false, null, 1600);
		Assert.Equal(((bool?)false, true), cache.Get(ChineseLayout, 1600));
		cache.CompleteRead(cache.BeginRead(7)!, false, false, 1700);
		Assert.Equal(((bool?)false, false), cache.Get(ChineseLayout, 1700));
	}

	[Fact]
	public void ATargetHasAtMostOneOutstandingReadAndCanRetryAfterFailure()
	{
		var cache = new KeyboardInputModeCache();
		Assert.Null(cache.BeginRead(7));
		cache.SelectTarget((nint)1, ChineseLayout, 0);
		Assert.Null(cache.BeginRead(0));
		var request = Assert.IsType<KeyboardInputModeCache.Request>(cache.BeginRead(7));
		Assert.Null(cache.BeginRead(7));
		cache.CompleteRead(request, null, null, 10);
		Assert.NotNull(cache.BeginRead(7));
	}

	[Fact]
	public void ReturningToAnExpiredTargetDoesNotReviveItsStaleMode()
	{
		var cache = new KeyboardInputModeCache();
		cache.SelectTarget((nint)1, ChineseLayout, 0);
		cache.CompleteRead(cache.BeginRead(7)!, true, true, 10);
		cache.SelectTarget((nint)2, ChineseLayout, 100);
		cache.SelectTarget((nint)1, ChineseLayout, 2000);
		Assert.Equal(((bool?)null, true), cache.Get(ChineseLayout, 2000));
	}
}
