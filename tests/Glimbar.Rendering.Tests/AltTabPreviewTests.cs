using Glimbar.Core.Security;
using Glimbar.Shell.Taskbar;
using SkiaSharp;
using Xunit;

namespace Glimbar.Tests;

public sealed class AltTabPreviewTests
{
	[Theory]
	[InlineData("ring")]
	[InlineData("fan")]
	[InlineData("flip")]
	public void MaximizedSnapshotKeepsItsShapeDuringRotationDespiteNormalPlacement(string style)
	{
		var window = new RingWindow(1, "Settings", null, 820, 760);
		var fitted = AltTabRingController.FitCardSize(window, 720, 405);
		var actual = SwitcherLayout.BuildCards(style, [(960, 720), fitted], 0.75f, 1920, 1080);
		var expected = SwitcherLayout.BuildCards(style, [(960, 720), (820, 820f * 9 / 16)], 0.75f, 1920, 1080);
		var corners = actual.Single(card => card.Index == 1).Corners;
		var reference = expected.Single(card => card.Index == 1).Corners;
		for (int i = 0; i < 4; i++)
		{
			Assert.InRange(Math.Abs(corners[i].X - reference[i].X), 0f, 0.5f);
			Assert.InRange(Math.Abs(corners[i].Y - reference[i].Y), 0f, 0.5f);
		}
	}

	[Theory]
	[InlineData("ring", 1, 1920, 1080)]
	[InlineData("fan", -1, 1080, 1920)]
	[InlineData("ring", -1, 800, 740)]
	[InlineData("fan", 1, 2560, 1080)]
	public void LiveImageUsesItsOwnAspectAndTheSelectedCardsBounds(string style, int offset, int width, int height)
	{
		var restored = MonitorWorkAreaQuery.RestoredBounds(SKRectI.Create(820, 760), SKRectI.Create(1920, 1080),
			SKRectI.Create(1920, 1026), maximized: true, toolWindow: false);
		var window = new RingWindow(1, "Settings", null, restored.Width, restored.Height);
		var size = AltTabRingController.FitCardSize(window, width, height);
		var card = SwitcherLayout.BuildCards(style, [(960, 720), size], offset, 1920, 1080)[^1];
		Assert.Equal(1, card.Index);
		var bounds = AltTabRingController.LiveThumbnailBounds(card);
		Assert.InRange(Math.Abs(bounds.Width * (double)height / width - bounds.Height), 0, 1);
		Assert.InRange(Math.Abs(card.Corners[0].X - bounds.Left), 0f, 0.5f);
		Assert.InRange(Math.Abs(card.Corners[2].Y - bounds.Bottom), 0f, 1f);
	}
}
