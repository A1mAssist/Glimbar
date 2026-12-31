using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Scene;
using static Glimbar.Windowing.GlimbarLocalization;

namespace Glimbar.Windowing;

internal sealed partial class LaunchpadWindow : Window
{
	private readonly LaunchpadCatalog _catalog;
	private readonly Task<IReadOnlyList<InstalledApp>> _inventory;
	private readonly WindowIconService _icons;
	private readonly WindowControlFactory _controls;
	private readonly TrayMenuService _menus;
	private readonly Action<string> _launch;
	private readonly Action<IReadOnlyList<string>> _save;
	private readonly bool _animate;
	private readonly bool _contrast;
	private readonly double _iconScale;
	private readonly Brush _accent;
	private readonly Brush _selectionFill;
	private readonly Brush _panelFill;
	private readonly Brush _edge;
	private readonly Grid _surface = new() { Background = Brushes.Transparent, ClipToBounds = true };
	private readonly Grid _content = new();
	private readonly Grid _pageHost = new();
	private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
	private readonly TextBlock _status = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
	private readonly TextBox _search;
	private readonly Border _header;
	private readonly Button _add;
	private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);
	private readonly HashSet<string> _manual = new(StringComparer.OrdinalIgnoreCase);
	private IReadOnlyList<string> _items;
	private IReadOnlyList<string> _results = [];
	private LaunchpadLayout.SearchIndex? _searchIndex;
	private TilePage _tiles = new();
	private int _folder = -1;
	private int _selection = -1;
	private int _page;
	private (int Page, int Selection)? _beforeSearch;
	private int _wheelCarry;
	private bool _horizontalWheel;
	private readonly DispatcherTimer _focusGrace = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(180) };
	private nint _previousWindow;
	private long _presentedAt;
	private string? _closeReason;
	private bool _wasActive;
	private bool _picking;
	private bool _loading = true;
	private bool _closed;
	internal bool Dismissing { get; private set; }
	private int PageSize => _tiles.Columns * _tiles.Rows;
	private bool Searching => !string.IsNullOrWhiteSpace(_search.Text);
	private bool InFolder => _folder >= 0 && !Searching;

	internal LaunchpadWindow(AppSettings settings, LaunchpadCatalog catalog, WindowIconService icons, WindowControlFactory controls,
		TrayMenuService menus, Action<string> launch, Action<IReadOnlyList<string>> save)
	{
		_catalog = catalog;
		// Overlap shell enumeration with window and backdrop creation, including on first open.
		_inventory = catalog.GetAppsAsync();
		_icons = icons;
		_controls = controls;
		_buttonTemplate = controls.CreateStartMenuButtonTemplate();
		_menus = menus;
		_launch = launch;
		_save = save;
		_items = settings.LaunchpadItems;
		_animate = !SettingValueCoercion.CoerceBool(settings.ReduceMotion, AccessibilitySettings.AreAnimationsDisabled());
		_contrast = SettingValueCoercion.CoerceBool(settings.HigherContrast, AccessibilitySettings.IsHighContrastEnabled());
		_iconScale = Math.Clamp(settings.LaunchpadIconSize, AppSettings.MinLaunchpadIconSize, AppSettings.MaxLaunchpadIconSize) / 100.0;
		Title = Translate("Launchpad");
		WindowStyle = WindowStyle.None;
		ResizeMode = ResizeMode.NoResize;
		Background = Brushes.Transparent;
		// Let DWM composite the full-screen glass instead of copying a layered window on every pan.
		WindowChrome.SetWindowChrome(this, new WindowChrome
		{
			CaptionHeight = 0, ResizeBorderThickness = new Thickness(0), CornerRadius = new CornerRadius(0),
			GlassFrameThickness = new Thickness(-1), UseAeroCaptionButtons = false
		});
		Topmost = true;
		ShowInTaskbar = false;
		WindowStartupLocation = WindowStartupLocation.Manual;
		UseLayoutRounding = true;
		var theme = controls.Theme;
		FontFamily = theme.BodyFontFamily;
		Foreground = _contrast ? (theme.LightSurface ? Brushes.Black : Brushes.White) : theme.PrimaryTextBrush;
		Resources[typeof(ToolTip)] = theme.CreateToolTipStyle();
		_accent = _contrast ? Foreground : theme.AccentTextBrush;
		_edge = _contrast ? Foreground : theme.ControlBorderBrush;
		var selection = ((SolidColorBrush)_accent).Color;
		_selectionFill = ThemeService.CreateArgbBrush(selection.R, selection.G, selection.B, 42);
		var paper = theme.ThemeBackgroundColor;
		_panelFill = theme.LightSurface && !_contrast
			? ThemeService.CreateArgbBrush(paper.R, paper.G, paper.B, 106)
			: theme.RowSelectedBackgroundBrush;
		Content = _surface;
		_content.LayoutTransform = new ScaleTransform(theme.UiScale, theme.UiScale);
		BuildBackdrop(settings.Surface);
		_surface.Children.Add(_content);
		_search = CreateInput(16);
		_header = BuildSearchField(_search, "Search apps");
		_header.HorizontalAlignment = HorizontalAlignment.Center;
		_header.VerticalAlignment = VerticalAlignment.Top;
		_search.TextChanged += (_, _) => { if (Searching || _beforeSearch != null) Refresh(searchChanged: true); };
		_add = BuildAddButton();
		_status.Text = Translate("Loading your apps…");
		_status.IsHitTestVisible = false;
		_status.FontSize = 17;
		_content.Children.Add(_pageHost);
		_pageHost.AddHandler(Button.ClickEvent, new RoutedEventHandler((_, e) =>
		{
			if (e.OriginalSource is TileButton tile && tile.Parent == _tiles) Open((int)tile.Tag);
		}));
		_content.Children.Add(_status);
		_content.Children.Add(_header);
		_content.Children.Add(_dots);
		_content.Children.Add(_add);
		_content.SizeChanged += (_, _) => RenderPage();
		DpiChanged += (_, e) =>
		{
			// Image also raises this routed event on first layout. Only the window changes the tile scale.
			if (e.OriginalSource != this || e.OldDpi.Equals(e.NewDpi)) return;
			Dispatcher.InvokeAsync(() =>
			{
				if (!_closed && !Dismissing && !_loading && _cell.Dpi != VisualTreeHelper.GetDpi(this).DpiScaleX) RenderPage();
			}, DispatcherPriority.Loaded);
		};
		_surface.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource == _surface) Back(clearSearch: false); };
		PreviewKeyDown += OnKey;
		PreviewMouseWheel += OnWheel;
		_panIdle.Tick += (_, _) => ReleasePanInput();
		SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(OnWheelMessage);
		PreviewMouseRightButtonUp += OnMenu;
		PreviewMouseMove += OnDrag;
		PreviewMouseLeftButtonUp += OnRelease;
		LostMouseCapture += (_, _) => { if (!IsMouseCaptured) EndDrag(); };
		_focusGrace.Tick += (_, _) =>
		{
			_focusGrace.Stop();
			CheckFocus(settled: true);
		};
		Activated += (_, _) => { _wasActive = true; _focusGrace.Stop(); };
		Deactivated += (_, _) =>
		{
			if (!_picking && !Dismissing && IsVisible) _focusGrace.Start();
		};
		Closing += (_, _) => LogClose();
		Closed += (_, _) => { _closed = true; _focusGrace.Stop(); CancelPanMotion(); EndDrag(); };
	}

	internal void Present(nint previousWindow)
	{
		_previousWindow = previousWindow;
		_presentedAt = Environment.TickCount64;
		Win32NativeApi.GetCursorPos(out var cursor);
		if (Win32NativeApi.GetMonitorAtPoint(cursor.X, cursor.Y) is not { Bounds: var bounds })
		{
			CloseNow("no-monitor");
			return;
		}
		var hwnd = new WindowInteropHelper(this).EnsureHandle();
		Win32NativeApi.SetWindowLongPtr(hwnd, -20, Win32NativeApi.GetWindowLongPtr(hwnd, -20) | 0x80);
		WindowBackdrop.Reattach(this);
		if (!Win32NativeApi.SetWindowPos(hwnd, Win32NativeApi.TopmostWindow, bounds.Left, bounds.Top, bounds.Width, bounds.Height, 16u))
		{
			CloseNow("position-failed");
			return;
		}
		var target = new PixelRect(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
		if (!WindowBackdrop.RefreshRegion(this, target, OnBackdropReady)) OnBackdropReady();
		_ = LoadAppsAsync();
	}

	internal void OnBackdropReady() => CheckFocus(settled: false);

	internal enum FocusAction { Wait, Reveal, Activate, Keep, Close }

	internal static bool CanActivate(nint previous, nint foreground, bool wasActive) =>
		!wasActive && previous != 0 && foreground == previous;

	internal static FocusAction DecideFocus(nint previous, nint hwnd, nint foreground, bool visible, bool settled, bool wasActive)
	{
		// Show can run a full layout while Windows briefly clears the foreground.
		if (visible && settled && CanActivate(previous, foreground, wasActive)) return FocusAction.Activate;
		if (foreground != 0 && (foreground == hwnd || (!visible && foreground == previous)))
			return visible ? FocusAction.Keep : FocusAction.Reveal;
		return settled ? FocusAction.Close : FocusAction.Wait;
	}

	private void CheckFocus(bool settled)
	{
		if (_closed || Dismissing || _picking) return;
		var hwnd = new WindowInteropHelper(this).Handle;
		var foreground = Win32NativeApi.GetForegroundWindow();
		switch (DecideFocus(_previousWindow, hwnd, foreground, IsVisible, settled, _wasActive))
		{
			case FocusAction.Wait:
				_focusGrace.Start();
				break;
			case FocusAction.Reveal:
				Reveal();
				break;
			case FocusAction.Activate:
				if (Activate()) FocusInputIfActive();
				else Dismiss("activation-failed", restore: false);
				break;
			case FocusAction.Close:
				if (!IsVisible) CloseNow("foreground-changed-before-show");
				else Dismiss(_wasActive ? "deactivated" : "activation-failed", restore: false);
				break;
		}
	}

	private void Reveal()
	{
		WindowBackdrop.ClearRegion(this);
		if (_animate)
		{
			_surface.BeginAnimation(OpacityProperty, Tween(0, 1, 150));
			var zoom = new ScaleTransform();
			_content.RenderTransform = zoom;
			_content.RenderTransformOrigin = new Point(0.5, 0.5);
			var grow = Tween(0.966, 1, 195);
			zoom.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
			zoom.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
		}
		// Show can run a full layout. Check again afterwards rather than activating over a new foreground.
		bool activate = ShowActivated;
		ShowActivated = false;
		Show();
		if (!activate || _closed || Dismissing) return;
		if (CanActivate(_previousWindow, Win32NativeApi.GetForegroundWindow(), _wasActive)) Activate();
		FocusInputIfActive();
	}

	private void FocusInputIfActive()
	{
		if (_closed || Dismissing) return;
		if (IsActive && Win32NativeApi.GetForegroundWindow() == new WindowInteropHelper(this).Handle)
			(_addPanel?.Input ?? _search).Focus();
		else _focusGrace.Start();
	}

	private static DoubleAnimation Tween(double from, double to, int ms) => new(from, to, TimeSpan.FromMilliseconds(ms))
	{
		EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
	};

	private void LogClose()
	{
		if (_presentedAt == 0) return;
		var foreground = Win32NativeApi.GetForegroundWindow();
		var buffer = new char[256];
		var name = new string(buffer, 0, Win32NativeApi.GetClassName(foreground, buffer, buffer.Length));
		AppLogger.Log($"Launchpad: close reason={_closeReason ?? "external"}, elapsed={Environment.TickCount64 - _presentedAt}ms, " +
			$"visible={IsVisible}, wasActive={_wasActive}, previous=0x{_previousWindow:X}, " +
			$"foreground=0x{foreground:X} ({TaskbarActivator.GetProcessName(foreground)}, class={name})");
	}

	internal void CloseNow(string reason)
	{
		_closeReason ??= reason;
		Close();
	}

	internal void Dismiss(string reason, bool restore = true)
	{
		if (Dismissing || _closed || _picking) return;
		_closeReason = reason;
		_focusGrace.Stop();
		Dismissing = true;
		WindowBackdrop.PauseForDismissal(this);
		CancelPanMotion();
		EndDrag();
		if (restore && IsActive && _previousWindow != 0 && Win32NativeApi.IsWindowVisible(_previousWindow) &&
			Win32NativeApi.GetForegroundWindow() == new WindowInteropHelper(this).Handle)
			Win32NativeApi.SetForegroundWindow(_previousWindow);
		if (!_animate || !restore || !IsVisible)
		{
			Close();
			return;
		}
		IsHitTestVisible = false;
		var fade = Tween(_surface.Opacity, 0, 108);
		fade.Completed += (_, _) => { if (!_closed) Close(); };
		_surface.BeginAnimation(OpacityProperty, fade);
	}

	private static bool IsLocalApp(string path) => Path.IsPathFullyQualified(path) && path[1] == ':' &&
		(path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) && File.Exists(path);

	internal async Task LoadAppsAsync()
	{
		var apps = await _inventory;
		if (_closed) return;
		_names.EnsureCapacity(apps.Count);
		foreach (var app in apps)
			_names.TryAdd(app.ShellPath, app.Name);
		var extra = _items.Where(entry => !_names.ContainsKey(entry)).SelectMany(PinnedFolderLayout.ExpandPin)
			.Where(path => !_names.ContainsKey(path)).ToArray();
		if (extra.Length > 0)
		{
			var found = await Task.Run(() => extra.Where(IsLocalApp).ToArray());
			if (_closed) return;
			foreach (string path in found) AddManual(path);
		}
		_items = LaunchpadLayout.Merge(_items, _names.Keys.ToArray());
		_searchIndex = null;
		_loading = false;
		_add.IsEnabled = true;
		Refresh();
	}

	private void Refresh(int select = -1, bool searchChanged = false)
	{
		if (_loading) return;
		EndDrag();
		bool searching = Searching;
		bool refining = searchChanged && searching && _beforeSearch != null && _page == 0 &&
			!IsPanMoving && !_strip.HasAnimatedProperties;
		if (searching) _beforeSearch ??= (_page, _selection);
		_page = 0;
		if (!searching && _beforeSearch is { } origin)
		{
			(_page, select) = origin;
			_beforeSearch = null;
		}
		var results = searching ? (_searchIndex ??= new(_items, _names)).Find(_search.Text)
			: InFolder ? StartFolder.ParseEntry(_items[_folder])!.Apps : _items;
		_selection = Math.Min(select < 0 && searching ? 0 : select, results.Count - 1);
		_wheelCarry = 0;
		if (refining && _results.SequenceEqual(results))
		{
			RetryFailedIcons();
			UpdateHighlights();
			return;
		}
		_results = results;
		RenderPage(reuseTiles: searchChanged);
	}

	private void Open(int index)
	{
		if (Dismissing || index < 0 || index >= _results.Count) return;
		string entry = _results[index];
		if (StartFolder.HasFolderPrefix(entry))
		{
			_folder = index;
			Refresh();
			_search.Focus();
			return;
		}
		Dismiss("launch", restore: false);
		_launch(entry);
	}

	private void Back(bool clearSearch = true)
	{
		if (_addPanel != null) CloseAddPanel();
		else if (_press != null) EndDrag();
		else if (_menu != null) CloseMenu();
		else if (_rename != null) FinishRename(cancel: true);
		else if (_search.Text.Length != 0 && clearSearch) _search.Clear();
		else if (InFolder)
		{
			int index = _folder;
			_folder = -1;
			Refresh(index);
		}
		else Dismiss(clearSearch ? "escape" : "background-click");
	}

	private void OnKey(object sender, KeyEventArgs e)
	{
		if (e.Key == Key.ImeProcessed || Dismissing) return;
		if (e.Key == Key.Escape)
		{
			e.Handled = true;
			Back();
			return;
		}
		if (_rename != null)
		{
			if (e.Key == Key.Enter) { e.Handled = true; FinishRename(cancel: false); }
			return;
		}
		if (_menu != null)
		{
			CloseMenu();
			if (e.Key == Key.Enter) { e.Handled = true; return; }
		}
		if (_press != null || _loading) return;
		if (Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.N or Key.O)
		{
			e.Handled = true;
			if (e.IsRepeat) return;
			if (e.Key == Key.N) ShowAddPanel();
			else PickApps();
			return;
		}
		if (_addPanel != null || Keyboard.Modifiers != ModifierKeys.None) return;
		if (Keyboard.FocusedElement is Button && e.Key is Key.Enter or Key.Space) return;
		int offset = e.Key switch
		{
			Key.Left => -1, Key.Right => 1,
			Key.Up => -_tiles.Columns, Key.Down => _tiles.Columns,
			_ => 0
		};
		if (offset != 0)
		{
			int index = _selection < 0 ? _page * PageSize : _selection + offset;
			Select(index);
		}
		else if (e.Key == Key.Enter && !e.IsRepeat) Open(_selection);
		else if (e.Key is Key.PageUp or Key.PageDown) ChangePage(_page + (e.Key == Key.PageUp ? -1 : 1), keyboard: true);
		else if (e.Key == Key.F2 && !Searching) BeginRename(InFolder ? _folder : _selection);
		else if (e.Key == Key.Delete && InFolder && _selection >= 0) MoveOut(_results[_selection]);
		else return;
		e.Handled = true;
	}

	private void OnWheel(object sender, MouseWheelEventArgs e) => e.Handled = ScrollPages(e.Delta, horizontal: false);

	private nint OnWheelMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
	{
		// WPF only forwards vertical wheels. WM_MOUSEHWHEEL is positive to the right.
		if (message == 0x020E) handled = ScrollPages(-(short)(wParam >> 16), horizontal: true);
		return 0;
	}

	private bool ScrollPages(int delta, bool horizontal)
	{
		if (Dismissing || _addPanel != null || _menu != null || _rename != null || _loading || (_press != null && _ghost == null)) return false;
		if (PageSize < 1 || _results.Count <= PageSize || delta == 0) return true;
		if (_horizontalWheel != horizontal) _wheelCarry = 0;
		_horizontalWheel = horizontal;
		double position = -_pan.X / _stride;
		const double notch = WheelStepAccumulator.WheelDeltaPerStep;
		if (horizontal && _animate && _ghost == null && Math.Abs(delta) < notch)
		{
			// Follow precision scrolling directly, then snap only after the last packet.
			double next = Math.Clamp(position - delta / notch, 0, (_results.Count - 1) / PageSize);
			if (next == position && !IsPanMoving) return true;
			int nearest = (int)(delta < 0 ? Math.Floor(next + 0.5) : Math.Ceiling(next - 0.5));
			ChangePage(nearest, scrollPosition: next);
			return true;
		}

		(int steps, _wheelCarry) = WheelStepAccumulator.Accumulate(_wheelCarry, delta);
		int direction = Math.Sign(steps);
		if (direction == 0) return true;
		// On reversal, don't keep travelling toward pages that have not reached the screen.
		int page = _page + direction;
		if (direction * (page - position) < 0)
			page = (int)(direction > 0 ? Math.Ceiling(position) : Math.Floor(position));
		ChangePage(page);
		return true;
	}

	private void ChangePage(int page, bool keyboard = false, double? scrollPosition = null)
	{
		if (PageSize < 1 || page < 0 || page * PageSize >= _results.Count) return;
		if (page != _page) _selection = keyboard || Searching ? page * PageSize : -1;
		else if (scrollPosition == null) return;
		ShowPage(page, scrollPosition);
	}

	private void Select(int index)
	{
		if (_results.Count == 0 || PageSize < 1) return;
		_selection = Math.Clamp(index, 0, _results.Count - 1);
		if (_selection / PageSize != _page) ShowPage(_selection / PageSize);
		else UpdateHighlights();
	}
}
