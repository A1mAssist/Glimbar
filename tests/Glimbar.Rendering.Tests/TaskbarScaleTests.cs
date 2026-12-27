using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Glimbar.App;
using Glimbar.App.Features.Taskbar;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Scene;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;
using Xunit;

namespace Glimbar.Tests;

public sealed class TaskbarScaleTests
{
	[Fact]
	public void EmptyDisplaySnapshotDoesNotFallBackToAnotherEnumeration() =>
		Assert.Empty(TaskbarOverlayCoordinator.CollectScreenFacts([]));

	[Fact]
	public void StandaloneMenuUsesThePrimaryDisplayScaleWithoutCreatingADock()
	{
		using var menu = new TaskbarOverlayController { MonitorDevice = "Main" };
		var monitor = new MonitorInfo { Bounds = new NativeRect { Right = 3840, Bottom = 2160 } };
		var settings = new AppSettings { MacMenuBar = true }.WithTaskbarLayout("Main", new(120, 85, true));
		menu.ConfigureMenuContext(monitor, 1.5f, settings);
		Assert.Equal(1.8f, menu.RenderScale, 3);
		Assert.True(menu.TaskbarRenderer.MacMenuBarMode);
		Assert.Equal(0, menu.Window.Handle);
		Assert.Equal(TaskbarOverlayHost.OverlayUpdate.None, TaskbarOverlayHost.SelectUpdate(false, menu, settings));
		Assert.Equal(TaskbarOverlayHost.OverlayUpdate.Rescale, TaskbarOverlayHost.SelectUpdate(false, menu, settings.WithTaskbarLayout("Main", null)));
		menu.UpdateMenuContext(true, 123);
		Assert.True(menu.IsFullscreen());
		menu.UpdateMenuContext(false, 0);
		Assert.False(menu.IsFullscreen());
		Assert.Equal(123, menu.LastPolledForegroundWindow);
	}

	[Fact]
	public void ScaleOnlyUsesTheCurrentHostButNeverSuppressesARequiredRebuild()
	{
		using var primary = new TaskbarOverlayController();
		var original = new AppSettings { TaskbarScale = 100, TaskbarIconScale = 100 };
		var scaled = original with { TaskbarScale = 110 };
		Assert.Equal(TaskbarOverlayHost.OverlayUpdate.None, TaskbarOverlayHost.SelectUpdate(false, primary, original));
		Assert.Equal(TaskbarOverlayHost.OverlayUpdate.Rescale, TaskbarOverlayHost.SelectUpdate(false, primary, scaled));
		Assert.Equal(TaskbarOverlayHost.OverlayUpdate.Rescale,
			TaskbarOverlayHost.SelectUpdate(false, primary, original with { TaskbarIconScale = 85 }));
		Assert.Equal(TaskbarOverlayHost.OverlayUpdate.Rebuild, TaskbarOverlayHost.SelectUpdate(true, primary, scaled));
		Assert.Equal(TaskbarOverlayHost.OverlayUpdate.None, TaskbarOverlayHost.SelectUpdate(false, null, scaled));
	}

	[Theory]
	[InlineData(IslandSide.Bottom)]
	[InlineData(IslandSide.Left)]
	[InlineData(IslandSide.Right)]
	public void ResizingButtonsKeepsTheStripAndRealignsTrayClicks(IslandSide side)
	{
		var monitor = new MonitorInfo { Bounds = new NativeRect { Left = -1920, Bottom = 1080 } };
		using var bar = new TaskbarOverlayController();
		bar.ConfigureGeometry(monitor, 1.5f, false, side, 60, 100, 100);
		var scene = new TaskbarScene([new TaskbarApp("mail", "Mail", null, [], true)], new Dictionary<string, SKImage>(),
			[new TrayIconState("tray", "Mail", null, true), new TrayIconState("hidden", "Music", null, false)],
			default, TaskbarExtras.Empty, DateTime.UnixEpoch, _ => false);
		bar.ApplyArrangement(bar.TaskbarRenderer.BuildArrangement(scene));
		var strip = side switch
		{
			IslandSide.Left => new SKRectI(-1920, 60, -1851, 1080),
			IslandSide.Right => new SKRectI(-69, 60, 0, 1080),
			_ => new SKRectI(-1920, 1011, 0, 1080)
		};
		Assert.Equal(strip, bar.StripScreenBounds);
		Assert.Equal(side == IslandSide.Bottom ? 1280f : 680f, bar.TaskbarRenderer.BarLength);
		var original = bar.FindSlotBounds(TaskbarSlotKind.App)!.Value;
		bar.NeedsRedraw = false;
		bar.ApplyScale(100, 125, 60, scene);
		Assert.True(bar.NeedsRedraw);
		Assert.Equal(45, bar.IconSizePixels);
		Assert.Equal(strip, bar.StripScreenBounds);
		var bigger = bar.FindSlotBounds(TaskbarSlotKind.App)!.Value;
		Assert.True(side == IslandSide.Bottom ? bigger.Width > original.Width : bigger.Height > original.Height);
		var targets = bar.GetTrayIconPlacements(scene);
		Assert.Equal(bar.FindSlotBounds(TaskbarSlotKind.Tray), targets.Single(t => t.Id == "tray").Bounds);
		Assert.Equal(bar.FindSlotBounds(TaskbarSlotKind.TrayMore), targets.Single(t => t.Id == "hidden").Bounds);
		bar.ApplyScale(100, 100, 60, scene);
		Assert.Equal(original, bar.FindSlotBounds(TaskbarSlotKind.App));
		bar.ConfigureGeometry(monitor, 1.5f, false, side, 60, 125, 75);
		Assert.Equal(86, bar.GetStripThicknessPixels());
		Assert.Equal(45, bar.IconSizePixels);
		Assert.Equal(side == IslandSide.Bottom ? 1024f : 544f, bar.TaskbarRenderer.BarLength);
	}

