using Glimbar.App;
using Glimbar.App.Features.Taskbar;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Shell.Taskbar;
using SkiaSharp;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class TaskbarLaunchpadTests
{
	private static TaskbarScene Scene() => new([new TaskbarApp("mail", "Mail", null, [], true)],
		new Dictionary<string, SKImage>(), [], default, TaskbarExtras.Empty, DateTime.UnixEpoch, _ => false);

	[Fact]
	public void LaunchpadIsAnOptInButtonThatKeepsAppNumbersAndPreviewTargets()
	{
		using var renderer = new TaskbarOverlayRenderer();
		var original = Scene();
		var enabled = original with { ShowLaunchpad = true };
		var before = renderer.BuildArrangement(original);
		var after = renderer.BuildArrangement(enabled);

		Assert.False(new AppSettings().LaunchpadOnTaskbar);
		Assert.DoesNotContain(before.Slots, slot => slot.Slot.Kind == TaskbarSlotKind.Launchpad);
		Assert.False(TaskbarSceneCoordinator.CanReuseTaskbarLayout(original, enabled));
		Assert.Equal(TaskbarSlotKind.Start, after.Slots[0].Slot.Kind);
		Assert.Equal(TaskbarSlotKind.Launchpad, after.Slots[1].Slot.Kind);
		Assert.Equal(-1, after.Slots[1].Slot.Index);
		Assert.Equal(2, TaskbarHitTester.IndexOfMatchingSlot(before.Slots[1].Slot, after.Slots));
		Assert.Equal(0, after.Slots[2].Slot.Index);
		Assert.Equal(after.Slots[2].Slot.Key, TaskbarNumberKeyNavigation.GetAppAtSlot(enabled.Apps, 0)?.AppKey);
	}

	[Fact]
	public void LaunchpadMagnifiesAndHitTestsAsAnAppEvenWhenTrayMagnificationIsOff()
	{
		using var renderer = new TaskbarOverlayRenderer();
		var layout = renderer.BuildArrangement(Scene() with { ShowLaunchpad = true });
		var button = layout.Slots[1];
		float x = button.X + button.Slot.Width / 2f;
		var swell = TaskbarLayoutMetrics.BuildDockSwell(layout, x, 1f, 140, includeSystemTray: false);

		Assert.Equal(1, TaskbarLayoutBuilder.HitTestSlot(layout, x));
		Assert.Equal(1.4f, swell.Scales[1], precision: 3);
		Assert.Equal(1, TaskbarLayoutMetrics.HitTestDockIndex(layout, swell, x));
	}

	[Fact]
	public void LaunchpadDrawsNineSeparateDots()
	{
		using var renderer = new TaskbarOverlayRenderer();
		var scene = Scene() with { ShowLaunchpad = true };
		var layout = renderer.BuildArrangement(scene);
		const int width = 480, height = 64, scale = 2;
		using var bitmap = new SKBitmap(width * scale, height * scale);
		using var canvas = new SKCanvas(bitmap);
		renderer.DrawTaskbar(canvas, scale, width, height, scene, layout, layout.Width, TaskbarPointer.None);

		var button = layout.Slots[1];
		int x = (int)((TaskbarOverlayRenderer.GetSlotOriginX(width, layout, scale) + button.X + button.Slot.Width / 2f) * scale);
		int y = (int)(TaskbarOverlayRenderer.GetBarBounds(width, height, layout.Width, scale).MidY * scale);
		const int pitch = 13; // 6.5 DIPs between dot centres at 2x.
		for (int row = -1; row <= 1; row++)
		{
			for (int column = -1; column <= 1; column++)
				Assert.True(bitmap.GetPixel(x + pitch * column, y + pitch * row).Red > 200);
			Assert.True(bitmap.GetPixel(x + pitch / 2, y + pitch * row).Red < 100);
			Assert.True(bitmap.GetPixel(x + pitch * row, y + pitch / 2).Red < 100);
		}
	}

	[Fact]
	public void LaunchpadFadesInAndLosesItsHitTargetAsSoonAsItIsHidden()
	{
		using var renderer = new TaskbarOverlayRenderer();
		var original = Scene();
		var enabled = original with { ShowLaunchpad = true };
		var animation = new TaskbarSlotAnimation();
		var before = renderer.BuildArrangement(original);
		animation.SnapTo(before);

		Assert.True(animation.Start(renderer.BuildArrangement(enabled), original));
		Assert.Equal(0f, animation[1].Opacity);
		animation.Advance(1f, settled: true, reduceMotion: false);
		Assert.True(animation.Start(before, enabled));
		Assert.DoesNotContain(animation.GetLayout().Slots, slot => slot.Slot.Kind == TaskbarSlotKind.Launchpad);
		Assert.Equal(TaskbarSlotKind.Launchpad, animation[animation.Count - 1].Slot.Kind);
		animation.Advance(1f, settled: true, reduceMotion: false);
		Assert.Equal(before.Slots.Count, animation.Count);
	}
}
