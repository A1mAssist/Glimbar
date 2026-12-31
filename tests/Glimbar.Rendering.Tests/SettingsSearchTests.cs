using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Services.Updates;
using Glimbar.Windowing;
using Xunit;
using Xunit.Abstractions;

namespace Glimbar.Tests;

[CollectionDefinition("Settings language", DisableParallelization = true)]
public class SettingsLanguageCollection;

[Collection("Settings language")]
public sealed class SettingsSearchTests(ITestOutputHelper output)
{
	[Theory]
	[InlineData("en")]
	[InlineData("zh-Hans")]
	public void BothLanguagesAndMixedKeywordsReachTheSameRows(string language) => RunSta(() =>
	{
		string previous = GlimbarLocalization.CurrentLanguage.Code;
		try
		{
			GlimbarLocalization.SetLanguage(language);
			using var services = new WindowServiceComposition();
			var service = services.Settings;
			var index = service.BuildSettingsIndex(new AppSettings { Language = language }, Context());
			Assert.Equal(23, index.Select(entry => entry.Page).Distinct().Count());
			void Match(string page, string title, string query)
			{
				var first = service.FindSettings(index, query, default).Rows.FirstOrDefault();
				Assert.True(first.Page == page && first.Title == GlimbarLocalization.Translate(title),
					$"{language}: {query} → {first.Page}/{first.Title}, expected {page}/{title}");
			}
			foreach (var (page, title, chinese) in new[]
			{
				("Island", "Smart scenes", "智能场景"), ("Activities", "Activity manager", "活动管理器"),
				("MenuBar", "Enable menu bar", "启用菜单栏"), ("MenuBarIcons", "Battery percentage", "电量百分比"),
				("MenuBar", "With Windows taskbar", "与 Windows 任务栏共存"),
				("Taskbar", "System panel style", "系统面板样式"),
				("MenuBarIcons", "Show system tray", "显示系统托盘"), ("MenuBarIcons", "Show notification bell", "显示通知铃铛"),
				("MenuBarIcons", "Monochrome tray icons", "单色托盘图标"),
				("MenuBarIcons", "Tray icon limit", "固定图标上限"),
				("MenuBarClock", "Show weekday", "显示星期"), ("MenuBarClock", "Show clock", "显示时钟"),
				("Appearance", "Appearance presets", "外观预设"), ("Appearance", "Day preset", "日间预设"),
				("Appearance", "Night preset", "夜间预设"), ("Appearance", "Switch by time", "按时间切换"),
				("Appearance", "Day starts", "日间开始时间"), ("Appearance", "Night starts", "夜间开始时间"),
				("Panels", "Clipboard history", "剪贴板历史记录"), ("Taskbar", "Taskbar scale", "任务栏缩放"),
				("Notifications", "Show notifications in games", "游戏时也显示通知"),
				("Advanced", "Import settings", "导入设置"), ("Advanced", "Export settings", "导出设置")
			})
			{
				Assert.Equal(language == "en" ? title : chinese, GlimbarLocalization.Translate(title));
				Match(page, title, title.ToUpperInvariant());
				Match(page, title, chinese);
			}
			Match("Island", "Smart scenes", "智能 WPS");
			Match("Island", "Smart scenes", "Island 通知静默");
			Match("Advanced", "Import settings", "Advanced 导入配置");
			Match("Taskbar", "Taskbar scale", "任务栏 scale");
			Match("Taskbar", "Style", "精简 Dock");
			Match("MenuBarClock", "Show weekday", "菜单栏 weekday");
			Match("MenuBar", "With Windows taskbar", "精简共存");
			Assert.Equal("Keys", service.FindSettings(index, "快捷键 Ctrl+Alt+P", default).Rows.First().Page);
			var broad = service.FindSettings(index, "a", default);
			Assert.True(broad.Total > 40);
			Assert.Equal(broad.Total, broad.Rows.Length);
			Assert.Empty(service.FindSettings(index, "a", new CancellationToken(true)).Rows);
			Assert.Equal(language, GlimbarLocalization.CurrentLanguage.Code);
		}
		finally { GlimbarLocalization.SetLanguage(previous); }
	});

