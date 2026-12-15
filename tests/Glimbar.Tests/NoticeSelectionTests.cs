using Glimbar.Core.Clipboard;
using Glimbar.Core.UiSupport;

namespace Glimbar.Tests;

public sealed class NoticeSelectionTests
{
	private sealed record Row(int Value);

	[Fact]
	public void SelectableStackKeepsOnlyNineAndNeverWraps()
	{
		var stack = SelectableList<Row>.Empty;
		for (int i = 0; i < 12; i++) stack = stack.Prepend(new Row(i));
		Assert.Equal("1/9", stack.Position);
		Assert.Equal(11, stack.Current!.Value);
		Assert.Same(stack, stack.MoveSelection(-1));
		var last = stack.MoveSelection(5).MoveSelection(int.MaxValue);
		Assert.Equal("9/9", last.Position);
		Assert.Equal(3, last.Current!.Value);
		Assert.False(last.CanMoveSelection(1));
		Assert.Same(last, last.ReplaceItem(new Row(3), new Row(4)));
		Assert.Equal(4, last.ReplaceItem(last.Current, new Row(4)).Current!.Value);
		Assert.Equal(3, last.Current!.Value);
	}

	[Theory]
	[InlineData(100, 30, -1, 10)]
	[InlineData(-90, -60, 1, -30)]
	[InlineData(-90, 60, 0, 60)]
	[InlineData(40, 0, 0, 40)]
	public void WheelCarriesPartialStepsAndResetsOnReversal(int carry, int delta, int steps, int next) =>
		Assert.Equal((steps, next), WheelStepAccumulator.Accumulate(carry, delta));

	[Fact]
	public void ScreenCacheIgnoresOrderButNotDpiAndDoesNotBorrowTheList()
	{
		var primary = new ScreenFacts("A", 0, 0, 100, 100, true, 96);
		var secondary = new ScreenFacts("B", 100, 0, 200, 100, false, 120);
		var cache = new ScreenLayoutCache();
		var screens = new[] { primary, secondary };
		cache.Capture(screens);
		screens[0] = primary with { Dpi = 144 };
		Assert.False(cache.IsUnchanged(screens));
		Assert.True(cache.IsUnchanged([secondary, primary]));
		cache.Invalidate();
		Assert.False(cache.IsUnchanged([primary, secondary]));
	}
}
