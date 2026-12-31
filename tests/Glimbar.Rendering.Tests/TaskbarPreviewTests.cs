using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Glimbar.App;
using Glimbar.App.Features.Tray;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;
using Xunit;

namespace Glimbar.Tests;

public sealed class TaskbarPreviewTests
{
	[Fact]
	public void IndependentBarMaterialPreservesPanelThemeAndRecoversWithoutResettingTheIsland()
	{
		var appearance = ThemePalette.Resolve("purewhite", "blue");
		var settings = new AppSettings { Surface = appearance.Name, CustomTaskbar = true, Accent = "blue" };
		Assert.Same(appearance, settings.ResolveTaskbarTheme(appearance));
		Assert.Equal("inherit", AppSettings.ParseStoredJson("""{"TaskbarSurface":"unknown"}""")!.TaskbarSurface);
		using var bar = new TaskbarOverlayController();
		settings.TaskbarSurface = "glass";
		bar.ApplyTheme(settings, appearance, false);
		Assert.Same(appearance, bar.PanelTheme);
		Assert.True(bar.TaskbarRenderer.Theme.Glass);
		Assert.Equal("glass", settings.SafetySurface);
		Assert.Equal("purewhite", (settings with { CustomTaskbar = false }).SafetySurface);
		bar.ApplyTheme(settings, appearance, true);
		Assert.False(bar.TaskbarRenderer.Theme.Glass);
		var recovered = SurfaceSafetyGuard.Recover(settings, "black");
		Assert.Equal("purewhite", recovered.Surface);
		Assert.Equal("inherit", recovered.TaskbarSurface);
		var contrast = settings with { TaskbarSurface = "transparent", HigherContrast = true };
		Assert.Equal("pureblack", contrast.ResolveTaskbarTheme(appearance).Name);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void TransparentDockHasNoFillOrRimAndContrastsWithWallpaper(bool light)
	{
		var settings = new AppSettings { TaskbarSurface = "transparent", MacMenuBar = true, LaunchpadOnDock = true };
		var scene = TaskbarSurfaceHost.CreateScene(new TaskbarPreviewData([], new Dictionary<string, SKImage>(), [], null, []), settings, DateTime.Now);
		using var renderer = new TaskbarOverlayRenderer { MacMenuBarMode = true,
			Theme = settings.ResolveTaskbarTheme(ThemePalette.Resolve("black", "blue")) };
		if (AccessibilitySettings.IsHighContrastEnabled()) { Assert.Equal("pureblack", renderer.Theme.Name); return; }
		using var bitmap = new SKBitmap(200, 80);
		using var canvas = new SKCanvas(bitmap);
		using var background = new SKBitmap(200, 80);
		background.Erase(light ? SKColors.White : SKColors.Black);
		using var wallpaper = SKImage.FromBitmap(background);
		renderer.Backdrop = new GlassBackdrop(wallpaper, default, light ? 1 : 0);
		var layout = renderer.BuildArrangement(scene);
		renderer.DrawTaskbar(canvas, 1, 200, 80, scene, layout, layout.Width, TaskbarPointer.None);
		var dots = bitmap.Pixels.Where(p => p.Alpha > 0).ToArray();
		Assert.InRange(dots.Length, 80, 250);
		Assert.Contains(dots, pixel => pixel.Alpha > 200);
		Assert.All(dots.Where(p => p.Alpha > 200), pixel => Assert.Equal(light, pixel.Red < 128));
	}

	[Theory]
	[InlineData("bottom", IslandSide.Bottom)]
	[InlineData("left", IslandSide.Left)]
	[InlineData("right", IslandSide.Right)]
	[InlineData("unknown", IslandSide.Bottom)]
	public void PositionMapsToTaskbarEdge(string position, IslandSide expected)
	{
		Assert.Equal(expected, TaskbarSurfaceHost.ResolveSide(position));
	}

	[Fact]
	public void VerticalPreviewHeightAndVirtualLengthKeepTheWholeBarVisible()
	{
		Assert.Equal(176f, TaskbarSurfaceHost.ResolvePreviewHeight("bottom"));
		Assert.Equal(352f, TaskbarSurfaceHost.ResolvePreviewHeight("left"));
		Assert.Equal(352f, TaskbarSurfaceHost.ResolvePreviewHeight("right"));
		Assert.Equal(646f, TaskbarSurfaceHost.ResolveVerticalVirtualLength(620f));
		Assert.True(TaskbarSurfaceHost.ResolveIslandStyle("island"));
		Assert.False(TaskbarSurfaceHost.ResolveIslandStyle("notch"));
	}

	[Fact]
	public void SceneReflectsPreviewToggles()
	{
		var data = new TaskbarPreviewData(
			[new TaskbarApp("mail", "Mail", null, [], true)],
			new Dictionary<string, SKImage>(),
			[new("t1", "One", null), new("t2", "Two", null), new("t3", "Three", null), new("t4", "Four", null)],
			null, []);
		var now = new DateTime(2026, 12, 24, 10, 30, 0);
		var settings = new AppSettings
		{
			TaskbarAllTrayIcons = false,
			TaskbarMediaControls = true,
			TaskbarFocusTimer = true,
			TaskbarClockSeconds = true,
			TaskbarInputLanguage = false,
			LaunchpadEnabled = true,
			LaunchpadOnTaskbar = true
		};
		TaskbarScene scene = TaskbarSurfaceHost.CreateScene(data, settings, now);
		Assert.Equal(now, scene.Now);
		Assert.True(scene.ShowClockSeconds);
		Assert.True(scene.ShowLaunchpad);
		Assert.True(scene.Extras.HasMusic);
		Assert.Equal("25:00", scene.Extras.Timer);
		Assert.Null(scene.Input);
		Assert.Equal([true, true, true, false], scene.Tray.Select(tray => tray.Shown).ToArray());

		scene = TaskbarSurfaceHost.CreateScene(data, settings with
		{
			TaskbarAllTrayIcons = true,
			TaskbarMediaControls = false,
			TaskbarFocusTimer = false,
			TaskbarClockSeconds = false,
			TaskbarInputLanguage = true,
			LaunchpadEnabled = false
		}, now);
		Assert.All(scene.Tray, tray => Assert.True(tray.Shown));
		Assert.False(scene.Extras.HasMusic);
		Assert.Null(scene.Extras.Timer);
		Assert.False(scene.ShowClockSeconds);
		Assert.False(scene.ShowLaunchpad);
		Assert.NotNull(scene.Input);
	}

	[Theory]
	[InlineData("black", 1280, 512, 768)]
	[InlineData("pureblack", 1280, 512, 768)]
	[InlineData("purewhite", 1024, 280, 780)]
	[InlineData("purewhite", 820, 530, 728)]
	[InlineData("black", 900, 610, 874)]
	[InlineData("black", 900, 64, 500)]
	public void MenuBarPaintsOneContinuousSurfaceBehindTheIsland(string theme, int width, int left, int right)
	{
		using var renderer = new TaskbarOverlayRenderer { Edge = IslandSide.Top, Theme = ThemePalette.Resolve(theme, "lilac") };
		var data = new TaskbarPreviewData([], new Dictionary<string, SKImage>(),
			[.. Enumerable.Range(0, 12).Select(i => new TaskbarPreviewTrayIcon($"icon{i}", $"Tray {i}", null))], null, []);
		var scene = TaskbarSurfaceHost.CreateScene(data, new AppSettings { TaskbarAllTrayIcons = true, MacMenuBar = true }, DateTime.Now);
		var island = new SKRect(left, 0, right, 320);
		var layout = renderer.BuildMenuBar(scene, width, MenuBarLayout.Height, island);
		using var bitmap = new SKBitmap(width, (int)layout.Strip.Height);
		using var canvas = new SKCanvas(bitmap);
		canvas.Clear(SKColors.Transparent);
		renderer.DrawMenuBar(canvas, 1, scene, layout);
		Assert.Same(renderer.Theme, renderer.MenuCardTheme(32, new AppSettings()));
		int centerY = bitmap.Height / 2;
		var edge = bitmap.GetPixel(0, centerY);
		if (theme is "black" or "pureblack") Assert.InRange(edge.Alpha, 160, 190);
		else Assert.Equal(renderer.Theme.Pill, edge);
		Assert.Equal(edge, bitmap.GetPixel(width - 1, centerY));
		Assert.Equal(edge, bitmap.GetPixel((left + right) / 2, centerY));
		foreach (int x in new[] { 0, width - 1 })
		{
			Assert.Equal(edge, bitmap.GetPixel(x, 0));
			Assert.Equal(edge, bitmap.GetPixel(x, bitmap.Height - 1));
		}
		Assert.Contains(layout.Items, item => item.Slot.Kind == TaskbarSlotKind.Clock);
		Assert.Contains(layout.Items, item => item.Slot.Kind == TaskbarSlotKind.TrayMore);
		var slots = layout.Items.OrderBy(item => item.Bounds.Left).ToArray();
		for (int i = 0; i < slots.Length; i++)
		{
			Assert.False(island.IntersectsWith(slots[i].Bounds));
			Assert.True(layout.Strip.Contains(slots[i].Bounds));
			if (i > 0) Assert.True(slots[i - 1].Bounds.Right <= slots[i].Bounds.Left);
		}
		var tray = slots.Where(item => item.Slot.Kind == TaskbarSlotKind.Tray).ToArray();
		Assert.Equal(scene.Tray.Take(tray.Length).Select(icon => icon.Id), tray.Select(item => item.Slot.Key));
		var target = slots[^1].Bounds;
		Assert.True(renderer.StepMenuBar(.016f, target, false, true, scene.Quick));
		Assert.True(renderer.MenuAnimating);
		renderer.ReduceMotion = true;
		renderer.StepMenuBar(.016f, null, false, false, scene.Quick);
		Assert.False(renderer.MenuAnimating);
	}

	[Theory]
	[InlineData("black")]
	[InlineData("pureblack")]
	public void MenuInkAndDropdownShareLocalWallpaperToneAndRestoreItAfterMaximizing(string surface)
	{
		var settings = new AppSettings { MacMenuBar = true, Accent = "custom", AccentCustom = "#1376CF" };
		using var wallpaper = new SKBitmap(1440, 64);
		wallpaper.Erase(SKColors.Black);
		wallpaper.Erase(SKColors.White, new SKRectI(0, 0, 720, 32));
		using var image = SKImage.FromBitmap(wallpaper);
		using var renderer = new TaskbarOverlayRenderer
		{
			Edge = IslandSide.Top, NativeGlassBackdrop = true, Backdrop = new(image, new(-160, 0), .5f, .5f),
			Theme = ThemePalette.Resolve(surface, settings.Accent, settings.AccentCustom)
		};
		var scene = TaskbarSurfaceHost.CreateScene(new TaskbarPreviewData([], new Dictionary<string, SKImage>(), [], null, []),
			settings, DateTime.Now);
		var layout = renderer.BuildMenuBar(scene, 1280, 32, default);
		using var bitmap = new SKBitmap(2560, 64);
		using var canvas = new SKCanvas(bitmap);
		foreach (bool maximized in new[] { false, false, true, false })
		{
			renderer.MenuMaximized = maximized;
			canvas.Clear(SKColors.Transparent);
			renderer.DrawMenuBar(canvas, 2, scene, layout);
			Assert.InRange(bitmap.GetPixel(1280, 30).Alpha, maximized ? 150 : 20, maximized ? 190 : 40);
			if (!maximized)
			{
				Assert.True(bitmap.GetPixel(0, 32).Red > bitmap.GetPixel(2559, 32).Red);
				Assert.True(bitmap.GetPixel(1280, 0).Alpha > bitmap.GetPixel(1280, 63).Alpha);
			}
			var start = bitmap.GetPixel(44, 24);
			Assert.True(start.Alpha > 220);
			Assert.Equal(maximized, start.Red > 200);
			var left = renderer.MenuCardTheme(44, settings);
			Assert.Equal(!maximized, left.LightSurface);
			Assert.Equal(renderer.Theme.Accent, left.Accent);
			Assert.Same(renderer.Theme, renderer.MenuCardTheme(2490, settings));
			Assert.Contains(Enumerable.Range(2440, 120), x => bitmap.GetPixel(x, 32) is { Red: > 220, Alpha: > 220 });
		}
		Assert.False(renderer.MenuCardTheme(44, settings with { MenuBarGlassTone = "dark" }).LightSurface);
		var light = renderer.MenuCardTheme(2490, settings with { MenuBarGlassTone = "light" });
		Assert.True(light.LightSurface);
		Assert.Equal(renderer.Theme.Accent, light.Accent);
		Assert.False(renderer.Theme.LightSurface);

		// Without DWM the preview must soften the actual wallpaper edge at (720 / .5) - 160.
		renderer.NativeGlassBackdrop = false;
		canvas.Clear(SKColors.Transparent);
		renderer.DrawMenuBar(canvas, 2, scene, layout);
		Assert.Equal(255, bitmap.GetPixel(1280, 30).Alpha);
		Assert.InRange(bitmap.GetPixel(1280, 30).Red, 80, 175);
		Assert.True(bitmap.GetPixel(1260, 30).Red > 200);
		Assert.True(bitmap.GetPixel(1300, 30).Red < 55);
		renderer.MenuHighContrast = true;
		canvas.Clear(SKColors.Transparent);
		renderer.DrawMenuBar(canvas, 2, scene, layout);
		Assert.Equal(renderer.Theme.Pill.WithAlpha(255), bitmap.GetPixel(1280, 30));
		Assert.Same(renderer.Theme, renderer.MenuCardTheme(44, settings));
	}

	[Theory]
	[InlineData("black")]
	[InlineData("glass")]
	public void TransparentMenuBarLeavesWallpaperUnpaintedAndKeepsLocalInkAndDropdownTheme(string surface)
	{
		var settings = new AppSettings { MacMenuBar = true, MenuBarTransparent = true };
		using var wallpaper = new SKBitmap(1280, 64);
		wallpaper.Erase(SKColors.Black);
		wallpaper.Erase(SKColors.White, new SKRectI(0, 0, 640, 64));
		using var image = SKImage.FromBitmap(wallpaper);
		using var renderer = new TaskbarOverlayRenderer
		{
			Edge = IslandSide.Top, Theme = ThemePalette.Resolve(surface, "lilac"),
			MenuSettings = settings, MenuMaximized = true, Backdrop = new(image, default, .5f, 1f)
		};
		var scene = TaskbarSurfaceHost.CreateScene(new TaskbarPreviewData([], new Dictionary<string, SKImage>(), [], null, []),
			settings, DateTime.Now);
		var layout = renderer.BuildMenuBar(scene, 1280, 32, new(560, 0, 720, 40));
		using var bitmap = new SKBitmap(1280, 32);
		using var canvas = new SKCanvas(bitmap);
		canvas.Clear(SKColors.Transparent);
		renderer.DrawMenuBar(canvas, 1, scene, layout);
		Assert.Equal(0, bitmap.GetPixel(0, 16).Alpha);
		Assert.Equal(0, bitmap.GetPixel(640, 16).Alpha);
		Assert.Equal(0, bitmap.GetPixel(1279, 16).Alpha);
		Assert.Contains(Enumerable.Range(16, 24), x => bitmap.GetPixel(x, 12) is { Red: < 50, Alpha: > 220 });
		Assert.Contains(Enumerable.Range(1100, 160), x => bitmap.GetPixel(x, 16) is { Red: > 220, Alpha: > 220 });
		if (surface == "black") Assert.True(renderer.MenuCardTheme(22, settings).LightSurface);
		else Assert.Same(renderer.Theme, renderer.MenuCardTheme(22, settings));
		Assert.Same(renderer.Theme, renderer.MenuCardTheme(1220, settings));
		Assert.True(renderer.MenuCardTheme(1220, settings with { MenuBarGlassTone = "light" }).LightSurface);

		renderer.Theme = ThemePalette.Resolve("black", "lilac");
		renderer.MenuHighContrast = true;
		canvas.Clear(SKColors.Transparent);
		renderer.DrawMenuBar(canvas, 1, scene, layout);
		Assert.Equal(255, bitmap.GetPixel(0, 16).Alpha);
		renderer.MenuSettings = settings with { MenuBarTransparent = false };
		renderer.MenuHighContrast = false;
		canvas.Clear(SKColors.Transparent);
		renderer.DrawMenuBar(canvas, 1, scene, layout);
		Assert.InRange(bitmap.GetPixel(0, 16).Alpha, 150, 190);
	}

	[Fact]
	public void MenuGlassFollowsTheAttachedStripOnDirectAndCachedFrames()
	{
		using var renderer = new TaskbarOverlayRenderer
		{
			Edge = IslandSide.Top, Theme = ThemePalette.Resolve("glass", "lilac"), NativeGlassBackdrop = true
		};
		var scene = TaskbarSurfaceHost.CreateScene(new TaskbarPreviewData([], new Dictionary<string, SKImage>(), [], null, []),
			new AppSettings { MacMenuBar = true }, DateTime.Now);
		var layout = renderer.BuildMenuBar(scene, 1280, MenuBarLayout.Height, default);
		using var bitmap = new SKBitmap(1600, 40);
		using var canvas = new SKCanvas(bitmap);
		for (int frame = 0; frame < 2; frame++)
		{
			canvas.Clear(SKColors.Transparent);
			renderer.DrawMenuBar(canvas, 1.25f, scene, layout);
			Assert.InRange(bitmap.GetPixel(800, 20).Alpha, 1, renderer.Theme.Pill.Alpha - 1);
			foreach (int y in new[] { 0, 39 })
			{
				var alpha = bitmap.GetPixel(800, y).Alpha;
				Assert.NotEqual(0, alpha);
				Assert.Equal(alpha, bitmap.GetPixel(0, y).Alpha);
				Assert.Equal(alpha, bitmap.GetPixel(1599, y).Alpha);
			}
		}
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void MenuBarUsesTheTaskbarStartButtonAndOnlyTheActiveAppName(bool launchpad)
	{
		using var renderer = new TaskbarOverlayRenderer { Edge = IslandSide.Top };
		using var tile = new SKBitmap(32, 32);
		tile.Erase(SKColors.Red);
		using var icon = SKImage.FromBitmap(tile);
		var data = new TaskbarPreviewData([], new Dictionary<string, SKImage> { ["app"] = icon }, [], null, []);
		var settings = new AppSettings { MacMenuBar = true, CustomTaskbar = true, LaunchpadEnabled = true,
			LaunchpadOnTaskbar = launchpad, LaunchpadOnDock = !launchpad };
		var scene = TaskbarSurfaceHost.CreateScene(data, settings, DateTime.Now);
		Assert.Equal(!launchpad, scene.ShowLaunchpad);
		var island = new SKRect(165.5f, 0, 680, 128);
		MenuBarLayout Layout() => renderer.BuildMenuBar(scene, 1440, MenuBarLayout.Height, island);
		var start = Assert.Single(Layout().Items, i => i.Bounds.Left < island.Left);
		Assert.Equal(MenuAction.Slot, start.Action);
		Assert.Equal(GlimbarLocalization.Translate("Start"), start.Label);
		Assert.Equal(TaskbarSlotKind.Start, start.Slot.Kind);
		Assert.Equal(32f, start.Bounds.Width);
		var menu = TrayCoordinator.DesktopMenuItems(settings.LaunchpadOnTaskbar);
		var actions = menu.TakeWhile(i => !i.IsSeparator).ToArray();
		string[] names = launchpad ? ["Start", "Launchpad", "Task view", "Show desktop"] : ["Start", "Task view", "Show desktop"];
		Assert.Equal(names.Select(name => GlimbarLocalization.Translate(name)), actions.Select(i => i.Text));
		Assert.Distinct(menu.Where(i => !i.IsSeparator).Select(i => i.Id));
		var app = new TaskbarApp("app", "A very long foreground application name", null,
			[new TaskWindow(1, "app", "Document", true, false, false)], false);
		scene.Apps = [app];
		renderer.MenuSettings = new AppSettings { MenuBarShowAppName = false };
		Assert.Equal(start, Assert.Single(Layout().Items, i => i.Bounds.Left < island.Left));
		renderer.MenuSettings = new AppSettings();
		var layout = Layout();
		Assert.Equal(start, Assert.Single(layout.Items, i => i.Bounds.Left < island.Left && i.Slot.Kind != TaskbarSlotKind.App));
		var title = Assert.Single(layout.Items, i => i.Slot.Kind == TaskbarSlotKind.App);
		Assert.Equal(start.Bounds.Right, title.Bounds.Left);
		Assert.Equal(app.Name, title.Label);
		Assert.NotEqual(app.Name, title.Text);
		Assert.True(title.Bounds.Right <= island.Left - 12);
		using var bitmap = new SKBitmap(1440, (int)MenuBarLayout.Height);
		using var canvas = new SKCanvas(bitmap);
		renderer.DrawMenuBar(canvas, 1, scene, layout);
		Assert.DoesNotContain(SKColors.Red, bitmap.Pixels);
		app.Name = "";
		Assert.Equal(start, Assert.Single(Layout().Items, i => i.Bounds.Left < island.Left));
	}

	[Theory]
	[InlineData("pureblack")]
	[InlineData("purewhite")]
	public void MenuTrayRemovesTheBackingAndUsesLocalInkWithoutRecoloringTheTaskbar(string theme)
	{
		using var tile = new SKBitmap(16, 16);
		tile.Erase(SKColors.Green);
		tile.Erase(SKColors.White, new SKRectI(4, 4, 12, 12));
		using var icon = SKImage.FromBitmap(tile);
		var settings = new AppSettings { MacMenuBar = true, TaskbarAllTrayIcons = true };
		var scene = TaskbarSurfaceHost.CreateScene(new TaskbarPreviewData([], new Dictionary<string, SKImage>(),
			[new("chat", "Chat", icon)], null, []), settings, DateTime.Now);
		using var menu = new TaskbarOverlayRenderer
		{
			Edge = IslandSide.Top, MenuSettings = settings, Theme = ThemePalette.Resolve(theme, "lilac")
		};
		using var bitmap = new SKBitmap(1280, (int)TaskbarOverlayRenderer.BarHeightDip);
		using var canvas = new SKCanvas(bitmap);
		var layout = menu.BuildMenuBar(scene, bitmap.Width, bitmap.Height, default);
		var slot = Assert.Single(layout.Items, i => i.Slot.Kind == TaskbarSlotKind.Tray).Bounds;
		int x = (int)slot.MidX, y = bitmap.Height / 2;
		canvas.Clear(SKColors.Transparent);
		menu.DrawMenuBar(canvas, 1, scene, layout);
		Assert.Equal(menu.Theme.LightSurface ? new SKColor(28, 28, 30) : SKColors.White, bitmap.GetPixel(x, y));
		Assert.Equal(bitmap.GetPixel(x - 10, y), bitmap.GetPixel(x - 7, y));

		menu.MenuSettings = settings with { MenuBarMonochromeTray = false };
		canvas.Clear(SKColors.Transparent);
		menu.DrawMenuBar(canvas, 1, scene, layout);
		Assert.Equal(SKColors.Green, bitmap.GetPixel(x - 7, y));
		using var bar = new TaskbarOverlayRenderer { Theme = menu.Theme, SharedIconSizes = menu.IconSizes, MenuSettings = settings };
		var slots = bar.BuildArrangement(scene);
		var tray = Assert.Single(slots.Slots, item => item.Slot.Kind == TaskbarSlotKind.Tray);
		bar.DrawTaskbar(canvas, 1, bitmap.Width, bitmap.Height, scene, slots, slots.Width, TaskbarPointer.None);
		x = (int)(TaskbarOverlayRenderer.GetSlotOriginX(bitmap.Width, slots, 1) + tray.X + tray.Slot.Width / 2);
		Assert.Equal(SKColors.Green, bitmap.GetPixel(x - 7, y));
	}

	[Fact]
	public void MenuTrayPreservesEnclosedHighlightsOnDarkGlassWithoutInvertingSimpleSymbols()
	{
		using var tile = new SKBitmap(16, 16);
		tile.Erase(SKColors.White);
		tile.Erase(SKColors.Black, new SKRectI(3, 3, 13, 13));
		tile.Erase(SKColors.White, new SKRectI(6, 7, 10, 11));
		using var symbol = SKImage.FromBitmap(tile);
		tile.Erase(SKColors.Red, new SKRectI(3, 5, 13, 7));
		// The bottom of a downsampled outline may be just one grey pixel thick.
		tile.Erase(new SKColor(160, 160, 160), new SKRectI(7, 11, 8, 13));
		using var picture = SKImage.FromBitmap(tile);
		using var sizes = new TaskbarIconSizes();
		var light = sizes.Fit(picture, 16, trayMask: true);
		var dark = sizes.Fit(picture, 16, trayMask: true, darkSurface: true);
		Assert.Same(light, sizes.Fit(picture, 16, trayMask: true));
		Assert.Same(dark, sizes.Fit(picture, 16, trayMask: true, darkSurface: true));
		using var normal = light.PeekPixels();
		using var outlined = dark.PeekPixels();
		using var simple = sizes.Fit(symbol, 16, trayMask: true, darkSurface: true).PeekPixels();
		Assert.Equal(0, normal.GetPixelColor(8, 8).Alpha);
		Assert.Equal(0, simple.GetPixelColor(8, 8).Alpha);
		Assert.Equal(255, outlined.GetPixelColor(8, 8).Alpha);
		Assert.Equal(0, outlined.GetPixelColor(0, 8).Alpha);
		Assert.True(outlined.GetPixelColor(2, 8).Alpha > 180);
		Assert.True(outlined.GetPixelColor(4, 8).Alpha < 50);
		using var enlarged = sizes.Fit(picture, 32, trayMask: true, darkSurface: true).PeekPixels();
		Assert.Equal(255, enlarged.GetPixelColor(16, 16).Alpha);
	}

	[Fact]
	public void TrayTemplatesPreserveTransparencyAndContrastAndCacheBySourceAndSize()
	{
		using var sizes = new TaskbarIconSizes();
		using var tile = new SKBitmap(16, 16);
		tile.Erase(SKColors.Transparent);
		tile.Erase(SKColors.Blue, new SKRectI(1, 1, 15, 15));
		tile.Erase(SKColors.Yellow, new SKRectI(8, 1, 15, 15));
		using var icon = SKImage.FromBitmap(tile);
		var mask = sizes.Fit(icon, 16, trayMask: true);
		Assert.Same(mask, sizes.Fit(icon, 16, trayMask: true));
		Assert.Same(icon, sizes.Fit(icon, 16));
		Assert.Equal(24, sizes.Fit(icon, 24, trayMask: true).Width);
		using var pixels = mask.PeekPixels();
		Assert.Equal(0, pixels.GetPixelColor(0, 0).Alpha);
		Assert.InRange(pixels.GetPixelColor(3, 4).Alpha, 48, 155);
		Assert.Equal(255, pixels.GetPixelColor(12, 4).Alpha);
		tile.Erase(SKColors.Red.WithAlpha(128));
		using var updated = SKImage.FromBitmap(tile);
		using var newPixels = sizes.Fit(updated, 16, trayMask: true).PeekPixels();
		Assert.Equal(128, newPixels.GetPixelColor(0, 0).Alpha);
	}

	[Theory]
	[InlineData(82, 0, false, 1f)]
	[InlineData(82, 2, false, 1f)]
	[InlineData(7, 1, false, 1.25f)]
	[InlineData(82, 2, false, 1.5f)]
	[InlineData(82, 0, true, 1.5f)]
	// A localized clock can shift the status group by one DIP (half a pixel at 150%).
	[InlineData(82, 0, true, 1.5f, 1441)]
	[InlineData(82, 1, true, 1.5f)]
	[InlineData(100, 120, true, 2f)]
	public void MenuIconsKeepConsistentSpacingAndWeight(int battery, int count, bool quiet, float scale, int width = 1440)
	{
		using var tile = new SKBitmap(16, 16);
		tile.Erase(SKColors.White);
		using var icon = SKImage.FromBitmap(tile);
		var data = new TaskbarPreviewData([], new Dictionary<string, SKImage>(),
			[new("a", "A", icon), new("b", "B", icon), new("c", "C", icon)], icon, []);
		var scene = TaskbarSurfaceHost.CreateScene(data, new AppSettings { MacMenuBar = true, TaskbarMediaControls = true,
			TaskbarTrayVisibility = new Dictionary<string, bool> { ["a"] = true, ["b"] = true } },
			new DateTime(2026, 12, 26, 13, 5, 0));
		scene.Input = new("中", "") { InputMethod = "拼" };
		scene.Quick = scene.Quick with { BatteryPercent = battery };
		scene.Quiet = quiet;
		using var renderer = new TaskbarOverlayRenderer { Edge = IslandSide.Top, ToastCount = count, FreshToast = true, ReduceMotion = true };
		var layout = renderer.BuildMenuBar(scene, width, MenuBarLayout.Height, new SKRect(615, 2, 825, 30));
		using var bitmap = new SKBitmap((int)MathF.Ceiling(width * scale), (int)(MenuBarLayout.Height * scale));
		using var canvas = new SKCanvas(bitmap);
		canvas.Clear(SKColors.Transparent);
		renderer.StepMenuBar(.016f, null, false, false, scene.Quick);
		renderer.DrawMenuBar(canvas, scale, scene, layout);

		var targets = layout.Items.Where(i => i.Bounds.Left > 825).OrderBy(i => i.Bounds.Left).ToArray();
		Assert.Equal(count > 0 || quiet ? 12 : 11, targets.Length);
		Assert.Equal(TaskbarSlotKind.Extra, targets[0].Slot.Kind);
		Assert.Equal(0, targets[0].Slot.Index);
		Assert.Equal(28f, targets[0].Bounds.Width);
		int last = -1;
		for (int i = 0; i < targets.Length; i++)
		{
			var b = targets[i].Bounds;
			Assert.True(b.Width >= 24f);
			if (i > 0) Assert.Equal(targets[i - 1].Bounds.Right, b.Left);
			int left = (int)MathF.Round(b.Left * scale), right = (int)MathF.Round(b.Right * scale);
			var ink = Enumerable.Range(left, right - left).Where(x =>
				Enumerable.Range(2, bitmap.Height - 4).Any(y => bitmap.GetPixel(x, y).Red > 100)).ToArray();
			Assert.NotEmpty(ink);
			if (i > 0)
			{
				bool group = targets[i].Slot.Kind == TaskbarSlotKind.Input || targets[i - 1].Slot.Kind == TaskbarSlotKind.Input;
				Assert.InRange((ink[0] - last - 1) / scale, group ? 14f : 10f, group ? 21f : 17f);
			}
			if (targets[i].Slot.Kind == TaskbarSlotKind.Input)
			{
				float mid = b.MidX * scale;
				Assert.InRange((ink.First(x => x >= mid) - ink.Last(x => x < mid) - 1) / scale, 10f, 17f);
			}
			if (targets[i].Slot.Kind == TaskbarSlotKind.Bell)
			{
				// Measure the left stem away from the dot or quiet-hours Z.
				int y = bitmap.Height / 2;
				int bg = bitmap.GetPixel(left, y).Red;
				float stem = Enumerable.Range(ink[0], (int)(4 * scale))
					.Sum(x => bitmap.GetPixel(x, y).Red - bg) / ((255f - bg) * scale);
				Assert.InRange(stem, 1.2f, 1.6f);
			}
			last = ink[^1];
		}
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void MenuReadoutsDoNotShiftTargetsAndDropdownTracksItsOwnIconAcrossReflow(bool seconds)
	{
		using var renderer = new TaskbarOverlayRenderer { Edge = IslandSide.Top, ToastCount = 11 };
		var scene = TaskbarSurfaceHost.CreateScene(new TaskbarPreviewData([], new Dictionary<string, SKImage>(), [], null, []),
			new AppSettings { MacMenuBar = true, TaskbarClockSeconds = seconds }, new DateTime(2026, 12, 26, 13, 11, 11));
		var first = renderer.BuildMenuBar(scene, 1440, 48, default);
		scene.Now = seconds ? scene.Now.AddSeconds(27) : scene.Now.AddMinutes(27);
		scene.Quick = scene.Quick with { BatteryPercent = 51 };
		var second = renderer.BuildMenuBar(scene, 1440, 48, default);
		Assert.True(second.SameTargets(first));
		var bluetooth = Assert.Single(first.Items, i => i.Action == MenuAction.Bluetooth);
		var sound = Assert.Single(first.Items, i => i.Slot.Kind == TaskbarSlotKind.Quick && i.Slot.Index == (int)QuickPart.Volume);
		scene.Quick = scene.Quick with { BluetoothOn = null, HasBattery = false };
		var next = renderer.BuildMenuBar(scene, 1440, 48, new(520, 0, 920, 170));
		Assert.False(next.SameTargets(second));
		Assert.Null(next.FindOpener(bluetooth));
		var moved = Assert.Single(next.Items, i => i.Slot.Kind == TaskbarSlotKind.Quick && i.Slot.Index == (int)QuickPart.Volume);
		Assert.NotEqual(sound.Bounds, moved.Bounds);
		Assert.Equal(moved.Bounds, next.FindOpener(sound));
	}

	[Fact]
	public void CompactMenuBarOmitsDuplicatesOnlyWhenSharingWithExplorer()
	{
		var settings = new AppSettings { MacMenuBar = true, MenuBarCoexistence = "compact", TaskbarFocusTimer = true };
		var app = new TaskbarApp("app", "Editor", null, [new TaskWindow(1, "app", "Document", true, false, false)], false);
		var data = new TaskbarPreviewData([app], new Dictionary<string, SKImage>(), [new("chat", "Chat", null)], null, []);
		var scene = TaskbarSurfaceHost.CreateScene(data, settings, DateTime.Now);
		using var renderer = new TaskbarOverlayRenderer { Edge = IslandSide.Top, ToastCount = 1 };
		MenuBarLayout Layout(AppSettings preferences)
		{
			renderer.MenuSettings = preferences;
			return renderer.BuildMenuBar(scene, 1440, 46, new SKRect(610, 0, 830, 46), dragging: true);
		}
		Assert.False(settings.UsesTaskbarNotificationFeed);
		var compact = Layout(settings);
		Assert.Equal(3, compact.Items.Count);
		Assert.Contains(compact.Items, i => i.Slot.Kind == TaskbarSlotKind.App && i.Text == "Editor");
		Assert.Contains(compact.Items, i => i.Slot.Kind == TaskbarSlotKind.Start);
		Assert.Contains(compact.Items, i => i.Slot.Kind == TaskbarSlotKind.Quick && i.Slot.Index < 0 && i.Action == MenuAction.Slot);
		var full = Layout(settings with { MenuBarCoexistence = "smart" });
		Assert.True(full.SameTargets(Layout(settings with { CustomTaskbar = true })));
		Assert.True(full.SameTargets(Layout(settings with { HideTaskbar = true })));
		var custom = settings with { MenuBarCoexistence = "custom", MenuBarShowNotifications = false, MenuBarShowTray = false };
		Assert.True(custom.UsesTaskbarNotificationFeed);
		custom = custom with { MenuBarShowClock = false };
		Assert.False(custom.UsesTaskbarNotificationFeed);
		var filtered = Layout(custom);
		Assert.DoesNotContain(filtered.Items, i => i.Slot.Kind is TaskbarSlotKind.Tray or TaskbarSlotKind.TrayMore or TaskbarSlotKind.Clock or TaskbarSlotKind.Bell);
		Assert.Contains(filtered.Items, i => i.Slot.Kind == TaskbarSlotKind.Input);
		Assert.Contains(filtered.Items, i => i.Slot.Kind == TaskbarSlotKind.Extra);
		Assert.Contains(full.Items, i => i.Slot.Kind == TaskbarSlotKind.TrayMore);
		Assert.Contains(full.Items, i => i.Slot.Kind == TaskbarSlotKind.Bell);
	}

	[Fact]
	public void MenuBarItemPreferencesReleaseAnchorsWithoutHidingControlCenterOrClock()
	{
		var settings = new AppSettings { MacMenuBar = true };
		using var renderer = new TaskbarOverlayRenderer { Edge = IslandSide.Top, MenuSettings = settings };
		var scene = TaskbarSurfaceHost.CreateScene(new TaskbarPreviewData([], new Dictionary<string, SKImage>(), [], null, []),
			settings, new DateTime(2026, 12, 26, 13, 11, 11));
		MenuBarLayout Layout() => renderer.BuildMenuBar(scene, 1440, 46, default);
		MenuBarItem Clock(MenuBarLayout bar) => Assert.Single(bar.Items, i => i.Slot.Kind == TaskbarSlotKind.Clock);
		var first = Layout();
		var icons = first.Items.Where(i => i.Slot.Kind == TaskbarSlotKind.Quick &&
			(i.Slot.Index >= 0 || i.Action == MenuAction.Bluetooth)).ToArray();
		Assert.Equal(4, icons.Length);
		Assert.NotNull(Clock(first).Date);
		var minimal = settings with
		{
			MenuBarShowBattery = false, MenuBarShowVolume = false, MenuBarShowBluetooth = false,
			MenuBarShowNetwork = false, MenuBarShowDate = false, MenuBarShowWeekday = false
		};
		renderer.MenuSettings = minimal;
		var next = Layout();
		Assert.All(icons, icon => Assert.Null(next.FindOpener(icon)));
		var center = Assert.Single(next.Items, i => i.Slot.Kind == TaskbarSlotKind.Quick);
		Assert.Equal(MenuAction.Slot, center.Action);
		Assert.True(center.Slot.Index < 0);
		Assert.Contains(next.Items, i => i.Slot.Kind == TaskbarSlotKind.Input);
		Assert.Null(Clock(next).Date);
		Assert.Equal(Clock(first).Text, Clock(next).Text);
		renderer.MenuSettings = minimal with { MenuBarShowWeekday = true };
		Assert.Equal(scene.Now.ToString("ddd"), Clock(Layout()).Date);
		renderer.MenuSettings = minimal with { MenuBarShowDate = true };
		Assert.NotNull(Clock(Layout()).Date);
		Assert.DoesNotContain(scene.Now.ToString("ddd"), Clock(Layout()).Date!);
	}

	[Fact]
	public void MenuBarDistinguishesKeyboardsThatShareTheSameLanguage()
	{
		using var renderer = new TaskbarOverlayRenderer { Edge = IslandSide.Top };
		var scene = TaskbarSurfaceHost.CreateScene(new TaskbarPreviewData([], new Dictionary<string, SKImage>(), [], null, []),
			new AppSettings { MacMenuBar = true }, DateTime.Now);
		scene.Input = new("ENG", "GB");
		var layout = renderer.BuildMenuBar(scene, 1440, 48, default);
		Assert.Equal("ENG GB", Assert.Single(layout.Items, i => i.Slot.Kind == TaskbarSlotKind.Input).Text);
	}

	[Theory]
	[InlineData("pureblack")]
	[InlineData("purewhite")]
	public void MenuBellMarksNewNotificationsInPlaceAndKeepsTheCountInItsLabel(string theme)
	{
		using var renderer = new TaskbarOverlayRenderer
		{
			Edge = IslandSide.Top, ToastCount = 2, Theme = ThemePalette.Resolve(theme, "lilac"), ReduceMotion = true
		};
		var scene = TaskbarSurfaceHost.CreateScene(new TaskbarPreviewData([], new Dictionary<string, SKImage>(), [], null, []),
			new AppSettings { MacMenuBar = true }, DateTime.Now);
		var seen = renderer.BuildMenuBar(scene, 1440, MenuBarLayout.Height, default);
		var bell = Assert.Single(seen.Items, i => i.Slot.Kind == TaskbarSlotKind.Bell);
		Assert.Equal(28f, bell.Bounds.Width);
		Assert.EndsWith("(2)", bell.Label);
		using var bitmap = new SKBitmap(2880, (int)MenuBarLayout.Height * 2);
		using var canvas = new SKCanvas(bitmap);
		int x = (int)(bell.Bounds.MidX * 2), y = bitmap.Height / 2;
		renderer.StepMenuBar(1, bell.Bounds, false, false, scene.Quick);
		canvas.Clear(SKColors.Transparent);
		renderer.DrawMenuBar(canvas, 2, scene, seen);
		var glass = bitmap.GetPixel(x, y);
		Assert.Equal(glass, bitmap.GetPixel(x + 11, y - 11));
		Assert.NotEqual(glass, bitmap.GetPixel(x + 10, y - 5));

		renderer.FreshToast = true;
		renderer.ToastCount = 120;
		var fresh = renderer.BuildMenuBar(scene, 1440, MenuBarLayout.Height, default);
		Assert.Equal(seen.Items.Select(i => i.Bounds), fresh.Items.Select(i => i.Bounds));
		Assert.EndsWith("(120)", Assert.Single(fresh.Items, i => i.Slot.Kind == TaskbarSlotKind.Bell).Label);
		canvas.Clear(SKColors.Transparent);
		renderer.DrawMenuBar(canvas, 2, scene, fresh);
		Assert.Equal(renderer.Theme.LightSurface ? new SKColor(28, 28, 30) : SKColors.White, bitmap.GetPixel(x + 11, y - 11));
		Assert.Equal(glass, bitmap.GetPixel(x + 10, y - 5));
	}

	[Theory]
	[InlineData(false, false, true, 1)]
	[InlineData(true, true, false, 8)]
	[InlineData(true, true, false, 23)]
	[InlineData(true, true, true, 120)]
	[InlineData(false, false, false, 120)]
	public void NotificationCountUsesASolidAppBadgeOnTheUpperRightOfTheBell(bool light, bool fresh, bool quiet, int count)
	{
		using var renderer = new TaskbarOverlayRenderer
		{
			ToastCount = count, FreshToast = fresh,
			Theme = ThemePalette.Resolve(light ? "purewhite" : "pureblack", "lilac")
		};
		var scene = TaskbarSurfaceHost.CreateScene(new TaskbarPreviewData([], new Dictionary<string, SKImage>(), [], null, []),
			new AppSettings(), DateTime.Now);
		using var bitmap = new SKBitmap(1440, (int)TaskbarOverlayRenderer.BarHeightDip);
		using var canvas = new SKCanvas(bitmap);
		var layout = renderer.BuildArrangement(scene);
		var slot = Assert.Single(layout.Slots, item => item.Slot.Kind == TaskbarSlotKind.Bell);
		scene.Quiet = quiet;
		var bell = SKRect.Create(TaskbarOverlayRenderer.GetSlotOriginX(bitmap.Width, layout, 1) + slot.X, 0, slot.Slot.Width, bitmap.Height);
		renderer.DrawTaskbar(canvas, 1, bitmap.Width, bitmap.Height, scene, layout, layout.Width, TaskbarPointer.None);
		var columns = Enumerable.Range((int)bell.Left, (int)bell.Width);
		var pixels = (from x in columns from y in Enumerable.Range(2, bitmap.Height - 4)
			select (x, y, pixel: bitmap.GetPixel(x, y))).ToArray();
		var surface = light ? new SKColor(249, 249, 249) : new SKColor(43, 42, 51);
		var badge = pixels.Where(p => p.pixel == surface).ToArray();
		Assert.NotEmpty(badge);
		Assert.True(badge.Average(p => p.x) > bell.MidX);
		Assert.True(badge.Average(p => p.y) < bell.MidY - 4);
		Assert.True(badge.Max(p => p.x) < bell.Right - 1);
		var ink = pixels.Where(p => light ? p.pixel.Red < 175 : p.pixel.Red > 90).ToArray();
		Assert.Contains(ink, p => p.x > bell.MidX && p.y < bell.MidY - 3);
		Assert.Contains(ink, p => p.x < bell.MidX && p.y > bell.MidY + 7);
	}

	[Fact]
	public void MenuFoldsRoutineStatusButKeepsUrgentReadouts()
	{
		using var renderer = new TaskbarOverlayRenderer { Edge = IslandSide.Top };
		var scene = TaskbarSurfaceHost.CreateScene(new TaskbarPreviewData([], new Dictionary<string, SKImage>(), [], null, []),
			new AppSettings { MacMenuBar = true }, DateTime.Now);
		MenuBarLayout Layout() => renderer.BuildMenuBar(scene, 1440, 46, default);
		float BatteryWidth() => Assert.Single(Layout().Items, i => i.Slot.Kind == TaskbarSlotKind.Quick &&
			i.Slot.Index == (int)QuickPart.Battery).Bounds.Width;
		var normal = BatteryWidth();
		renderer.MenuSettings = new AppSettings { MenuBarBatteryPercent = "always" };
		Assert.True(BatteryWidth() > normal);
		renderer.MenuSettings = new AppSettings();
		Assert.DoesNotContain(Layout().Items, item => item.Slot.Kind == TaskbarSlotKind.Bell);
		scene.Quick = scene.Quick with { BatteryPercent = 20 };
		Assert.True(BatteryWidth() > normal);
		scene.Quick = scene.Quick with { BatteryPercent = 50, Charging = true };
		Assert.True(BatteryWidth() > normal);
		renderer.MenuSettings = new AppSettings { MenuBarBatteryPercent = "never" };
		Assert.Equal(normal, BatteryWidth());
		scene.Quiet = true;
		Assert.Contains(Layout().Items, item => item.Slot.Kind == TaskbarSlotKind.Bell);
	}

	[Fact]
	public void MenuBarDropsTheBellAndItsAnchorWhenNotificationsAreDisabled()
	{
		using var renderer = new TaskbarOverlayRenderer { Edge = IslandSide.Top, ToastCount = 3 };
		var scene = TaskbarSurfaceHost.CreateScene(new TaskbarPreviewData([], new Dictionary<string, SKImage>(), [], null, []),
			new AppSettings { MacMenuBar = true }, DateTime.Now);
		var bell = Assert.Single(renderer.BuildMenuBar(scene, 1440, 48, default).Items, i => i.Slot.Kind == TaskbarSlotKind.Bell);
		renderer.MenuBellOpen = true;
		renderer.ToastCount = 0;
		Assert.Equal(bell.Bounds, renderer.BuildMenuBar(scene, 1440, 48, default).FindOpener(bell));
		renderer.MenuBellOpen = false;
		Assert.Null(renderer.BuildMenuBar(scene, 1440, 48, default).FindOpener(bell));
		renderer.ToastCount = 3;
		renderer.MenuBellOpen = true;
		renderer.MenuNotificationsEnabled = false;
		Assert.Null(renderer.BuildMenuBar(scene, 1440, 48, default).FindOpener(bell));
	}

	[Fact]
	public void BluetoothKeepsItsAnchorWhileSwitchingOffThenFoldsIntoControlCenter()
	{
		using var renderer = new TaskbarOverlayRenderer { Edge = IslandSide.Top };
		var scene = TaskbarSurfaceHost.CreateScene(new TaskbarPreviewData([], new Dictionary<string, SKImage>(), [], null, []),
			new AppSettings { MacMenuBar = true }, DateTime.Now);
		var layout = renderer.BuildMenuBar(scene, 1440, 48, new SKRect(615, 6, 825, 42));
		var bluetooth = Assert.Single(layout.Items, i => i.Action == MenuAction.Bluetooth);
		var center = Assert.Single(layout.Items, i => i.Action == MenuAction.Slot && i.Slot.Kind == TaskbarSlotKind.Quick && i.Slot.Index < 0);
		Assert.True(bluetooth.Bounds.Right < center.Bounds.Left);
		scene.Quick = scene.Quick with { BluetoothOn = false };
		renderer.MenuBluetoothOpen = true;
		Assert.Equal(bluetooth.Bounds, renderer.BuildMenuBar(scene, 1440, 48, default).FindOpener(bluetooth));
		renderer.MenuBluetoothOpen = false;
		Assert.Null(renderer.BuildMenuBar(scene, 1440, 48, default).FindOpener(bluetooth));
		scene.Quick = scene.Quick with { BluetoothOn = null };
		Assert.DoesNotContain(renderer.BuildMenuBar(scene, 1440, 48, default).Items, i => i.Action == MenuAction.Bluetooth);
	}

	[Fact]
	public void MenuBarStartOpensBelowItsButtonWithoutMovingTheStandardLauncher()
	{
		var anchor = new StartAnchor(140, 196, 840, 0, 1440, 0) { Edge = IslandSide.Bottom, ScreenBottom = 900 };
		var regular = StartMenuService.ComputeStartMenuBounds(anchor, 512, 600, 12);
		Assert.Equal((464, 228), (regular.Left, regular.Top));
		var menu = StartMenuService.ComputeStartMenuBounds(anchor with { Edge = IslandSide.Top, MenuBottom = 48 }, 512, 600, 12);
		Assert.Equal((12, 60), (menu.Left, menu.Top));
	}

	[Fact]
	public void TaskbarPageKeepsOnePreviewAcrossPageSwitches() => RunSta(() =>
	{
		var settings = new AppSettings { CustomTaskbar = true, ReduceMotion = true };
		using var services = new WindowServiceComposition();
		var service = services.Settings;
		var context = new SettingsContext(false, () => false, _ => default, 1, () => false, () => false, () => false);
		service.PendingSettingsTarget = ("Taskbar", "");
		var root = service.BuildGeneralSettingsPage(settings, context, edit => settings = edit(settings));
		var preview = Assert.Single(Children<TaskbarSurfaceHost>(root));
		Assert.Equal(Visibility.Visible, preview.Visibility);
		Button Navigation(string page) => Assert.Single(Children<Button>(root),
			button => AutomationProperties.GetName(button) == GlimbarLocalization.Translate(page));
		Navigation("Appearance").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		Assert.Equal(Visibility.Collapsed, preview.Visibility);
		Assert.Equal(Visibility.Visible, Assert.Single(Children<IslandSurfaceHost>(root)).Visibility);
		Navigation("Taskbar & Dock").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		Assert.Same(preview, Assert.Single(Children<TaskbarSurfaceHost>(root)));
		Assert.Equal(Visibility.Visible, preview.Visibility);
		Assert.Equal(Visibility.Collapsed, Assert.Single(Children<IslandSurfaceHost>(root)).Visibility);
	});

	private static void RunSta(Action check)
	{
		Exception? failure = null;
		Thread thread = new(() =>
		{
			try { check(); }
			catch (Exception error) { failure = error; }
		});
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		Assert.True(thread.Join(10000));
		Assert.Null(failure);
	}

	private static IEnumerable<T> Children<T>(DependencyObject root)
	{
		foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
		{
			if (child is T match) yield return match;
			foreach (var descendant in Children<T>(child)) yield return descendant;
		}
	}
}