	[Fact]
	public void ScaleDefaultsClampsSnapsAndRoundTrips()
	{
		Assert.Equal(100, AppSettings.ParseStoredJson("{}")!.TaskbarScale);
		Assert.Equal(100, AppSettings.ParseStoredJson("{}")!.TaskbarIconScale);
		Assert.Equal(85, AppSettings.ParseStoredJson("""{ "TaskbarScale": 10 }""")!.TaskbarScale);
		Assert.Equal(125, AppSettings.ParseStoredJson("""{ "TaskbarScale": 200 }""")!.TaskbarScale);
		Assert.Equal(105, AppSettings.ParseStoredJson("""{ "TaskbarScale": 103 }""")!.TaskbarScale);
		Assert.Equal(75, AppSettings.ParseStoredJson("""{ "TaskbarIconScale": 10 }""")!.TaskbarIconScale);
		Assert.Equal(125, AppSettings.ParseStoredJson("""{ "TaskbarIconScale": 200 }""")!.TaskbarIconScale);
		Assert.Equal(95, AppSettings.ParseStoredJson("""{ "TaskbarIconScale": 94 }""")!.TaskbarIconScale);
		var loaded = AppSettings.ParseStoredJson(JsonSerializer.Serialize(new AppSettings { TaskbarScale = 115, TaskbarIconScale = 80 },
			AppJsonSerializerContext.Default.AppSettings));
		Assert.Equal(115, loaded!.TaskbarScale);
		Assert.Equal(80, loaded.TaskbarIconScale);
	}

	[Fact]
	public void DisplayOverridesRoundTripAndScenesOnlyOverrideTheEffectiveHideMode()
	{
		var settings = AppSettings.ParseStoredJson("""
			{ "TaskbarScale": 90, "TaskbarIconScale": 105, "TaskbarAutoHide": false,
			  "TaskbarMonitorLayouts": { " Left ": { "Scale": 126, "IconScale": 74 }, "": {}, "Old": null } }
			""")!;
		Assert.True(settings.TaskbarAppProgress);
		Assert.Single(settings.TaskbarMonitorLayouts);
		Assert.Equal((125, 75, false), settings.TaskbarLayoutFor("LEFT"));
		Assert.Equal((90, 105, false), settings.TaskbarLayoutFor("Right"));
		var edited = settings.WithTaskbarLayout("Right", new(108, 92, false)) with { TaskbarAppProgress = false, TaskbarAutoHide = true };
		Assert.Equal((125, 75, true), edited.TaskbarLayoutFor("left"));
		Assert.Equal((110, 90, false), edited.TaskbarLayoutFor("RIGHT"));
		Assert.True((edited with { ActiveScene = "game" }).TaskbarAutoHideFor("RIGHT"));
		var presentation = edited with { ActiveScene = "presentation" };
		Assert.True(presentation.TaskbarAutoHideFor("Right"));
		var loaded = AppSettings.ParseStoredJson(JsonSerializer.Serialize(presentation, AppJsonSerializerContext.Default.AppSettings))!;
		Assert.False(loaded.TaskbarAppProgress);
		Assert.False(loaded.TaskbarAutoHideFor("right"));
		Assert.Equal((90, 105, true), loaded.WithTaskbarLayout("RIGHT", null).TaskbarLayoutFor("right"));
		Assert.Equal((110, 90, false), loaded.TaskbarLayoutFor("RIGHT"));
	}

