using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;
using Xunit;
using FocusAction = Glimbar.Windowing.LaunchpadWindow.FocusAction;

namespace Glimbar.Tests;

public sealed class LaunchpadSurfaceTests
{
	[Fact]
	public void OnlyRevealCanTakeFocusFromTheOpenerAndOnlyAfterTheForegroundSettles()
	{
		const int opener = 1, launchpad = 2, other = 3;
		FocusAction Check(int foreground, bool visible, bool settled, bool wasActive = false) =>
			LaunchpadWindow.DecideFocus(opener, launchpad, foreground, visible, settled, wasActive);

		Assert.Equal(FocusAction.Reveal, Check(opener, visible: false, settled: false));
		Assert.True(LaunchpadWindow.CanActivate(opener, opener, wasActive: false));
		Assert.False(LaunchpadWindow.CanActivate(0, 0, wasActive: false));
		foreach (var transient in new[] { 0, other })
		{
			Assert.Equal(FocusAction.Wait, Check(transient, visible: false, settled: false));
			Assert.Equal(FocusAction.Close, Check(transient, visible: false, settled: true));
			Assert.False(LaunchpadWindow.CanActivate(opener, transient, wasActive: false));
			Assert.Equal(FocusAction.Wait, Check(transient, visible: true, settled: false));
			Assert.Equal(FocusAction.Close, Check(transient, visible: true, settled: true));
		}
		Assert.Equal(FocusAction.Reveal, Check(opener, visible: false, settled: true));
		Assert.Equal(FocusAction.Keep, Check(launchpad, visible: true, settled: true));
		Assert.Equal(FocusAction.Activate, Check(opener, visible: true, settled: true));
		Assert.Equal(FocusAction.Close, Check(opener, visible: true, settled: true, wasActive: true));
		Assert.False(LaunchpadWindow.CanActivate(opener, opener, wasActive: true));
	}

