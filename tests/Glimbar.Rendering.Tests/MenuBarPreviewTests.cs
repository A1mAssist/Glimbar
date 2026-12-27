using System.Windows;
using System.Windows.Automation;
using Glimbar.App;
using Glimbar.Core.Motion;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;
using Xunit;

namespace Glimbar.Tests;

public sealed class MenuBarPreviewTests
{
	[Fact]
	public void MenuTogglePreservesStandardControlsAndIsSearchableBeforeOpeningThePage()
	{
		Exception? failure = null;
		Thread thread = new(() =>
		{
			try
			{
				var settings = new AppSettings
				{
					CustomTaskbar = true, ReduceMotion = true, TaskbarTrayDock = true,
					TaskbarMediaControls = true, TaskbarFocusTimer = true
				};
				using var services = new WindowServiceComposition();
				var service = services.Settings;
				var context = new SettingsContext(false, () => false, _ => default, 1, () => false, () => false, () => false);
				var index = service.BuildSettingsIndex(settings, context);
				var result = service.FindSettings(index, "顶栏", default).Rows.First();
				Assert.Equal("Taskbar", result.Page);
				Assert.Equal(GlimbarLocalization.Translate("macOS-style menu bar"), result.Title);
				service.PendingSettingsTarget = (result.Page, result.Title);
				var root = service.BuildGeneralSettingsPage(settings, context, edit => settings = edit(settings));
				var switches = Switches(root).ToArray();
				ToggleSwitch Switch(string name) => Assert.Single(switches,
					item => AutomationProperties.GetName(item) == GlimbarLocalization.Translate(name));
				var menu = Switch("macOS-style menu bar");
				var tray = Switch("Magnify the tray, input and clock");
				var media = Switch("Media controls");
				var timer = Switch("Focus timer");
				menu.IsChecked = true;
				Assert.True(settings.MacMenuBar);
				Assert.False(tray.IsEnabled);
				Assert.True(media.IsEnabled && timer.IsEnabled);
				Switch("Dock effect").IsChecked = false;
				Switch("Dock effect").IsChecked = true;
				Assert.False(tray.IsEnabled);
				menu.IsChecked = false;
				Assert.True(tray.IsEnabled && media.IsEnabled && timer.IsEnabled);
				Assert.True(settings.TaskbarTrayDock && settings.TaskbarMediaControls && settings.TaskbarFocusTimer);
			}
			catch (Exception error) { failure = error; }
		});
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		Assert.True(thread.Join(10000));
		Assert.Null(failure);

		static IEnumerable<ToggleSwitch> Switches(DependencyObject root)
		{
			foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
			{
				if (child is ToggleSwitch item) yield return item;
				foreach (var nested in Switches(child)) yield return nested;
			}
		}
	}

	[Theory]
	[InlineData(IslandShape.Island)]
	[InlineData(IslandShape.Notch)]
	public void FullWidthBarAndCompactMediaUseTheSamePreviewScale(IslandShape shape)
	{
		const int height = 32;
		using var album = new SKBitmap(32, 32);
		album.Erase(SKColors.Red);
		using var cover = SKImage.FromBitmap(album);
		var data = new TaskbarPreviewData([], new Dictionary<string, SKImage>(), [], cover, []);
		var settings = new AppSettings { MacMenuBar = true, Shape = shape, ReduceMotion = true };
		var scene = TaskbarSurfaceHost.CreateScene(data, settings, new DateTime(2026, 12, 26, 10, 12, 0));
		using var preview = new TaskbarMenuPreview(data);
		preview.Configure(settings, ThemePalette.Resolve("black", "white"), 512f, 1f);
		using var bitmap = new SKBitmap(1024, 96);
		using var canvas = new SKCanvas(bitmap);
		canvas.Clear(SKColors.Transparent);
		preview.Draw(canvas, 2f, scene, null, 1);
		Assert.Equal(height / 2f, preview.HeightDip);
		Assert.NotEqual(0, bitmap.GetPixel(0, height / 2).Alpha);
		Assert.NotEqual(0, bitmap.GetPixel(bitmap.Width - 1, height / 2).Alpha);
		Assert.Equal(0, bitmap.GetPixel(0, height).Alpha);
		Assert.Contains(Enumerable.Range(360, 152).Select(x => bitmap.GetPixel(x, height / 2)),
			color => color.Red > 180 && color.Green < 50 && color.Blue < 50);
	}

