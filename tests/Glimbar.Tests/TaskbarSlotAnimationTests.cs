using System.IO;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Windows;
using Glimbar.Services;
using Glimbar.Shell.Taskbar;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class TaskbarSlotAnimationTests
{
	[Fact]
	public void RemovingAnApp_AnimatesSlotsOutlineAndExitWhileHitsUseTargetSceneIndexes()
	{
		var start = new TaskbarSlot(TaskbarSlotKind.Start, 42f);
		var firstApp = new TaskbarSlot(TaskbarSlotKind.App, 42f, 0, "app-a");
		var closingApp = new TaskbarSlot(TaskbarSlotKind.App, 42f, 1, "app-b");
		var survivingApp = new TaskbarSlot(TaskbarSlotKind.App, 42f, 2, "app-c");
		var clock = new TaskbarSlot(TaskbarSlotKind.Clock, 80f);
		TaskbarArrangement before = TaskbarLayoutBuilder.ArrangeSlots([start, firstApp, closingApp, survivingApp, clock]);
		TaskbarArrangement after = TaskbarLayoutBuilder.ArrangeSlots([
			start, firstApp, survivingApp with { Index = 1 }, clock]);
		var previousScene = Scene(
			new TaskbarApp("app-a", "A", null, [], isPinned: false),
			new TaskbarApp("app-b", "B", null, [], isPinned: false),
			new TaskbarApp("app-c", "C", null, [], isPinned: false));
		var animation = new TaskbarSlotAnimation();
		animation.SnapTo(before);

		Assert.True(animation.Start(after, previousScene));
		Assert.True(animation.IsMoving);
		Assert.Equal(before.Width, animation.Width);
		Assert.True(animation.Advance(.5f, settled: false, reduceMotion: false));

		TaskbarArrangement halfway = animation.GetLayout();
		Assert.Equal(after.Slots.Count, halfway.Slots.Count);
		Assert.Equal((before.Width + after.Width) / 2f, halfway.Width, precision: 4);
		Assert.Equal((before.Slots[1].X + after.Slots[1].X) / 2f, halfway.Slots[1].X, precision: 4);
		Assert.Equal((before.Slots[3].X + after.Slots[2].X) / 2f, halfway.Slots[2].X, precision: 4);

		Assert.Equal(after.Slots.Count + 1, animation.Count);
		TaskbarSlotVisual exit = animation[after.Slots.Count];
		Assert.Equal("app-b", exit.Slot.Key);
		Assert.Equal(1, exit.Slot.Index);
		Assert.Equal(.5f, exit.Opacity, precision: 4);
		Assert.InRange(exit.Scale, .87f, .89f);
		int hitIndex = TaskbarLayoutBuilder.HitTestSlot(halfway, exit.X + exit.Width / 2f);
		Assert.InRange(hitIndex, 0, halfway.Slots.Count - 1);
		Assert.Equal("app-c", halfway.Slots[hitIndex].Slot.Key);
		Assert.Equal(1, halfway.Slots[hitIndex].Slot.Index);
		Assert.NotEqual(exit.Slot.Key, halfway.Slots[hitIndex].Slot.Key);

		Assert.True(animation.Advance(1f, settled: true, reduceMotion: false));
		Assert.False(animation.IsMoving);
		Assert.Equal(after.Slots.Count, animation.Count);
		Assert.Same(after, animation.GetLayout());
		AssertLayoutsEqual(after, animation.GetLayout());
	}

	[Fact]
	public void RemovingPinnedApp_DoesNotCreateAnExitAnimation()
	{
		var pinned = new TaskbarSlot(TaskbarSlotKind.App, 42f, 0, "pinned-app");
		var before = TaskbarLayoutBuilder.ArrangeSlots([pinned]);
		var after = TaskbarLayoutBuilder.ArrangeSlots(Array.Empty<TaskbarSlot>());
		var animation = new TaskbarSlotAnimation();
		animation.SnapTo(before);

		animation.Start(after, Scene(new TaskbarApp("pinned-app", "Pinned", null, [], isPinned: true)));

		Assert.Equal(0, animation.Count);
	}

	[Fact]
	public void ReduceMotion_SnapsEveryAnimatedValueToItsStableLayout()
	{
		var before = TaskbarLayoutBuilder.ArrangeSlots([
			new TaskbarSlot(TaskbarSlotKind.Start, 42f),
			new TaskbarSlot(TaskbarSlotKind.App, 42f, 0, "app-a"),
			new TaskbarSlot(TaskbarSlotKind.App, 42f, 1, "app-b")]);
		var after = TaskbarLayoutBuilder.ArrangeSlots([
			new TaskbarSlot(TaskbarSlotKind.Start, 42f),
			new TaskbarSlot(TaskbarSlotKind.App, 42f, 0, "app-a")]);
		var animation = new TaskbarSlotAnimation();
		animation.SnapTo(before);
		animation.Start(after, Scene(
			new TaskbarApp("app-a", "A", null, [], isPinned: false),
			new TaskbarApp("app-b", "B", null, [], isPinned: false)));

		Assert.True(animation.Advance(0f, settled: false, reduceMotion: true));

		Assert.False(animation.IsMoving);
		Assert.Equal(after.Slots.Count, animation.Count);
		AssertLayoutsEqual(after, animation.GetLayout());
	}

	[Fact]
	public void LayoutChangeDuringExit_ReversesFromTheCurrentlyVisibleIconPositionAndOpacity()
	{
		var app = new TaskbarSlot(TaskbarSlotKind.App, 42f, 0, "app-a");
		var before = TaskbarLayoutBuilder.ArrangeSlots([new TaskbarSlot(TaskbarSlotKind.Start, 42f), app]);
		var removed = TaskbarLayoutBuilder.ArrangeSlots([new TaskbarSlot(TaskbarSlotKind.Start, 42f)]);
		var animation = new TaskbarSlotAnimation();
		animation.SnapTo(before);
		animation.Start(removed, Scene(new TaskbarApp("app-a", "A", null, [], isPinned: false)));
		animation.Advance(.4f, settled: false, reduceMotion: false);
		TaskbarSlotVisual halfwayOut = animation[removed.Slots.Count];

		Assert.True(animation.Start(before, Scene()));
		TaskbarSlotVisual halfwayBack = animation[1];
		Assert.Equal(before.Slots.Count, animation.Count);
		Assert.Null(halfwayBack.Scene);
		// The start button occupies target slot 0; the returning app is slot 1.
		Assert.Equal(1, halfwayBack.TargetIndex);
		Assert.Equal(halfwayOut.X, halfwayBack.X);
		Assert.Equal(halfwayOut.Opacity, halfwayBack.Opacity);
		Assert.Equal(halfwayOut.Scale, halfwayBack.Scale);
	}

	[Theory]
	[InlineData(1f)]
	[InlineData(1.25f)]
	[InlineData(1.5f)]
	public void ClosingAndReopeningPaintsTheIntermediateIconAtItsOriginalScreenPosition(float scale)
	{
		using var renderer = new TaskbarOverlayRenderer { IsIslandStyle = true };
		using var blue = SampleIcon(SKColors.DodgerBlue);
		using var red = SampleIcon(SKColors.Red);
		using var purple = SampleIcon(SKColors.MediumPurple);
		var before = Scene(Running("A"), Running("B"), Running("C")) with
		{
			AppIcons = new Dictionary<string, SKImage> { ["A"] = blue, ["B"] = red, ["C"] = purple },
			Tray = [new("hidden", "", null, false), new("tray", "", purple, true)],
			Input = LanguageTag.FromLanguageId(0x0804, true, true),
			Quick = new QuickStatus(new NetworkSnapshot(NetworkKind.Wifi, 4), .8f, false, true, 79, true),
			Now = new DateTime(2026, 12, 15, 12, 30, 42), ShowClockSeconds = true
		};
		var after = before with { Apps = [before.Apps[0], before.Apps[2]] };
		var initial = renderer.BuildArrangement(before);
		var target = renderer.BuildArrangement(after);
		var animation = new TaskbarSlotAnimation();
		animation.SnapTo(initial);
		const int width = 700, height = 62;
		using var pixels = new SKBitmap((int)(width * scale), (int)(height * scale));
		using var canvas = new SKCanvas(pixels);
		int x = (int)(((width - initial.Width) / 2f + initial.Slots[2].X + 21f) * scale);
		int y = (int)((height - 33f) * scale);
		byte Draw(TaskbarScene scene, string name)
		{
			renderer.SlotAnimation = animation.IsMoving ? animation : null;
			renderer.DrawTaskbar(canvas, scale, width, height, scene, animation.GetLayout(), animation.Width, TaskbarPointer.None);
			if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_RENDER_DIR") is { Length: > 0 } dir)
			{
				Directory.CreateDirectory(dir);
				using var png = pixels.Encode(SKEncodedImageFormat.Png, 100);
				using var output = File.Create(Path.Combine(dir, $"taskbar-{name}-{scale * 100:0}.png"));
				png.SaveTo(output);
			}
			return pixels.GetPixel(x, y).Red;
		}
		Assert.Equal(255, Draw(before, "open"));
		Assert.True(animation.Start(target, before));
		animation.Advance(.5f, false, false);
		byte half = Draw(after, "halfway");
		Assert.InRange(half, (byte)120, (byte)150);
		Assert.False(animation.Start(target, before));
		Assert.True(animation.Start(initial, after));
		Assert.Equal(half, Draw(before, "reverse"));
		animation.Advance(1f, true, false);
		Assert.Equal(255, Draw(before, "restored"));
		animation.Start(target, before);
		animation.Advance(1f, true, false);
		Assert.True(Draw(after, "closed") < half);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void OverflowStartsTheTrayEvenWhenSpaceForcesAnIconOffTheBar(bool hidden)
	{
		using var renderer = new TaskbarOverlayRenderer();
		var scene = Scene() with
		{
			Tray = [new("a", "", null, true), new("b", "", null, true), new("c", "", null, !hidden)],
			Input = LanguageTag.FromLanguageId(0x0804)
		};
		var layout = renderer.BuildArrangement(scene);
		if (!hidden)
		{
			renderer.BarLength = layout.Width + 24f;
			layout = renderer.BuildArrangement(scene);
		}
		Assert.Equal([TaskbarSlotKind.TrayMore, TaskbarSlotKind.Tray, TaskbarSlotKind.Tray, TaskbarSlotKind.Input,
			TaskbarSlotKind.Quick, TaskbarSlotKind.Clock, TaskbarSlotKind.Bell, TaskbarSlotKind.Desktop],
			layout.Slots.Skip(2).Select(item => item.Slot.Kind));
	}

	private static TaskbarApp Running(string key) => new(key, key, null, [new TaskWindow(1, key, key, false, false, false)], false);

	private static SKImage SampleIcon(SKColor color)
	{
		using var bitmap = new SKBitmap(36, 36);
		using var canvas = new SKCanvas(bitmap);
		using var paint = new SKPaint { Color = color, IsAntialias = true };
		canvas.Clear(SKColors.Transparent);
		canvas.DrawRoundRect(new SKRect(0, 0, 36, 36), 10, 10, paint);
		return SKImage.FromBitmap(bitmap);
	}

	private static TaskbarScene Scene(params TaskbarApp[] apps) => new(
		apps, new Dictionary<string, SkiaSharp.SKImage>(), [], default, TaskbarExtras.Empty, DateTime.UnixEpoch, _ => false);

	private static void AssertLayoutsEqual(TaskbarArrangement expected, TaskbarArrangement actual)
	{
		Assert.Equal(expected.Width, actual.Width);
		Assert.Equal(expected.Slots.Count, actual.Slots.Count);
		for (int index = 0; index < expected.Slots.Count; index++)
		{
			Assert.Equal(expected.Slots[index].Slot, actual.Slots[index].Slot);
			Assert.Equal(expected.Slots[index].X, actual.Slots[index].X);
		}
	}
}