	[Theory]
	[InlineData("en")]
	[InlineData("zh-Hans")]
	public void PositionPickerKeepsOneSelectionAcrossWidthChanges(string language) => RunSta(() =>
	{
		string previous = GlimbarLocalization.CurrentLanguage.Code;
		try
		{
			GlimbarLocalization.SetLanguage(language);
			using var services = new WindowServiceComposition();
			var settings = new AppSettings { Language = language, ReduceMotion = true };
			int changes = 0;
			services.Settings.PendingSettingsTarget = ("Island", "");
			var root = services.Settings.BuildGeneralSettingsPage(settings, Context(), edit => { settings = edit(settings); changes++; });
			void Resize(int width)
			{
				var size = new Size(width, 740);
				root.Measure(size);
				root.Arrange(new Rect(size));
				root.UpdateLayout();
			}
			Resize(576);
			var menu = Assert.Single(Descendants<ComboBox>(root), item =>
				AutomationProperties.GetName(item) == GlimbarLocalization.Translate("Position"));
			Assert.Equal(Visibility.Visible, menu.Visibility);
			Assert.Equal(settings.Position.ToString(), ((ComboBoxItem)menu.SelectedItem).Tag);
			var left = Assert.Single(menu.Items.OfType<ComboBoxItem>(), item => item.Tag is "LeftEdge");
			Assert.Equal(GlimbarLocalization.Translate("Left side"), left.Content);
			menu.SelectedItem = left;
			Assert.Equal("LeftEdge", settings.Position.ToString());
			Resize(992);
			Assert.NotEqual(Visibility.Visible, menu.Visibility);
			var buttons = Descendants<ToggleButton>(menu.Parent).ToArray();
			Assert.Equal("LeftEdge", Assert.Single(buttons, b => b.IsChecked == true).Tag);
			Assert.All(buttons, button => Assert.True(button.ActualWidth > 0));
			Assert.Single(buttons, b => b.Tag is "Bottom").IsChecked = true;
			Resize(576);
			Assert.Equal(Visibility.Visible, menu.Visibility);
			Assert.Equal("Bottom", ((ComboBoxItem)menu.SelectedItem).Tag);
			Assert.Equal(2, changes);
		}
		finally { GlimbarLocalization.SetLanguage(previous); }
	});

	[Fact]
	public void AboutSignatureKeepsItsEnglishTextAndRendersARedHeart() => RunSta(() =>
	{
		using var services = new WindowServiceComposition();
		var signature = services.Settings.BuildAboutSignature();
		Assert.Equal("Made with ❤ in C# by A1mAssist.", AutomationProperties.GetName(signature));
		signature.Measure(new Size(320, 64));
		signature.Arrange(new Rect(signature.DesiredSize));
		var target = new RenderTargetBitmap(320, 32, 96, 96, PixelFormats.Pbgra32);
		target.Render(signature);
		var pixels = new byte[320 * 32 * 4];
		target.CopyPixels(pixels, 320 * 4, 0);
		Assert.Contains(Enumerable.Range(0, pixels.Length / 4), i => pixels[4*i + 2] > pixels[4*i + 1] + 60);
	});

	[Fact]
	public void SettingsLabelsReplaceEmojiWithoutLeavingStaleAccessibleText() => RunSta(() =>
	{
		using var services = new WindowServiceComposition();
		services.Settings.PendingSettingsTarget = ("Wallpaper", "");
		var settings = new AppSettings { LiveWallpaperFile = "👩‍💻.mp4" };
		var root = services.Settings.BuildGeneralSettingsPage(settings, Context(), _ => Assert.Fail());
		var file = Assert.Single(Descendants<TextBlock>(root), label => AutomationProperties.GetName(label) == settings.LiveWallpaperFile);
		Assert.Single(file.Inlines.OfType<System.Windows.Documents.InlineUIContainer>());
		ColorEmojiText.SetText(file, "✓ ✕ 普通文字");
		Assert.Equal("✓ ✕ 普通文字", file.Text);
		Assert.Empty(AutomationProperties.GetName(file));
	});

