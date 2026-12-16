using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Common;
using Glimbar.Core.Motion;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Widgets;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class SettingsPageInteractionTests
{
	[Theory]
	[InlineData(false, false)]
	[InlineData(true, false)]
	[InlineData(false, true)]
	[InlineData(true, true)]
	public void CombinedVolumeShortcutReflectsBothIndependentOptions(bool show, bool hideWindows)
	{
		var settings = new AppSettings { ShowVolumeHud = show, ReplaceVolumeFlyout = hideWindows };
		Assert.Equal(show && hideWindows, settings.IslandVolumeEnabled);
		var toggled = settings.WithIslandVolume(!settings.IslandVolumeEnabled);
		Assert.Equal(!settings.IslandVolumeEnabled, toggled.ShowVolumeHud);
		Assert.Equal(toggled.ShowVolumeHud, toggled.ReplaceVolumeFlyout);
	}

	[Fact]
	public void EnablingAgentsPicksUpPortEditedWhileDisabled()
	{
		var initial = new AppSettings { AgentsEnabled = false, NotifyPort = 47823 };
		var changed = initial with { NotifyPort = 49490 };
		var enabled = changed with { AgentsEnabled = true };
		Assert.False(IslandController.ShouldSyncAgentPort(initial, null));
		Assert.False(IslandController.ShouldSyncAgentPort(changed, initial));
		Assert.True(IslandController.ShouldSyncAgentPort(enabled, changed));
		Assert.True(IslandController.ShouldSyncAgentPort(enabled, null));
		Assert.False(IslandController.ShouldSyncAgentPort(enabled, enabled));
		Assert.True(IslandController.ShouldSyncAgentPort(enabled with { NotifyPort = 49500 }, enabled));
	}

	[Fact]
	public Task PreviewUsesEffectiveSideHeightAfterTaskbarMoves() => OnUi(() =>
	{
		var settings = new AppSettings { Position = IslandPosition.RightEdge, SidePosition = 73, CustomTaskbar = true, TaskbarPosition = "right" };
		var host = new IslandSurfaceHost(settings);
		var draw = typeof(IslandSurfaceHost).GetMethod("DrawFrame", BindingFlags.Instance | BindingFlags.NonPublic)!;
		using var renderer = new IslandRenderer(new IslandMetrics()) { ReduceMotion = true };
		using var bitmap = new SKBitmap(780, 315);
		using var canvas = new SKCanvas(bitmap);
		draw.Invoke(host, [renderer, canvas, 780, 315, 1.5f, 1d]);
		Assert.Equal(IslandSide.Right, renderer.Side);
		Assert.Equal(0, renderer.SideCenterY);
		Assert.NotNull(renderer.IslandBackdrop);
		Assert.Equal(new SKPointI(0, 0), renderer.IslandBackdrop.Origin);
		Assert.Equal(1f, renderer.IslandBackdrop.Scale);
		host.ApplySettings(settings with { TaskbarPosition = "left" }, settings);
		draw.Invoke(host, [renderer, canvas, 780, 315, 1.5f, 2d]);
		Assert.Equal(0.73f, renderer.SideCenterY / renderer.StageHeight, 4);
	});

	[Fact]
	public Task NavigatingBeforeSliderDebounceCommitsTheLastValueOnce() => OnUi(() =>
	{
		var page = new Page();
		page.Select("Island");
		var delay = page.Control<CompactSlider>("Open delay");
		delay.Value = 500;
		delay.Value = 1500;
		Assert.Equal(0, page.Edits);
		page.Select("General");
		Assert.Equal(1500, page.Settings.HoverDelayMs);
		page.Select("Island");
		Assert.Equal(1, page.Edits);
	});

	[Fact]
	public Task SwitchingSettingsTabsAnimatesHighlightAndContentUnlessReducedMotion() => OnUi(() =>
	{
		var page = new Page(new AppSettings { ReduceMotion = false, AnimationSpeed = "normal" });
		page.Layout();
		var highlight = page.NavigationHighlight;
		var highlightTransform = Assert.IsType<TranslateTransform>(highlight.RenderTransform);
		Assert.False(highlightTransform.HasAnimatedProperties);
		Assert.Equal(0, highlightTransform.Y);

		page.Select("Appearance");
		page.Layout();
		Assert.True(highlightTransform.HasAnimatedProperties);
		Assert.Equal(Visibility.Visible, highlight.Visibility);
		var content = Assert.IsAssignableFrom<FrameworkElement>(page.Viewer.Content);
		Assert.True(content.HasAnimatedProperties);
		var contentTransform = Assert.IsType<TranslateTransform>(content.RenderTransform);
		Assert.True(contentTransform.HasAnimatedProperties);
		Assert.True(contentTransform.Y > 0);

		var still = new Page(new AppSettings { ReduceMotion = true });
		still.Layout();
		still.Select("Appearance");
		still.Layout();
		var stillTransform = Assert.IsType<TranslateTransform>(still.NavigationHighlight.RenderTransform);
		Assert.False(stillTransform.HasAnimatedProperties);
		Assert.Equal(2 * 38.0, stillTransform.Y);
		var stillContent = Assert.IsAssignableFrom<FrameworkElement>(still.Viewer.Content);
		Assert.False(stillContent.HasAnimatedProperties);
		Assert.Equal(1.0, stillContent.Opacity);
	});

	[Fact]
	public Task ChangingNotifyPortUpdatesExamplesAndExistingAndNewAgentInstructions() => OnUi(() =>
	{
		var page = new Page(new() { CustomAgents = ["Scout"], AgentsEnabled = true });
		page.Select("Tools");
		page.Edit("Port", "49490");
		page.Capture("notify-port", "Port");
		Assert.Equal(49490, page.Settings.NotifyPort);
		var port = page.Control<TextBox>("Port");
		var controls = (Grid)port.Parent;
		Assert.True(controls.ColumnDefinitions[0].ActualWidth >= port.MinWidth, $"Port field has {controls.ColumnDefinitions[0].ActualWidth}px for {port.MinWidth}px");
		string examples = Find<TextBox>(page.Viewer).Single(box => box.IsReadOnly).Text;
		Assert.Contains(":49490/notify", examples);
		Assert.Contains(":49490/tile", examples);
		page.Select("AI agents");
		page.Edit("Add an agent", "Orchid");
		var instructions = Find<TextBox>(page.Viewer).Where(box => box.IsReadOnly).ToArray();
		Assert.Equal(2, instructions.Length);
		Assert.All(instructions, box => Assert.Contains(":49490/agent", box.Text));
		Assert.Equal(2, Find<TextBlock>(page.Viewer).Count(label => label.Text.Contains(":49490/agent")));
	});

	private static Border ClockCard => Assert.IsType<Border>(RegisteredRows.Single(row => row.Page == "Widgets"
		&& row.Title == GlimbarLocalization.Translate("Clock")).Row);

	private static Border DesktopClockButton => Find<Border>(ClockCard).Single(button => button.ToolTip != null);

	private static void ClickWidget(Border target) => target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,
		Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });

	[Fact]
	public Task CustomAccentShowsItsWheelAndEditsTheColourWithoutARebuild() => OnUi(() =>
	{
		var page = new Page();
		page.Select("Appearance");
		var swatches = Find<ToggleButton>(page.Row("Accent")).ToArray();
		var custom = Assert.Single(swatches, swatch => Equals(swatch.Tag, "custom"));
		Assert.Equal(Visibility.Collapsed, page.Row("Custom colour").Visibility);

		ToggleSwatch(custom);
		Assert.Equal("custom", page.Settings.Accent);
		Assert.Equal(Visibility.Visible, page.Row("Custom colour").Visibility);
		var wheel = page.Control<ColorWheelPicker>("Custom colour");
		wheel.UpdateFromWheelPoint(new Point(74, 74));
		string hex = page.Settings.AccentCustom;
		Assert.StartsWith("#", hex);
		Assert.Equal(hex, ThemePalette.NormalizeCustomAccent(hex));

		ToggleSwatch(Assert.Single(swatches, swatch => Equals(swatch.Tag, "lilac")));
		Assert.Equal("lilac", page.Settings.Accent);
		Assert.Equal(Visibility.Collapsed, page.Row("Custom colour").Visibility);
		Assert.Equal(3, page.Edits);
	});

	// A colour swatch only changes the settings once it is the checked one.
	private static void ToggleSwatch(ToggleButton swatch)
	{
		if (swatch.IsChecked == true)
		{
			swatch.Unchecked += (_, _) => swatch.IsChecked = true;
		}
		swatch.IsChecked = true;
	}

	[Fact]
	public Task ClockCardTogglesTaggedDesktopCopiesIndependentlyOfIslandSelection() => OnUi(() =>
	{
		var page = new Page(new() { ChosenWidgets = ["Timer"], ClockStyle = "date",
			DesktopWidgets = [new("Clock@2", 10, 20), new("Clock", 30, 40)] });
		page.Select("Widgets");
		var card = ClockCard;
		var desktop = DesktopClockButton;
		Assert.Equal("On the desktop. Click to take it off.", desktop.ToolTip);
		ClickWidget(desktop);
		Assert.Empty(page.Settings.DesktopWidgets);
		Assert.Equal("Add to desktop", desktop.ToolTip);
		ClickWidget(card);
		Assert.Equal(["Timer", "Clock"], page.Settings.ChosenWidgets);
		ClickWidget(desktop);
		Assert.Equal("Clock", Assert.Single(page.Settings.DesktopWidgets).Tile);
		Assert.Equal("On the desktop. Click to take it off.", desktop.ToolTip);
		ClickWidget(card);
		Assert.Equal(["Timer"], page.Settings.ChosenWidgets);
		Assert.Equal("Clock", Assert.Single(page.Settings.DesktopWidgets).Tile);
		Assert.Equal("date", page.Settings.ClockStyle);
		Assert.Equal(4, page.Edits);
	});

	[Theory]
	[InlineData("en", 800)]
	[InlineData("zh-Hans", 576)]
	public Task ClockStyleKeepsPlacementCitiesAndDesktopLayout(string language, int width) => OnUi(() =>
	{
		GlimbarLocalization.SetLanguage(language);
		var widget = new DesktopWidget("Clock@2", -900, 80, 150);
		using var renderer = new IslandRenderer(new IslandMetrics());
		var cityCache = new IslandController.WidgetCityCache();
		var faces = new List<string>();
		Page page = null!;
		Task<TilePicture?> Preview(WidgetTiles tile)
		{
			var settings = page.Settings;
			var (city, cities) = cityCache.Resolve(settings.WorldClockCity, settings.WorldClockCity2, settings.WorldClockCity3, IslandFrameSample.Now.Offset);
			var content = new PanelContent { Extras = new WidgetExtras { City = city, Cities = cities, ClockStyle = settings.ClockStyle } };
			if (tile == WidgetTiles.Clock) faces.Add(settings.ClockStyle);
			return Task.FromResult(renderer.RenderWidgetPicture(tile, content, IslandFrameSample.Now, 2));
		}
		page = new Page(new() { Language = language, ChosenWidgets = ["Clock"], DesktopWidgets = [widget] },
			context: FakeContext() with { WidgetPreview = Preview });
		page.Select("Widgets", width);
		var image = Assert.Single(Find<Image>(ClockCard));
		void ShowPreview()
		{
			// Simulate the controller's acknowledgement of the last edit in this batch, without opening a window.
			const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
			var previous = image.Source;
			var version = typeof(IslandWindowHost).GetField("_committedSettingsVersion", flags)!.GetValue(null);
			typeof(IslandWindowHost).GetMethod("AdvanceSettingsVersion", flags)!.Invoke(null, [version]);
			image.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
			Assert.NotNull(image.Source);
			Assert.NotSame(previous, image.Source);
		}
		var choices = Find<ToggleButton>(page.Row("Clock style")).ToArray();
		Assert.Equal(["world", "analog", "date"], choices.Select(button => (string)button.Tag));
		Assert.Equal("world", choices.Single(button => button.IsChecked == true).Tag);
		page.Control<ComboBox>("First city").SelectedItem = "London";
		page.Control<ComboBox>("Second city").SelectedItem = "Tokyo";
		page.Control<ComboBox>("Third city").SelectedItem = "Sydney";
		Assert.Equal(Visibility.Collapsed, page.Row("Desktop colour").Visibility);
		ShowPreview();
		page.Capture("clock-world-" + language, "Clock style");
		choices[1].IsChecked = true;
		Assert.Equal("analog", page.Settings.ClockStyle);
		Assert.Equal(Visibility.Collapsed, page.Row("First city").Visibility);
		Assert.Equal(Visibility.Collapsed, page.Row("Desktop layout").Visibility);
		Assert.Equal(Visibility.Visible, page.Row("Desktop colour").Visibility);
		ShowPreview();
		page.Capture("clock-analog-" + language, "Clock style");
		choices[2].IsChecked = true;
		Assert.Equal("date", page.Settings.ClockStyle);
		Assert.Equal(Visibility.Visible, page.Row("Desktop size").Visibility);
		Assert.Equal(Visibility.Visible, page.Row("Desktop layout").Visibility);
		var layouts = Find<ToggleButton>(page.Row("Desktop layout")).ToArray();
		Assert.Equal(5, layouts.Length);
		layouts.Single(button => Equals(button.Tag, "outline")).IsChecked = true;
		ShowPreview();
		page.Capture("clock-date-" + language, "Clock style");
		choices[0].IsChecked = true;
		ShowPreview();
		Assert.Equal(["world", "analog", "date", "world"], faces);
		Assert.Equal(Visibility.Visible, page.Row("First city").Visibility);
		Assert.Equal("world", page.Settings.ClockStyle);
		Assert.Equal("outline", page.Settings.DayClockStyle);
		Assert.Equal(("London", "Tokyo", "Sydney"), (page.Settings.WorldClockCity, page.Settings.WorldClockCity2, page.Settings.WorldClockCity3));
		Assert.Same(widget, Assert.Single(page.Settings.DesktopWidgets));
		Assert.Equal(["Clock"], page.Settings.ChosenWidgets);
	});

	[Theory]
	[InlineData("en", "Analog clock")]
	[InlineData("zh-Hans", "日期时钟")]
	[InlineData("zh-Hans", "World clock")]
	public Task ClockSearchLeadsToOnePickerAndIndexesOnlyVisibleOptions(string language, string search) => OnUi(() =>
	{
		GlimbarLocalization.SetLanguage(language);
		var page = new Page(new() { Language = language });
		page.SearchFor(search);
		var result = Assert.Single(Find<Button>(page.Viewer));
		Assert.Contains(Find<TextBlock>(result), label => label.Text == GlimbarLocalization.Translate("Clock style"));
		Click(result);
		Assert.Equal(0, page.Edits);
		var choices = Find<ToggleButton>(page.Row("Clock style")).ToArray();
		foreach (var option in choices)
		{
			option.IsChecked = true;
			var index = IslandWindowHost.BuildSettingsIndex(page.Settings, FakeContext());
			var actual = RegisteredRows.Where(row => row.Page == "Widgets" && row.Row.Visibility == Visibility.Visible)
				.Select(row => (row.Title, row.Description)).Order();
			Assert.Equal(actual, index.Where(row => row.Page == "Widgets").Select(row => (row.Title, row.Description)).Order());
		}
		page.SearchFor("Desktop layout");
		Click(Assert.Single(Find<Button>(page.Viewer)));
		Assert.Equal(Visibility.Visible, page.Row("Desktop layout").Visibility);
	});

	[Fact]
	public Task ClockDesktopEditsApplyToTaggedCopiesAndKeepOtherSizes() => OnUi(() =>
	{
		var timer = new DesktopWidget("Timer", 60, 20, 170);
		var page = new Page(new() { ClockStyle = "date", DesktopWidgets =
			[new("Clock", -820, 14, 110), new("Clock@2", 34, 22, 90), timer] });
		page.Select("Widgets");
		var size = page.Control<CompactSlider>("Desktop size");
		size.Value = 300;
		page.Control<ColorWheelPicker>("Desktop colour").UpdateFromValuePoint(new Point(0, 0));
		page.Select("General"); // Flush the delayed slider edit.
		Assert.Equal("#000000", page.Settings.DayClockColor);
		Assert.Equal(300, page.Settings.DayClockSize);
		Assert.Collection(page.Settings.DesktopWidgets,
			item => Assert.Equal(new DesktopWidget("Clock", -820, 14), item),
			item => Assert.Equal(new DesktopWidget("Clock@2", 34, 22), item),
			item => Assert.Same(timer, item));
	});

	[Fact]
	public Task ClearDesktopActionReflectsWidgetSelectionAndSearchDoesNotInvokeIt() => OnUi(() =>
	{
		int clears = 0;
		var page = new Page(context: FakeContext() with { ClearDesktopWidgets = () => clears++ });
		page.SearchFor("Take all widgets off");
		Click(Assert.Single(Find<Button>(page.Viewer)));
		Assert.Equal(0, clears);
		var clear = Find<Button>(page.Viewer).Single(button => Equals(button.Content, "Take all widgets off the desktop"));
		Assert.False(clear.IsEnabled);
		Assert.Equal("There are no widgets on the desktop.", AutomationProperties.GetHelpText(clear));
		var clock = DesktopClockButton;
		ClickWidget(clock);
		Assert.True(clear.IsEnabled);
		Assert.Null(clear.ToolTip);
		Click(clear);
		Assert.Equal(1, clears);
		ClickWidget(clock);
		Assert.False(clear.IsEnabled);
	});

	[Fact]
	public Task HardwareUnitsFollowWeatherUntilExplicitlyChosen() => OnUi(() =>
	{
		var page = new Page();
		page.Select("Widgets");
		var weather = page.Control<ToggleSwitch>("Fahrenheit");
		page.Select("Performance monitoring");
		var options = Find<ToggleButton>(page.Row("CPU and GPU temperature")).ToArray();
		weather.IsChecked = true;
		Assert.Equal("TempFahrenheit", options.Single(option => option.IsChecked == true).Tag);
		Assert.Null(page.Settings.StatsFahrenheit);
		Assert.Equal(1, page.Edits);
		options.Single(option => Equals(option.Tag, "TempCelsius")).IsChecked = true;
		weather.IsChecked = false;
		weather.IsChecked = true;
		Assert.False(page.Settings.StatsFahrenheit);
		Assert.Equal("TempCelsius", options.Single(option => option.IsChecked == true).Tag);
	});

	[Theory]
	[InlineData("Second city")]
	[InlineData("Third city")]
	public Task OptionalClockCityIncludesDisplayedPrimaryCity(string name) => OnUi(() =>
	{
		var page = new Page();
		page.Select("Widgets");
		var first = page.Control<ComboBox>("First city");
		var optional = page.Control<ComboBox>(name);
		Assert.Equal(TimeZoneCatalog.SortedCities.Select(city => city.City), first.Items.Cast<string>());
		Assert.Equal(first.Items.Cast<string>(), optional.Items.Cast<string>().Skip(1));
		Assert.Equal("None", optional.SelectedItem);
		optional.SelectedItem = "Tokyo";
		if (name == "Second city") page.Capture("clock-cities", "First city");
		var settings = page.Settings;
		var cities = TextLinkParser.ResolveCities([settings.WorldClockCity, settings.WorldClockCity2, settings.WorldClockCity3], DateTimeOffset.Now.Offset);
		Assert.Equal(new[] { (string)first.SelectedItem, "Tokyo" }, cities.Select(city => city.City));
		Assert.Equal(1, page.Edits);
		optional.SelectedIndex = 0;
		Assert.Empty(name == "Second city" ? page.Settings.WorldClockCity2 : page.Settings.WorldClockCity3);
		Assert.Equal(2, page.Edits);
	});

	[Fact]
	public Task SavedWatchFieldsDisplayTheEffectiveValuesAndPreserveQueryStrings() => OnUi(() =>
	{
		var page = new Page();
		page.Select("Online widgets");
		const string link = "https://status.example.org/?check=a%20b&region=2#status";
		page.Edit("Sites to watch", $"{link}, example.org");
		Assert.Equal(link, TextLinkParser.FindLinks(page.Settings.SitesWatch)[0].AbsoluteUri);
		page.Select("Widgets");
		page.Edit("Photos folder", "\"C:\\Synthetic\\Family photos\"");
		Assert.Equal(@"C:\Synthetic\Family photos", page.Settings.PhotosFolder);
		Assert.Equal(page.Settings.PhotosFolder, page.Control<TextBox>("Photos folder").Text);
		page.Select("Online widgets");
		page.Edit("Currencies", "eur usd usd jpy cad gbp");
		Assert.Equal("EUR: USD, JPY, CAD", page.Settings.CurrencyWatch);
		Assert.Equal(page.Settings.CurrencyWatch, page.Control<TextBox>("Currencies").Text);
		page.Edit("Ping", "");
		Assert.Equal("1.1.1.1", page.Control<TextBox>("Ping").Text);
		page.Capture("watch-fields", "Currencies");
		string savedSites = page.Settings.SitesWatch;
		page.Edit("Sites to watch", "invalid");
		Assert.Equal(savedSites, page.Settings.SitesWatch);
		Assert.Equal("invalid", page.Control<TextBox>("Sites to watch").Text);
		Assert.Contains(Find<TextBlock>(page.Row("Sites to watch")), text => text.Text == "Not saved" && text.Visibility == Visibility.Visible);
		page.Edit("Sites to watch", "");
		Assert.Empty(page.Settings.SitesWatch);
	});

	[Fact]
	public Task InvalidCountdownKeepsLastDateAndDraftUntilCorrectedOrCleared() => OnUi(() =>
	{
		var page = new Page(new() { CountdownDate = "2028-02-29" });
		page.Select("Widgets");
		page.Edit("Countdown date", "2027-02-29");
		page.Capture("countdown-validation", "Countdown date");
		Assert.Equal("2028-02-29", page.Settings.CountdownDate);
		Assert.Equal("2027-02-29", page.Control<TextBox>("Countdown date").Text);
		Assert.Contains(Find<TextBlock>(page.Row("Countdown date")), label => label.Text == "Not saved" && label.Visibility == Visibility.Visible);
		page.Select("General");
		Assert.Equal(0, page.Edits);
		page.Select("Widgets");
		page.Edit("Countdown date", "2027-02-28");
		Assert.Equal("2027-02-28", page.Settings.CountdownDate);
		page.Edit("Countdown date", "");
		Assert.Empty(page.Settings.CountdownDate);
	});

	[Fact]
	public Task ManualObsPasswordIsMaskedAndPreservesIntentionalSpaces() => OnUi(() =>
	{
		const string example = " sample value ";
		var page = new Page(new() { ObsEnabled = true, ObsAuto = false, ObsPassword = example });
		page.Select("Live streaming");
		Assert.Equal(0, page.Edits);
		var field = page.Control<PasswordBox>("Password");
		Assert.Equal(example, field.Password);
		field.Password = "  synthetic  ";
		Click(page.Control<Button>("Password"));
		Assert.Equal("  synthetic  ", page.Settings.ObsPassword);
		page.Capture("manual-obs", "Password");
		field.Clear();
		page.Select("General");
		Assert.Empty(page.Settings.ObsPassword);
		Assert.Equal(2, page.Edits);
	});

	[Fact]
	public Task TextWidgetStopsAtCompleteGraphemesAndNoteIsNotLimited() => OnUi(() =>
	{
		var changes = new List<string>();
		string expected = new string('a', LabelTextNormalizer.MaxLength - 1) + "👩‍💻";
		var editor = IslandWindowHost.CreateSingleLineTextEditor(() => "", changes.Add);
		var input = Assert.Single(Find<TextBox>(editor));
		input.Text = expected + "overflow";
		CaptureDialog(editor, "text-limit");
		input.Select(1, 0);
		input.SelectedText = "extra";
		editor.Close();
		Assert.Equal(expected, input.Text);
		Assert.Equal(expected, Assert.Single(changes));
		var note = IslandWindowHost.CreateMultilineTextEditor(() => "", changes.Add);
		Assert.Single(Find<TextBox>(note)).Text = expected + "\r\nmore";
		note.Close();
		Assert.Equal(expected + "\r\nmore", changes.Last());
	});

	[Fact]
	public Task TextWidgetLimitsOnlyTheInsertedTextWhenReplacingASelection() => OnUi(() =>
	{
		var changes = new List<string>();
		var editor = IslandWindowHost.CreateSingleLineTextEditor(() => new string('a', LabelTextNormalizer.MaxLength), changes.Add);
		var input = Assert.Single(Find<TextBox>(editor));
		try
		{
			input.SelectAll();
			input.SelectedText = new string('b', 36);
			Assert.Equal(new string('b', LabelTextNormalizer.MaxLength), input.Text);
			input.Select(1, 2);
			input.SelectedText = "👩‍💻北方";
			Assert.Equal("b👩‍💻北" + new string('b', 29), input.Text);
		}
		finally { editor.Close(); }
		Assert.Equal(input.Text, Assert.Single(changes));
	});

	[Fact]
	public Task WelcomeVolumeSwitchControlsBothPromisedBehaviors() => OnUi(() =>
	{
		var settings = new AppSettings { ReplaceVolumeFlyout = true, ShowVolumeHud = false };
		var window = IslandWindowHost.CreateWelcomeTourWindow(settings, FakeContext(), edit => settings = edit(settings), () => false, () => { });
		try
		{
			var next = Find<Button>(window).Single(button => Equals(button.Content, "Next"));
			Click(next);
			Click(next);
			var toggle = Find<ToggleSwitch>(window).Single(item => AutomationProperties.GetName(item) == "Volume in the island");
			CaptureDialog(window, "welcome-extras");
			Assert.False(toggle.IsOn);
			toggle.IsChecked = true;
			Assert.True(settings.ReplaceVolumeFlyout && settings.ShowVolumeHud);
			toggle.IsChecked = false;
			Assert.False(settings.ReplaceVolumeFlyout || settings.ShowVolumeHud);
		}
		finally { window.Close(); }
	});

	[Theory]
	[InlineData(0)]
	[InlineData(TodoListOperations.MaxItems)]
	public Task TodoDoneCommitsDraftOrKeepsFullListOpen(int count) => OnUi(() =>
	{
		IReadOnlyList<TodoItem> todos = Enumerable.Range(0, count).Select(index => new TodoItem(index.ToString(), "Existing " + index)).ToArray();
		var window = IslandWindowHost.CreateTodoEditorWindow(() => todos, edit => todos = edit(todos));
		bool closed = false;
		window.Closed += (_, _) => closed = true;
		try
		{
			var input = Assert.Single(Find<TextBox>(window));
			input.Text = "Keep this draft";
			Click(Find<Button>(window).Single(button => Equals(button.Content, "Done")));
			if (count == 0)
			{
				Assert.Equal("Keep this draft", Assert.Single(todos).Text);
				Assert.True(closed);
				return;
			}
			Assert.False(closed);
			Assert.Equal("Keep this draft", input.Text);
			Assert.Equal(count, todos.Count);
			Assert.Contains(Find<TextBlock>(window), label => label.Text.StartsWith("The list is full.", StringComparison.Ordinal));
			CaptureDialog(window, "todo-full");
		}
		finally { if (!closed) window.Close(); }
	});

	[Fact]
	public Task EditingWeatherQueryImmediatelyInvalidatesOldResultsAndCancelsPendingLookup() => OnUi(() =>
	{
		using var pending = new CancellationTokenSource();
		var picker = new IslandWindowHost.WeatherLocationPicker
		{
			SearchBox = new TextBox { Text = "New" }, SavedLocationLabel = "Saved city", LastSearchQuery = "Old",
			SearchTimer = new(), SearchCancellation = pending, ResultsPopup = new(), StatusLabel = new(),
			SaveButton = new(), LocateButton = new(), ResultsListBox = new() { Items = { "Old" }, SelectedIndex = 0 },
			SearchResults = [new WeatherPlace("Old", "", "", 10, 20)], OnLocationChanged = _ => Assert.Fail("A stale result was applied")
		};
		picker.OnLocationTextChanged(picker.SearchBox, null!);
		picker.SearchTimer.Stop();
		Assert.True(pending.IsCancellationRequested);
		Assert.Empty(picker.ResultsListBox.Items);
		picker.OnResultMouseUp(picker.ResultsListBox, null!);
	});

	[Fact]
	public Task LateWeatherSaveSurvivesReplacementWithoutOverwritingANewerLocation() => OnUi(() =>
	{
		var saved = new AppSettings { WeatherLocation = "Initial" };
		var old = new Page(saved, edit => saved = edit(saved));
		old.Select("Widgets");
		var commits = (List<(string? Page, Action Commit)>)typeof(IslandWindowHost)
			.GetField("_pendingLayoutActions", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
		var picker = commits.Select(item => item.Commit.Target).OfType<IslandWindowHost.WeatherLocationPicker>().Single();
		var current = new Page(saved, edit => saved = edit(saved));
		current.Select("Widgets");
		current.Edit("Focus minutes", "37");
		picker.OnLocationChanged(new WeatherPlace("First", "", "", 10, 20));
		Assert.Equal(10, saved.WeatherLatitude);
		Assert.Equal(37, saved.FocusMinutes);
		current.Control<TextBox>("Place").Clear();
		current.Select("General");
		picker.OnLocationChanged(new WeatherPlace("Late", "", "", 30, 40));
		Assert.Empty(saved.WeatherLocation);
		Assert.Null(saved.WeatherLatitude);
	});

	[Fact]
	public Task ClearingWeatherLocationRemovesCoordinatesOnce() => OnUi(() =>
	{
		var page = new Page(new() { WeatherLocation = "Example", WeatherLatitude = 1, WeatherLongitude = 2 });
		page.Select("Widgets");
		page.Control<TextBox>("Place").Clear();
		page.Select("General");
		Assert.Empty(page.Settings.WeatherLocation);
		Assert.Null(page.Settings.WeatherLatitude);
		Assert.Null(page.Settings.WeatherLongitude);
		page.Select("Widgets");
		Assert.Equal(1, page.Edits);
	});

	[Fact]
	public Task NarrowChinesePagesNavigateWithoutEditsAndKeepActionsInBounds() => OnUi(() =>
	{
		GlimbarLocalization.SetLanguage("zh-Hans");
		var page = new Page(new() { Language = "zh-Hans", WebExtensions = [new("folder-test", "示例扩展", @"C:\Synthetic\Extension")] });
		foreach (string name in AllPages)
		{
			page.Select(name, 576);
			Assert.NotEmpty(Find<TextBlock>(page.Viewer));
		}
		Assert.Equal(0, page.Edits);
		page.Select("Web workspace", 576);
		var row = page.Row("Add an extension");
		var add = page.Control<Button>("Add an extension");
		page.Control<TextBox>("Add an extension").Text = "https://example.org/synthetic";
		page.Capture("extensions-zh", "Add an extension");
		Assert.True(add.IsEnabled);
		Assert.True(add.TransformToAncestor(row).Transform(new Point(add.ActualWidth, 0)).X <= row.ActualWidth + 1);
		page.SearchFor("示例扩展");
		Click(Assert.Single(Find<Button>(page.Viewer)));
		Assert.True(page.Control<ToggleSwitch>("示例扩展").IsOn);
		Assert.Equal("https://example.org/synthetic", page.Control<TextBox>("Add an extension").Text);
		page.Select("Widgets", 576);
		page.Edit("Countdown date", "2027-02-29");
		page.Capture("countdown-zh", "Countdown date");
		Assert.Contains(Find<TextBlock>(page.Row("Countdown date")), label => label.Text == GlimbarLocalization.Translate("Not saved") && label.Visibility == Visibility.Visible);
		Assert.Equal(0, page.Edits);
	});

	[Theory]
	[InlineData("Desktop visuals", "Video", "Choose a video…")]
	[InlineData("Panels", "Slot 1", "Clear")]
	public Task NarrowPageLeavesActionsVisibleBesideLongNames(string section, string title, string action) => OnUi(() =>
	{
		string path = @"C:\Synthetic\" + new string('W', 42);
		var page = new Page(new() { LaunchApps = [path + ".exe"], LiveWallpaperFile = path + ".mp4" });
		page.Select(section, 576);
		var row = page.Row(title);
		var button = Find<Button>(row).Single(control => Equals(control.Content, action));
		page.Capture("narrow-" + section, title);
		double right = button.TransformToAncestor(row).Transform(new Point(button.ActualWidth, 0)).X;
		Assert.True(right <= row.ActualWidth + 1, $"{action} extends to {right} in a {row.ActualWidth}px row");
	});

	private static SettingsContext FakeContext() => new(false, false, () => false, value => new(true, value), 1, () => false, () => false, () => false);

	[Fact]
	public Task ExtensionRefreshPreservesDraftAndSelection() => OnUi(() =>
	{
		IReadOnlyList<BrowserExtension> extensions = [];
		var section = new IslandWindowHost.ExtensionSettingsSection
		{
			ExtensionRowsPanel = new(), StatusLabel = new(), GetExtensions = () => extensions,
			SaveExtensions = _ => Assert.Fail("Rebuilding the list should not install anything")
		};
		section.RebuildExtensionRows();
		var draft = Assert.Single(Find<TextBox>(section.ExtensionRowsPanel));
		draft.Text = "next extension link";
		draft.Select(5, 9);
		extensions = [new("folder-test", "Example", "synthetic")];
		section.RebuildExtensionRows();
		var refreshed = Assert.Single(Find<TextBox>(section.ExtensionRowsPanel));
		Assert.Equal("next extension link", refreshed.Text);
		Assert.Equal("extension", refreshed.SelectedText);
		Assert.Single(Find<ToggleSwitch>(section.ExtensionRowsPanel));
		Assert.True(Find<Button>(section.ExtensionRowsPanel).Single(b => Equals(b.Content, "Add")).IsEnabled);
	});

	private static List<(string Page, string Title, string Description, FrameworkElement Row)> RegisteredRows =>
		(List<(string, string, string, FrameworkElement)>)typeof(IslandWindowHost)
			.GetField("_settingsSearchEntries", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

	[Theory]
	[InlineData("en", "black")]
	[InlineData("zh-Hans", "christmas")]
	public Task ColdIndexMatchesVisibleRowsWithoutBuildingOtherPages(string language, string surface) => OnUi(() =>
	{
		GlimbarLocalization.SetLanguage(language);
		var settings = new AppSettings
		{
			Language = language, Surface = surface, CustomAgents = ["OrangeCrane"],
			WebExtensions = [new("folder-test", "Café", @"C:\Synthetic\Extension"), new("sample", "Example", "")]
		};
		var page = new Page(settings);
		page.SearchFor("CAFE\u0301");
		var match = Assert.Single(Find<Button>(page.Viewer));
		Assert.Contains(Find<TextBlock>(match), label => label.Text == "Café");
		if (language == "zh-Hans")
		{
			page.SearchFor("Glass blur");
			Assert.Contains(Find<TextBlock>(page.Viewer), label => label.Text == "玻璃模糊度");
			page.SearchFor("Spinning record");
			Assert.Contains(Find<TextBlock>(page.Viewer), label => label.Text == GlimbarLocalization.Translate("Spinning record"));
		}
		Assert.NotEmpty(RegisteredRows);
		Assert.All(RegisteredRows, entry => Assert.Equal("General", entry.Page));
		var index = IslandWindowHost.BuildSettingsIndex(settings, FakeContext());
		page.Select("AI agents");
		Assert.DoesNotContain(Find<TextBlock>(page.Viewer), label => label.Text == "Hermes");
		foreach (string name in AllPages)
			page.Select(name);

		bool capture = WindowCaptureService.IsWindowCaptureEnabled();
		var visible = RegisteredRows.Where(row => row.Row.Visibility == Visibility.Visible)
			.Select(row => (row.Page, row.Title, row.Description)).Order().ToArray();
		var indexed = index.Select(row => (row.Page, row.Title, row.Description)).Order().ToArray();
		Assert.Equal(visible, indexed);
		Assert.Equal(!capture, IslandWindowHost.FindSettings(index, "PrtScn", default).Rows.Any(row => row.HasCaptureNote));
		Assert.Equal(0, page.Edits);
	});

	[Fact]
	public Task SearchSelectsTheRightStyleAndReportsTheFullCount() => OnUi(() =>
	{
		var page = new Page();
		page.SearchFor("a");
		Assert.Equal(40, Find<Button>(page.Viewer).Count());
		Assert.Contains(Find<TextBlock>(page.Viewer), text => text.Text.StartsWith("First 40 of "));
		page.SearchFor("Ring\u3000Flip 3D");
		Click(Assert.Single(Find<Button>(page.Viewer)));
		page.Viewer.Dispatcher.Invoke(() => { }, DispatcherPriority.Input);
		var styles = RegisteredRows.Where(row => row.Page == "Taskbar" && row.Title == "Style").ToArray();
		Assert.Equal(2, styles.Length);
		var selected = Assert.Single(styles, row => ((Panel)row.Row).Background != null);
		Assert.Contains("Flip 3D", selected.Description);
		page.SearchFor("Ring\u3000Flip 3D");
		Click(Assert.Single(Find<Button>(page.Viewer)));
		page.Viewer.Dispatcher.Invoke(() => { }, DispatcherPriority.Input);
		page.Select("General");
		Assert.Null(((Panel)selected.Row).Background);
	});

	[Fact]
	public Task ColdSearchYieldsToInputAndKeepsTheOriginalDraftUntilNavigation() => OnUi(() =>
	{
		var page = new Page(new() { CustomAgents = ["OrangeCrane"] });
		page.Select("Tools");
		var port = page.Control<TextBox>("Port");
		port.Text = "49199";
		object previous = page.Viewer.Content;
		var dispatcher = page.Viewer.Dispatcher;
		page.Search.Text = "Orange";
		var searching = page.Viewer.Content;
		Assert.NotSame(previous, searching);
		// A new input can cancel the request before the worker publishes its results.
		dispatcher.Invoke(page.Search.Clear, DispatcherPriority.Input);
		dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
		Assert.Same(previous, page.Viewer.Content);
		Assert.Same(port, page.Control<TextBox>("Port"));
		Assert.Equal("49199", port.Text);
		Assert.Equal(0, page.Edits);

		page.Search.Text = "unmatched text";
		dispatcher.Invoke(() => { }, DispatcherPriority.Input);
		Assert.Contains(Find<TextBlock>(page.Viewer), text => text.Text == "Searching…");
		page.SearchFor("OrangeCrane");
		Click(Assert.Single(Find<Button>(page.Viewer)));
		Assert.Empty(page.Search.Text);
		Assert.Equal(49199, page.Settings.NotifyPort);
		Assert.Equal(1, page.Edits);
		Assert.Contains(Find<TextBlock>(page.Viewer), text => text.Text.Contains(":49199/agent"));
		dispatcher.Invoke(() => { }, DispatcherPriority.Input);
		Assert.NotNull(page.Row("OrangeCrane").Background);
	});

	[Fact]
	public Task SwitchingPagesOrReplacingTheViewCancelsInFlightSearch() => OnUi(() =>
	{
		var old = new Page(new() { CustomAgents = ["CraneOld"] });
		old.Search.Text = "Crane";
		old.Viewer.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
		old.Select("Island");
		var slider = old.Control<CompactSlider>("Open delay");
		old.Viewer.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
		Assert.Empty(old.Search.Text);
		Assert.Same(slider, old.Control<CompactSlider>("Open delay"));
		slider.Value = 1500;
		old.Search.Text = "Crane";
		old.Viewer.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
		var page = new Page(new() { CustomAgents = ["CraneNew"] });
		Assert.Equal(1500, old.Settings.HoverDelayMs);
		Assert.Equal(1, old.Edits);
		page.Search.Text = "Crane";
		old.Search.Clear();
		old.Select("About");
		SettingsWindowTests.WaitForSearch(page.Viewer);
		var result = Assert.Single(Find<Button>(page.Viewer));
		Assert.Contains(Find<TextBlock>(result), text => text.Text == "CraneNew");
		Click(result);
		Assert.Empty(page.Search.Text);
		Assert.Equal(0, page.Edits);
	});

	[Fact]
	public Task OpeningWidgetsDuringSearchFinishesThePageWithoutDuplicateRows() => OnUi(() =>
	{
		var page = new Page();
		foreach (string name in new[] { "Accessibility", "Appearance", "Island", "Taskbar", "Panels" })
			page.Select(name);
		page.Search.Text = "clock";
		page.Viewer.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
		page.Select("Widgets");
		Assert.Empty(page.Search.Text);
		Assert.Equal(3, Find<ToggleButton>(page.Row("Clock style")).Count());
		Assert.NotNull(page.Control<TextBox>("Focus minutes"));
		page.SearchFor("spinning record");
		var card = Assert.Single(Find<Button>(page.Viewer));
		Assert.Contains(Find<TextBlock>(card), label => label.Text == "Spinning record");
		Click(card);
		Assert.NotNull(page.Control<TextBox>("Remind me"));
		Assert.Equal(0, page.Edits);
	});

	[Fact]
	public Task ReturningToAQueryReusesOnlyResultsThatStillMatch() => OnUi(() =>
	{
		var page = new Page(new() { CustomAgents = ["OrangeCrane"], NotifyPort = 49101 });
		page.SearchFor("OrangeC");
		var first = Assert.Single(Find<Button>(page.Viewer));
		page.SearchFor("OrangeCr");
		Click(first);
		Assert.Equal("OrangeCr", page.Search.Text);
		page.SearchFor("OrangeC");
		Assert.Same(first, Assert.Single(Find<Button>(page.Viewer)));
		page.Select("Tools");
		page.Edit("Port", "49102");
		page.SearchFor("OrangeC");
		var updated = Assert.Single(Find<Button>(page.Viewer));
		Assert.NotSame(first, updated);
		Assert.Contains(Find<TextBlock>(updated), label => label.Text.Contains(":49102/agent"));
	});

	[Fact]
	public Task SearchTracksCustomAgentAddRemoveAndPortChange() => OnUi(() =>
	{
		var page = new Page();
		page.Select("AI agents");
		page.Edit("Add an agent", "OrangeCrane");
		page.Select("Tools");
		page.Edit("Port", "49199");
		page.SearchFor("OrangeCrane");
		var result = Assert.Single(Find<Button>(page.Viewer));
		Assert.Contains(Find<TextBlock>(result), text => text.Text.Contains(":49199/agent"));
		Click(result);
		Click(Find<Button>(page.Row("OrangeCrane")).Single(button => Equals(button.Content, "Remove")));
		page.SearchFor("OrangeCrane");
		Assert.Empty(Find<Button>(page.Viewer));
	});

	[Fact]
	public Task SearchOnlyOffersVisibleSurfaceControls() => OnUi(() =>
	{
		var page = new Page(new() { Surface = "black" });
		page.SearchFor("Glass blur");
		Assert.DoesNotContain(Find<TextBlock>(page.Viewer), label => label.Text == "Glass blur");
		page = new Page(new() { Surface = "glass" });
		page.SearchFor("Glass blur");
		Assert.Contains(Find<TextBlock>(page.Viewer), label => label.Text == "Glass blur");
	});

	[Fact]
	public Task WallpaperResetDoesNotQueueFourExtraEdits() => OnUi(() =>
	{
		var page = new Page(new() { LiveWallpaperHue = 20, LiveWallpaperSaturation = 50, LiveWallpaperBrightness = 10, LiveWallpaperContrast = 40 });
		page.Select("Desktop visuals");
		page.Control<CompactSlider>("Hue").Value = 70;
		Click(page.Control<Button>("As made"));
		page.Select("General");
		Assert.Equal(0, page.Settings.LiveWallpaperHue);
		Assert.Equal(1, page.Edits);
	});

	[Fact]
	public Task SideHeightFollowsSharedTaskbarEdgeAndKeepsPreference() => OnUi(() =>
	{
		var page = new Page(new() { Position = IslandPosition.LeftEdge, SidePosition = 73, CustomTaskbar = true, TaskbarPosition = "left" });
		page.Select("Island");
		var height = page.Control<CompactSlider>("Height on the side");
		Assert.Equal(0, IslandWindow.GetSidePositionPercent(page.Settings, IslandEdge.Left));
		Assert.False(height.IsEnabled);
		page.Capture("shared-side", "Height on the side");
		Assert.Equal(0, height.Value);
		Assert.Equal(73, page.Settings.SidePosition);
		Assert.Equal(0, page.Edits);
		page.Select("Taskbar");
		Find<ToggleButton>(page.Row("Position")).Single(button => Equals(button.Tag, "right")).IsChecked = true;
		page.Select("Island");
		Assert.True(height.IsEnabled);
		Assert.Equal(73, height.Value);
		height.Value = 48;
		Find<ToggleButton>(page.Row("Position")).Single(button => Equals(button.Tag, "RightEdge")).IsChecked = true;
		Assert.False(height.IsEnabled);
		Assert.Equal(0, height.Value);
		page.Select("Taskbar");
		page.Control<ToggleSwitch>("Glimbar taskbar").IsChecked = false;
		Assert.True(height.IsEnabled);
		Assert.Equal(48, page.Settings.SidePosition);
		Assert.Equal(48, height.Value);
		Assert.Equal(4, page.Edits);
	});

	[Fact]
	public Task QueuedAgentEditsKeepTheirOwnNames() => OnUi(() =>
	{
		var pending = new Queue<Func<AppSettings, AppSettings>>();
		var page = new Page(new() { AgentsEnabled = true }, pending.Enqueue);
		page.Select("AI agents");
		page.Edit("Add an agent", "Scout");
		page.Edit("Add an agent", "Orchid");
		var first = pending.Dequeue()(new());
		Assert.Equal(["Scout"], first.CustomAgents);
		var second = pending.Dequeue()(first);
		Assert.Equal(["Scout", "Orchid"], second.CustomAgents);
	});

	[Fact]
	public Task NumberFieldsRespectBoundsAndCommitFocusLossOnlyOnce() => OnUi(() =>
	{
		var page = new Page();
		page.Select("Tools");
		var port = page.Control<TextBox>("Port");
		port.Text = new string('9', 80);
		page.Row("Port").UpdateLayout();
		Assert.True(port.ActualWidth <= 64);
		port.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
		Assert.Equal(page.Settings.NotifyPort.ToString(), port.Text);
		port.Text = "10";
		port.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
		Assert.Equal(1024, page.Settings.NotifyPort);
		Assert.Equal("1024", port.Text);
		page.Select("Widgets");
		page.Edit("Focus minutes", "181");
		page.Edit("Break minutes", "-1");
		Assert.Equal(180, page.Settings.FocusMinutes);
		Assert.Equal(1, page.Settings.BreakMinutes);
		page.Select("Panels");
		page.Edit("Entries to keep", "100");
		page.Edit("Hours to keep them", "0");
		Assert.Equal(50, page.Settings.ClipboardHistorySize);
		Assert.Equal(1, page.Settings.ClipboardKeepHours);
		page.Select("General");
		Assert.Equal(5, page.Edits);
	});

	[Theory]
	[InlineData("en")]
	[InlineData("zh-Hans")]
	public Task ExtensionLinksAndSearchOpenTheSameLazyPages(string language) => OnUi(() =>
	{
		GlimbarLocalization.SetLanguage(language);
		var captures = new List<string>();
		var page = new Page(new() { Language = language }, context: FakeContext() with { RunCaptureAction = captures.Add });
		page.Select("Extensions");
		var links = Find<Button>(page.Viewer).ToArray();
		Assert.Equal(ExtensionPages.Select(GlimbarLocalization.Translate), links.Select(AutomationProperties.GetName));
		Assert.All(RegisteredRows, row => Assert.True(row.Page is "General" or "Extensions"));
		Assert.All(links, link => Assert.NotEmpty(AutomationProperties.GetHelpText(link)));
		page.CapturePage("extensions-" + language);
		foreach (string name in ExtensionPages)
		{
			string label = GlimbarLocalization.Translate(name);
			Click(links.Single(link => AutomationProperties.GetName(link) == label));
			page.Layout();
			Assert.Contains(Find<TextBlock>(page.Viewer), block => block.Text == label && block.FontSize == 30);
			object target = page.Viewer.Content;
			page.CapturePage(name.Replace(' ', '-').ToLowerInvariant() + "-" + language);
			Click(Find<Button>(page.Viewer).Single(link => AutomationProperties.GetName(link) == GlimbarLocalization.Translate("Back to extensions")));
			Assert.Equal(links, Find<Button>(page.Viewer));
			page.SearchFor(label);
			Click(Find<Button>(page.Viewer).First());
			Assert.Same(target, page.Viewer.Content);
			Assert.Empty(page.Search.Text);
		}
		page.SearchFor("Deck");
		Assert.Empty(Find<Button>(page.Viewer));
		page.Select("Capture center");
		Click(page.Control<Button>("Full screen"));
		Click(page.Control<Button>("Screen recording"));
		Assert.Equal(new[] { "screenshot", "screen-record" }, captures);
		Assert.Equal(0, page.Edits);
	});

	[Theory]
	[InlineData("zh-Hans", "汇率", "Online widgets", "Currencies")]
	[InlineData("zh-Hans", "网站探测", "Online widgets", "Sites to watch")]
	[InlineData("en", "Ping", "Online widgets", "Ping")]
	[InlineData("zh-Hans", "YouTube 聊天", "Streaming", "YouTube channel")]
	[InlineData("zh-Hans", "游戏性能", "Gaming", "Gamer overlay")]
	[InlineData("en", "Hardware monitoring", "Gaming", "Show system stats on the island")]
	[InlineData("zh-Hans", "网页面板", "Web workspace", "Web tab")]
	[InlineData("zh-Hans", "桌面飘雪", "Wallpaper", "Snow on the desktop")]
	[InlineData("en", "Capture library", "Capture center", "Screenshot library")]
	[InlineData("zh-Hans", "Save report", "Advanced", "Something went wrong?")]
	public Task SearchPrefersExtensionEditors(string language, string query, string id, string setting) => OnUi(() =>
	{
		GlimbarLocalization.SetLanguage(language);
		var page = new Page(new() { Language = language, Surface = "black" });
		page.Layout();
		page.SearchFor(query);
		if (query == "汇率")
		{
			page.Layout();
			page.CapturePage("search-online-zh-Hans");
		}
		Click(Find<Button>(page.Viewer).First());
		page.Layout();
		var row = page.Row(setting);
		Assert.Contains(RegisteredRows, item => item.Page == id && item.Row == row);
		if (id == "Wallpaper")
		{
			Click(Find<Button>(page.Viewer).Single(button => Equals(button.Content, GlimbarLocalization.Translate("Choose the Christmas look"))));
			Assert.NotNull(page.Row("Surface"));
		}
		Assert.Equal(0, page.Edits);
	});

	[Fact]
	public Task OnlineAndHardwareTilesShareTheFourIslandSlots() => OnUi(() =>
	{
		var page = new Page(new() { ChosenWidgets = ["Timer", "Date", "Weather"] });
		page.Select("Online widgets");
		page.Control<ToggleSwitch>("Show exchange rates on the island").IsChecked = true;
		Assert.Equal(new[] { "Timer", "Date", "Weather", "Currency" }, page.Settings.ChosenWidgets);
		page.Select("Performance monitoring");
		var stats = page.Control<ToggleSwitch>("Show system stats on the island");
		stats.IsChecked = true;
		Assert.False(stats.IsOn);
		Assert.Equal(1, page.Edits);
		page.Select("Online widgets");
		page.Control<ToggleSwitch>("Show exchange rates on the island").IsChecked = false;
		page.Select("Performance monitoring");
		stats.IsChecked = true;
		Assert.Equal(new[] { "Timer", "Date", "Weather", "Stats" }, page.Settings.ChosenWidgets);
		Assert.Equal(3, page.Edits);
	});

	[Fact]
	public Task WebShortcutsUseRealPinsAndRefreshSearchAfterEdits() => OnUi(() =>
	{
		var page = new Page(new() { HiddenWebSites = ["spotify"], WebPanel = false });
		page.Select("Web workspace");
		page.Edit("Add website shortcut", "file:///C:/Example");
		Assert.Equal(0, page.Edits);
		page.Edit("Add website shortcut", "open.spotify.com");
		Assert.True(page.Control<ToggleSwitch>("Spotify").IsOn);
		Assert.Empty(page.Settings.HiddenWebSites);
		Assert.Empty(page.Settings.WebPins);
		page.Edit("Add website shortcut", "example.org/board?view=42#today");
		Assert.Equal("https://example.org/board?view=42#today", Assert.Single(page.Settings.WebPins).Url);
		Assert.False(page.Settings.WebPanel);
		page.Edit("Add website shortcut", "https://example.org/board?view=42#today");
		Assert.Equal(2, page.Edits);
		page.SearchFor("example.org");
		Click(Assert.Single(Find<Button>(page.Viewer)));
		Click(page.Control<Button>("example.org"));
		Assert.Empty(page.Settings.WebPins);
		page.SearchFor("example.org");
		Assert.Empty(Find<Button>(page.Viewer));
	});

	private static readonly string[] ExtensionPages =
	[
		"Live streaming", "Performance monitoring", "Desktop visuals", "Online widgets", "Capture center", "Web workspace", "AI agents", "Tools"
	];

	private static readonly string[] AllPages =
	[
		"General", "Accessibility", "Appearance", "Island", "Taskbar", "Panels", "Widgets", "Extensions", .. ExtensionPages, "Keys", "Advanced", "About"
	];

	private sealed class Page
	{
		private readonly DockPanel _root;
		public readonly WheelScrollViewer Viewer;
		public TextBox Search => Assert.Single(Find<TextBox>(_root.Children[1]));
		public AppSettings Settings { get; private set; }
		public int Edits { get; private set; }
		public Border NavigationHighlight => Assert.Single(Find<Border>(_root.Children[1]), border =>
			border is { Height: 36, IsHitTestVisible: false, RenderTransform: TranslateTransform });

		public Page(AppSettings? settings = null, Action<Func<AppSettings, AppSettings>>? commit = null, SettingsContext? context = null)
		{
			Settings = settings ?? new();
			_root = (DockPanel)IslandWindowHost.BuildGeneralSettingsPage(Settings, context ?? FakeContext(), commit ?? (edit =>
			{
				Settings = edit(Settings);
				Edits++;
			}));
			_root.Background = new SolidColorBrush(Color.FromRgb(12, 12, 14));
			Viewer = Find<WheelScrollViewer>(_root.Children[2]).First();
		}

		public void Select(string page, int width = 800)
		{
			bool extension = ExtensionPages.Contains(page);
			string side = GlimbarLocalization.Translate(extension ? "Extensions" : page);
			Click(Find<Button>(_root.Children[1]).Single(item => AutomationProperties.GetName(item) == side));
			if (extension) Click(Find<Button>(Viewer).Single(item => AutomationProperties.GetName(item) == GlimbarLocalization.Translate(page)));
			Layout(width);
		}

		public void Layout(int width = 800)
		{
			_root.Measure(new Size(width, 740));
			_root.Arrange(new Rect(0, 0, width, 740));
			_root.UpdateLayout();
		}

		public void SearchFor(string query)
		{
			Search.Text = query;
			SettingsWindowTests.WaitForSearch(Viewer);
		}

		public Grid Row(string title) => Find<Grid>(Viewer).Single(grid => grid.Children.Count == 2
			&& grid.Children[0] is StackPanel labels && labels.Children.Count > 0 && labels.Children[0] is TextBlock text && text.Text == GlimbarLocalization.Translate(title));
		public T Control<T>(string title) where T : DependencyObject => Assert.Single(Find<T>(Row(title)));
		public void Edit(string title, string value)
		{
			Control<TextBox>(title).Text = value;
			Click(Control<Button>(title));
		}

		public void CapturePage(string filename) => CaptureElement(_root, filename);

		public void Capture(string filename, string title)
		{
			_root.UpdateLayout();
			double top = Row(title).TransformToAncestor((Visual)Viewer.Content).Transform(new Point()).Y;
			Viewer.ScrollToVerticalOffset(Math.Max(0, top - 150));
			_root.UpdateLayout();
			CaptureElement(_root, filename);
		}
	}

	private static void CaptureDialog(Window window, string filename)
	{
		var root = (FrameworkElement)window.Content;
		root.Measure(new Size(window.Width, double.IsNaN(window.Height) ? double.PositiveInfinity : window.Height));
		root.Arrange(new Rect(0, 0, window.Width, double.IsNaN(window.Height) ? root.DesiredSize.Height : window.Height));
		root.UpdateLayout();
		CaptureElement(root, filename);
	}

	private static void CaptureElement(FrameworkElement root, string filename)
	{
		if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_RENDER_DIR") is not { Length: > 0 } directory) return;
		var bitmap = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
		bitmap.Render(root);
		var encoder = new PngBitmapEncoder();
		encoder.Frames.Add(BitmapFrame.Create(bitmap));
		Directory.CreateDirectory(directory);
		using var file = File.Create(Path.Combine(directory, filename + ".png"));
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
