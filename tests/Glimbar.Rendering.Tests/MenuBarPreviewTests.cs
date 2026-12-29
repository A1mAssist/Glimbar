using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
				Assert.Equal("Taskbar", service.FindSettings(index, "Show seconds", default).Rows.First().Page);
				var result = service.FindSettings(index, "顶栏", default).Rows.First();
				Assert.Equal("MenuBar", result.Page);
				Assert.Equal(GlimbarLocalization.Translate("Enable menu bar"), result.Title);
				service.PendingSettingsTarget = (result.Page, result.Title);
				var root = service.BuildGeneralSettingsPage(settings, context, edit => settings = edit(settings));
				T Named<T>(string name) where T : DependencyObject => Assert.Single(Walk(root).OfType<T>(),
					item => AutomationProperties.GetName(item) == GlimbarLocalization.Translate(name));
				ToggleSwitch Switch(string name) => Named<ToggleSwitch>(name);
				void Click(string name) => Named<Button>(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
				ToggleButton Mode(string key) => Assert.Single(Walk(root).OfType<ToggleButton>(), item => item.Tag as string == key);
				static bool Shown(FrameworkElement control)
				{
					for (FrameworkElement? item = control; item != null; item = item.Parent as FrameworkElement)
						if (item.Visibility != Visibility.Visible) return false;
					return true;
				}
				var menu = Switch("Enable menu bar");
				menu.IsChecked = true;
				Assert.True(settings.MacMenuBar);
				var transparent = Switch("Transparent menu bar");
				Assert.True(Shown(transparent));
				Assert.False(transparent.IsOn);
				transparent.IsChecked = true;
				Assert.True(settings.MenuBarTransparent);
				Assert.Equal("auto", settings.MenuBarGlassTone);
				Assert.False(Shown(Mode("smart")));
				var enabledIndex = service.BuildSettingsIndex(settings, context);
				Assert.Equal("MenuBar", service.FindSettings(enabledIndex, "透明菜单栏", default).Rows.First().Page);
				Assert.Equal("MenuBarClock", Assert.Single(enabledIndex, entry =>
					entry.Title == GlimbarLocalization.Translate("Show seconds")).Page);
				Click("Status icons");
				Switch("Keyboard language").IsChecked = false;
				Switch("Show battery").IsChecked = false;
				Switch("Include icons hidden by Windows").IsChecked = true;
				var count = Named<ComboBox>("Tray icon limit");
				Assert.Equal("-1", ((ComboBoxItem)count.SelectedItem).Tag);
				count.SelectedItem = Assert.Single(count.Items.OfType<ComboBoxItem>(), item => item.Tag as string == "2");
				Assert.Equal(2, settings.MenuBarTrayLimit);
				Assert.True(Switch("Monochrome tray icons").IsOn);
				Switch("Monochrome tray icons").IsChecked = false;
				Assert.False(settings.MenuBarMonochromeTray);
				Switch("Show system tray").IsChecked = false;
				Assert.False(Shown(Switch("Monochrome tray icons")));
				Assert.False(Shown(count) || Shown(Switch("Include icons hidden by Windows")));
				Switch("Show notification bell").IsChecked = false;
				Switch("Media controls").IsChecked = false;
				Switch("Focus timer").IsChecked = false;
				Click("Back");
				Click("Date & time");
				Switch("Show seconds").IsChecked = true;
				Switch("Show clock").IsChecked = false;
				Assert.False(Shown(Switch("Show seconds")));
				Assert.False(settings.MenuBarShowTray || settings.MenuBarShowClock || settings.MenuBarShowNotifications);
				Click("Taskbar & Dock");
				Assert.False(Shown(Switch("Show seconds")));
				Assert.False(Shown(Mode("windows")));
				var tray = Switch("Magnify the tray, input and clock");
				Assert.False(tray.IsEnabled);
				Switch("Dock effect").IsChecked = false;
				Switch("Dock effect").IsChecked = true;
				Assert.False(tray.IsEnabled);
				Click("Menu Bar");
				menu.IsChecked = false;
				Assert.False(Shown(transparent));
				Click("Taskbar & Dock");
				Assert.True(tray.IsEnabled && Shown(Switch("Show seconds")));
				Assert.True(Shown(Mode("glimbar")) && Mode("glimbar").IsChecked == true);
				Mode("windows").IsChecked = true;
				Assert.Equal("windows", settings.TaskbarPanelStyle);
				Assert.False(settings.UsesTaskbarNotificationFeed);
				Mode("glimbar").IsChecked = true;
				Assert.True((settings with { TaskbarPosition = "left", NotificationsPanel = true }).UsesTaskbarNotificationFeed);
				Assert.False((settings with { NotificationsPanel = false }).UsesTaskbarNotificationFeed);
				Assert.True(Switch("Show seconds").IsOn);
				Assert.False(Switch("Keyboard language").IsOn);
				Assert.True(Switch("Show every tray icon").IsOn);
				Assert.False(Switch("Media controls").IsOn || Switch("Focus timer").IsOn);
				Switch("Show seconds").IsChecked = false;
				Switch("Keyboard language").IsChecked = true;
				Switch("Show every tray icon").IsChecked = false;
				Switch("Media controls").IsChecked = true;
				Switch("Focus timer").IsChecked = true;
				Switch("Glimbar taskbar").IsChecked = false;
				Click("Menu Bar");
				Assert.True(menu.IsEnabled);
				Assert.True(Shown(Mode("smart")) && Mode("smart").IsChecked == true);
				Mode("compact").IsChecked = true;
				Assert.False(settings.MacMenuBar);
				Assert.Equal("compact", settings.MenuBarCoexistence);
				menu.IsChecked = true;
				Assert.True(settings.MacMenuBar && !settings.CustomTaskbar && !settings.HideTaskbar);
				Assert.True(settings.CompactMenuBar);
				Assert.False(Shown(Named<Button>("Status icons")) || Shown(Named<Button>("Date & time")));
				Mode("custom").IsChecked = true;
				Assert.Equal("custom", settings.MenuBarCoexistence);
				Assert.True(Shown(Named<Button>("Status icons")) && Shown(Named<Button>("Date & time")));
				Click("Date & time");
				Assert.False(Switch("Show clock").IsOn);
				Switch("Show clock").IsChecked = true;
				Assert.False(Switch("Show seconds").IsOn);
				Click("Back");
				Click("Status icons");
				Switch("Show system tray").IsChecked = true;
				Assert.True(Shown(Switch("Include icons hidden by Windows")));
				Assert.False(Switch("Include icons hidden by Windows").IsOn);
				Assert.Equal(2, settings.MenuBarTrayLimit);
				Assert.True(Switch("Keyboard language").IsOn);
				Assert.True(Switch("Media controls").IsOn && Switch("Focus timer").IsOn);
				Click("Back");
				Mode("compact").IsChecked = true;
				Assert.True(settings.TaskbarTrayDock && settings.TaskbarMediaControls && settings.TaskbarFocusTimer);
				Click("Taskbar & Dock");
				Switch("Hide Windows' taskbar").IsChecked = true;
				Click("Menu Bar");
				Assert.False(Shown(Mode("compact")));
				Assert.True(Shown(Named<Button>("Status icons")));
				Click("Taskbar & Dock");
				Switch("Hide Windows' taskbar").IsChecked = false;
				Switch("Glimbar taskbar").IsChecked = true;
				Click("Menu Bar");
				Assert.False(Shown(Mode("compact")));
				Assert.True(Shown(Named<Button>("Date & time")));
				Click("Taskbar & Dock");
				Switch("Glimbar taskbar").IsChecked = false;
				Click("Menu Bar");
				Assert.True(menu.IsEnabled && menu.IsOn);
				Assert.True(settings.CompactMenuBar && Shown(Mode("compact")));
				Assert.False(settings.MenuBarShowBattery || settings.MenuBarShowNotifications);
			}
			catch (Exception error) { failure = error; }
		});
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		Assert.True(thread.Join(10000));
		Assert.Null(failure);

		static IEnumerable<DependencyObject> Walk(DependencyObject root)
		{
			foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
			{
				yield return child;
				foreach (var nested in Walk(child)) yield return nested;
			}
		}
	}

	[Theory]
	[InlineData(IslandShape.Island, 46)]
	[InlineData(IslandShape.Notch, 33)]
	public void FullWidthBarAndCompactMediaUseTheSamePreviewScale(IslandShape shape, int height)
	{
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
		Assert.Equal(SKColors.Black, bitmap.GetPixel(512, height / 2));
		Assert.Equal(shape == IslandShape.Notch, bitmap.GetPixel(512, 0) == SKColors.Black);
		Assert.Contains(Enumerable.Range(360, 152).Select(x => bitmap.GetPixel(x, height / 2)),
			color => color.Red > 180 && color.Green < 50 && color.Blue < 50);
	}

	[Theory]
	[InlineData(false, 6.5f, 33f, 46f)]
	[InlineData(true, 0f, 32f, 33f)]
	public void MenuFitsTheRestingIslandWithoutShrinkingTheOpenCard(bool notch, float top, float height, float strip)
	{
		var panel = new CardPanelController(IslandMetrics.Default);
		panel.SetNotchShape(notch);
		panel.SetCompactMetrics(MenuBarLayout.MetricsForIsland(notch, panel.TopGap, 1f));
		panel.SnapToTargets();
		Assert.Equal(notch ? (185f, 32f, 0f) : (58f, 31f, 7.5f), (panel.Width, panel.Height, panel.TopOffset));
		Assert.Equal(notch ? 10f : 15.5f, panel.CornerRadius);
		Assert.Equal(strip, MenuBarLayout.HeightForIsland(panel, 1f));
		panel.SetMediaSessionAvailable(true);
		panel.SnapToTargets();
		Assert.Equal(notch ? 185f : 109f, panel.Width);
		Assert.Equal((top, height), (panel.TopOffset, panel.Height));
		Assert.Equal(height / 2f, panel.ArtworkAnchor.Y + panel.ArtworkSize / 2f);
		Assert.Equal(24f, panel.ArtworkSize);
		Assert.Equal(strip, MenuBarLayout.HeightForIsland(panel, 1f));
		Assert.Equal(strip * 1.25f, MenuBarLayout.HeightForIsland(panel, 1.25f));
		panel.SetTitleInPill(true);
		panel.SetCompactMediaTitleWidth(246f);
		panel.SnapToTargets();
		Assert.Equal(246f, panel.Width);
		panel.SetOpenRequested(true);
		panel.SnapToTargets();
		Assert.Equal((400f, 166f), (panel.Width, panel.Height));
		Assert.Equal(notch ? 0f : 6f, panel.TopOffset);
		Assert.Equal(strip, MenuBarLayout.HeightForIsland(panel, 1f));
		panel.SetCompactMetrics(null);
		panel.SetTitleInPill(false);
		panel.SetOpenRequested(false);
		panel.SnapToTargets();
		Assert.Equal(IslandMetrics.Default.CompactWidth, panel.Width);
		Assert.Equal((36f, 24f), (panel.Height, panel.ArtworkSize));
		Assert.Equal(notch ? 0f : 6f, panel.TopOffset);
	}

	[Theory]
	[InlineData(false, 58f, 160f, 150f)]
	[InlineData(true, 185f, 185f, 185f)]
	public void CameraRespectsContentAndSwitchesLayoutsWithoutRemeasuring(bool notch, float idle, float titled, float timer)
	{
		var panel = new CardPanelController(IslandMetrics.Default);
		panel.SetNotchShape(notch);
		panel.SetTitleInPill(true);
		panel.SetCompactMediaTitleWidth(160f);
		panel.SetIdleFace("event");
		panel.SetCompactMetrics(MenuBarLayout.MetricsForIsland(notch, panel.TopGap, 1f));
		panel.SnapToTargets();
		Assert.Equal(236f, panel.Width);
		panel.SetIdleFace("empty");
		panel.SnapToTargets();
		Assert.Equal(idle, panel.Width);
		panel.SetFocusTimerActive(true);
		panel.SnapToTargets();
		Assert.Equal(timer, panel.Width);
		panel.SetFocusTimerActive(false);
		panel.SetMediaSessionAvailable(true);
		panel.SnapToTargets();
		Assert.Equal(titled, panel.Width);
		panel.SetCompactMetrics(null);
		panel.SnapToTargets();
		Assert.Equal(IslandMetrics.Default.CompactWidth, panel.Width);
	}

	[Theory]
	[InlineData(6f, .8f, 6.5f, 33f, 36.8f)]
	[InlineData(6f, .64f, 8.5f, 33f, 32f)]
	[InlineData(10f, 1f, 10f, 33f, 49.5f)]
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
		Assert.Equal(strip, MenuBarLayout.HeightForIsland(panel, scale), 3);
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
		Assert.Equal(4, menu.Tray.Count);
		Assert.All(menu.Tray, icon => Assert.False(icon.Shown));
		var pinned = TaskbarSurfaceHost.CreateScene(data, settings with
		{
			MacMenuBar = true, TaskbarTrayVisibility = new Dictionary<string, bool> { ["tray-3"] = true }
		}, DateTime.Now);
		Assert.Equal([false, false, true, false], pinned.Tray.Select(icon => icon.Shown));
	}
}