	[Fact]
	public void ReleaseNotesOnlyAnnounceUpgradesAndPreferTheInstalledVersion()
	{
		Assert.True(ReleaseNotes.NeedsBaseline(null, false));
		Assert.True(ReleaseNotes.NeedsBaseline("invalid", true));
		Assert.False(ReleaseNotes.NeedsBaseline(null, true));
		Assert.False(ReleaseNotes.NeedsBaseline("1.4.3", true));
		Assert.False(ReleaseNotes.ShouldShow("1.4.4", null, false));
		Assert.True(ReleaseNotes.ShouldShow("1.4.4", null, true));
		Assert.True(ReleaseNotes.ShouldShow("1.4.4", "1.4.3", true));
		Assert.False(ReleaseNotes.ShouldShow("1.4.4", "1.4.4", true));
		Assert.False(ReleaseNotes.ShouldShow("1.4.4", "1.4.10", true));
		Assert.False(ReleaseNotes.ShouldShow("1.4.4", "invalid", true));
		Assert.Equal("1.4.3", ReleaseNotes.History("1.4.4-beta.1")[0]);
		Assert.Empty(ReleaseNotes.Read("0.0.0", true));
		var history = ReleaseNotes.History(ReleaseNotes.Version);
		if (!ReleaseNotes.Version.Contains('-')) Assert.Equal(ReleaseNotes.Version, history[0]);
		foreach (string version in history)
			foreach (bool chinese in new[] { true, false })
			{
				string[] notes = ReleaseNotes.Read(version, chinese);
				Assert.NotEmpty(notes);
				Assert.DoesNotContain(notes, line => line is "## 安装与升级" or "## Install or update" or "## Download and install" or "---");
			}
	}

	[Theory]
	[InlineData("zh-Hans", "通知中心与设置", "任务栏与菜单栏")]
	[InlineData("en", "Notification center and Settings", "Taskbar and menu bar")]
	public void ReleaseHistoryRendersAndSwitchesOffline(string language, string title, string older) => RunSta(() =>
	{
		string previous = GlimbarLocalization.CurrentLanguage.Code;
		try
		{
			GlimbarLocalization.SetLanguage(language);
			using var services = new WindowServiceComposition();
			services.Settings.BuildGeneralSettingsPage(new AppSettings { Language = language }, Context(), _ => Assert.Fail());
			bool closed = false;
			var content = services.Settings.BuildReleaseNotes(ReleaseNotes.History("1.4.4"), () => closed = true);
			var root = new Border { Child = content };
			var size = new Size(536, 290);
			root.Measure(size);
			root.Arrange(new Rect(size));
			root.UpdateLayout();
			var viewer = Assert.Single(Descendants<ScrollViewer>(root));
			viewer.ScrollToBottom();
			root.UpdateLayout();
			Assert.True(viewer.VerticalOffset > 0);
			var versions = Assert.Single(Descendants<ComboBox>(root));
			Assert.Equal(0, versions.SelectedIndex);
			Assert.Contains(Descendants<TextBlock>(root), b => b.Text == title);
			versions.SelectedIndex = 1;
			root.UpdateLayout();
			Assert.Equal(0, viewer.VerticalOffset);
			Assert.DoesNotContain(Descendants<TextBlock>(root), b => b.Text == title);
			Assert.Contains(Descendants<TextBlock>(root), b => b.Text == older);
			Assert.Single(Descendants<Button>(root), b => b.IsDefault).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
			Assert.True(closed);
		}
		finally { GlimbarLocalization.SetLanguage(previous); }
	});

	[Fact]
	public void AboutCardKeepsTheNameOnOneLineAndVersionActionsInsideTheCard() => RunSta(() =>
	{
		string previous = GlimbarLocalization.CurrentLanguage.Code;
		try
		{
			foreach (var (language, version, kind) in new[] { ("zh-Hans", "1.4.1", "Installed"), ("en", "1.4.2-beta.10", "Development build") })
			{
				GlimbarLocalization.SetLanguage(language);
				using var services = new WindowServiceComposition();
				var card = services.Settings.BuildAboutHero(version, kind);
				var root = new StackPanel { Children = { card } };
				var texts = Descendants<TextBlock>(card).ToArray();
				var title = Assert.Single(texts, text => text.Text == GlimbarLocalization.Translate("Glimbar"));
				Assert.Contains(texts, text => text.Text == "v" + version);
				Assert.Contains(texts, text => text.Text == GlimbarLocalization.Translate(kind));
				var copy = Assert.Single(Descendants<Button>(card));
				foreach (int width in new[] { 254, 478, 254 })
				{
					var size = new Size(width, 740);
					root.Measure(size);
					root.Arrange(new Rect(size));
					root.UpdateLayout();
					Assert.InRange(title.ActualHeight, title.FontSize, title.FontSize * 1.6);
					Assert.All(texts.Cast<FrameworkElement>().Append(copy), item =>
					{
						var x = item.TranslatePoint(new Point(), card).X;
						Assert.True(item.ActualWidth > 0 && x >= card.Padding.Left && x + item.ActualWidth <= width - card.Padding.Right);
					});
				}
			}
		}
		finally { GlimbarLocalization.SetLanguage(previous); }
	});

