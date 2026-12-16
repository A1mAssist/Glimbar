using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Security;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Services.Integrations;
using Glimbar.Widgets;
using Glimbar.Windowing;

namespace Glimbar.Tests;

[CollectionDefinition(nameof(SettingsWindowTests), DisableParallelization = true)]
public sealed class SettingsWindowCollection;

[Collection(nameof(SettingsWindowTests))]
public sealed class SettingsWindowTests(Xunit.Abstractions.ITestOutputHelper output)
{
	internal static void WaitForSearch(ScrollViewer viewer, bool settleResults = true)
	{
		object previous = viewer.Content;
		var frame = new DispatcherFrame();
		var content = DependencyPropertyDescriptor.FromProperty(ContentControl.ContentProperty, viewer.GetType());
		void Stop(object? sender, EventArgs args) => frame.Continue = false;
		var timeout = new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Normal, Stop, viewer.Dispatcher);
		content.AddValueChanged(viewer, Stop);
		try { Dispatcher.PushFrame(frame); }
		finally
		{
			timeout.Stop();
			content.RemoveValueChanged(viewer, Stop);
		}
		Assert.NotSame(previous, viewer.Content);
		if (settleResults)
			viewer.Dispatcher.Invoke(static () => { }, DispatcherPriority.ApplicationIdle);
	}

	[Fact]
	public async Task ClosingSettingsDoesNotAskAnotherGlimbarThreadForItsWindowTitle()
	{
		const int getTextLength = 0x000E;
		var ready = new TaskCompletionSource<HwndSource>(TaskCreationOptions.RunContinuationsAsynchronously);
		int titleRequests = 0;
		var thread = new Thread(() =>
		{
			using var source = new HwndSource(new HwndSourceParameters("Busy overlay", 1, 1) { WindowStyle = 0 });
			source.AddHook((nint hwnd, int message, nint wParam, nint lParam, ref bool handled) =>
			{
				if (message == getTextLength)
				{
					Interlocked.Increment(ref titleRequests);
					Thread.Sleep(1000);
				}
				return 0;
			});
			ready.SetResult(source);
			Dispatcher.Run();
		}) { IsBackground = true };
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		var overlay = await ready.Task.WaitAsync(TimeSpan.FromSeconds(5));
		try
		{
			var describe = typeof(SettingsFocusRestorer).GetMethod("DescribeWindow", BindingFlags.NonPublic | BindingFlags.Static)!
				.CreateDelegate<Func<nint, WindowLook>>();
			Assert.True(describe(overlay.Handle).Own);
			Assert.Equal(0, Volatile.Read(ref titleRequests));
		}
		finally
		{
			overlay.Dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
			Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
		}
	}

	// The production window caches controls and brushes. Exercise all transitions on the same STA.
	[Fact]
	public void SettingsWindow_NavigatesAndCommitsEditsWithoutChangingSystemPreferences()
	{
		ExceptionDispatchInfo? failure = null;
		var thread = new Thread(() =>
		{
			try
			{
				CheckNarrowSettingRowLayout();
				string language = GlimbarLocalization.CurrentLanguage.Code;
				var log = AppLogger.Sink;
				try
				{
					AppLogger.Sink = _ => { };
					GlimbarLocalization.SetLanguage("en");
					SettingsView.CheckStartupFeedback();
					var window = new SettingsView();
					window.CheckNavigationAndSearch();
					window.CheckOverlaySwitches();
					window.CheckTaskbarAndStreaming();
					window.CheckWallpaperReset();
					window.CheckMonitorAndNotifications();
					using var source = new HwndSource(new HwndSourceParameters("Glimbar editor events", 40, 30) { WindowStyle = 0 });
					window.CheckHotkeyEdits(source);
					SettingsView.CheckHotkeyNavigation(source);
					SettingsView.CheckTextEditors(source);
					SettingsView.CheckTourNavigation(source);
					SettingsView.CheckEqualSnippets();
					SettingsView.CheckTodoCapacity(source);
					SettingsView.CheckExtensionEditor(source);
					SettingsView.CheckWelcomeNavigation(source);
					SettingsView.CheckWelcomeLanguageChange();
					SettingsView.CheckLanguageSelection();
					SettingsView.CheckSettingsClose(output);
				}
				finally
				{
					GlimbarLocalization.SetLanguage(language);
					AppLogger.Sink = log;
				}
			}
			catch (Exception exception)
			{
				failure = ExceptionDispatchInfo.Capture(exception);
			}
			finally
			{
				Dispatcher.CurrentDispatcher.InvokeShutdown();
			}
		})
		{ IsBackground = true };
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		Assert.True(thread.Join(TimeSpan.FromSeconds(45)), "Settings layout did not finish on the UI thread.");
		failure?.Throw();
	}

	private static void CheckNarrowSettingRowLayout()
	{
		var row = new Grid();
		row.ColumnDefinitions.Add(new ColumnDefinition());
		row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
		row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
		var label = new TextBlock { Text = "A long settings label" };
		var control = new Border
		{
			Width = 280,
			Child = new TextBox { Width = 280, Tag = "shrink-when-stacked" }
		};
		row.Children.Add(label);
		row.Children.Add(control);
		SettingsRowLayout.Attach(row, label, control);

		row.Measure(new Size(120, double.PositiveInfinity));
		row.Arrange(new Rect(0, 0, 120, row.DesiredSize.Height));
		row.UpdateLayout();
		Assert.Equal(1, Grid.GetRow(control));
		Assert.True(control.Child is FrameworkElement part && part.Width >= 0);

		row.Measure(new Size(720, double.PositiveInfinity));
		row.Arrange(new Rect(0, 0, 720, row.DesiredSize.Height));
		row.UpdateLayout();
		Assert.Equal(0, Grid.GetRow(control));
		Assert.Equal(1, Grid.GetColumn(control));
		Assert.Equal(280, control.Width);
	}

	private sealed class SettingsView
	{
		private const string DisconnectedScreen = "offline-monitor-42";
		private readonly DockPanel _root;
		private readonly Dictionary<string, Button> _pages;
		private readonly TextBox _search;
		private readonly WheelScrollViewer _viewer;
		private readonly Border _preview;
		private int _commits;
		private AppSettings _saved = new()
		{
			GamerOverlay = false,
			GameStripEverywhere = false,
			GameStripFullscreen = false,
			Monitor = DisconnectedScreen,
			AllMonitors = false,
			CustomTaskbar = false,
			TaskbarDock = false,
			ObsEnabled = false,
			ObsAuto = true,
			MirrorNotifications = true
		};

		private static SettingsContext CreateContext() => new(
				isPackaged: false, notificationsAllowed: false,
				isStartupEnabled: () => false, setStartup: enabled => new(true, enabled), monitorCount: 2,
				hasFpsPermission: () => false, isFpsGroupMember: () => false, grantFpsPermission: () => false);

		public static void CheckSettingsClose(Xunit.Abstractions.ITestOutputHelper output)
		{
			const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
			var host = typeof(IslandWindowHost);
			var appearance = host.GetMethod("GetSettingsAppearance", flags)!;
			var createShell = host.GetMethod("CreateSettingsWindowShell", flags)!;
			var settings = new AppSettings { CustomTaskbar = true, Language = "zh-Hans", FocusMinutes = 25 };
			GlimbarLocalization.SetLanguage(settings.Language);
			var context = CreateContext();
			FrameworkElement BuildPage(AppSettings? snapshot = null) => IslandWindowHost.BuildGeneralSettingsPage(snapshot ?? settings, context, edit => settings = edit(settings));
			var page = BuildPage();
			var (window, content) = ((Window, ContentControl))createShell.Invoke(null, [appearance.Invoke(null, null)])!;
			window.WindowStartupLocation = WindowStartupLocation.Manual;
			window.Left = window.Top = -10000;
			window.ShowActivated = false;
			window.ShowInTaskbar = false;
			bool animations = LiquidMorphController.AnimationsEnabled;
			LiquidMorphController.AnimationsEnabled = false;
			try
			{
				if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_SETTINGS_HANDBACK") == "always")
				{
					var handback = host.GetMethod("LogSettingsPageMetrics", flags)!.CreateDelegate<Action<string>>();
					foreach (bool trim in new[] {false, true, false, true, false, true, false})
					{
						var stopwatch = Stopwatch.StartNew();
						ProcessMemoryReader.TryReadCurrent(out var before);
						content.Content = BuildPage();
						if (trim) handback("built");
						window.Show();
						window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
						if (trim) handback("drawn");
						Click(Find<Button>(content).Single(button => AutomationProperties.GetName(button) == GlimbarLocalization.Translate("Close")));
						window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
						ProcessMemoryReader.TryReadCurrent(out var after);
						output.WriteLine($"trim={trim} reopen+close={stopwatch.ElapsedMilliseconds}ms page faults={after.PageFaultCount - before.PageFaultCount}");
					}
					page = BuildPage();
				}
				var snapshotBeforeEdit = settings;
				for (int i = 0; i < 4; i++)
				{
					TaskCompletionSource<bool>? release = null;
					TaskCompletionSource? started = null;
					if (i is 1 or 2)
					{
						// Hold the index warmup started by the page build; search waits on this same worker.
						started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
						release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
						context.HasFpsPermission = () =>
						{
							started.TrySetResult();
							return release.Task.WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
						};
					}
					content.Content = i == 0 ? page : BuildPage(i == 3 ? snapshotBeforeEdit : settings);
					Assert.Null(host.GetField("_settingsCloseTimer", flags)!.GetValue(null));
					Button? save = null;
					Window? previous = null;
					if (i == 3)
					{
						// Swap just started. Close before either ContentRendered or its timeout.
						previous = new Window { Left = -10000, Top = -10000, Width = 40, Height = 40, ShowInTaskbar = false, ShowActivated = false };
						previous.Show();
						var stateType = host.GetNestedType("SettingsWindowState", BindingFlags.NonPublic)!;
						var state = Activator.CreateInstance(stateType, window, Stopwatch.StartNew(), true);
						stateType.GetMethod("WaitForReplacement", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(state, [previous]);
					}
					window.Show();
					if (i != 3)
						PumpUntil(() => window.IsLoaded && window.IsVisible);
					if (i == 0)
					{
						Click(Find<Button>(content).Single(button => AutomationProperties.GetName(button) == GlimbarLocalization.Translate("Advanced")));
						Assert.DoesNotContain(Find<TextBlock>(content), text => text.Text == GlimbarLocalization.Translate("Footprint"));
						Assert.DoesNotContain(Find<Button>(content), button => Equals(button.Content, GlimbarLocalization.Translate("Copy as image")));
						var input = Find<TextBox>(content).Single(box => AutomationProperties.GetName(box) == "搜索设置");
						var viewer = Find<WheelScrollViewer>(((DockPanel)content.Content).Children[2]).First();
						var source = (HwndSource)PresentationSource.FromVisual(input)!;
						input.Text = "保存报告";
						WaitForSearch(viewer);
						var oldResult = Assert.Single(Find<Button>(viewer));
						Assert.Contains("高级", AutomationProperties.GetName(oldResult));
						Assert.NotEmpty(AutomationProperties.GetHelpText(oldResult));
						input.Text = "复制为图片";
						WaitForSearch(viewer);
						Assert.Empty(Find<Button>(viewer));
						Assert.Contains(Find<TextBlock>(viewer), label => label.Text == GlimbarLocalization.TranslateFormat("Nothing matches “{0}”", input.Text));
						Assert.Equal("复制为图片", input.Text);
						input.Text = "游戏";
						Assert.True(Press(input, source, Key.Escape, preview: true).Handled);
						Assert.Empty(input.Text);
						Assert.True(window.IsVisible);
					}
					if (i == 1)
					{
						Click(Find<Button>(content).Single(button => AutomationProperties.GetName(button) == GlimbarLocalization.Translate("Appearance")));
						string note = WindowCaptureService.IsWindowCaptureEnabled() ? "截图、录屏、直播" : "用 PrtScn";
						PumpUntil(() => Find<TextBlock>(content).Any(label => label.Text.StartsWith(note) && label.IsVisible));
					}
					if (i >= 2)
					{
						Click(Find<Button>(content).Single(button => AutomationProperties.GetName(button) == GlimbarLocalization.Translate("Widgets")));
						var row = Find<Grid>(content).Single(grid => grid.Children.Count == 2 && grid.Children[0] is StackPanel header
							&& header.Children.Count > 0 && header.Children[0] is TextBlock title && title.Text == GlimbarLocalization.Translate("Focus minutes"));
						var focus = Find<TextBox>(row).Single();
						if (i == 2)
						{
							save = Find<Button>(row).Single();
							focus.Text = "37";
						}
						else Assert.Equal("37", focus.Text);
					}
					if (i != 3)
						window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
					if (started != null)
					{
						// Hold the worker across close. The assertion must not depend on how fast it builds the index.
						var search = Find<TextBox>(content).Single(box => AutomationProperties.GetName(box) == GlimbarLocalization.Translate("Search settings"));
						search.Text = "设置";
						PumpUntil(() => started.Task.IsCompleted);
						Assert.Contains(Find<TextBlock>(content), label => label.Text == GlimbarLocalization.Translate("Searching…"));
					}
					if (i == 2)
						Assert.True(Win32NativeApi.PostMessage(new WindowInteropHelper(window).Handle, 0x10, 0, 0));
					else
						Click(Find<Button>(content).Single(button => AutomationProperties.GetName(button) == GlimbarLocalization.Translate("Close")));
					PumpUntil(() => !window.IsVisible);
					release?.TrySetResult(false);
					Assert.Null(content.Content);
					if (save != null) Assert.False(Assert.IsType<DispatcherTimer>(save.Tag).IsEnabled);
					Assert.Null(host.GetField("_pendingSettingsSearch", flags)!.GetValue(null));
					Assert.Empty((System.Collections.IEnumerable)host.GetField("_settingsSearchEntries", flags)!.GetValue(null)!);
					window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
					Assert.False(window.IsVisible);
					if (i >= 2)
						Assert.Equal(37, settings.FocusMinutes);
					if (previous != null)
						Assert.Equal(0, new WindowInteropHelper(previous).Handle);
				}
				// Exercise the App's secondary destinations on the reused, non-activating shell.
				var requests = new List<string>();
				context = CreateContext() with { RunCaptureAction = action =>
				{
					Assert.Equal(WindowState.Minimized, window.WindowState);
					requests.Add(action);
				} };
				foreach (var (id, section) in new[]
				{
					("Streaming", "OBS Studio"), ("Web workspace", "Browser extensions"),
					("Gaming", "Hardware monitoring"), ("Online widgets", "Website checks"),
					("Wallpaper", "Live wallpaper"), ("Capture center", "Capture library")
				})
				{
					IslandWindowHost.PendingSettingsTarget = (id, section);
					var root = (DockPanel)BuildPage();
					Assert.Null(IslandWindowHost.PendingSettingsTarget);
					content.Content = root;
					window.Show();
					window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
					var viewer = Find<WheelScrollViewer>(root.Children[2]).First();
					var heading = ((StackPanel)viewer.Content).Children.OfType<TextBlock>()
						.Single(item => item.Text == GlimbarLocalization.Translate(section).ToUpperInvariant());
					double y = heading.TransformToAncestor(viewer).Transform(new Point()).Y;
					Assert.InRange(y, -1, viewer.ViewportHeight - heading.ActualHeight);
					Assert.Equal(FontWeights.SemiBold, Find<Button>(root.Children[1]).Single(button => AutomationProperties.GetName(button) == "扩展").FontWeight);
					if (id == "Capture center")
						Click(Find<Button>(viewer).Single(button => Equals(button.Content, "截图")));
					Click(Find<Button>(root.Children[0]).Single(button => AutomationProperties.GetName(button) == GlimbarLocalization.Translate("Close")));
					PumpUntil(() => !window.IsVisible);
					Assert.Null(content.Content);
				}
				Assert.Equal(IslandActionCatalog.Screenshot, Assert.Single(requests));
				host.GetMethod("ScheduleSettingsClose", flags)!.Invoke(null, [TimeSpan.FromMilliseconds(1)]);
				PumpUntil(() => host.GetField("_settingsWindow", flags)!.GetValue(null) is null);
				Assert.Equal(0, new WindowInteropHelper(window).Handle);
			}
			finally
			{
				LiquidMorphController.AnimationsEnabled = animations;
				if (host.GetField("_settingsWindow", flags)!.GetValue(null) == window)
				{
					host.GetMethod("CloseSettingsWindowShell", flags)!.Invoke(null, [window]);
					host.GetMethod("ReleaseSettingsContent", flags)!.Invoke(null, null);
				}
			}
		}

		public SettingsView(string language = "auto", SettingsContext? context = null)
		{
			_saved.Language = language;
			_root = (DockPanel)IslandWindowHost.BuildGeneralSettingsPage(_saved, context ?? CreateContext(), transform =>
			{
				_saved = transform(_saved);
				_commits++;
			});
			// The production window normally paints the surface behind this transparent page.
			var surface = ThemePalette.Resolve(_saved.Surface, _saved.Accent).Pill;
			_root.Background = new SolidColorBrush(Color.FromRgb(surface.Red, surface.Green, surface.Blue));
			var sidebar = _root.Children[1];
			_pages = Find<Button>(sidebar).ToDictionary(button => AutomationProperties.GetName(button));
			_search = Find<TextBox>(sidebar).Single();
			var body = (DockPanel)_root.Children[2];
			_preview = (Border)body.Children[0];
			_viewer = Find<WheelScrollViewer>(body.Children[1]).First();
		}

		private static void CheckLanguageOptions(ComboBox menu, string automaticLabel)
		{
			var items = menu.Items.Cast<ComboBoxItem>().ToArray();
			Assert.Equal(new[] { "auto", "en", "zh-Hans" }, items.Select(item => (string)item.Tag));
			Assert.Equal(new[] { automaticLabel, "English", "简体中文" }, items.Select(item => (string)item.Content));
		}

		public static void CheckLanguageSelection()
		{
			var english = new SettingsView();
			english.CheckAccessibleControls(false);
			english.Select("General");
			var menu = Assert.Single(Find<ComboBox>(english.Row("Language")));
			CheckLanguageOptions(menu, "Same as Windows");
			Assert.Equal(0, menu.SelectedIndex);
			menu.SelectedIndex = 2;
			Assert.Equal("zh-Hans", english._saved.Language);
			Assert.Equal("zh-Hans", GlimbarLocalization.CurrentLanguage.Code);

			var chinese = new SettingsView(english._saved.Language);
			chinese.CheckAccessibleControls(true);
			chinese.Select("常规");
			menu = Assert.Single(Find<ComboBox>(chinese.Row("语言")));
			CheckLanguageOptions(menu, "与 Windows 相同");
			Assert.Equal(2, menu.SelectedIndex);
			chinese.SavePreview("settings-zh-Hans.png");
			chinese.Select("关于");
			Assert.Equal("复制版本号", Assert.Single(Find<Button>(chinese._viewer)).Content);
			Assert.Single(Find<TextBlock>(chinese._viewer), text => text.Text == "关于");
			Assert.IsType<BitmapImage>(Assert.Single(Find<System.Windows.Controls.Image>(chinese._viewer)).Source);
			chinese.SavePreview("about-zh-Hans.png");
			chinese.Select("高级");
			Assert.Equal(new[] { "保存报告" }, Find<Button>(chinese._viewer).Select(button => button.Content as string));
			Assert.DoesNotContain(Find<TextBlock>(chinese._viewer), text => text.Text == "资源占用");
			chinese.SavePreview("advanced-zh-Hans.png");
			chinese._search.Text = "玻璃";
			WaitForSearch(chinese._viewer);
			Assert.NotEmpty(Find<Button>(chinese._viewer));
			chinese._root.UpdateLayout();
			chinese.SavePreview("search-zh-Hans.png");
			chinese.Select("常规");
			menu.SelectedIndex = 1;
			Assert.Equal("en", chinese._saved.Language);
			Assert.Equal("en", GlimbarLocalization.CurrentLanguage.Code);
		}

		private void CheckAccessibleControls(bool chinese)
		{
			string search = chinese ? "搜索设置" : "Search settings";
			var searchPeer = UIElementAutomationPeer.CreatePeerForElement(_search);
			Assert.Equal(search, searchPeer.GetName());
			_search.Text = "Glimbar";
			Assert.Equal(search, searchPeer.GetName());
			_search.Clear();
			Select(chinese ? "常规" : "General");
			string startup = chinese ? "开机自启动" : "Run at startup";
			var togglePeer = UIElementAutomationPeer.CreatePeerForElement(Switch(startup));
			Assert.Equal(startup, togglePeer.GetName());
			Assert.Equal(ToggleState.Off, Assert.IsAssignableFrom<IToggleProvider>(togglePeer.GetPattern(PatternInterface.Toggle)).ToggleState);
			string language = chinese ? "语言" : "Language";
			Assert.Equal(language, UIElementAutomationPeer.CreatePeerForElement(Find<ComboBox>(Row(language)).Single()).GetName());
			Select(chinese ? "外观" : "Appearance");
			string size = chinese ? "大小" : "Size";
			var slider = Find<CompactSlider>(Row(size)).Single();
			var peer = UIElementAutomationPeer.CreatePeerForElement(slider);
			Assert.Equal(size, peer.GetName());
			Assert.Equal($"{slider.Value}%", peer.GetItemStatus());
			var range = Assert.IsAssignableFrom<IRangeValueProvider>(peer.GetPattern(PatternInterface.RangeValue));
			range.SetValue(range.Minimum + 1);
			Assert.Equal($"{range.Minimum + 1}%", peer.GetItemStatus());
			Assert.Contains(Find<TextBlock>(Row(size)), label => label.Text == peer.GetItemStatus());
			Select(chinese ? "快捷键" : "Keys");
			var first = Find<TextBox>(_viewer).First();
			var binding = UIElementAutomationPeer.CreatePeerForElement(first);
			Assert.Equal(chinese ? "展开或收起灵动岛" : "Open or close the island", binding.GetName());
			Assert.Equal(chinese ? "按 Enter 或空格键录入快捷键，按 Esc 取消。" : "Press Enter or Space to record a shortcut. Esc cancels.", binding.GetHelpText());
			SavePreview(chinese ? "keys-zh-Hans.png" : "keys-en.png");
		}

		private void SavePreview(string filename)
		{
			if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_RENDER_DIR") is not { Length: > 0 } directory)
				return;

			Directory.CreateDirectory(directory);
			var bitmap = new RenderTargetBitmap((int)_root.ActualWidth, (int)_root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
			bitmap.Render(_root);
			var encoder = new PngBitmapEncoder();
			encoder.Frames.Add(BitmapFrame.Create(bitmap));
			using var stream = File.Create(Path.Combine(directory, filename));
			encoder.Save(stream);
		}

		private static void PumpUntil(Func<bool> ready)
		{
			long timeout = Environment.TickCount64 + 5000;
			while (!ready() && Environment.TickCount64 < timeout)
			{
				Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
				Thread.Yield();
			}
			Assert.True(ready(), "The startup result did not reach the UI dispatcher.");
		}

		public static void CheckStartupFeedback()
		{
			foreach (bool chinese in new[] { false, true })
			{
				string language = chinese ? "zh-Hans" : "en";
				GlimbarLocalization.SetLanguage(language);
				var context = CreateContext() with { IsStartupEnabled = () => true };
				var view = new SettingsView(language, context);
				string general = chinese ? "常规" : "General";
				string title = chinese ? "开机自启动" : "Run at startup";
				string error = chinese ? "未能更改开机自启动设置，请重试。" : "Couldn't change the startup setting. Try again.";
				string waiting = chinese ? "正在等待 Windows…" : "Waiting for Windows…";
				view.Select(general);
				var toggle = view.Switch(title);
				var feedback = Find<TextBlock>(view.Row(title)).Single(label => label.Text == error);
				void Change(bool requested, bool actual, bool failed)
				{
					toggle.IsChecked = requested;
					Assert.Equal(waiting, AutomationProperties.GetItemStatus(toggle));
					Assert.Equal(Visibility.Collapsed, feedback.Visibility);
					PumpUntil(() => AutomationProperties.GetItemStatus(toggle) != waiting);
					Assert.Equal(actual, toggle.IsOn);
					Assert.Equal(failed ? Visibility.Visible : Visibility.Collapsed, feedback.Visibility);
					Assert.Equal(failed ? error : "", AutomationProperties.GetItemStatus(toggle));
				}

				Assert.True(toggle.IsOn);
				context.SetStartup = _ => new(false, true);
				Change(false, true, true);
				view.Select(general);
				view.SavePreview($"startup-failed-{language}.png");
				context.SetStartup = _ => throw new InvalidOperationException("Synthetic refusal");
				Change(false, true, true);
				context.IsStartupEnabled = () => throw new InvalidOperationException("Read unavailable");
				Change(false, true, true);
				context.SetStartup = enabled => new(true, enabled);
				Change(false, false, false);
				context.SetStartup = _ => new(false, null);
				Change(true, false, true);

				var requests = new System.Collections.Concurrent.ConcurrentQueue<bool>();
				using var release = new ManualResetEventSlim();
				context.SetStartup = enabled =>
				{
					requests.Enqueue(enabled);
					if (requests.Count == 3) release.Wait(TimeSpan.FromSeconds(5));
					return requests.Count == 2 ? new(false, false) : new(true, enabled);
				};
				toggle.IsChecked = true;
				toggle.IsChecked = false;
				toggle.IsChecked = true;
				try
				{
					PumpUntil(() => requests.Count == 3);
					Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
					Assert.True(toggle.IsOn);
					Assert.Equal(waiting, AutomationProperties.GetItemStatus(toggle));
					Assert.Equal(Visibility.Collapsed, feedback.Visibility);
				}
				finally { release.Set(); }
				PumpUntil(() => AutomationProperties.GetItemStatus(toggle) != waiting);
				Assert.Equal(new[] { true, false, true }, requests);
				Assert.True(toggle.IsOn);
				Assert.Equal(Visibility.Collapsed, feedback.Visibility);
				Assert.Empty(AutomationProperties.GetItemStatus(toggle));

				// If the final read fails, restore the immediately preceding confirmed state.
				context.SetStartup = enabled => enabled ? new(false, null) : new(true, false);
				toggle.IsChecked = false;
				Change(true, false, true);
				Assert.Equal(0, view._commits);
			}
			GlimbarLocalization.SetLanguage("en");
		}

		public void CheckNavigationAndSearch()
		{
			Assert.Equal(new[] { "General", "Appearance", "Island", "Taskbar", "Panels", "Widgets",
				"Extensions", "Accessibility", "Keys", "Advanced", "About" }, _pages.Keys);
			foreach (string name in _pages.Keys)
			{
				Select(name);
				Assert.Equal(FontWeights.SemiBold, _pages[name].FontWeight);
				Assert.Equal(name is "Appearance" or "Island" or "Accessibility", _preview.Visibility == Visibility.Visible);
			}
			Select("About");
			Assert.Equal("Copy version", Assert.Single(Find<Button>(_viewer)).Content);
			Select("Advanced");
			Assert.Equal(new[] { "Save report" }, Find<Button>(_viewer).Select(button => button.Content as string));
			Assert.DoesNotContain(Find<TextBlock>(_viewer), text => text.Text == "Footprint");
			Select("Appearance");
			object previous = _viewer.Content;
			_search.Text = "no_such_option_349";
			WaitForSearch(_viewer);
			Assert.Contains(Find<TextBlock>(_viewer), label => label.Text.Contains("Nothing matches"));
			Assert.Empty(Find<Button>(_viewer));
			Assert.Equal(Visibility.Collapsed, _preview.Visibility);
			_search.Clear();
			Assert.Same(previous, _viewer.Content);
			Assert.Equal(FontWeights.SemiBold, _pages["Appearance"].FontWeight);
			Assert.Equal(Visibility.Visible, _preview.Visibility);
			_search.Text = "Gamer overlay";
			WaitForSearch(_viewer);
			Click(Find<Button>(_viewer).Single(result => Find<TextBlock>(result).Any(text => text.Text == "Gamer overlay")));
			Assert.Empty(_search.Text);
			Assert.Equal(FontWeights.SemiBold, _pages["Extensions"].FontWeight);
			Assert.Equal(0, _commits);
		}

		public void CheckOverlaySwitches()
		{
			var master = Switch("Gamer overlay");
			var fps = Switch("FPS");
			Assert.False(fps.IsEnabled);
			_saved = _saved with { TopGap = 11 };
			Switch("Show it everywhere").IsChecked = true;
			Assert.True(master.IsChecked);
			Assert.True(fps.IsEnabled);
			Assert.True(_saved.GamerOverlay && _saved.GameStripEverywhere);
			Assert.Equal(11, _saved.TopGap);
			Assert.Equal(1, _commits);
			master.IsChecked = false;
			Assert.False(fps.IsEnabled);
			Switch("Every fullscreen app").IsChecked = true;
			Assert.True(master.IsChecked);
			Assert.True(fps.IsEnabled);
			Assert.True(_saved.GamerOverlay && _saved.GameStripFullscreen);
			Assert.Equal(3, _commits);
		}

		public void CheckTaskbarAndStreaming()
		{
			Select("Taskbar");
			var custom = Switch("Glimbar taskbar");
			var dock = Switch("Dock effect");
			var trayDock = Switch("Magnify the tray, input and clock");
			var media = Switch("Media controls");
			var seconds = Switch("Show seconds");
			Assert.False(media.IsEnabled || seconds.IsEnabled);
			Assert.False(dock.IsEnabled);
			Assert.False(trayDock.IsEnabled);
			custom.IsChecked = true;
			Assert.True(media.IsEnabled && seconds.IsEnabled);
			Assert.True(media.IsChecked);
			Assert.False(seconds.IsChecked);
			seconds.IsChecked = true;
			media.IsChecked = false;
			Assert.True(_saved.TaskbarClockSeconds);
			Assert.False(_saved.TaskbarMediaControls);
			Assert.True(dock.IsEnabled);
			Assert.False(trayDock.IsEnabled);
			Assert.False(Switch("Hide the taskbar").IsEnabled);
			Assert.False(Row("Dock size").IsEnabled);
			dock.IsChecked = true;
			Assert.True(Row("Dock size").IsEnabled);
			Assert.True(trayDock.IsEnabled);
			Assert.True(trayDock.IsChecked);
			trayDock.IsChecked = false;
			Assert.False(_saved.TaskbarTrayDock);
			Assert.True(Row("Dock size").IsEnabled);
			Assert.True(dock.IsChecked);
			trayDock.IsChecked = true;
			Assert.True(_saved.TaskbarTrayDock);
			custom.IsChecked = false;
			Assert.False(Row("Dock size").IsEnabled);
			Assert.False(trayDock.IsEnabled);
			Assert.True(_saved.TaskbarDock && !_saved.CustomTaskbar);
			SelectExtension("Live streaming");
			var automatic = Switch("Use OBS's own settings");
			Assert.False(automatic.IsEnabled);
			Switch("Connect to OBS").IsChecked = true;
			Assert.True(automatic.IsEnabled);
			Assert.False(Row("Port").IsEnabled);
			automatic.IsChecked = false;
			Assert.True(Row("Port").IsEnabled);
			Assert.True(Row("Password").IsEnabled);
			Assert.True(_saved.ObsEnabled && !_saved.ObsAuto);

			var port = Find<TextBox>(Row("Port")).Single();
			int previous = _saved.ObsPort;
			int before = _commits;
			port.Text = "invalid";
			port.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
			Assert.Equal(previous.ToString(), port.Text);
			Assert.Equal(before, _commits);
			port.Text = " 75000 ";
			Click(Find<Button>(Row("Port")).Single());
			port.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
			Assert.Equal(65535, _saved.ObsPort);
			Assert.Equal(before + 1, _commits);
			var channel = Find<TextBox>(Row("Twitch channel")).Single();
			channel.Text = "  sample  ";
			channel.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
			Assert.Equal("sample", _saved.ChatTwitch);
			Assert.Equal(before + 2, _commits);

			var color = Find<TextBox>(Row("Text colour")).Single();
			var saveColor = Find<Button>(Row("Text colour")).Single();
			color.Text = "abC019";
			Assert.True(saveColor.IsEnabled);
			Click(saveColor);
			Assert.Equal("#ABC019", _saved.ChatTextColor);
			var confirmation = Assert.IsType<DispatcherTimer>(saveColor.Tag);
			Assert.True(confirmation.IsEnabled);
			color.Text = "#BADHEX";
			Assert.False(confirmation.IsEnabled);
			Assert.True(saveColor.IsEnabled);
			Click(saveColor);
			Assert.Equal("#ABC019", color.Text);
			Assert.False(saveColor.IsEnabled);
			Assert.Equal(before + 3, _commits);
		}

		public void CheckWallpaperReset()
		{
			SelectExtension("Desktop visuals");
			var sliders = new[] { "Hue", "Saturation", "Brightness", "Contrast" }
				.Select(name => Find<CompactSlider>(Row(name)).Single()).ToArray();
			foreach (var slider in sliders) slider.Value = 42;
			Click(Find<Button>(Row("As made")).Single());
			Assert.Equal(new[] { 0, 100, 0, 100 }, sliders.Select(slider => slider.Value));
			Assert.Equal((0, 100, 0, 100), (_saved.LiveWallpaperHue, _saved.LiveWallpaperSaturation,
				_saved.LiveWallpaperBrightness, _saved.LiveWallpaperContrast));
		}

		public void CheckMonitorAndNotifications()
		{
			Select("Panels");
			Assert.False(Switch("Mirror notifications").IsEnabled);
			Assert.Contains(Find<TextBlock>(Row("Mirror notifications")), text => text.Text == "Mirroring notifications requires a Windows package identity.");
			Assert.False(Row("Notification time").IsEnabled);
			Assert.True(_saved.MirrorNotifications);
			Select("Island");
			var monitors = Find<ToggleButton>(Row("Monitor")).ToList();
			monitors.Single(item => Equals(item.Tag, "*every")).IsChecked = true;
			Assert.True(_saved.AllMonitors);
			Assert.Equal(DisconnectedScreen, _saved.Monitor);
			monitors.Single(item => Equals(item.Tag, "")).IsChecked = true;
			Assert.False(_saved.AllMonitors);
			Assert.Equal("", _saved.Monitor);
			var hoverOnly = Switch("Hidden until hover");
			var music = Switch("Show music while hidden");
			Assert.False(music.IsChecked);
			Assert.False(music.IsEnabled);
			hoverOnly.IsChecked = true;
			Assert.True(music.IsEnabled);
			music.IsChecked = true;
			Assert.True(_saved.HiddenUntilHover && _saved.ShowMediaWhenHidden);
			hoverOnly.IsChecked = false;
			Assert.False(music.IsEnabled);
			hoverOnly.IsChecked = true;
			Assert.True(music.IsChecked);
			music.IsChecked = false;
			Assert.False(_saved.ShowMediaWhenHidden);
		}

		public void CheckHotkeyEdits(HwndSource source)
		{
			Select("Keys");
			var action = IslandActionCatalog.HotkeyActions.Single(item => item.Key == IslandActionCatalog.ToggleCard);
			var row = Row(action.Label);
			var input = Find<TextBox>(row).Single();
			var save = Find<Button>(row).Single();
			string original = input.Text;
			int before = _commits;
			Assert.False(string.IsNullOrWhiteSpace(original));
			input.RaiseEvent(new RoutedEventArgs(UIElement.GotFocusEvent));
			Assert.Equal(original, input.Text);
			Assert.False(Press(input, source, Key.Tab, preview: true).Handled);
			Assert.False(Press(input, source, Key.Delete, preview: true).Handled);
			Assert.False(save.IsEnabled);
			Assert.True(Press(input, source, Key.Return, preview: true).Handled);
			Assert.Equal("Press keys…", input.Text);
			Press(input, source, Key.Delete, preview: true);
			Assert.True(save.IsEnabled);
			Press(input, source, Key.Escape, preview: true);
			input.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
			Assert.Equal(original, input.Text);
			Assert.False(save.IsEnabled);
			Assert.Equal(before, _commits);

			input.RaiseEvent(new RoutedEventArgs(UIElement.GotFocusEvent));
			Assert.True(Press(input, source, Key.Space, preview: true).Handled);
			Press(input, source, Key.Back, preview: true);
			Click(save);
			input.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
			Assert.Equal("", _saved.Hotkeys.Single(item => item.Action == action.Key).Gesture);
			Assert.Equal(before + 1, _commits);
		}

		public static void CheckHotkeyNavigation(HwndSource source)
		{
			ModifierKeys pressed = ModifierKeys.None;
			var edits = new List<string>();
			var row = IslandWindowHost.BuildHotkeyEditorRow("Test shortcut", "Alt+S", edits.Add, () => pressed);
			var input = Find<TextBox>(row).Single();
			var save = Find<Button>(row).Single();
			Assert.True(input.IsTabStop && input.Focusable && !input.AcceptsTab);
			Assert.True(save.IsTabStop);
			bool KeyDown(Key key, ModifierKeys modifiers = ModifierKeys.None)
			{
				pressed = modifiers;
				return Press(input, source, key, preview: true).Handled;
			}
			foreach (var modifiers in new[] { ModifierKeys.None, ModifierKeys.Shift })
			{
				input.RaiseEvent(new RoutedEventArgs(UIElement.GotFocusEvent));
				Assert.False(KeyDown(Key.Tab, modifiers));
				Assert.Equal("Alt+S", input.Text);
				Assert.True(KeyDown(Key.Space));
				Assert.False(KeyDown(Key.Tab, modifiers));
				input.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
				Assert.Equal("Alt+S", input.Text);
				Assert.False(save.IsEnabled);
			}
			Assert.Empty(edits);
			input.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
			{
				RoutedEvent = UIElement.PreviewMouseLeftButtonDownEvent
			});
			Assert.Equal("Press keys…", input.Text);
			Assert.True(KeyDown(Key.H, ModifierKeys.Control | ModifierKeys.Shift));
			Assert.Equal("Ctrl+Shift+H", input.Text);
			Assert.True(save.IsEnabled);
			Assert.True(KeyDown(Key.Return));
			Assert.Equal("Ctrl+Shift+H", Assert.Single(edits));
			Assert.False(KeyDown(Key.Tab, ModifierKeys.Shift));
			Assert.True(KeyDown(Key.Return));
			Assert.True(KeyDown(Key.Tab, ModifierKeys.Control));
			Assert.Equal("Ctrl+Tab", input.Text);
			Assert.False(KeyDown(Key.Tab));
			input.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
			Assert.Equal(new[] { "Ctrl+Shift+H", "Ctrl+Tab" }, edits);
		}

		public static void CheckTextEditors(HwndSource source)
		{
			var updates = new List<string>();
			var label = IslandWindowHost.CreateSingleLineTextEditor(() => "first", updates.Add);
			var input = Find<TextBox>(label).Single();
			Assert.False(input.AcceptsReturn);
			input.Text = "draft";
			input.Text = "final";
			Assert.Empty(updates);
			Press(label, source, Key.Return);
			Assert.Equal("final", Assert.Single(updates));

			var note = IslandWindowHost.CreateMultilineTextEditor(() => "first", updates.Add);
			var text = Find<TextBox>(note).Single();
			Assert.True(text.AcceptsReturn);
			text.Text = "first\r\nsecond";
			Press(note, source, Key.Return);
			Assert.Single(updates);
			Press(note, source, Key.Escape);
			Assert.Equal(new[] { "final", "first\r\nsecond" }, updates);

			var reply = IslandWindowHost.CreateTextInputDialog("Example", "", updates.Add);
			var message = Find<TextBox>(reply).Single();
			var send = Find<Button>(reply).Single(button => Equals(button.Content, "Send"));
			message.Text = "   ";
			Click(send);
			Assert.Equal(2, updates.Count);
			message.Text = "  keep spaces  ";
			Click(send);
			Assert.Equal("  keep spaces  ", updates.Last());
		}

		public static void CheckTourNavigation(HwndSource source)
		{
			int finished = 0;
			var tour = IslandWindowHost.CreateTourOverlay([
				new TourStep(() => new Rect(0, 0, 20, 20), "First", "One"),
				new TourStep(() => new Rect(40, 0, 20, 20), "Second", "Two")
			], () => finished++);
			tour.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
			var next = Find<Button>(tour).Single(button => Equals(button.Content, "Next"));
			Press(tour, source, Key.Right);
			Assert.Equal("Done", next.Content);
			Assert.Equal(0, finished);
			Click(next);
			Assert.Equal(1, finished);

			var empty = IslandWindowHost.CreateTourOverlay([], () => finished++);
			empty.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
			Assert.Equal(2, finished);
		}

		public static void CheckEqualSnippets()
		{
			var first = new Snippet("Name", "Same");
			var second = first with { };
			IReadOnlyList<Snippet> values = [first, second];
			var saves = new List<Action>();
			int removals = 0;
			var row = IslandWindowHost.BuildSnippetEditorRow(second, () => values, updated => values = updated, () => removals++, saves);
			var text = Find<TextBox>(row).Single(box => box.AcceptsReturn);
			var save = Assert.Single(saves);
			text.Text = "Changed second";
			save();
			Assert.Same(first, values[0]);
			Assert.Equal("Changed second", values[1].Text);
			text.Text = first.Text;
			save();
			text.Text = "Pending edit";
			Click(Find<Button>(row).Single(button => Equals(button.Content, "✕")));
			Assert.Empty(saves);
			save();
			Assert.Equal(1, removals);
			Assert.Same(first, Assert.Single(values));
		}

		public static void CheckTodoCapacity(HwndSource source)
		{
			IReadOnlyList<TodoItem> todos = Enumerable.Range(0, TodoListOperations.MaxItems)
				.Select(index => new TodoItem(index.ToString(), $"Item {index}", index == 0)).ToArray();
			var editor = IslandWindowHost.CreateTodoEditorWindow(() => todos, edit => todos = edit(todos));
			var input = Find<TextBox>(editor).Single();
			input.Text = "Replace completed task";
			Press(input, source, Key.Return);
			Assert.Equal(TodoListOperations.MaxItems, todos.Count);
			Assert.Equal("Replace completed task", todos.Last().Text);
			Assert.DoesNotContain(todos, item => item.Id == "0");
			Assert.Equal("", input.Text);
			Assert.Contains(Find<TextBlock>(editor), label => label.Text == "Added. Another, or Done.");

			input.Text = "Keep this draft";
			Click(Find<Button>(editor).Single(button => Equals(button.Content, "Add")));
			Assert.Equal("Keep this draft", input.Text);
			Assert.DoesNotContain(todos, item => item.Text == input.Text);
			Assert.Contains(Find<TextBlock>(editor), label => label.Text.StartsWith("The list is full.", StringComparison.Ordinal));
			editor.Close();
		}

		public static void CheckWelcomeNavigation(HwndSource source)
		{
			var requests = new System.Collections.Concurrent.ConcurrentQueue<bool>();
			using var disabled = new ManualResetEventSlim();
			var context = CreateContext() with
			{
				SetStartup = enabled =>
				{
					requests.Enqueue(enabled);
					if (!enabled) disabled.Set();
					return new(true, enabled);
				}
			};
			int finished = 0;
			var edits = new Queue<Func<AppSettings, AppSettings>>();
			var welcome = IslandWindowHost.CreateWelcomeTourWindow(new AppSettings { ClipboardEnabled = true }, context, edits.Enqueue, () => false, () => finished++);
			CheckLanguageOptions(Assert.Single(Find<ComboBox>(welcome)), "Same as Windows");
			var back = Find<Button>(welcome).Single(button => Equals(button.Content, "Back"));
			var next = Find<Button>(welcome).Single(button => Equals(button.Content, "Next"));
			Assert.Equal(Visibility.Hidden, back.Visibility);
			Click(next);
			var startup = Assert.Single(Find<ToggleSwitch>(welcome));
			Assert.True(startup.IsOn);
			Assert.Empty(requests);
			Click(next);
			Assert.Equal("Done", next.Content);
			Assert.Contains(Find<TextBlock>(welcome), text => text.Text == "Mirroring notifications requires a Windows package identity.");
			var history = Find<ToggleSwitch>(welcome).Single(toggle => AutomationProperties.GetName(toggle) == "Clipboard history");
			history.IsChecked = false;
			history.IsChecked = true;
			// Drain both edits against a newer settings version, after the preview is already back on.
			var current = new AppSettings { ClipboardEnabled = true, ClipboardHistorySize = 20 };
			current = edits.Dequeue()(current);
			Assert.False(current.ClipboardEnabled);
			current = edits.Dequeue()(current);
			Assert.True(current.ClipboardEnabled);
			Assert.Equal(20, current.ClipboardHistorySize);
			Assert.Empty(edits);
			Click(back);
			Click(next);
			Click(back);
			startup.IsChecked = false;
			Click(next);
			Assert.True(disabled.Wait(TimeSpan.FromSeconds(5)), "The new startup choice was never submitted.");
			Assert.Equal(new[] { true, false }, requests.ToArray());
			Assert.Equal(0, finished);
			Click(next);
			Assert.Equal(1, finished);

			var dismissed = IslandWindowHost.CreateWelcomeTourWindow(new AppSettings(), context, _ => { }, () => false, () => finished++);
			Press(dismissed, source, Key.Escape);
			Assert.Equal(2, finished);
		}

		public static void CheckWelcomeLanguageChange()
		{
			var choices = new System.Collections.Concurrent.ConcurrentQueue<bool>();
			var languages = new List<string>();
			int finished = 0;
			var context = CreateContext() with
			{
				SetStartup = enabled =>
				{
					choices.Enqueue(enabled);
					return new(true, enabled);
				}
			};
			var welcome = IslandWindowHost.CreateWelcomeTourWindow(new AppSettings(), context,
				edit => languages.Add(edit(new AppSettings()).Language), () => false, () => finished++);
			var next = Find<Button>(welcome).Single(b => Equals(b.Content, "Next"));
			var back = Find<Button>(welcome).Single(b => Equals(b.Content, "Back"));
			Click(next);
			Assert.Single(Find<ToggleSwitch>(welcome)).IsChecked = false;
			Click(back);
			Assert.Single(Find<ComboBox>(welcome)).SelectedIndex = 2;
			Assert.Equal("下一步", next.Content);
			Assert.Equal("返回", back.Content);
			Assert.False(welcome.IsVisible);
			Assert.Empty(choices);
			Click(next);
			Assert.False(Assert.Single(Find<ToggleSwitch>(welcome)).IsOn);
			Click(next);
			PumpUntil(() => !choices.IsEmpty);
			Assert.False(Assert.Single(choices));
			Click(back);
			Click(back);
			Assert.Single(Find<ComboBox>(welcome)).SelectedIndex = 1;
			Assert.Equal(new[] { "zh-Hans", "en" }, languages);
			Assert.Equal("Next", next.Content);
			Click(next);
			Assert.False(Assert.Single(Find<ToggleSwitch>(welcome)).IsOn);
			Click(next);
			Assert.Equal(0, finished);
			// A later change drains the same serial queue, so a duplicate submission can't escape the assertion.
			Click(back);
			context.SetStartup = enabled =>
			{
				choices.Enqueue(enabled);
				return new(false, false);
			};
			Assert.Single(Find<ToggleSwitch>(welcome)).IsChecked = true;
			Click(next);
			Click(back);
			Click(back);
			Assert.Single(Find<ComboBox>(welcome)).SelectedIndex = 2;
			var error = Find<TextBlock>(welcome).Single(label => label.Text == "未能更改开机自启动设置，请重试。");
			PumpUntil(() => error.Visibility == Visibility.Visible);
			Assert.Equal(new[] { false, true }, choices);
			Click(next);
			Assert.False(Assert.Single(Find<ToggleSwitch>(welcome)).IsOn);
			Click(back);
			Assert.Single(Find<ComboBox>(welcome)).SelectedIndex = 1;
			Click(next);
			Click(next);
			Click(next);
			Assert.Equal(1, finished);
		}

		public static void CheckExtensionEditor(HwndSource source)
		{
			const string extensionId = "abcdefghijklmnopabcdefghijklmnop";
			IReadOnlyList<BrowserExtension> extensions = [new(extensionId, "Example", "example")];
			var editor = new IslandWindowHost.ExtensionSettingsSection
			{
				ExtensionRowsPanel = new StackPanel(),
				StatusLabel = new TextBlock(),
				GetExtensions = () => extensions,
				SaveExtensions = updated => extensions = updated
			};
			editor.RebuildExtensionRows();
			var panel = editor.ExtensionRowsPanel;
			var toggle = Assert.Single(Find<ToggleSwitch>(panel));
			Assert.Equal("Example", UIElementAutomationPeer.CreatePeerForElement(toggle).GetName());
			extensions = [extensions[0] with { Pinned = true }];
			toggle.IsChecked = false;
			Assert.False(Assert.Single(extensions).Enabled);
			Assert.True(extensions[0].Pinned);
			var url = Assert.Single(Find<TextBox>(panel));
			var add = Find<Button>(panel).Single(button => Equals(button.Content, "Add"));
			url.Text = "   ";
			Assert.False(add.IsEnabled);
			url.Text = $"https://chromewebstore.google.com/detail/example/{extensionId}";
			Assert.True(add.IsEnabled);
			Press(url, source, Key.Return);
			Assert.Equal("That extension is already added.", editor.StatusLabel.Text);
			editor.StatusLabel.Text = "";
			Click(add);
			Assert.Equal("That extension is already added.", editor.StatusLabel.Text);
			Assert.Single(extensions);
		}

		private static KeyEventArgs Press(UIElement element, HwndSource source, Key key, bool preview = false)
		{
			var args = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, key)
			{
				RoutedEvent = preview ? Keyboard.PreviewKeyDownEvent : Keyboard.KeyDownEvent
			};
			element.RaiseEvent(args);
			return args;
		}

		private void SelectExtension(string name)
		{
			Select("Extensions");
			Click(Find<Button>(_viewer).Single(button => AutomationProperties.GetName(button) == name));
			_root.UpdateLayout();
		}

		private void Select(string name)
		{
			Click(_pages[name]);
			_root.Measure(new Size(800, 740));
			_root.Arrange(new Rect(0, 0, 800, 740));
			_root.UpdateLayout();
		}

		private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		private ToggleSwitch Switch(string name) => Find<ToggleSwitch>(Row(name)).Single();
		private Grid Row(string name) => Find<Grid>(_viewer).Single(grid => grid.Children.Count == 2
			&& grid.Children[0] is StackPanel header && header.Children.Count > 0
			&& header.Children[0] is TextBlock title && title.Text == name);

		private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
		{
			foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
			{
				if (child is T match)
					yield return match;
				foreach (var descendant in Find<T>(child))
					yield return descendant;
			}
		}
	}
}
