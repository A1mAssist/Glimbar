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
	public void MenuBarDockCanLeadWithLaunchpadWithoutMovingTheStartButtonBack()
	{
		using var renderer = new TaskbarOverlayRenderer { MacMenuBarMode = true };
		Assert.Equal(TaskbarSlotKind.App, Assert.Single(renderer.BuildArrangement(Scene()).Slots).Slot.Kind);
		var scene = Scene() with { ShowLaunchpad = true };
		var layout = renderer.BuildArrangement(scene);

		Assert.Equal([TaskbarSlotKind.Launchpad, TaskbarSlotKind.App], layout.Slots.Select(s => s.Slot.Kind));
		Assert.Equal("mail", layout.Slots[1].Slot.Key);
		Assert.Equal(0, layout.Slots[1].Slot.Index);
	}

	[Fact]
	public void CompactDockFoldsAllTrayIconsWithoutChangingTheirPins()
	{
		using var renderer = new TaskbarOverlayRenderer { CompactDock = true };
		var scene = Scene() with
		{
			ShowLaunchpad = true,
			Tray = [new("pinned", "Pinned", null, true), new("hidden", "Hidden", null, false)]
		};
		var layout = renderer.BuildArrangement(scene);
		Assert.Equal([TaskbarSlotKind.Launchpad, TaskbarSlotKind.Start, TaskbarSlotKind.App, TaskbarSlotKind.TrayMore],
			layout.Slots.Select(item => item.Slot.Kind));
		var tray = layout.Slots[^1];
		Assert.Equal(layout.Slots.Count - 1, TaskbarLayoutBuilder.HitTestSlot(layout, tray.X + tray.Slot.Width / 2f));
		Assert.DoesNotContain(renderer.BuildArrangement(scene with { Tray = [] }).Slots,
			item => item.Slot.Kind == TaskbarSlotKind.TrayMore);

		renderer.BarLength = 220f;
		var crowded = scene with { Apps = [.. Enumerable.Range(0, 12).Select(i => new TaskbarApp($"app{i}", "App", null, [], true))] };
		layout = renderer.BuildArrangement(crowded);
		Assert.Equal(TaskbarSlotKind.TrayMore, layout.Slots[^1].Slot.Kind);
		Assert.Contains(layout.Slots, item => item.Slot.Kind == TaskbarSlotKind.AppsMore);

		renderer.BarLength = 0f;
		renderer.CompactDock = false;
		layout = renderer.BuildArrangement(scene);
		Assert.Equal("pinned", Assert.Single(layout.Slots, item => item.Slot.Kind == TaskbarSlotKind.Tray).Slot.Key);
		Assert.Contains(layout.Slots, item => item.Slot.Kind == TaskbarSlotKind.Clock);
		Assert.False(scene.Tray[1].Shown);
	}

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
	public void FlashingAppsKeepSeparateLiveSlotsThroughTheBlinkGap()
	{
		using var renderer = new TaskbarOverlayRenderer();
		var scene = Scene() with { ShowLaunchpad = true };
		scene.Apps = Enumerable.Range(0, 6).Select(i => new TaskbarApp($"app{i}", "App", null,
			[new TaskWindow(i + 1, $"app{i}", "App", false, false, i is 0 or 5)], true)).ToArray();
		var layout = renderer.BuildArrangement(scene);
		var live = new bool[layout.Slots.Count];
		renderer.AdvanceAttentionAnimation(0.04f, true);
		Assert.True(renderer.RememberFlashingApps(scene));
		Assert.True(renderer.UpdateAttentionSlots(scene, layout, live));
		Assert.Equal([2, 3, 7, 8], Enumerable.Range(0, live.Length).Where(i => live[i]));
		foreach (var app in scene.Apps) app.Windows[0].IsFlashing = false;
		renderer.AdvanceAttentionAnimation(0.04f, false);
		Assert.False(renderer.RememberFlashingApps(scene));
		Assert.False(renderer.UpdateAttentionSlots(scene, layout, live));
		using var bitmap = new SKBitmap(72, 16);
		using var badge = SKImage.FromBitmap(bitmap);
		scene.BadgeOf = handle => handle == 4 ? badge : null;
		Assert.True(renderer.UpdateAttentionSlots(scene, layout, live));
		Assert.True(live[5]);
		for (int i = 0; i < 40; i++) renderer.AdvanceAttentionAnimation(0.05f, false);
		Assert.True(renderer.UpdateAttentionSlots(scene, layout, live));
		Assert.DoesNotContain(true, live);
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