	[Fact]
	public void SecondaryScaleOnlyReflowsThatDisplayAndSuppliesTheLargestSharedIcon()
	{
		using var main = new TaskbarOverlayController { MonitorDevice = "Main" };
		using var side = new TaskbarOverlayController { MonitorDevice = "Side" };
		var monitor = new MonitorInfo { Bounds = new NativeRect { Left = -3840, Bottom = 2160 } };
		side.ConfigureGeometry(monitor, 2f, false, IslandSide.Bottom, 0, 100, 100);
		var settings = new AppSettings().WithTaskbarLayout("Side", new(125, 120, false));
		Assert.Equal(TaskbarOverlayHost.OverlayUpdate.None, TaskbarOverlayHost.SelectUpdate(false, main, settings));
		Assert.Equal(TaskbarOverlayHost.OverlayUpdate.Rescale, TaskbarOverlayHost.SelectUpdate(false, side, settings));
		var layout = settings.TaskbarLayoutFor(side.MonitorDevice);
		side.ConfigureGeometry(monitor, 2f, false, IslandSide.Bottom, 0, layout.Scale, layout.IconScale);
		Assert.Equal(TaskbarOverlayHost.OverlayUpdate.None, TaskbarOverlayHost.SelectUpdate(false, side, settings));
		Assert.Equal(115, side.GetStripThicknessPixels());
		Assert.Equal(72, TaskbarOverlayHost.SharedIconSize(new(main, [side])));
		Assert.Equal(24, TaskbarOverlayHost.SharedIconSize(new(main, [])));
	}

	[Fact]
	public void PreviewHeightScalesVerticalBarsOnly()
	{
		Assert.Equal(176f, TaskbarSurfaceHost.ResolvePreviewHeight("bottom", 125));
		Assert.Equal(352f, TaskbarSurfaceHost.ResolvePreviewHeight("left"));
		Assert.Equal(440f, TaskbarSurfaceHost.ResolvePreviewHeight("left", 125));
		Assert.Equal(299.2f, TaskbarSurfaceHost.ResolvePreviewHeight("right", 85), 3);
	}

	[Fact]
	public void CompactSliderSnapsToScaleSteps() => RunSta(() =>
	{
		var slider = new CompactSlider(100, AppSettings.MinTaskbarScale, AppSettings.MaxTaskbarScale, step: AppSettings.TaskbarScaleStep);
		slider.Value = 103;
		Assert.Equal(105, slider.Value);
		slider.Value = 86;
		Assert.Equal(85, slider.Value);
		slider.Value = 500;
		Assert.Equal(125, slider.Value);
	});

	[Fact]
	public void PreviewLayoutKeepsScaledBarCenteredAndAnchoredToItsEdge()
	{
		const float width = 480f;
		const float height = 176f;
		var scene = new TaskbarScene([new TaskbarApp("mail", "Mail", null, [], true)],
			new Dictionary<string, SKImage>(), [], default, TaskbarExtras.Empty, DateTime.UnixEpoch, _ => false);
		using var renderer = new TaskbarOverlayRenderer();
		foreach (int percent in new[] { 85, 100, 125 })
		{
			float scale = percent / 100f;
			float layoutWidth = width / scale;
			float layoutHeight = height / scale;
			renderer.BarLength = layoutWidth;
			TaskbarArrangement layout = renderer.BuildArrangement(scene);
			SKRect bar = TaskbarOverlayRenderer.GetBarBounds(layoutWidth, layoutHeight, layout.Width, scale);

			Assert.Equal(46f * scale, bar.Height * scale, 2);
			Assert.Equal(height, bar.Bottom * scale, 2);
			Assert.InRange(MathF.Abs((bar.Left + bar.Right) * scale - width), 0f, 1f);
		}
	}

	[Fact]
	public void IconProportionScalesSlotsWithoutChangingTheBarHeight()
	{
		var scene = new TaskbarScene(
			[new TaskbarApp("mail", "Mail", null, [], true), new TaskbarApp("docs", "Docs", null, [], false)],
			new Dictionary<string, SKImage>(), [], default, TaskbarExtras.Empty, DateTime.UnixEpoch, _ => false)
		{
			ShowLaunchpad = true
		};
		using var renderer = new TaskbarOverlayRenderer { BarLength = 1000f };

		TaskbarArrangement normal = renderer.BuildArrangement(scene);
		Assert.All(normal.Slots.Where(slot => slot.Slot.Kind is TaskbarSlotKind.Start or TaskbarSlotKind.Launchpad or TaskbarSlotKind.App),
			slot => Assert.Equal(42f, slot.Slot.Width, 2));
		float bellWidth = Assert.Single(normal.Slots, slot => slot.Slot.Kind == TaskbarSlotKind.Bell).Slot.Width;
		Assert.Equal(46f, TaskbarOverlayRenderer.GetBarBounds(1000f, 176f, normal.Width, 1f).Height, 2);

		renderer.IconScale = 1.25f;
		TaskbarArrangement enlarged = renderer.BuildArrangement(scene);
		Assert.All(enlarged.Slots.Where(slot => slot.Slot.Kind is TaskbarSlotKind.Start or TaskbarSlotKind.Launchpad or TaskbarSlotKind.App),
			slot => Assert.Equal(52.5f, slot.Slot.Width, 2));
		Assert.Equal(bellWidth, Assert.Single(enlarged.Slots, slot => slot.Slot.Kind == TaskbarSlotKind.Bell).Slot.Width);
		Assert.Equal(46f, TaskbarOverlayRenderer.GetBarBounds(1000f, 176f, enlarged.Width, 1f).Height, 2);
	}