	[Theory]
	[InlineData(false, 5f, 22f)]
	[InlineData(true, 0f, 27f)]
	public void MenuFitsTheRestingIslandWithoutShrinkingTheOpenCard(bool notch, float top, float height)
	{
		var panel = new CardPanelController(IslandMetrics.Default);
		panel.SetNotchShape(notch);
		panel.SetCompactMetrics(MenuBarLayout.MetricsForIsland(notch, panel.TopGap, 1f));
		panel.SnapToTargets();
		Assert.Equal(height, panel.Height);
		panel.SetMediaSessionAvailable(true);
		panel.SnapToTargets();
		Assert.Equal(IslandMetrics.Default.IdleWidth, panel.Width);
		Assert.Equal((top, height), (panel.TopOffset, panel.Height));
		Assert.Equal(height / 2f, panel.ArtworkAnchor.Y + panel.ArtworkSize / 2f);
		Assert.Equal(notch ? 20f : 16f, panel.ArtworkSize);
		Assert.Equal(32f, MenuBarLayout.HeightForIsland(panel, 1f));
		Assert.Equal(40f, MenuBarLayout.HeightForIsland(panel, 1.25f));
		panel.SetTitleInPill(true);
		panel.SetCompactMediaTitleWidth(246f);
		panel.SnapToTargets();
		Assert.Equal(246f, panel.Width);
		panel.SetOpenRequested(true);
		panel.SnapToTargets();
		Assert.Equal((400f, 166f), (panel.Width, panel.Height));
		Assert.Equal(notch ? 0f : 6f, panel.TopOffset);
		Assert.Equal(32f, MenuBarLayout.HeightForIsland(panel, 1f));
		panel.SetCompactMetrics(null);
		panel.SetTitleInPill(false);
		panel.SetOpenRequested(false);
		panel.SnapToTargets();
		Assert.Equal(IslandMetrics.Default.CompactWidth, panel.Width);
		Assert.Equal((36f, 24f), (panel.Height, panel.ArtworkSize));
		Assert.Equal(notch ? 0f : 6f, panel.TopOffset);
	}

	[Theory]
	[InlineData(6f, .8f, 9f, 22f, 32f)]
	[InlineData(6f, .64f, 14f, 22f, 32f)]
	[InlineData(10f, 1f, 10f, 22f, 37f)]
	[InlineData(32f, 1f, 32f, 36f, 32f)]
	public void LowerScaleCentersTheIslandAndCustomGapsCanDetachIt(
		float gap, float scale, float top, float height, float strip)
	{
		var panel = new CardPanelController(IslandMetrics.Default);
		panel.SetTopGap(gap);
		panel.SetCompactMetrics(MenuBarLayout.MetricsForIsland(false, gap, scale));
		panel.SetMediaSessionAvailable(true);
		panel.SnapToTargets();
		Assert.Equal(top, panel.TopOffset, 3);
		Assert.Equal(height, panel.Height);
		Assert.Equal(strip, MenuBarLayout.HeightForIsland(panel, scale));
	}

	[Fact]
	public void PreviewUsesPlainHeightOffTheTopEdgeAndFollowsPointerWithTheMenuSpring()
	{
		var data = new TaskbarPreviewData([], new Dictionary<string, SKImage>(), [], null, []);
		var settings = new AppSettings
		{
			MacMenuBar = true, ReduceMotion = false, Size = AppSettings.MaxSize,
			OpenSize = AppSettings.MaxOpenSize, Position = IslandPosition.Right
		};
		var theme = ThemePalette.Resolve("black", "white");
		var scene = TaskbarSurfaceHost.CreateScene(data, settings, DateTime.Now);
		using var preview = new TaskbarMenuPreview(data);
		preview.Configure(settings, theme, 8f, 1.25f);
		Assert.InRange(preview.HeightDip, 0f, 1f);
		preview.Configure(settings with { Position = IslandPosition.LeftEdge }, theme, 512f, 1f);
		Assert.Equal(16f, preview.HeightDip);
		using var bitmap = new SKBitmap(512, 24);
		using var canvas = new SKCanvas(bitmap);
		preview.Draw(canvas, 1f, scene, null, 1, new SKPoint(12, 9));
		Assert.True(preview.Animating);
		for (int i = 1; i <= 90 && preview.Animating; i++)
			preview.Draw(canvas, 1f, scene, null, 1 + i / 60d);
		Assert.False(preview.Animating);
	}

	[Fact]
	public void SideDockNoLongerNeedsToShortenTheTopTrayOrAppList()
	{
		var data = new TaskbarPreviewData(
			[.. Enumerable.Range(1, 4).Select(i => new TaskbarApp($"app-{i}", $"App {i}", null, [], true))],
			new Dictionary<string, SKImage>(),
			[.. Enumerable.Range(1, 4).Select(i => new TaskbarPreviewTrayIcon($"tray-{i}", $"Tray {i}", null))], null, []);
		var settings = new AppSettings { TaskbarPosition = "right", TaskbarAllTrayIcons = false };
		var standard = TaskbarSurfaceHost.CreateScene(data, settings, DateTime.Now);
		Assert.Equal(data.Apps.Take(2), standard.Apps);
		Assert.Equal([true, true, false], standard.Tray.Select(icon => icon.Shown));
		var menu = TaskbarSurfaceHost.CreateScene(data, settings with { MacMenuBar = true }, DateTime.Now);
		Assert.Equal(data.Apps, menu.Apps);
		Assert.Equal([true, true, true, false], menu.Tray.Select(icon => icon.Shown));
	}
}
