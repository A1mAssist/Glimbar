using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;
using Xunit;

namespace Glimbar.Tests;

public sealed class LaunchpadSurfaceTests
{
	[Theory]
	[InlineData(false, "rose", false, true)]
	[InlineData(true, "chroma", false, true)]
	[InlineData(false, "purewhite", false, false)]
	[InlineData(true, "pureblack", false, false)]
	[InlineData(true, "lavender", true, false)]
	[InlineData(true, "chroma", true, false)]
	public Task KeyboardSearchPagingAndFolderEditsShareOneLayout(bool reduceMotion, string surface, bool contrast, bool glow) =>
		OnUiThread(() => ExerciseSurface(reduceMotion, surface, contrast, glow));

	[Fact]
	public Task AddAppsKeepsSearchIsolatedAndRevealsExistingShortcutsWithoutLaunching() => OnUiThread(async () =>
	{
		string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
		string local = Path.Combine(Environment.SystemDirectory, "notepad.exe");
		string alias = InstalledAppCatalog.AppsFolderPrefix + "FileManager";
		var folder = new StartFolder("Work", ["editor.lnk", alias]).EncodeEntry();
		var others = Enumerable.Range(0, 10).Select(i => new InstalledApp($"Tool {i}", $"{i}.lnk")).ToArray();
		var settings = new AppSettings { ReduceMotion = true, WindowTextSize = 1, LaunchpadItems = [folder, .. others.Select(a => a.ShellPath)] };
		var catalog = new LaunchpadCatalog(new AppLauncherCatalog
		{
			Apps = [new("Editor", "editor.lnk"), new("Files", alias), .. others],
			Shortcuts = [new("Files", "files.lnk", explorer, false), new("Custom", "custom.lnk", local, true)],
			AppsRefreshedAt = Environment.TickCount64, ShortcutsRefreshedAt = Environment.TickCount64
		});
		var icons = new WindowIconService();
		var theme = new ThemeService(icons);
		theme.ApplyThemeSettings(settings);
		var controls = new WindowControlFactory(theme, icons);
		using var chrome = new WindowChromeService(theme);
		var menu = new TrayMenuService(theme, chrome, new PopupService(null!), controls);
		using var source = new HwndSource(new HwndSourceParameters("Test") { WindowStyle = 0, ParentWindow = new IntPtr(-3) });
		int saves = 0;
		var window = new LaunchpadWindow(settings, catalog, icons, controls, menu, _ => Assert.Fail("Unexpected launch"),
			items => { saves++; settings.LaunchpadItems = items; });
		var hwnd = new WindowInteropHelper(window).EnsureHandle();
		var root = (Grid)window.Content;
		var size = new Size(720, 435);
		await window.LoadAppsAsync();
		root.Measure(size);
		root.Arrange(new Rect(size));
		root.UpdateLayout();
		var search = Descendants<TextBox>(root).Single();
		var add = Descendants<Button>(root).Single(b => AutomationProperties.GetName(b) == GlimbarLocalization.Translate("Add app"));
		Assert.Equal("Ctrl+N", AutomationProperties.GetAcceleratorKey(add));
		TextBox OpenPanel()
		{
			add.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
			root.UpdateLayout();
			return Descendants<TextBox>(root).Single(t => t != search);
		}
		void Press(UIElement target, Key key)
		{
			target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 1, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
			root.UpdateLayout();
		}
		UniformGrid Tiles() => Descendants<UniformGrid>(root).First(t => t.IsHitTestVisible);
		search.Text = "Tool";
		var input = OpenPanel();
		var home = Tiles();
		input.Text = Path.Combine(Environment.SystemDirectory, "kernel32.dll");
		Assert.Empty(Descendants<ListBox>(root).Single().Items);
		Press(input, Key.Enter);
		Press(input, Key.PageDown);
		Win32NativeApi.SendMessage(hwnd, 0x020E, 120 << 16, 0);
		Assert.Same(home, Tiles());
		Press(input, Key.Escape);
		Assert.Equal("Tool", search.Text);
		Assert.True(search.IsEnabled);
		Assert.Single(Descendants<TextBox>(root));

		input = OpenPanel();
		input.Text = explorer;
		var row = Assert.IsType<ListBoxItem>(Descendants<ListBox>(root).Single().SelectedItem);
		Assert.Contains(GlimbarLocalization.Translate("Show in Launchpad"), AutomationProperties.GetName(row));
		row.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 1, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
		root.UpdateLayout();
		Assert.Equal(2, Tiles().Children.Count);
		Assert.Equal("Files", AutomationProperties.GetName((Button)Tiles().Children[1]));
		Assert.Equal(0, saves);
		Press(window, Key.Escape);

		input = OpenPanel();
		input.Text = $"\"{local}\"";
		Press(input, Key.Enter);
		Assert.Equal(1, saves);
		Assert.Equal(local, settings.LaunchpadItems[0]);
		Assert.Equal(folder, settings.LaunchpadItems[1]);
		Assert.Equal("", search.Text);
		Assert.Single(Descendants<TextBox>(root));
		window.AddApps([local.ToUpperInvariant(), explorer]);
		Assert.Equal(1, saves);
		var previous = settings.LaunchpadItems;
		string first = Path.Combine(Environment.SystemDirectory, "where.exe");
		string second = Path.Combine(Environment.SystemDirectory, "winver.exe");
		window.AddApps([first, local, first.ToUpperInvariant(), "invalid.lnk", second]);
		Assert.Equal(2, saves);
		Assert.Equal([first, second, .. previous], settings.LaunchpadItems);
		Assert.False(window.Dismissing);
		window.Close();
	});