	[Fact]
	public void PreviousSectionLinksOpenTheNewOwnersWithoutChangingSettings() => RunSta(() =>
	{
		using var services = new WindowServiceComposition();
		foreach (var (page, section, title) in new[]
		{
			("Taskbar", "Task view & gestures", "Touchpad gestures"),
			("Island", "Live activities", "Activity manager"),
			("Appearance", "Shape and size", "Hidden until hover")
		})
		{
			services.Settings.PendingSettingsTarget = (page, section);
			var root = services.Settings.BuildGeneralSettingsPage(new AppSettings(), Context(), _ => Assert.Fail());
			Assert.Contains(Descendants<ToggleSwitch>(root),
				toggle => AutomationProperties.GetName(toggle) == GlimbarLocalization.Translate(title));
		}
	});

	[Fact]
	public void ClearDockKeepsTheIslandAndMenuSettingsIndependent() => RunSta(() =>
	{
		using var services = new WindowServiceComposition();
		var settings = new AppSettings { CustomTaskbar = true, MacMenuBar = true, Surface = "graphite", ReduceMotion = true };
		services.Settings.PendingSettingsTarget = ("Taskbar", "");
		var root = services.Settings.BuildGeneralSettingsPage(settings, Context(), edit => settings = edit(settings));
		var clear = Assert.Single(Descendants<ToggleButton>(root), t => t.Tag as string == "transparent");
		clear.IsChecked = true;
		Assert.Equal("transparent", settings.TaskbarSurface);
		Assert.Equal("graphite", settings.Surface);
		Assert.False(settings.MenuBarTransparent);
		var dock = Assert.Single(Descendants<ToggleSwitch>(root), t =>
			AutomationProperties.GetName(t) == GlimbarLocalization.Translate("Show Launchpad in the Dock"));
		dock.IsChecked = true;
		Assert.True(settings.ShowLaunchpadButton);
		Assert.False(settings.LaunchpadOnTaskbar);
	});

