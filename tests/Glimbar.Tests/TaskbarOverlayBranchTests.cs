using System.IO;
using System.Reflection;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Shell.Taskbar;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class TaskbarOverlayBranchTests
{
	private const string AppKey = "mail";
	private static readonly TaskbarSlot AppSlot = new(TaskbarSlotKind.App, 42, 0, AppKey);
	private static readonly SKColor BadgeSurface = new(43, 42, 51);

	private static TaskbarScene Scene(params TaskWindow[] windows) => new(
		[new TaskbarApp(AppKey, "Mail", null, windows, true)], new Dictionary<string, SKImage>(), [],
		default, TaskbarExtras.Empty, new DateTime(2026, 1, 2, 10, 15, 0), _ => true);

	private static TaskWindow Window(int handle, bool active = false, bool flashing = false, TaskProgress progress = default) =>
		new(handle, AppKey, "Inbox", active, false, flashing, progress);

	private static SKImage Image(SKColor color, int size = 24)
	{
		using var bitmap = new SKBitmap(size, size);
		bitmap.Erase(color);
		return SKImage.FromBitmap(bitmap);
	}

	private static void DumpTaskbarBitmap(SKBitmap bitmap, string name)
	{
		if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_RENDER_DIR") is not { Length: > 0 } directory)
		{
			return;
		}
		Directory.CreateDirectory(directory);
		using SKData png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
		File.WriteAllBytes(Path.Combine(directory, name), png.ToArray());
	}

	// Single slot, centred at (64, 73). The icon ends at y = 83, the running marker at y = 91.
	private static void Render(SKBitmap bitmap, TaskbarOverlayRenderer renderer, TaskbarScene scene,
		TaskbarSlot? slot = null, float scale = 1f, float width = 100f)
	{
		using var canvas = new SKCanvas(bitmap);
		var layout = TaskbarLayoutBuilder.ArrangeSlots([slot ?? AppSlot]);
		var pointer = new TaskbarPointer(-1, -1, null, 0);
		if (scale != 1)
		{
			pointer.Swell = new DockSwell([scale], [layout.Slots[0].X], [layout.Slots[0].Slot.Width], 0);
		}
		int before = canvas.SaveCount;
		renderer.DrawTaskbar(canvas, 1, bitmap.Width, bitmap.Height, scene, layout, width, pointer);
		Assert.Equal(before, canvas.SaveCount);
	}

	[Fact]
	public void MinimizeTargets_TrackWindowsAndLayoutWithoutMutatingPublishedMaps()
	{
		using var primary = new TaskbarOverlayController();
		using var secondary = new TaskbarOverlayController();
		var layout = TaskbarLayoutBuilder.ArrangeSlots([AppSlot, new(TaskbarSlotKind.AppsMore, 42)]);
		primary.ApplyArrangement(layout);
		secondary.ApplyArrangement(layout);
		var mail = Window(11);
		var scene = Scene(mail);
		scene.Apps = [scene.Apps[0], new TaskbarApp("notes", "Notes", null, [Window(22)], false)];
		var builder = new BarPlacementCalculator.SnapshotBuilder();
		IReadOnlyList<BarPlacementCalculator.BarPlaces> Read(bool both = true)
		{
			builder.Begin();
			builder.Add(primary, scene);
			if (both) builder.Add(secondary, scene);
			return builder.Build();
		}

		var first = Read();
		Assert.Same(first, Read());
		Assert.Equal(primary.GetSlotBounds(0), first[0].Places[11]);
		Assert.Equal(primary.GetSlotBounds(1), first[0].Places[22]);
		primary.ApplyArrangement(TaskbarLayoutBuilder.ArrangeSlots([AppSlot]));
		var resized = Read();
		Assert.Same(first[1], resized[1]);
		Assert.False(resized[0].Places.ContainsKey(22));
		Assert.Equal(primary.GetSlotBounds(0), resized[0].Places[11]);
		mail.Handle = 33;
		var replaced = Assert.Single(Read(false));
		Assert.Equal(primary.GetSlotBounds(0), replaced.Places[33]);
		Assert.True(resized[0].Places.ContainsKey(11));
		Assert.Equal(2, first[0].Places.Count);
		scene.Apps = [];
		Assert.Empty(Assert.Single(Read(false)).Places);
	}

	[Theory]
	[InlineData(1f, true, false)]
	[InlineData(1.5f, true, true)]
	[InlineData(1.5f, false, false)]
	public void AppIcon_UsesLargeImageOnlyWhenEnlargedAndAvailable(float scale, bool hasLarge, bool useLarge)
	{
		using var normal = Image(SKColors.Blue);
		using var large = Image(SKColors.Lime, 36);
		using var bitmap = new SKBitmap(128, 96);
		using var renderer = new TaskbarOverlayRenderer();
		var scene = Scene() with
		{
			AppIcons = new Dictionary<string, SKImage> { [AppKey] = normal },
			LargeIcons = hasLarge ? new Dictionary<string, SKImage> { [AppKey] = large } : null,
			IconLoading = _ => throw new InvalidOperationException()
		};
		Render(bitmap, renderer, scene, scale: scale);
		Assert.Equal(useLarge ? SKColors.Lime : SKColors.Blue, bitmap.GetPixel(64, 72));
		Assert.Equal(scale > 1f ? bitmap.GetPixel(64, 72) : renderer.Theme.Pill, bitmap.GetPixel(50, 60));
		Assert.Equal(renderer.Theme.Pill, bitmap.GetPixel(64, 91));
	}

	[Fact]
	public void ActiveWindowBadge_WinsOverOtherBadgesAndStillDrawsProgress()
	{
		using var badge = Image(SKColors.Lime, 16);
		using var bitmap = new SKBitmap(128, 96);
		var lookups = new List<nint>();
		var scene = Scene(Window(1, true, true, new TaskProgress(TaskProgressKind.Failed, 1)), Window(2)) with
		{
			BadgeOf = handle => { lookups.Add(handle); return badge; },
			AppBadgeOf = _ => throw new InvalidOperationException(),
		};
		using (var renderer = new TaskbarOverlayRenderer())
		{
			Render(bitmap, renderer, scene);
			Assert.Equal([1, 1], lookups);
			Assert.Equal(SKColors.Lime, bitmap.GetPixel(70, 64));
			Assert.Equal(new SKColor(255, 69, 58), bitmap.GetPixel(54, 91));
			Assert.NotEqual(renderer.Theme.Pill, bitmap.GetPixel(48, 71));
		}
		Assert.NotEqual(IntPtr.Zero, badge.Handle);
	}

	[Fact]
	public void FlashingApp_PulsesHighlightIconAndIndicatorAcrossFrames()
	{
		using var icon = Image(SKColors.Blue);
		using var bitmap = new SKBitmap(128, 96);
		using var renderer = new TaskbarOverlayRenderer();
		var scene = Scene(Window(1, flashing: true)) with
		{
			AppIcons = new Dictionary<string, SKImage> { [AppKey] = icon }
		};
		var layout = TaskbarLayoutBuilder.ArrangeSlots([AppSlot]);
		var pointer = TaskbarPointer.None;

		void Draw()
		{
			using var canvas = new SKCanvas(bitmap);
			canvas.Clear(new SKColor(18, 18, 22));
			renderer.DrawTaskbar(canvas, 1f, bitmap.Width, bitmap.Height, scene, layout, 100f, pointer, clear: false);
		}

		renderer.AdvanceAttentionAnimation(1f / 60f, active: true);
		Draw();
		SKColor peakTint = bitmap.GetPixel(48, 71);
		SKColor peakIndicator = bitmap.GetPixel(54, 91);
		DumpTaskbarBitmap(bitmap, "taskbar-flashing-peak.png");

		Assert.True(renderer.AdvanceAttentionAnimation(0.5f / 1.5f, active: true));
		Draw();
		SKColor troughTint = bitmap.GetPixel(48, 71);
		SKColor troughIndicator = bitmap.GetPixel(54, 91);
		DumpTaskbarBitmap(bitmap, "taskbar-flashing-trough.png");

		int tintChange = Math.Abs(peakTint.Red - troughTint.Red) + Math.Abs(peakTint.Green - troughTint.Green) +
			Math.Abs(peakTint.Blue - troughTint.Blue);
		Assert.True(tintChange > 45, $"Expected the attention halo to pulse visibly, changed by {tintChange}.");
		Assert.True(peakTint.Red > troughTint.Red + 25);
		Assert.Equal(new SKColor(255, 159, 10), peakIndicator);
		Assert.NotEqual(new SKColor(255, 159, 10), troughIndicator);
	}

	[Fact]
	public void ReducedMotion_KeepsAStrongStaticAttentionHighlight()
	{
		using var icon = Image(SKColors.Blue);
		using var bitmap = new SKBitmap(128, 96);
		using var renderer = new TaskbarOverlayRenderer { ReduceMotion = true };
		var scene = Scene(Window(1, flashing: true)) with
		{
			AppIcons = new Dictionary<string, SKImage> { [AppKey] = icon }
		};
		Assert.False(renderer.AdvanceAttentionAnimation(0.1f, active: true));
		Render(bitmap, renderer, scene);

		SKColor tint = bitmap.GetPixel(48, 71);
		Assert.True(tint.Red > renderer.Theme.Pill.Red + 35);
		Assert.Equal(new SKColor(255, 159, 10), bitmap.GetPixel(54, 91));
		DumpTaskbarBitmap(bitmap, "taskbar-flashing-reduced-motion.png");
	}

	[Fact]
	public void NonFlashingApp_KeepsItsSlotClear()
	{
		using var icon = Image(SKColors.Blue);
		using var bitmap = new SKBitmap(128, 96);
		using var renderer = new TaskbarOverlayRenderer();
		var scene = Scene(Window(1)) with
		{
			AppIcons = new Dictionary<string, SKImage> { [AppKey] = icon }
		};
		Render(bitmap, renderer, scene);

		Assert.Equal(renderer.Theme.Pill, bitmap.GetPixel(48, 71));
		Assert.Equal(renderer.Theme.Pill, bitmap.GetPixel(54, 91));
	}

	[Fact]
	public void VanishedWindowBadge_LeavesNoBadgeWhenAppBadgeIsEmptyAndKeepsFlashingMarker()
	{
		using var badge = Image(SKColors.Blue, 16);
		using var bitmap = new SKBitmap(128, 96);
		using var renderer = new TaskbarOverlayRenderer();
		var calls = new List<string>();
		var scene = Scene(Window(1, flashing: true)) with
		{
			BadgeOf = _ => { calls.Add("window"); return calls.Count == 1 ? badge : null; },
			AppBadgeOf = _ => { calls.Add("app"); return AppBadge.Empty; },
		};
		Render(bitmap, renderer, scene);
		Assert.Equal(["window", "window", "app"], calls);
		Assert.NotEqual(BadgeSurface, bitmap.GetPixel(68, 63));
		Assert.Equal(new SKColor(255, 159, 10), bitmap.GetPixel(64, 91));
	}

	[Fact]
	public void ClosedPinnedApp_StillShowsAppBadgeButSkipsWindowLookup()
	{
		using var bitmap = new SKBitmap(128, 96);
		using var renderer = new TaskbarOverlayRenderer();
		var scene = Scene() with
		{
			BadgeOf = _ => throw new InvalidOperationException(),
			AppBadgeOf = _ => new AppBadge(0, BadgeGlyph.NewMessage),
		};
		Render(bitmap, renderer, scene);
		Assert.Equal(BadgeSurface, bitmap.GetPixel(68, 63));
		Assert.Equal(renderer.Theme.Pill, bitmap.GetPixel(64, 91));
		Render(bitmap, renderer, scene with { AppBadgeOf = null });
		Assert.NotEqual(BadgeSurface, bitmap.GetPixel(68, 63));
	}

	[Fact]
	public void NumericAppBadge_UsesANeutralTopRightCircleWithoutRed()
	{
		using var icon = Image(SKColors.Blue);
		using var bitmap = new SKBitmap(128, 96);
		using var renderer = new TaskbarOverlayRenderer();
		var scene = Scene() with
		{
			AppIcons = new Dictionary<string, SKImage> { [AppKey] = icon },
			BadgeOf = _ => null,
			AppBadgeOf = _ => new AppBadge(3, BadgeGlyph.None),
		};
		Render(bitmap, renderer, scene);

		Assert.Equal(BadgeSurface, bitmap.GetPixel(66, 64));
		int red = 0, white = 0;
		for (int y = 56; y < 72; y++)
		for (int x = 63; x < 79; x++)
		{
			SKColor pixel = bitmap.GetPixel(x, y);
			if (pixel.Red > 200 && pixel.Green < 80 && pixel.Blue < 90) red++;
			if (pixel.Red > 220 && pixel.Green > 220 && pixel.Blue > 220) white++;
		}
		Assert.Equal(0, red);
		Assert.True(white > 4, $"Expected a light numeric glyph on the badge, got {white} pixels.");
	}

	[Theory]
	[InlineData(IslandSide.Left)]
	[InlineData(IslandSide.Right)]
	[InlineData(IslandSide.Top)]
	[InlineData(IslandSide.Bottom)]
	public void VerticalSlots_FixOnlyClockTimerAndLanguageWidths(IslandSide edge)
	{
		using var renderer = new TaskbarOverlayRenderer { Edge = edge };
		var scene = Scene() with
		{
			Extras = new TaskbarExtras(true, false, null, "10:30:00"),
			Input = new LanguageTag.LanguageTagValue("English", "United States")
		};
		var layout = renderer.BuildArrangement(scene);
		float Width(TaskbarSlotKind kind, int index = -1) => layout.Slots.Single(
			entry => entry.Slot.Kind == kind && entry.Slot.Index == index).Slot.Width;
		Assert.Equal(58, Width(TaskbarSlotKind.Extra, 0));
		if (edge is IslandSide.Left or IslandSide.Right)
		{
			Assert.Equal(46, Width(TaskbarSlotKind.Extra, 1));
			Assert.Equal(78, Width(TaskbarSlotKind.Input));
			Assert.Equal(44, Width(TaskbarSlotKind.Clock));
		}
		else
		{
			Assert.True(Width(TaskbarSlotKind.Extra, 1) > 46);
			Assert.True(Width(TaskbarSlotKind.Input) > 36);
		}
	}

	[Theory]
	[InlineData(IslandSide.Bottom)]
	[InlineData(IslandSide.Left)]
	public void ClockSecondsUseEnoughSpaceForEveryDigit(IslandSide edge)
	{
		using var renderer = new TaskbarOverlayRenderer { Edge = edge };
		var minutes = Assert.Single(renderer.BuildArrangement(Scene()).Slots,
			entry => entry.Slot.Kind == TaskbarSlotKind.Clock).Slot.Width;
		var seconds = Assert.Single(renderer.BuildArrangement(Scene() with { ShowClockSeconds = true }).Slots,
			entry => entry.Slot.Kind == TaskbarSlotKind.Clock).Slot.Width;
		Assert.True(seconds > minutes, $"The clock with seconds ({seconds}) must be wider than without ({minutes}).");
		var scene = Scene() with { ShowClockSeconds = true };
		var widths = Enumerable.Range(0, 60).Select(second => renderer.BuildArrangement(scene with
		{
			Now = new DateTime(2026, 12, 15, 12, 30, second)
		}).Width);
		Assert.Single(widths.Distinct());
	}

	[Fact]
	public void TurningOffTheMediaControlLeavesOtherTaskbarExtrasAlone()
	{
		using var renderer = new TaskbarOverlayRenderer();
		var extras = new TaskbarExtras(false, true, null, "10:30");
		var slots = renderer.BuildArrangement(Scene() with { Extras = extras }).Slots;
		Assert.DoesNotContain(slots, entry => entry.Slot.Kind == TaskbarSlotKind.Extra && entry.Slot.Index == 0);
		Assert.Contains(slots, entry => entry.Slot.Kind == TaskbarSlotKind.Extra && entry.Slot.Index == 1);
	}

	[Theory]
	[InlineData(IslandSide.Bottom, "black")]
	[InlineData(IslandSide.Top, "purewhite")]
	[InlineData(IslandSide.Left, "black")]
	[InlineData(IslandSide.Right, "purewhite")]
	public void ChineseInputGlyph_IsCompactVisibleAndCentredOnEveryEdge(IslandSide edge, string surface)
	{
		var scene = Scene() with { Input = new LanguageTag.LanguageTagValue("中", "") };
		using var renderer = new TaskbarOverlayRenderer { Edge = edge, Theme = ThemePalette.Resolve(surface, "white") };
		var input = Assert.Single(renderer.BuildArrangement(scene).Slots, slot => slot.Slot.Kind == TaskbarSlotKind.Input);
		Assert.Equal(78f, input.Slot.Width);

		using var glyph = new SKBitmap(128, 96);
		using var empty = new SKBitmap(128, 96);
		var slot = new TaskbarSlot(TaskbarSlotKind.Input, 78);
		Render(glyph, renderer, scene, slot);
		using var emptyRenderer = new TaskbarOverlayRenderer { Edge = edge, Theme = renderer.Theme };
		Render(empty, emptyRenderer, scene with { Input = new LanguageTag.LanguageTagValue("", "") }, slot);

		int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1, changed = 0;
		for (int y = 0; y < glyph.Height; y++)
		{
			for (int x = 0; x < glyph.Width; x++)
			{
				if (glyph.GetPixel(x, y) == empty.GetPixel(x, y)) continue;
				changed++;
				minX = Math.Min(minX, x);
				minY = Math.Min(minY, y);
				maxX = Math.Max(maxX, x);
				maxY = Math.Max(maxY, y);
			}
		}
		Assert.True(changed > 20, $"Expected a visible glyph, changed {changed} pixels.");
		Assert.InRange(maxX - minX + 1, 8, 32);
		Assert.InRange(maxY - minY + 1, 8, 32);
		Assert.InRange((minX + maxX) / 2.0, 62.5, 65.5);
		Assert.InRange((minY + maxY) / 2.0, 71.5, 74.5);

		var font = Assert.IsType<SKFont>(typeof(TaskbarOverlayRenderer)
			.GetField("_imeFont", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(renderer));
		Assert.True(font.ContainsGlyph('中'));
		Assert.Contains(font.Typeface.FamilyName, Glimbar.Rendering.FontCatalog.SimplifiedChineseFamilies);
	}

	[Fact]
	public void CachedOutline_TracksMovingLiftAndReturnsToTheFlatBarDuringDrag()
	{
		using var bitmap = new SKBitmap(480, 104);
		using var canvas = new SKCanvas(bitmap);
		using var renderer = new TaskbarOverlayRenderer();
		var layout = TaskbarLayoutBuilder.ArrangeSlots([AppSlot]);
		var scene = Scene();
		var swell = new DockSwell([1f], [layout.Slots[0].X], [AppSlot.Width], 0, 0.5f);
		var pointer = TaskbarPointer.None;
		pointer.Swell = swell;
		float origin = TaskbarOverlayRenderer.GetSlotOriginX(480, layout, 1);
		void Draw() => renderer.DrawTaskbar(canvas, 1, 480, 104, scene, layout, 440, pointer);

		swell.Middle = 100 - origin;
		Draw();
		Assert.Equal(renderer.Theme.Pill, bitmap.GetPixel(100, 52));
		Assert.Equal(0, bitmap.GetPixel(380, 52).Alpha);
		swell.Middle = 380 - origin;
		Draw();
		Assert.Equal(0, bitmap.GetPixel(100, 52).Alpha);
		Assert.Equal(renderer.Theme.Pill, bitmap.GetPixel(380, 52));
		pointer.Dragged = 0;
		Draw();
		Assert.Equal(0, bitmap.GetPixel(380, 52).Alpha);
	}

	[Fact]
	public void LightTrayTint_OnlyAffectsWhiteIconsOnLightSurfaces()
	{
		using var white = Image(SKColors.White, 16);
		using var blue = Image(SKColors.Blue, 16);
		using var bitmap = new SKBitmap(128, 96);
		using var renderer = new TaskbarOverlayRenderer();
		var tray = new TrayIconState("tray", "Tray", white, true);
		var scene = Scene() with { Tray = [tray] };
		var slot = new TaskbarSlot(TaskbarSlotKind.Tray, 28, 0);
		renderer.Theme = ThemePalette.Resolve("purewhite", "white");
		Render(bitmap, renderer, scene, slot);
		Assert.Equal(new SKColor(28, 28, 30), bitmap.GetPixel(64, 73));
		tray.Icon = blue;
		Render(bitmap, renderer, scene, slot);
		Assert.Equal(SKColors.Blue, bitmap.GetPixel(64, 73));
		tray.Icon = white;
		renderer.Theme = ThemePalette.Resolve("black", "white");
		Render(bitmap, renderer, scene, slot);
		Assert.Equal(SKColors.White, bitmap.GetPixel(64, 73));
		renderer.Theme = ThemePalette.Resolve("purewhite", "white");
		Render(bitmap, renderer, scene, slot);
		Assert.Equal(new SKColor(28, 28, 30), bitmap.GetPixel(64, 73));
	}

	[Theory]
	[InlineData(IslandSide.Bottom, 44, 73)]
	[InlineData(IslandSide.Left, 53, 84)]
	[InlineData(IslandSide.Right, 53, 62)]
	public void MediaArtwork_CropsToTheCentralSquareOnEachOrientation(IslandSide edge, int x, int y)
	{
		using var source = new SKBitmap(84, 28);
		source.Erase(SKColors.Blue);
		source.Erase(SKColors.Lime, new SKRectI(28, 0, 56, 28));
		using var image = SKImage.FromBitmap(source);
		using var bitmap = new SKBitmap(128, 96);
		using var renderer = new TaskbarOverlayRenderer { Edge = edge };
		var scene = Scene() with { Extras = new TaskbarExtras(true, false, image, null) };
		Render(bitmap, renderer, scene, new TaskbarSlot(TaskbarSlotKind.Extra, 58, 0));
		Assert.Equal(SKColors.Lime, bitmap.GetPixel(x, y));
	}

	[Fact]
	public void Garland_SeparatesMovementFromVelocityAndSnapsForReducedMotion()
	{
		using var renderer = new TaskbarOverlayRenderer { Theme = ThemePalette.Resolve("christmas", "white") };
		Assert.False(renderer.UpdateGarlandAnimation(0.01f, 0, false));
		Assert.False(renderer.UpdateGarlandAnimation(0.01f, 0.05f, false));
		Assert.True(renderer.UpdateGarlandAnimation(0.0001f, 1, false));
		Assert.False(renderer.UpdateGarlandAnimation(0.01f, 1, true));
		Assert.True(renderer.UpdateGarlandAnimation(0.01f, null, true));
		Assert.False(renderer.UpdateGarlandAnimation(0.01f, null, true));
	}

	[Fact]
	public void Garland_AppliesVelocityOnlyAboveTheMinimumTimeStepAndClearsRotationOnReducedMotion()
	{
		using var bitmap = new SKBitmap(128, 96);
		using var renderer = new TaskbarOverlayRenderer { Theme = ThemePalette.Resolve("christmas", "white") };
		Render(bitmap, renderer, Scene());
		var rotations = Assert.IsType<float[]>(typeof(TaskbarOverlayRenderer)
			.GetField("spectrumRotations", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(renderer));
		Assert.NotEmpty(rotations);
		renderer.UpdateGarlandAnimation(0.01f, 20, false);
		renderer.UpdateGarlandAnimation(0.0001f, 25, false);
		Assert.All(rotations, angle => Assert.Equal(0f, angle));
		renderer.UpdateGarlandAnimation(0.00011f, 30, false);
		Assert.True(rotations[0] < 0f);
		renderer.UpdateGarlandAnimation(0.01f, 30, true);
		Assert.All(rotations, angle => Assert.Equal(0f, angle));
	}

	[Fact]
	public void GarlandSnapshots_ReuseUntilWidthChangesAndReleaseOnThemeChangeOrDisposal()
	{
		using var bitmap = new SKBitmap(128, 96);
		using var renderer = new TaskbarOverlayRenderer { Theme = ThemePalette.Resolve("christmas", "white") };
		var scene = Scene();
		Render(bitmap, renderer, scene);
		SKImage Snapshot(string name) => Assert.IsType<SKImage>(typeof(TaskbarOverlayRenderer)
			.GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(renderer));
		var strip = Snapshot("waveformSnapshot");
		var bars = Snapshot("spectrumSnapshot");
		Render(bitmap, renderer, scene);
		Assert.Same(strip, Snapshot("waveformSnapshot"));
		Assert.Same(bars, Snapshot("spectrumSnapshot"));
		Render(bitmap, renderer, scene, width: 110);
		Assert.Equal(IntPtr.Zero, strip.Handle);
		Assert.Equal(IntPtr.Zero, bars.Handle);
		strip = Snapshot("waveformSnapshot");
		bars = Snapshot("spectrumSnapshot");
		renderer.Theme = ThemePalette.Resolve("black", "white");
		Assert.False(renderer.UpdateGarlandAnimation(0.01f, null, false));
		Assert.Equal(IntPtr.Zero, strip.Handle);
		Assert.Equal(IntPtr.Zero, bars.Handle);
		renderer.Theme = ThemePalette.Resolve("christmas", "white");
		Render(bitmap, renderer, scene);
		strip = Snapshot("waveformSnapshot");
		bars = Snapshot("spectrumSnapshot");
		renderer.Dispose();
		Assert.Equal(IntPtr.Zero, strip.Handle);
		Assert.Equal(IntPtr.Zero, bars.Handle);
	}
}
