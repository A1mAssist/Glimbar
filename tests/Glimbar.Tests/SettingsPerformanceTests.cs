using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Widgets;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class SettingsPerformanceTests(Xunit.Abstractions.ITestOutputHelper output)
{
	private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.NonPublic;
	private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
	private static readonly SettingsContext Context = new(false, false, () => false, value => new(true, value), 1, () => false, () => false, () => false);

	[Fact]
	public Task SearchImmediatelyAfterOpening() => OnUi(() =>
	{
		var root = Build(new AppSettings { Surface = "glass" });
		Layout(root);
		var search = Find<TextBox>(root.Children[1]).Single();
		var viewer = Find<WheelScrollViewer>(root.Children[2]).First();
		var start = Stopwatch.GetTimestamp();
		search.Text = "Glass blur";
		var input = Stopwatch.GetElapsedTime(start);
		long resultsStart = Stopwatch.GetTimestamp();
		var results = WaitForFirstResults(viewer, resultsStart);
		long layoutStart = Stopwatch.GetTimestamp();
		Layout(root);
		var layout = Stopwatch.GetElapsedTime(layoutStart);
		output.WriteLine($"Search from General: input {input.TotalMilliseconds:F2} ms, first results {results.First:F2} ms, all results {results.Settled:F2} ms, first layout {layout.TotalMilliseconds:F2} ms, complete {Stopwatch.GetElapsedTime(start).TotalMilliseconds:F2} ms");
		Assert.Contains(Find<TextBlock>(viewer), label => label.Text == "Glass blur");
	});

	private void WaitForFirstResults(ScrollViewer viewer) => SettingsWindowTests.WaitForSearch(viewer);

	private (double First, double Settled) WaitForFirstResults(ScrollViewer viewer, long start)
	{
		long operationStart = 0;
		double longest = 0;
		void Started(object sender, DispatcherHookEventArgs args)
		{
			if (args.Operation.Priority == DispatcherPriority.Background) operationStart = Stopwatch.GetTimestamp();
		}
		void Completed(object sender, DispatcherHookEventArgs args)
		{
			if (args.Operation.Priority == DispatcherPriority.Background && operationStart != 0)
				longest = Math.Max(longest, Stopwatch.GetElapsedTime(operationStart).TotalMilliseconds);
		}
		var hooks = viewer.Dispatcher.Hooks;
		hooks.OperationStarted += Started;
		hooks.OperationCompleted += Completed;
		double first;
		double settled;
		try
		{
			SettingsWindowTests.WaitForSearch(viewer, settleResults: false);
			first = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
			viewer.Dispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle);
			settled = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
		}
		finally
		{
			hooks.OperationStarted -= Started;
			hooks.OperationCompleted -= Completed;
		}
		output.WriteLine($"Longest background UI turn: {longest:F2} ms");
		return (first, settled);
	}

	[Fact]
	public Task BuildNavigateSearchAndPreview() => OnUi(() =>
	{
		var settings = new AppSettings { Language = "en", CustomAgents = ["OrangeCrane"], ReduceMotion = true };
		var timings = new Dictionary<string, List<(double Ms, long Bytes)>>();
		void Record(string name, Action action, int count = 1)
		{
			long allocated = GC.GetAllocatedBytesForCurrentThread();
			long start = Stopwatch.GetTimestamp();
			for (int i = 0; i < count; i++) action();
			var sample = (Stopwatch.GetElapsedTime(start).TotalMilliseconds / count,
				(GC.GetAllocatedBytesForCurrentThread() - allocated) / count);
			if (!timings.TryGetValue(name, out var list)) timings.Add(name, list = []);
			list.Add(sample);
		}

		bool measure = Environment.GetEnvironmentVariable("GLIMBAR_SETTINGS_BENCH") == "1";
		for (int i = 0; i < (measure ? 10 : 1); i++)
		{
			DockPanel root = null!;
			Record("Build", () => root = Build(settings));
			Record("Layout", () => Layout(root));
			if (i == 0) Capture(root, "general");
			var buttons = Find<Button>(root.Children[1]).ToDictionary(AutomationProperties.GetName);
			var search = Find<TextBox>(root.Children[1]).Single();
			var viewer = Find<WheelScrollViewer>(root.Children[2]).First();
			Assert.Equal(11, buttons.Count);
			void Navigate(string name)
			{
				Click(buttons[name]);
				Layout(root);
			}
			Record("First Appearance", () => Navigate("Appearance"));
			Record("First search input", () => search.Text = "OrangeCrane");
			Assert.Contains(Find<TextBlock>(viewer), label => label.Text == "Searching…");
			if (i == 0 && ImageDirectory != null)
			{
				Layout(root);
				Capture(root, "searching");
			}
			Record("Finish first search", () =>
			{
				WaitForFirstResults(viewer);
				Layout(root);
			});
			if (i == 0) Capture(root, "results");
			var result = Assert.Single(Find<Button>(viewer));
			Click(result);
			Assert.Empty(search.Text);
			Assert.Contains(Find<TextBlock>(viewer), text => text.Text == "OrangeCrane");
			Record("Widgets", () => Navigate("Widgets"));
			Record("Appearance", () => Navigate("Appearance"));
			Record("Revisit General + Appearance", () => { Navigate("General"); Navigate("Appearance"); }, 3);
			// Finish pending navigation, including the previous result's Loaded scroll, before timing a new query.
			Record("Pending navigation", () => root.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle));
			Record("Search again", () =>
			{
				search.Text = "Glass blur";
				SettingsWindowTests.WaitForSearch(viewer);
				Layout(root);
			});
			Record("Edit search", () =>
			{
				search.Text = "OrangeCrane";
				SettingsWindowTests.WaitForSearch(viewer);
				Layout(root);
			});
			Assert.Single(Find<Button>(viewer));
			search.Clear();
		}

		var preview = new IslandSurfaceHost(settings, _ => { });
		var renderer = (IslandRenderer)typeof(IslandSurfaceHost).GetMethod("GetRenderer", Instance)!.Invoke(preview, null)!;
		var panels = (CardPanelController)typeof(IslandSurfaceHost).GetField("_cardPanels", Instance)!.GetValue(preview)!;
		panels.SetOpenRequested(true);
		panels.SnapToTargets();
		var draw = typeof(IslandSurfaceHost).GetMethod("DrawFrame", Instance)!
			.CreateDelegate<Action<IslandRenderer, SKCanvas, int, int, float, double>>(preview);
		try
		{
			using var bitmap = new SKBitmap(780, 315, SKColorType.Bgra8888, SKAlphaType.Premul);
			using var canvas = new SKCanvas(bitmap);
			double now = 1;
			for (int i = 0; i < (measure ? 10 : 1); i++)
				Record("Preview frame", () => draw(renderer, canvas, bitmap.Width, bitmap.Height, 1.5f, now += 1d / 30), 12);
			if (ImageDirectory is { Length: > 0 } directory)
			{
				using var image = bitmap.Encode(SKEncodedImageFormat.Png, 100);
				using var file = File.Create(Path.Combine(directory, "preview.png"));
				image.SaveTo(file);
			}
		}
		finally { typeof(IslandSurfaceHost).GetMethod("DisposeRenderer", Instance)!.Invoke(preview, null); }
		foreach (var (name, samples) in timings)
		{
			int mid = samples.Count / 2;
			output.WriteLine($"{name}: first {samples[0].Ms:F3} ms {samples[0].Bytes:N0} B" +
				(measure ? $", warm median {samples.Select(s => s.Ms).Skip(1).Order().ElementAt(mid - 1):F3} ms {samples.Select(s => s.Bytes).Skip(1).Order().ElementAt(mid - 1):N0} B" : ""));
		}
	});

	private static DockPanel Build(AppSettings settings) => (DockPanel)IslandWindowHost.BuildGeneralSettingsPage(settings, Context,
		edit => settings = edit(settings));

	private static void Layout(FrameworkElement root)
	{
		root.Measure(new Size(800, 740));
		root.Arrange(new Rect(0, 0, 800, 740));
		root.UpdateLayout();
	}

	private static string? ImageDirectory => Environment.GetEnvironmentVariable("GLIMBAR_TEST_RENDER_DIR");

	private static void Capture(DockPanel page, string name)
	{
		if (ImageDirectory is not { Length: > 0 } directory) return;
		page.Background = new SolidColorBrush(Color.FromRgb(12, 12, 14));
		page.UpdateLayout();
		var bitmap = new RenderTargetBitmap(800, 740, 96, 96, PixelFormats.Pbgra32);
		bitmap.Render(page);
		var encoder = new PngBitmapEncoder();
		encoder.Frames.Add(BitmapFrame.Create(bitmap));
		Directory.CreateDirectory(directory);
		using var file = File.Create(Path.Combine(directory, name + ".png"));
		encoder.Save(file);
	}

	private static Task OnUi(Action check) => UiDispatcher.Dispatcher.InvokeAsync(() =>
	{
		string language = GlimbarLocalization.CurrentLanguage.Code;
		var log = AppLogger.Sink;
		try
		{
			AppLogger.Sink = _ => { };
			GlimbarLocalization.SetLanguage("en");
			check();
		}
		finally
		{
			typeof(IslandWindowHost).GetMethod("ReleaseSettingsContent", Static)!.Invoke(null, null);
			GlimbarLocalization.SetLanguage(language);
			AppLogger.Sink = log;
		}
	}).Task;

	private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

	private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
	{
		foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
		{
			if (child is T match) yield return match;
			foreach (var descendant in Find<T>(child)) yield return descendant;
		}
	}
}