	[Fact]
	public void SettingsPageExposesScaleSliderAndFollowsTaskbarSwitch() => RunSta(() =>
	{
		var settings = new AppSettings { CustomTaskbar = true, TaskbarScale = 115, TaskbarIconScale = 80, ReduceMotion = true };
		using var services = new WindowServiceComposition();
		var service = services.Settings;
		var context = new SettingsContext(false, () => false, _ => default, 1, () => false, () => false, () => false);
		service.PendingSettingsTarget = ("Taskbar", "");
		var root = service.BuildGeneralSettingsPage(settings, context, edit => settings = edit(settings));
		CompactSlider slider = Assert.Single(Children<CompactSlider>(root),
			item => AutomationProperties.GetName(item) == GlimbarLocalization.Translate("Taskbar scale"));
		CompactSlider iconSlider = Assert.Single(Children<CompactSlider>(root),
			item => AutomationProperties.GetName(item) == GlimbarLocalization.Translate("Icon proportion"));
		Assert.Equal(115, slider.Value);
		Assert.Equal(80, iconSlider.Value);
		Assert.True(slider.IsEnabled);
		Assert.True(iconSlider.IsEnabled);
		ToggleSwitch taskbar = Assert.Single(Children<ToggleSwitch>(root),
			item => AutomationProperties.GetName(item) == GlimbarLocalization.Translate("Glimbar taskbar"));
		taskbar.IsChecked = false;
		Assert.False(slider.IsEnabled);
		Assert.False(iconSlider.IsEnabled);
	});

	[Fact]
	public void TaskbarScreenPickerCommitsToThePreviousDeviceAndRestoresGlobalValues() => RunSta(() =>
	{
		const string device = "Display900";
		var settings = new AppSettings { CustomTaskbar = true, ReduceMotion = true }.WithTaskbarLayout(device, new(120, 85, false));
		using var services = new WindowServiceComposition();
		var service = services.Settings;
		service.PendingSettingsTarget = ("Taskbar", "");
		var context = new SettingsContext(false, () => false, _ => default, 2, () => false, () => false, () => false);
		var edits = new Queue<Func<AppSettings, AppSettings>>();
		var root = service.BuildGeneralSettingsPage(settings, context, edits.Enqueue);
		T Row<T>(string label) where T : DependencyObject => Assert.Single(Children<T>(root),
			item => AutomationProperties.GetName(item) == GlimbarLocalization.Translate(label));
		var picker = Row<ComboBox>("Taskbar display");
		var slider = Row<CompactSlider>("Taskbar scale");
		var icons = Row<CompactSlider>("Icon proportion");
		var hide = Row<ToggleSwitch>("Hide over maximized windows");
		var custom = Row<ToggleSwitch>("Customize this screen");
		var progress = Row<ToggleSwitch>("App progress");
		var selected = picker.Items.OfType<ComboBoxItem>().Single(item => (string)item.Tag == device);
		picker.SelectedItem = selected;
		Assert.True(custom.IsOn);
		Assert.False(hide.IsOn);
		Assert.Equal(120, slider.Value);
		Assert.Equal(85, icons.Value);
		slider.Value = 110;
		picker.SelectedIndex = 0;
		Assert.Equal(100, slider.Value);
		Assert.True(hide.IsOn);
		progress.IsChecked = false;
		while (edits.TryDequeue(out var edit)) settings = edit(settings);
		Assert.Equal((110, 85, false), settings.TaskbarLayoutFor(device));
		Assert.Equal(100, settings.TaskbarScale);
		Assert.False(settings.TaskbarAppProgress);
		picker.SelectedItem = selected;
		custom.IsChecked = false;
		Assert.False(icons.IsEnabled);
		Assert.True(hide.IsOn);
		Assert.Equal(100, icons.Value);
		while (edits.TryDequeue(out var reset)) settings = reset(settings);
		Assert.Empty(settings.TaskbarMonitorLayouts);
		custom.IsChecked = true;
		Assert.True(icons.IsEnabled);
		hide.IsChecked = false;
		icons.Value = 115;
		picker.SelectedIndex = 0;
		while (edits.TryDequeue(out var customize)) settings = customize(settings);
		Assert.Equal((100, 115, false), settings.TaskbarLayoutFor(device));
		Assert.Equal((100, 100, true), settings.TaskbarLayoutFor(""));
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