	[Fact]
	public Task LostOpenerWaitsOnceThenClosesWithoutShowingOrReactivating() => OnUiThread(async () =>
	{
		using var view = new PagedApps((_, _) => null);
		var closed = new TaskCompletionSource();
		view.Window.Closed += (_, _) => closed.TrySetResult();
		view.Window.ShowActivated = false;
		// A hidden HWND with no opener cannot match the desktop's foreground window.
		view.Window.OnBackdropReady();
		await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
		Assert.False(closed.Task.IsCompleted);
		Assert.False(view.Window.IsVisible);
		await closed.Task.WaitAsync(TimeSpan.FromSeconds(3));
		view.Window.OnBackdropReady();
		Assert.False(view.Window.IsVisible);
	});

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public Task EscapeAndBackgroundClickDismissImmediatelyDuringFocusGrace(bool escape) => OnUiThread(() =>
	{
		using var view = new PagedApps((_, _) => null);
		var window = view.Window;
		window.ShowActivated = false;
		window.OnBackdropReady();
		if (escape)
		{
			var source = HwndSource.FromHwnd(new WindowInteropHelper(window).Handle);
			window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, source, 1, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
		}
		else
			((Grid)window.Content).RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 1, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonDownEvent });
		Assert.True(window.Dismissing);
		return Task.CompletedTask;
	});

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
	public Task LaunchAllUsesTheMergedFolderInOrderAcrossPagesAndDismissesOnce() => OnUiThread(async () =>
	{
		var folder = new StartFolder("My workspace", ["03.lnk", "missing.lnk", "01.LNK", "03.LNK", "shell:unlisted", "02.lnk", "04.lnk"]);
		List<string> launched = [];
		using var view = new PagedApps((_, _) => null, [folder.EncodeEntry()], launched.Add);
		await view.Window.LoadAppsAsync();
		view.Layout();
		((Button)view.Current.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		view.Layout();
		Assert.Empty(launched);
		string label = GlimbarLocalization.TranslateFormat("Launch all ({0})", 4);
		IEnumerable<Button> Actions() => Descendants<Button>((Grid)view.Window.Content).Where(b => AutomationProperties.GetName(b) == label);
		Assert.Single(Actions());
		view.Search.Text = "tool 01";
		view.Layout();
		Assert.Empty(Actions());
		view.Search.Clear();
		view.Scroll(120);
		Assert.Equal(1, view.Current.Tag);
		var launch = Assert.Single(Actions());
		Assert.True(launch.Focusable);
		launch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		launch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		Assert.True(view.Window.Dismissing);
		Assert.Equal(["03.lnk", "01.lnk", "02.lnk", "04.lnk"], launched);
	});

	[Fact]
	public Task ClearingDisjointResultsRestoresTheSettledPageWithoutRebindingOrLeavingHiddenActionsLive() => OnUiThread(async () =>
	{
		var image = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Pbgra32, null, new int[1], 4);
		image.Freeze();
		using var view = new PagedApps((_, _) => image);
		await view.Window.LoadAppsAsync();
		view.Layout();
		var home = view.Current;
		var original = (Button)home.Children[0];
		var host = (Border)((StackPanel)((Border)original.Content).Child).Children[0];
		int pixels = (int)Math.Ceiling(host.Width * VisualTreeHelper.GetDpi(view.Window).DpiScaleX);
		await Task.WhenAll(Enumerable.Range(0, 108).Select(i => view.Catalog.GetIconAsync($"{i:00}.lnk", pixels)));
		await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
		view.Search.Text = "tool 2";
		view.Layout();
		var result = view.Current;
		Assert.False(home.IsHitTestVisible);
		Assert.Equal("Example Tool 20", AutomationProperties.GetName((Button)result.Children[0]));
		original.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
		view.Search.Clear();
		view.Layout();
		Assert.Same(home, view.Current);
		Assert.False(result.IsHitTestVisible);
		Assert.Same(original, home.Children[0]);
		Assert.Equal("Example Tool 00", AutomationProperties.GetName(original));
		Assert.Same(image, Assert.IsType<Image>(host.Child).Source);
	});

	[Fact]
	public Task ColdSwipeFillsJustTheExposedEdgeAndRapidReversalsStayWithinBudget() => OnUiThread(async () =>
	{
		using var view = new PagedApps((_, _) => null);
		await view.Window.LoadAppsAsync();
		view.Layout();
		var home = view.Current;
		int size = home.Columns * home.Rows;
		var strip = (Grid)home.Parent;
		UniformGrid Page(int page) => strip.Children.Cast<UniformGrid>().Single(g => (int)g.Tag == page);
		view.Scroll(6);
		var next = Page(1);
		var edge = next.Children.Cast<Button>().ToArray();
		Assert.Equal(Enumerable.Range(0, home.Rows).Select(row => size + row * home.Columns), edge.Select(b => (int)b.Tag));
		var positions = edge.Select(b => b.TranslatePoint(new Point(), next)).ToArray();
		view.Scroll(-6);
		view.Window.ReleasePanInput();
		await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
		view.Layout();
		Assert.Equal(2, strip.Children.Count);
		Assert.Equal(size, next.Children.Count);
		Assert.Equal(positions, edge.Select(b => b.TranslatePoint(new Point(), next)));
		for (int i = 1; i <= 15; i++)
		{
			view.Scroll(120);
			Assert.Equal(i, view.Current.Tag);
			if (i > 1) Assert.True(view.Current.Children.Count < size);
			Assert.InRange(strip.Children.Count, 2, 12);
		}
		double stride = ((TranslateTransform)Page(15).RenderTransform).X / 15;
		for (int i = 0; i < 120 && view.Window.IsPanMoving; i++)
		{
			view.Window.AdvancePan(1d / 60);
			view.Layout();
			Assert.InRange(strip.Children.Count, 2, 12);
			double position = -((TranslateTransform)strip.RenderTransform).X / stride;
			for (int page = (int)Math.Floor(position); page <= Math.Ceiling(position); page++)
			{
				double dx = strip.ActualWidth / home.Columns;
				double left = strip.TranslatePoint(new Point(page * stride, 0), (Grid)view.Window.Content).X;
				double width = ((Button)home.Children[0]).ActualWidth;
				for (int slot = 0; slot < size; slot++)
				{
					double x = left + (slot % home.Columns + 0.5) * dx;
					if (x + width / 2 > 0 && x - width / 2 < 720)
					{
						int index = page * size + slot;
						var tile = Assert.Single(Page(page).Children.Cast<Button>(), b => (int)b.Tag == index);
						Assert.Equal($"Example Tool {index:00}", AutomationProperties.GetName(tile));
					}
				}
			}
		}
		Assert.False(view.Window.IsPanMoving);
		await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
		Assert.Equal(size, Page(14).Children.Count);
		Assert.Equal(size, Page(16).Children.Count);
		view.Scroll(-90);
		view.Scroll(90);
		Assert.Equal(15, view.Current.Tag);
		view.Search.Text = "tool 1";
		Assert.False(view.Window.IsPanMoving);
		Assert.Equal(0, view.Current.Tag);
		view.Search.Clear();
		Assert.Equal(15, view.Current.Tag);
	});

	[Fact]
	public Task RecycledSearchTilesRejectLateImagesAndCommitTheVisiblePageAtSnap() => OnUiThread(async () =>
	{
		using var old = new ManualResetEventSlim();
		using var moving = new ManualResetEventSlim();
		using var view = new PagedApps((path, pixels) =>
		{
			if (path == "00.lnk") old.Wait(TimeSpan.FromSeconds(5));
			if (path is "20.lnk" or "26.lnk") moving.Wait(TimeSpan.FromSeconds(5));
			var image = BitmapSource.Create(pixels, pixels, 96, 96, PixelFormats.Pbgra32, null, new int[pixels * pixels], pixels * 4);
			image.Freeze();
			return image;
		});
		await view.Window.LoadAppsAsync();
		view.Layout();
		Button First() => (Button)view.Current.Children[0];
		Border Host() => (Border)((StackPanel)((Border)First().Content).Child).Children[0];
		var first = First();
		var host = Host();
		int pixels = (int)Math.Ceiling(host.Width * VisualTreeHelper.GetDpi(view.Window).DpiScaleX);
		var obsolete = view.Catalog.GetIconAsync("00.lnk", pixels);
		view.Search.Text = "e";
		await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
		view.Layout();
		var neighbour = ((Grid)view.Current.Parent).Children[1];
		view.Search.Text = "ex";
		Assert.Same(neighbour, ((Grid)view.Current.Parent).Children[1]);
		view.Search.Text = "tool 1";
		Assert.Same(first, First());
		Assert.Equal("Example Tool 10", AutomationProperties.GetName(first));
		var expected = await view.Catalog.GetIconAsync("10.lnk", pixels);
		old.Set();
		await obsolete;
		await Dispatcher.Yield(DispatcherPriority.Background);
		Assert.Same(expected, Assert.IsType<Image>(host.Child).Source);
		Assert.Equal(pixels, Assert.IsAssignableFrom<BitmapSource>(expected).PixelWidth);
		view.Search.Text = "tool 2";
		Assert.Null(host.Child);
		view.Scroll(120);
		var visible = Host();
		moving.Set();
		var next = await view.Catalog.GetIconAsync("26.lnk", pixels);
		var previous = await view.Catalog.GetIconAsync("20.lnk", pixels);
		await Dispatcher.Yield(DispatcherPriority.Background);
		Assert.True(view.Window.IsPanMoving);
		Assert.Null(visible.Child);
		Assert.Null(host.Child);
		for (int i = 0; i < 120 && view.Window.IsPanMoving; i++) view.Window.AdvancePan(1d / 60);
		Assert.Same(next, Assert.IsType<Image>(visible.Child).Source);
		Assert.Null(host.Child);
		await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
		Assert.Same(previous, Assert.IsType<Image>(host.Child).Source);

		// A window DPI change with the same DIP layout still needs a new device-pixel request.
		double scale = VisualTreeHelper.GetDpi(view.Window).DpiScaleX == 2 ? 1.25 : 2;
		VisualTreeHelper.SetRootDpi(view.Window, new DpiScale(scale, scale));
		await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
		view.Layout();
		Assert.Equal(1, view.Current.Tag);
		int resizedPixels = (int)Math.Ceiling(Host().Width * scale);
		var resized = await view.Catalog.GetIconAsync("26.lnk", resizedPixels);
		await Dispatcher.Yield(DispatcherPriority.Background);
		Assert.Same(resized, Assert.IsType<Image>(Host().Child).Source);
		Assert.Equal(resizedPixels, Assert.IsAssignableFrom<BitmapSource>(resized).PixelWidth);
	});

	private sealed class PagedApps : IDisposable
	{
		private readonly WindowChromeService _chrome;
		private readonly nint _hwnd;
		internal LaunchpadWindow Window { get; }
		internal LaunchpadCatalog Catalog { get; }
		internal UniformGrid Current => Descendants<UniformGrid>((Grid)Window.Content).First(g => g.IsHitTestVisible);
		internal TextBox Search => Descendants<TextBox>((Grid)Window.Content).Single();

		internal PagedApps(Func<string, int, ImageSource?> readIcon, IReadOnlyList<string>? layout = null, Action<string>? launch = null)
		{
			var apps = Enumerable.Range(0, 108).Select(i => new InstalledApp($"Example Tool {i:00}", $"{i:00}.lnk")).ToArray();
			var settings = new AppSettings { ReduceMotion = false, WindowTextSize = 1, LaunchpadItems = layout ?? apps.Select(a => a.ShellPath).ToArray() };
			Catalog = new LaunchpadCatalog(new AppLauncherCatalog
			{
				Apps = apps, AppsRefreshedAt = Environment.TickCount64, ShortcutsRefreshedAt = Environment.TickCount64
			}, readIcon);
			var icons = new WindowIconService();
			var theme = new ThemeService(icons);
			theme.ApplyThemeSettings(settings);
			var controls = new WindowControlFactory(theme, icons);
			_chrome = new WindowChromeService(theme);
			var menu = new TrayMenuService(theme, _chrome, new PopupService(null!), controls);
			Window = new LaunchpadWindow(settings, Catalog, icons, controls, menu, launch ?? (_ => Assert.Fail("Launch")), _ => Assert.Fail("Save"));
			_hwnd = new WindowInteropHelper(Window).EnsureHandle();
		}

		internal void Scroll(int delta)
		{
			Win32NativeApi.SendMessage(_hwnd, 0x020E, delta << 16, 0);
			Layout();
		}

		internal void Layout()
		{
			var root = (Grid)Window.Content;
			var size = new Size(720, 435);
			root.Measure(size);
			root.Arrange(new Rect(size));
			root.UpdateLayout();
		}

		public void Dispose()
		{
			Window.Close();
			_chrome.Dispose();
		}
	}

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
		var tint = Assert.IsType<SolidColorBrush>(background).Color;
		if (contrast) Assert.Equal(theme.LightSurface ? Colors.White : Colors.Black, tint);
		else
		{
			Assert.Equal(theme.GetSurfaceColor() with { A = tint.A }, tint);
			Assert.InRange(tint.A, (byte)148, (byte)220);
		}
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
		var ime = new KeyEventArgs(Keyboard.PrimaryDevice, source, 1, Key.ImeProcessed) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
		window.RaiseEvent(ime);
		Assert.False(ime.Handled);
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