	[Fact]
	public void ReopeningMenuBarDuringCollapseKeepsItsSettingsVisible() => RunSta(() =>
	{
		using var services = new WindowServiceComposition();
		using var source = new HwndSource(new HwndSourceParameters("Menu bar") { WindowStyle = 0, Width = 800, Height = 740 });
		var settings = new AppSettings { CustomTaskbar = true, MacMenuBar = true, ReduceMotion = false };
		services.Settings.PendingSettingsTarget = ("MenuBar", "");
		var root = services.Settings.BuildGeneralSettingsPage(settings, Context(), edit => settings = edit(settings));
		source.RootVisual = root;
		root.Dispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(() => { }));
		var toggle = Assert.Single(Descendants<ToggleSwitch>(root),
			item => AutomationProperties.GetName(item) == GlimbarLocalization.Translate("Enable menu bar"));
		var link = Assert.Single(Descendants<Button>(root),
			item => AutomationProperties.GetName(item) == GlimbarLocalization.Translate("Status icons"));
		Assert.True(link.IsVisible);
		toggle.IsChecked = false;
		var section = Assert.Single(Descendants<StackPanel>(root), panel => panel.HasAnimatedProperties && Descendants<Button>(panel).Contains(link));
		toggle.IsChecked = true;
		var frame = new DispatcherFrame();
		var timeout = Stopwatch.StartNew();
		var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
		timer.Tick += (_, _) => frame.Continue = section.HasAnimatedProperties && timeout.ElapsedMilliseconds < 3000;
		timer.Start();
		Dispatcher.PushFrame(frame);
		timer.Stop();
		root.UpdateLayout();
		Assert.False(section.HasAnimatedProperties);
		Assert.True(settings.MacMenuBar && link.IsVisible && section.ActualHeight > 0);
	});

	[Fact]
	public void GeneralOpensWithoutConstructingOtherPages() => RunSta(() =>
	{
		using var services = new WindowServiceComposition();
		int otherPages = 0, probes = 0;
		var context = Context() with
		{
			HasFpsPermission = () => { Interlocked.Increment(ref probes); return false; },
			HotkeyRegistrations = () => { otherPages++; return new Dictionary<string, Glimbar.Services.Integrations.HotkeyRegistrationResult>(); }
		};
		var size = new Size(800, 740);
		var settings = new AppSettings();
		Button? general = null;
		Button General(DependencyObject root) => Assert.Single(Descendants<Button>(root),
			b => AutomationProperties.GetName(b) == GlimbarLocalization.Translate("General"));
		double[] times = new double[6];
		for (int i = 0; i < times.Length; i++)
		{
			var clock = Stopwatch.StartNew();
			var root = services.Settings.BuildGeneralSettingsPage(settings, context, _ => { });
			root.Measure(size);
			root.Arrange(new Rect(size));
			root.UpdateLayout();
			times[i] = clock.Elapsed.TotalMilliseconds;
			general ??= General(root);
			Assert.Same(general, General(root));
			Assert.Single(Descendants<TextBox>(root), t => AutomationProperties.GetName(t) == GlimbarLocalization.Translate("Search settings"));
		}
		var scaled = services.Settings.BuildGeneralSettingsPage(settings with { WindowTextSize = 1.75 }, context, _ => { });
		Assert.NotSame(general, General(scaled));
		output.WriteLine($"800x740 build + layout: first {times[0]:F1} ms; warm median {times.Skip(1).Order().ElementAt(2):F1} ms");
		Assert.Equal(0, otherPages);
		Assert.Equal(0, probes);
	});

	[Fact]
	public void TypeAheadDiscardsOldResultsAndNavigatesToHighlightedSettingOffscreen() => RunSta(() =>
	{
		using var services = new WindowServiceComposition();
		int builds = 0, probes = 0;
		var context = Context() with
		{
			HasFpsPermission = () => { Interlocked.Increment(ref probes); return false; },
			HotkeyRegistrations = () => { builds++; return new Dictionary<string, Glimbar.Services.Integrations.HotkeyRegistrationResult>(); },
			CommitImport = (_, _) => null
		};
		var settings = new AppSettings { ReduceMotion = true, MenuBarCoexistence = "compact" };
		var root = services.Settings.BuildGeneralSettingsPage(settings, context, edit => settings = edit(settings));
		var size = new Size(800, 500);
		void Layout()
		{
			root.Measure(size);
			root.Arrange(new Rect(size));
			root.UpdateLayout();
			root.Dispatcher.Invoke(DispatcherPriority.ContextIdle, new Action(() => { }));
			root.UpdateLayout();
		}
		Layout();
		var box = Assert.Single(Descendants<TextBox>(root), t => AutomationProperties.GetName(t) == GlimbarLocalization.Translate("Search settings"));
		var viewer = Assert.Single(Descendants<ScrollViewer>(root), scroller => scroller.Content is StackPanel);
		IEnumerable<Button> Results() => Descendants<Button>(viewer).Where(b => b.Tag is SettingsWindowService.SearchEntry);
		void Query(string query)
		{
			var frame = new DispatcherFrame();
			var property = DependencyPropertyDescriptor.FromProperty(ContentControl.ContentProperty, typeof(ScrollViewer));
			void OnChanged(object? sender, EventArgs args) { if (Results().Any()) frame.Continue = false; }
			property.AddValueChanged(viewer, OnChanged);
			var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
			timeout.Tick += (_, _) => frame.Continue = false;
			timeout.Start();
			box.Text = query;
			Dispatcher.PushFrame(frame);
			timeout.Stop();
			property.RemoveValueChanged(viewer, OnChanged);
			Layout();
			Assert.NotEmpty(Results());
		}
		static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		box.Text = "ctrl";
		Query("导入配置");
		Assert.Equal(1, probes);
		Assert.Equal(0, builds);
		Click(Results().First());
		Layout();
		Assert.Empty(box.Text);
		var label = Assert.Single(Descendants<TextBlock>(viewer), item => item.Text == GlimbarLocalization.Translate("Import settings"));
		var row = Assert.IsType<Grid>(Assert.IsType<StackPanel>(label.Parent).Parent);
		Assert.NotNull(row.Background);
		Assert.True(viewer.VerticalOffset > 0);
		Assert.InRange(row.TranslatePoint(new Point(), viewer).Y, 0, viewer.ViewportHeight);
		Query("a");
		Assert.Equal(40, Results().Count());
		Click(Assert.Single(Descendants<Button>(viewer), button => button.Content as string == GlimbarLocalization.Translate("More results")));
		Layout();
		Assert.True(Results().Count() > 40);
		Query("Ctrl+Alt+P");
		Click(Results().First());
		Layout();
		Assert.Equal(1, builds);
		Assert.Equal(1, probes);
		foreach (var (query, expected) in new[] { ("Smart scenes", "Smart scenes"), ("Day preset", "Day preset"),
			("Night preset", "Night preset"), ("Day starts", "Switch by time"), ("Appearance presets", "Appearance presets"),
			("Pet name", "When resting, show"), ("Show music while hidden", "Hidden until hover"),
			("Show weekday", "Enable menu bar"), ("精简共存", "With Windows taskbar") })
		{
			Query(query);
			Click(Results().First());
			Layout();
			var text = Assert.Single(Descendants<TextBlock>(viewer), block =>
				block.Text.Equals(GlimbarLocalization.Translate(expected), StringComparison.OrdinalIgnoreCase));
			if (expected == "Appearance presets") Assert.NotNull(text.Background);
			else Assert.NotNull(Assert.IsType<Grid>(Assert.IsType<StackPanel>(text.Parent).Parent).Background);
			Assert.InRange(text.TranslatePoint(new Point(), viewer).Y, 0, viewer.ViewportHeight);
		}
		Assert.False(settings.MacMenuBar);
		Assert.Single(Descendants<ToggleSwitch>(viewer), item =>
			AutomationProperties.GetName(item) == GlimbarLocalization.Translate("Enable menu bar")).IsChecked = true;
		Query("Show weekday");
		Click(Results().First());
		Layout();
		var mode = Assert.Single(Descendants<TextBlock>(viewer), block => block.Text == GlimbarLocalization.Translate("With Windows taskbar"));
		Assert.NotNull(Assert.IsType<Grid>(Assert.IsType<StackPanel>(mode.Parent).Parent).Background);
		Assert.True(settings.MacMenuBar && settings.CompactMenuBar);
	});

	[Fact]
	public void SceneAndVolumeSwitchesAndScheduledLooksApplyWithoutReplacingOtherPreferences() => RunSta(() =>
	{
		using var services = new WindowServiceComposition();
		var settings = AppSettings.ParseStoredJson("{}")! with { Surface = "pureblack", CustomTaskbar = true, ReduceMotion = true };
		FrameworkElement Page(string id)
		{
			services.Settings.PendingSettingsTarget = (id, "");
			return services.Settings.BuildGeneralSettingsPage(settings, Context(), change => settings = change(settings));
		}
		var root = Page("Island");
		T Named<T>(string name) where T : DependencyObject => Assert.Single(Descendants<T>(root),
			item => AutomationProperties.GetName(item) == GlimbarLocalization.Translate(name));
		void Choose(string name, string key)
		{
			var combo = Named<ComboBox>(name);
			combo.SelectedItem = Assert.Single(combo.Items.OfType<ComboBoxItem>(), option => option.Tag as string == key);
		}
		void Click(string label, int index) => Descendants<Button>(root)
			.Where(b => b.Content as string == GlimbarLocalization.Translate(label)).ElementAt(index)
			.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		Choose("Smart scenes", "auto");
		Assert.Equal("auto", settings.SceneMode);
		root = Page("Activities");
		Named<ToggleSwitch>("Switch to headphones automatically").IsChecked = true;
		root = Page("Taskbar");
		Named<ToggleSwitch>("Per-app volume").IsChecked = true;
		Assert.True(settings.AppVolumeEnabled);
		Assert.False(settings.TaskbarWheelSwitchWindows);
		Named<ToggleSwitch>("Scroll to switch windows").IsChecked = true;
		root = Page("Appearance");
		Assert.False(Named<ToggleSwitch>("Switch by time").IsEnabled);
		Click("Save look", 0);
		settings = settings with { TaskbarScale = 110 };
		root = Page("Appearance");
		Click("Save look", 1);
		root = Page("Appearance");
		Click("Apply look", 0);
		Assert.Equal(100, settings.TaskbarScale);
		Named<ToggleSwitch>("Switch by time").IsChecked = true;
		root = Page("Appearance");
		Choose("Night starts", "21");
		Assert.True(settings.ScheduleAppearance);
		Assert.Equal(110, settings.AppearanceAt(21)!.TaskbarScale);
		Assert.Equal(100, settings.AppearanceAt(20)!.TaskbarScale);
		Assert.True(settings.AppVolumeEnabled && settings.TaskbarWheelSwitchWindows && settings.AutoSwitchHeadphones);
		Assert.Equal("auto", settings.SceneMode);
	});

	[Fact]
	public void ImportReviewExplainsWhenEnablingTheMenuWillAutoHideWindows() => RunSta(() =>
	{
		using var services = new WindowServiceComposition();
		var original = new AppSettings();
		using var file = new System.IO.MemoryStream(AppSettings.Transfer.Export(original with { MacMenuBar = true, MenuBarTrayLimit = 3 }));
		var preview = AppSettings.Transfer.Preview(original, file);
		var review = services.Settings.BuildImportReview(preview, () => Assert.Fail(), () => { });
		Assert.Contains(Descendants<TextBlock>(review), text => text.Text == GlimbarLocalization.Translate("No limit") + " → 3");
		Assert.Contains(Descendants<TextBlock>(review), text => text.Text == GlimbarLocalization.Translate(
			"Auto-hide the Windows taskbar while the menu bar is on. Point to the bottom edge to reveal it."));
	});

	[Fact]
	public void ImportReviewRendersTheDeltaAndRequiresExplicitConfirmation() => RunSta(() =>
	{
		using var services = new WindowServiceComposition();
		var original = new AppSettings { NoteText = "must stay private" };
		using var file = new System.IO.MemoryStream(AppSettings.Transfer.Export(original with
		{
			Size = 110, Language = "zh-Hans", ReduceMotion = false, Motion = "fluid", TimeFormat = "24h", MenuBarCoexistence = "compact",
			Accent = "system", TopGap = 20, WindowTextSize = 1.3, TaskbarClockSeconds = true, Shape = IslandShape.Notch
		}));
		var preview = AppSettings.Transfer.Preview(original, file);
		bool applied = false, cancelled = false;
		var review = services.Settings.BuildImportReview(preview, () => applied = true, () => cancelled = true);
		review.Background = new SolidColorBrush(Color.FromRgb(28, 28, 30));
		review.Measure(new Size(400, 360));
		review.Arrange(new Rect(0, 0, 400, 360));
		review.UpdateLayout();
		var image = new RenderTargetBitmap(400, 360, 96, 96, PixelFormats.Pbgra32);
		image.Render(review);
		var pixels = new int[400 * 360];
		image.CopyPixels(pixels, 400 * 4, 0);
		Assert.True(pixels.Count(pixel => pixel != pixels[^1]) > 100);
		var labels = Descendants<TextBlock>(review).Select(label => label.Text).ToArray();
		Assert.Contains(labels, text => text.Contains("100") && text.Contains('→') && text.Contains("110"));
		Assert.Contains(labels, text => text.EndsWith(GlimbarLocalization.Translate("Windows accent")));
		Assert.Contains(labels, text => text.StartsWith(GlimbarLocalization.Translate("Smart")) && text.EndsWith(GlimbarLocalization.Translate("Compact")));
		Assert.Contains(labels, text => text.StartsWith(GlimbarLocalization.Translate("System")) && text.EndsWith(GlimbarLocalization.Translate("24-hour")));
		Assert.DoesNotContain(labels, text => text.Contains(original.NoteText));
		Assert.False(applied);
		void Click(string title) => Assert.Single(Descendants<Button>(review), b => b.Content as string == GlimbarLocalization.Translate(title))
			.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		Click("Cancel");
		Assert.True(cancelled);
		Assert.False(applied);
		Click("Apply changes");
		Assert.True(applied);
	});

	private static SettingsContext Context() => new(false, () => false, _ => default, 1, () => false, () => false, () => false);

	private static IEnumerable<T> Descendants<T>(DependencyObject root)
	{
		foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
		{
			if (child is T match) yield return match;
			foreach (var nested in Descendants<T>(child)) yield return nested;
		}
	}

	private static void RunSta(Action check)
	{
		ExceptionDispatchInfo? failure = null;
		Thread thread = new(() =>
		{
			SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
			try { check(); }
			catch (Exception error) { failure = ExceptionDispatchInfo.Capture(error); }
			finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
		});
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		Assert.True(thread.Join(15000));
		failure?.Throw();
	}
}
