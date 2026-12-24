using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Glimbar.App;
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