	private static async Task OnUiThread(Func<Task> run)
	{
		var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var thread = new Thread(() =>
		{
			var dispatcher = Dispatcher.CurrentDispatcher;
			dispatcher.InvokeAsync(async () =>
			{
				try { await run(); done.SetResult(); }
				catch (Exception error) { done.SetException(error); }
				finally { dispatcher.InvokeShutdown(); }
			});
			Dispatcher.Run();
		});
		thread.IsBackground = true;
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		await done.Task.WaitAsync(TimeSpan.FromSeconds(12));
	}

	private static async Task ExerciseSurface(bool reduceMotion, string surface, bool contrast, bool glow)
	{
		var apps = Enumerable.Range(0, 23).Select(i => new InstalledApp(i == 1 ? "微信" : $"Tool {i}", $@"C:\LaunchpadTests\tool{i}.exe")).ToArray();
		var settings = new AppSettings { OwnStart = false, CustomTaskbar = false, ReduceMotion = reduceMotion, WindowTextSize = 1,
			Surface = surface, Accent = "custom", AccentCustom = "#DB6942", HigherContrast = contrast,
			LaunchpadItems = apps.Select(app => app.ShellPath).ToArray() };
		var catalog = new LaunchpadCatalog(new AppLauncherCatalog
		{
			Apps = apps, AppsRefreshedAt = Environment.TickCount64, ShortcutsRefreshedAt = Environment.TickCount64
		});
		var icons = new WindowIconService();
		var theme = new ThemeService(icons);
		theme.ApplyThemeSettings(settings);
		var controls = new WindowControlFactory(theme, icons);
		using var chrome = new WindowChromeService(theme);
		var menu = new TrayMenuService(theme, chrome, new PopupService(null!), controls);
		using var source = new HwndSource(new HwndSourceParameters("Test") { WindowStyle = 0, ParentWindow = new IntPtr(-3) });
		string? opened = null;
		var window = new LaunchpadWindow(settings, catalog, icons, controls, menu, path => opened = path,
			items => settings.LaunchpadItems = items);
		var hwnd = new WindowInteropHelper(window).EnsureHandle();
		var root = (Grid)window.Content;
		var size = new Size(1024, 576);
		void Layout()
		{
			root.Measure(size);
			root.Arrange(new Rect(size));
			root.UpdateLayout();
		}
		void KeyPress(Key key)
		{
			window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 1, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
			Layout();
		}
		void Wheel(int delta)
		{
			window.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 1, delta) { RoutedEvent = Mouse.PreviewMouseWheelEvent });
			Layout();
		}
		void HorizontalWheel(int delta)
		{
			Win32NativeApi.SendMessage(hwnd, 0x020E, delta << 16, 0);
			Layout();
		}
		UniformGrid Tiles() => Descendants<UniformGrid>(root).First(t => t.IsHitTestVisible);
		Button FirstTile() => (Button)Tiles().Children[0];
		await window.LoadAppsAsync();
		Layout();
		await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
		Layout();
		var search = Descendants<TextBox>(root).Single();
		var ink = contrast ? (theme.LightSurface ? Brushes.Black : Brushes.White) : theme.PrimaryTextBrush;
		var accent = contrast ? ink : theme.AccentTextBrush;
		var background = ((Border)root.Children[0]).Background;
		var tint = contrast ? (theme.LightSurface ? Colors.White : Colors.Black) : theme.GetSurfaceColor();
		Assert.Equal(tint, Assert.IsType<SolidColorBrush>(background).Color);
		var glows = root.Children.OfType<Border>().Select(b => b.Background).OfType<RadialGradientBrush>();
		if (glow) Assert.Equal(Color.FromRgb(219, 105, 66), Assert.Single(glows).GradientStops[0].Color);
		else Assert.Empty(glows);
		Assert.Same(ink, search.Foreground);
		Assert.Same(ink, Descendants<TextBlock>(FirstTile()).Single(t => t.Text == apps[0].Name).Foreground);
		var header = (Border)((Grid)search.Parent).Parent;
		search.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 1, null, search) { RoutedEvent = Keyboard.GotKeyboardFocusEvent });
		Assert.Same(accent, header.BorderBrush);
		search.RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 1, search, null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
		Assert.Same(contrast ? ink : theme.ControlBorderBrush, header.BorderBrush);
		var dots = Descendants<StackPanel>(root).Single(p => p.Orientation == Orientation.Horizontal);
		Assert.Same(accent, ((Border)((Button)dots.Children[0]).Content).Background);
		var home = Tiles();
		var next = Descendants<UniformGrid>(root).Single(t => !t.IsHitTestVisible);
		int pageSize = Tiles().Columns * Tiles().Rows;
		Assert.InRange(pageSize, 3, 22);
		Assert.Equal(apps.Length - pageSize, next.Children.Count);
		double homeX = home.TranslatePoint(new Point(), root).X;
		double stride = next.TranslatePoint(new Point(), root).X - homeX;
		Wheel(-60);
		HorizontalWheel(-120);
		Assert.Same(home, Tiles());
		HorizontalWheel(30);
		Assert.Equal(homeX - (reduceMotion ? 0 : stride / 4), home.TranslatePoint(new Point(), root).X, 1);
		var pan = Assert.IsType<TranslateTransform>(((Grid)home.Parent).RenderTransform);
		Assert.False(pan.HasAnimatedProperties);
		HorizontalWheel(90);
		Assert.Same(next, Tiles());
		Assert.Equal(homeX, next.TranslatePoint(new Point(), root).X, 1);
		HorizontalWheel(-60);
		Assert.Same(reduceMotion ? next : home, Tiles());
		HorizontalWheel(-60);
		Assert.Same(home, Tiles());
		Assert.Equal(homeX, home.TranslatePoint(new Point(), root).X, 1);
		if (!reduceMotion)
		{
			// Repeated sub-notch packets move the strip directly. Only the final snap gets a clock.
			for (int i = 0; i < 8; i++) HorizontalWheel(10);
			Assert.False(pan.HasAnimatedProperties);
			Assert.Equal(-stride * 2 / 3, pan.X, 1);
			Assert.Same(next, Tiles());
			await WaitForSnap(-stride);
			HorizontalWheel(-80);
			await WaitForSnap(0);
			Assert.Same(home, Tiles());
		}

		async Task WaitForSnap(double expected)
		{
			// Hidden test windows get no composition frames; step the same spring clock directly.
			await Task.Delay(38);
			window.ReleasePanInput();
			for (int i = 0; i < 120 && (pan.HasAnimatedProperties || Math.Abs(pan.X - expected) > 0.01); i++)
			{
				window.AdvancePan(1.0 / 60.0);
				await Task.Delay(2);
			}
			Assert.Equal(expected, pan.X, 1);
			Assert.False(pan.HasAnimatedProperties);
		}

		Wheel(-60);
		Assert.Equal(0, FirstTile().Tag);
		Wheel(-60);
		Assert.Same(next, Tiles());
		Assert.Same(accent, ((Border)((Button)dots.Children[1]).Content).Background);
		Assert.False(home.IsHitTestVisible);
		Assert.Equal(pageSize, FirstTile().Tag);
		Assert.Equal(homeX, (reduceMotion ? next : home).TranslatePoint(new Point(), root).X, 1);
		KeyPress(Key.PageUp);
		Assert.Same(home, Tiles());
		Assert.Equal(homeX, home.TranslatePoint(new Point(), root).X, 1);
		Assert.Equal(0, FirstTile().Tag);

		// Reverse two notches before the first animation frame, with three pages available.
		size = new Size(720, 435);
		Layout();
		var firstCompact = Tiles();
		int compactPage = Tiles().Columns * Tiles().Rows;
		HorizontalWheel(120);
		HorizontalWheel(120);
		Assert.Equal(2 * compactPage, FirstTile().Tag);
		HorizontalWheel(-120);
		Assert.Equal(reduceMotion ? compactPage : 0, FirstTile().Tag);
		KeyPress(Key.PageUp);
		// A quick round trip to the last dot shouldn't rebuild the first page.
		((Button)dots.Children[dots.Children.Count - 1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		Assert.Equal((apps.Length - 1) / compactPage * compactPage, FirstTile().Tag);
		((Button)dots.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		Assert.Same(firstCompact, Tiles());
		if (!reduceMotion)
		{
			search.Text = "tool";
			HorizontalWheel(30);
			search.Text = "TOOL";
			Layout();
			Assert.Equal(0, ((TranslateTransform)((Grid)Tiles().Parent).RenderTransform).X);
			search.Clear();
		}
		size = new Size(1024, 576);
		Layout();

		KeyPress(Key.PageDown);
		KeyPress(Key.Right);
		search.Text = " ";
		Layout();
		Assert.Equal(pageSize, FirstTile().Tag);
		search.Text = "absent";
		Layout();
		Assert.Empty(Tiles().Children);
		search.Text = "tool 2";
		Layout();
		var tool = Tiles().Children.OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Tool 21");
		Assert.NotEqual(0, tool.Tag);
		await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
		search.Text = "tool 21";
		Layout();
		Assert.Same(tool, FirstTile());
		Assert.Equal(0, tool.Tag);
		Assert.Equal("Tool 21", tool.ToolTip);
		KeyPress(Key.Escape);
		Assert.Equal(pageSize, FirstTile().Tag);
		Assert.Same(accent, ((Border)((Button)Tiles().Children[1]).Content).BorderBrush);

		var cell = new Size(Tiles().ActualWidth / Tiles().Columns, Tiles().ActualHeight / Tiles().Rows);
		var firstEdge = new Point(cell.Width * 0.1, cell.Height * 0.4);
		window.DropTile(0, firstEdge);
		Layout();
		Assert.Equal(apps[0].ShellPath, settings.LaunchpadItems[pageSize]);
		Assert.Equal(apps[0].Name, AutomationProperties.GetName(FirstTile()));
		KeyPress(Key.PageUp);
		window.DropTile(pageSize, firstEdge);
		Layout();
		Assert.Equal(apps.Select(app => app.ShellPath), settings.LaunchpadItems);

		window.DropTile(1, new Point(cell.Width * 0.5, cell.Height * 0.4));
		Layout();
		Assert.Equal([apps[0].ShellPath, apps[1].ShellPath], StartFolder.ParseEntry(settings.LaunchpadItems[0])!.Apps);
		KeyPress(Key.F2);
		var rename = Descendants<TextBox>(root).Single(t => t != search);
		Assert.Same(ink, rename.Foreground);
		rename.Text = "办公";
		KeyPress(Key.Enter);
		Assert.Equal("办公", StartFolder.ParseEntry(settings.LaunchpadItems[0])!.Name);
		Assert.Equal(2, Tiles().Children.Count);
		KeyPress(Key.F2);
		Descendants<TextBox>(root).Single(t => t != search).Text = "cancelled";
		KeyPress(Key.Escape);
		Assert.Equal("办公", StartFolder.ParseEntry(settings.LaunchpadItems[0])!.Name);
		search.Text = "wx";
		Layout();
		Assert.Equal("微信", AutomationProperties.GetName(FirstTile()));
		var match = FirstTile();
		search.Text = "WX ";
		Layout();
		Assert.Same(match, FirstTile());
		Assert.Equal("微信", FirstTile().ToolTip);
		Assert.Same(accent, ((Border)FirstTile().Content).BorderBrush);
		KeyPress(Key.Escape);
		Assert.Equal(2, Tiles().Children.Count);
		window.DropTile(1, new Point(-5, 0));
		Layout();
		Assert.Equal(apps.Select(app => app.ShellPath), settings.LaunchpadItems);
		window.DropTile(0, new Point(cell.Width * 1.92, cell.Height * 0.45));
		Assert.Equal(apps[1].ShellPath, settings.LaunchpadItems[0]);
		search.Text = "absent";
		KeyPress(Key.Enter);
		Assert.Null(opened);
		if (reduceMotion)
		{
			search.Text = "tool 2";
			Layout();
			search.Text = "tool 21";
			Layout();
			FirstTile().RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
			Assert.Equal(apps[21].ShellPath, opened);
		}
		else
		{
			search.Text = "wx";
			KeyPress(Key.Enter);
			Assert.Equal(apps[1].ShellPath, opened);
		}
		Assert.True(window.Dismissing);
	}

	private static IEnumerable<T> Descendants<T>(DependencyObject root)
	{
		for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
		{
			var child = VisualTreeHelper.GetChild(root, i);
			if (child is T match) yield return match;
			foreach (var item in Descendants<T>(child)) yield return item;
		}
	}
}
