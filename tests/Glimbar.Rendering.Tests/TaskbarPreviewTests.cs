using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Scene;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;
using Xunit;

namespace Glimbar.Tests;

public sealed class TaskbarPreviewTests
{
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

	[Fact]
	public void MenuBarPaintsOneContinuousSurfaceBehindTheIsland() => RunSta(() =>
	{
		var bar = new MacMenuBarWindow((_, _) => { });
		var content = (FrameworkElement)bar.Content;
		bar.Content = null;
		const int width = 1280;
		var size = new Size(width, bar.Height);
		content.Measure(size);
		content.Arrange(new Rect(size));
		var image = new RenderTargetBitmap(width, (int)bar.Height, 96, 96, PixelFormats.Pbgra32);
		image.Render(content);
		var row = new uint[width];
		image.CopyPixels(new Int32Rect(0, image.PixelHeight / 2, width, 1), row, width * 4, 0);
		Assert.NotEqual(0u, row[0] >> 24);
		Assert.All(row.Take(width * 3 / 4), pixel => Assert.Equal(row[0], pixel));
		Assert.Equal(row[0], row[^1]);
		bar.Close();
	});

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
		Navigation("Taskbar").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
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
