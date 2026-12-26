using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using static Glimbar.Windowing.GlimbarLocalization;

namespace Glimbar.Windowing;

internal sealed partial class TaskViewWindow : Window
{
	private readonly TaskViewSession _session;
	private readonly WindowControlFactory _controls;
	private readonly bool _reduce;
	private readonly TaskViewDesktopBar _header;
	private readonly Canvas _canvas = new() { ClipToBounds = true, Background = Brushes.Transparent };
	private readonly TextBlock _empty = new() { Text = Translate("No open windows on this display"), FontSize = 17,
		VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
	private readonly StackPanel _pager = new() { HorizontalAlignment = HorizontalAlignment.Center,
		VerticalAlignment = VerticalAlignment.Bottom, Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
	private readonly TextBlock _status = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 13,
		TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 40, Margin = new Thickness(14, 0, 8, 0) };
	private readonly TextBlock _pageText = new() { VerticalAlignment = VerticalAlignment.Center, FontSize = 13, Margin = new Thickness(5, 0, 5, 0) };
	private TaskViewSnapBar? _snap;
	private readonly TranslateTransform _slide = new();
	private readonly List<TaskViewTile> _tiles = [];
	private readonly List<TaskViewSource> _sources = [];
	private readonly Button _back, _next;
	private readonly ControlTemplate _buttonTemplate, _hitTemplate;
	private nint _hwnd;
	private MonitorInfo _monitor;
	private Size _size;
	private double _scale, _progress;
	private int _selected, _page;
	private int _preparedCaptions;
	private int _iconDeliveryPending;
	private TaskViewTile? _press;
	private Point _down;
	private bool _draggingTile;
	private TaskViewTile? _ghost;
	private long _lastFrame;
	private bool _hovering;
	private int Capacity => TaskViewLayout.Capacity(_size);
	private int Pages => Math.Max(1, (_sources.Count + Capacity - 1) / Capacity);

	internal static WindowControlFactory CreateControls(bool warm)
	{
		// Keep the theme and frozen glyphs on this dispatcher. No HWND or desktop is sampled here.
		var icons = new WindowIconService();
		var theme = new ThemeService(icons);
		var controls = new WindowControlFactory(theme, icons);
		if (warm)
		{
			icons.RenderGlimbarIcon(GlimbarIcon.LayoutGrid, 22);
			icons.RenderGlimbarIcon(GlimbarIcon.X, 17);
			icons.RenderGlimbarIcon(GlimbarIcon.AppWindow, 32);
			var button = new Button { Template = controls.CreateStartMenuButtonTemplate(), FontFamily = theme.BodyFontFamily,
				Content = new TextBlock { Text = Translate("Task view"), FontWeight = FontWeights.Medium, FontSize = 13 } };
			button.Measure(new Size(240, TaskViewLayout.Caption));
		}
		return controls;
	}

	internal TaskViewWindow(WindowControlFactory controls, TaskViewSession session, bool reduce)
	{
		_controls = controls;
		_session = session;
		_reduce = reduce;
		var theme = controls.Theme;
		Title = Translate("Task view");
		ShowInTaskbar = ShowActivated = false;
		Topmost = true;
		WindowStyle = WindowStyle.None;
		ResizeMode = ResizeMode.NoResize;
		WindowStartupLocation = WindowStartupLocation.Manual;
		UseLayoutRounding = true;
		FontFamily = theme.BodyFontFamily;
		Background = theme.WindowSurfaceBrush;
		Foreground = theme.PrimaryTextBrush;
		_empty.Foreground = _status.Foreground = theme.SecondaryTextBrush;
		Resources[typeof(ToolTip)] = theme.CreateToolTipStyle();
		var root = new Grid { ClipToBounds = true };
		var accent = ((SolidColorBrush)theme.HighlightBrush).Color;
		if (!SystemParameters.HighContrast)
			root.Background = new RadialGradientBrush(accent, accent with { A = 0 })
			{
				Center = new Point(0.48, 0), GradientOrigin = new Point(0.48, 0), RadiusX = 0.74, RadiusY = 0.86,
				Opacity = theme.LightSurface ? 0.14 : 0.20
			};
		_buttonTemplate = controls.CreateStartMenuButtonTemplate();
		var hit = new FrameworkElementFactory(typeof(Border));
		hit.SetValue(Border.BackgroundProperty, Brushes.Transparent);
		_hitTemplate = new ControlTemplate(typeof(Button)) { VisualTree = hit };
		_header = new TaskViewDesktopBar(controls, session, _buttonTemplate) { RenderTransform = _slide };
		_back = PageButton(GlimbarIcon.ChevronLeft, -1);
		_next = PageButton(GlimbarIcon.ChevronRight, 1);
		_pager.Children.Add(_status);
		_pager.Children.Add(_back);
		_pager.Children.Add(_pageText);
		_pager.Children.Add(_next);
		root.Children.Add(_canvas);
		root.Children.Add(_empty);
		root.Children.Add(_header);
		root.Children.Add(_pager);
		Content = root;
		_canvas.MouseLeftButtonDown += (_, e) => { if (e.OriginalSource == _canvas) session.Choose(null); };
		PreviewKeyDown += KeyPressed;
		MouseWheel += (_, e) => { if (!_header.IsMouseOver && _ghost == null) ChangePage(Math.Sign(-e.Delta)); };
		PreviewMouseMove += Drag;
		PreviewMouseLeftButtonUp += Release;
		LostMouseCapture += (_, _) => { if (_press?.IsMouseCaptured == false) StopDrag(); };
		Closed += (_, _) => ClearTiles();
	}

	private Button PageButton(GlimbarIcon icon, int direction)
	{
		var button = new Button { Width = 32, Height = 32, Cursor = Cursors.Hand,
			Content = _controls.CreateGlimbarIconShape(icon, 18, Foreground), Template = _buttonTemplate };
		AutomationProperties.SetName(button, Translate(direction < 0 ? "Previous page" : "Next page"));
		button.Click += (_, _) => ChangePage(direction);
		return button;
	}

	internal bool Prepare(MonitorInfo monitor, IReadOnlyList<OverviewDesktop> desktops, IReadOnlyList<TaskViewSource> windows)
	{
		_monitor = monitor;
		var bounds = monitor.Bounds;
		_hwnd = new WindowInteropHelper(this).EnsureHandle();
		Win32NativeApi.SetWindowLongPtr(_hwnd, -20, Win32NativeApi.GetWindowLongPtr(_hwnd, -20) | 0x80);
		if (!Win32NativeApi.SetWindowPos(_hwnd, Win32NativeApi.TopmostWindow, bounds.Left, bounds.Top, bounds.Width, bounds.Height, 16u)) return false;
		CaptureExclusionState.ApplyWindowDisplayAffinity(_hwnd);
		HwndSource.FromHwnd(_hwnd)?.AddHook(WatchDisplay);
		RefreshWindows(desktops, windows);
		return true;
	}

	internal void RefreshWindows(IReadOnlyList<OverviewDesktop>? desktops, IReadOnlyList<TaskViewSource> windows)
	{
		nint handle = Win32NativeApi.MonitorFromInfo(_monitor);
		double scale = Math.Max(1, Win32NativeApi.GetDpiForWindow(_hwnd) / 96d);
		var feedback = _status.Text;
		Populate(_monitor.Bounds, scale, desktops, windows.Where(w => w.Monitor == handle).ToArray());
		if (desktops == null) _status.Text = feedback;
	}

	private nint WatchDisplay(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
	{
		if (msg is 0x007E or 0x02E0) Dispatcher.BeginInvoke(_session.Dispose);
		return 0;
	}

	internal void Populate(NativeRect bounds, double scale, IReadOnlyList<OverviewDesktop>? desktops, IReadOnlyList<TaskViewSource> sources)
	{
		_monitor.Bounds = bounds;
		_scale = scale;
		_size = new Size(bounds.Width / scale, bounds.Height / scale);
		_sources.Clear();
		foreach (var source in sources)
		{
			Rect rect = source.Frame;
			rect.Offset(-bounds.Left, -bounds.Top);
			rect.Scale(1 / scale, 1 / scale);
			if (source.Minimized)
			{
				double ratio = Math.Min(1, 56 / Math.Max(rect.Width, rect.Height));
				rect = new Rect((_size.Width - rect.Width * ratio) / 2, _size.Height + 4, rect.Width * ratio, rect.Height * ratio);
			}
			_sources.Add(source with { Frame = rect });
		}
		_page = Math.Min(_page, Pages - 1);
		if (desktops != null) _header.SetDesktops(desktops);
		BuildPage();
	}

	internal void SetDesktops(IReadOnlyList<OverviewDesktop> desktops)
	{
		_header.SetDesktops(desktops);
		RefreshPager();
	}

	private void RefreshPager()
	{
		_back.Visibility = _next.Visibility = _pageText.Visibility = Pages > 1 ? Visibility.Visible : Visibility.Collapsed;
		_back.IsEnabled = _page > 0;
		_next.IsEnabled = _page + 1 < Pages;
		_back.Opacity = _back.IsEnabled ? 1 : 0.4;
		_next.Opacity = _next.IsEnabled ? 1 : 0.4;
		_pageText.Text = $"{_page + 1}  /  {Pages}";
		_status.Width = Math.Clamp(_size.Width - (Pages > 1 ? 588 : 450), 120, 330);
		_status.Text = Translate(_status.Width < 240 ? "Drag to a zone" : "Drag a window to a zone, display or desktop. Click a zone to place the selected window.");
	}

	internal void RefreshWorkspace() => _header.RefreshWorkspace();

	internal void Report(string message) => _status.Text = message;

	internal void ShowError() => _status.Text = Translate("Windows couldn't complete that desktop action.");

	internal void Prune(nint removed = 0)
	{
		if (_press != null) return;
		bool changed = _sources.RemoveAll(w => w.Handle == removed || !w.Alive) != 0;
		int first = _page * Capacity, end = Math.Min(_sources.Count, first + Capacity);
		for (int i = first; i < end; i++)
		{
			var item = _sources[i];
			bool preview = TaskViewSource.CanPreview(item.Handle);
			if (item.Preview == preview) continue;
			_sources[i] = item with { Preview = preview };
			changed = true;
		}
		if (!changed) return;
		_page = Math.Min(_page, Pages - 1);
		BuildPage();
	}

	private void ChangePage(int delta)
	{
		int page = Math.Clamp(_page + delta, 0, Pages - 1);
		if (page == _page || _press != null) return;
		_page = page;
		_selected = 0;
		BuildPage();
	}

	private void BuildPage()
	{
		StopDrag();
		StopHover();
		// A close or a placement often changes one window. Keep unaffected DWM sessions and icon reads.
		var previous = _tiles.ToDictionary(t => t.Source);
		_tiles.Clear();
		int first = _page * Capacity;
		var frames = new Rect[Math.Min(Capacity, _sources.Count - first)];
		for (int i = 0; i < frames.Length; i++) frames[i] = _sources[first + i].Frame;
		var placement = TaskViewLayout.Arrange(_size, frames);
		_preparedCaptions = 0;
		for (int i = 0; i < frames.Length; i++)
		{
			var item = _sources[first + i];
			if (previous.Remove(item, out var existing))
			{
				existing.Retarget(placement[i]);
				_tiles.Add(existing);
				continue;
			}
			var tile = new TaskViewTile(_controls, item, placement[i], _reduce, _hitTemplate, _buttonTemplate,
				() => _session.Choose(item), Hover);
			tile.PreviewMouseLeftButtonDown += (_, args) =>
			{
				if (tile.IsCloseTarget || !tile.CaptureMouse()) return;
				args.Handled = true;
				_press = tile;
				_down = args.GetPosition(_canvas);
			};
			_tiles.Add(tile);
		}
		foreach (var old in previous.Values)
		{
			_canvas.Children.Remove(old);
			old.Dispose();
		}
		for (int i = _tiles.Count - 1; i >= 0; i--)
		{
			var tile = _tiles[i];
			if (tile.Parent == null) _canvas.Children.Add(tile);
			Panel.SetZIndex(tile, -i);
		}
		Select(Math.Min(_selected, _tiles.Count - 1));
		RefreshPager();
		Draw(_progress, null);
		if (_hwnd == 0 || _tiles.Count == 0) return;
		Action ready = ScheduleIconDelivery;
		foreach (var tile in _tiles) tile.QueueIconRead(ready);
	}

	// Fast windows can share a dispatcher turn without waiting for an unresponsive one.
	private void ScheduleIconDelivery()
	{
		if (Interlocked.Exchange(ref _iconDeliveryPending, 1) == 0)
			Dispatcher.BeginInvoke(DeliverIcons);
	}

	private void DeliverIcons()
	{
		Interlocked.Exchange(ref _iconDeliveryPending, 0);
		foreach (var tile in _tiles) tile.ApplyReadyIcon();
	}

	private void ClearTiles()
	{
		StopDrag();
		ClearDrop();
		StopHover();
		foreach (var tile in _tiles) tile.Dispose();
		_tiles.Clear();
		_canvas.Children.Clear();
	}

	private void Select(int index)
	{
		_selected = Math.Max(0, index);
		for (int i = 0; i < _tiles.Count; i++) _tiles[i].Highlight(i == _selected);
	}

	internal void Step(int delta)
	{
		if (_tiles.Count == 0 || _press != null) return;
		int index = (_page * Capacity + _selected + delta + _sources.Count) % _sources.Count;
		ChangePage(index / Capacity - _page);
		Select(index % Capacity);
	}

	private void KeyPressed(object sender, KeyEventArgs args)
	{
		if (_header.Editing) return;
		if (_press != null && args.Key != Key.Escape) return;
		switch (args.Key)
		{
			case Key.Escape:
				if (_press != null) StopDrag();
				else _session.Choose(null);
				break;
			case Key.Tab: Step(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1); break;
			case Key.Left: Step(-1); break;
			case Key.Right: Step(1); break;
			case Key.Down: case Key.Up:
				if (_tiles.Count == 0) break;
				var from = _tiles[_selected].Target;
				int next = _tiles.FindIndex(t => t.Target.Top >= from.Bottom);
				int previous = _tiles.FindLastIndex(t => t.Target.Bottom <= from.Top);
				int row = args.Key == Key.Down ? next : previous;
				if (row < 0) break;
				var target = _tiles[row].Target;
				var nearest = _tiles.Where(t => t.Target.Top < target.Bottom && t.Target.Bottom > target.Top)
					.MinBy(t => Math.Abs(t.Target.Left + t.Target.Right - from.Left - from.Right));
				Select(_tiles.IndexOf(nearest!));
				break;
			case Key.PageUp: ChangePage(-1); break;
			case Key.PageDown: ChangePage(1); break;
			case Key.Enter when _tiles.Count > 0: _session.Choose(_tiles[_selected].Source); break;
			case Key.Delete when _tiles.Count > 0:
				if (!args.IsRepeat) _tiles[_selected].CloseWindow();
				break;
			default: return;
		}
		args.Handled = true;
	}

	private void Drag(object sender, MouseEventArgs e)
	{
		if (_press == null) return;
		if (e.LeftButton != MouseButtonState.Pressed) { StopDrag(); return; }
		Point point = e.GetPosition(_canvas);
		if (!_draggingTile && (point - _down).Length < 7) return;
		_draggingTile = true;
		_session.DragOver(this, _press.Source, TaskViewLayout.ScreenPoint(point, _monitor.Bounds, _scale));
	}

	private void Release(object sender, MouseButtonEventArgs e)
	{
		if (_press == null) return;
		var source = _press.Source;
		bool click = !_draggingTile && new Rect(_press.RenderSize).Contains(e.GetPosition(_press));
		var target = _draggingTile ? _session.DragOver(this, source,
			TaskViewLayout.ScreenPoint(e.GetPosition(_canvas), _monitor.Bounds, _scale)) : null;
		e.Handled = true;
		StopDrag();
		if (click) _session.Choose(source);
		else if (target is { } drop) _session.Drop(source, drop);
	}

	private void StopDrag()
	{
		var tile = _press;
		_press = null;
		tile?.ReleaseMouseCapture();
		if (!_draggingTile) return;
		_draggingTile = false;
		_session.ClearDrop();
	}

	internal bool CheckPress()
	{
		if (_press != null && !_press.Source.Alive) StopDrag();
		return _press != null;
	}

	private void Hover(TaskViewTile tile)
	{
		if (_progress != 1 || _draggingTile || !_tiles.Contains(tile)) return;
		if (tile.IsMouseOver) Select(_tiles.IndexOf(tile));
		if (!_hovering && !_reduce)
		{
			_hovering = true;
			CompositionTarget.Rendering += AnimateHover;
		}
	}

	private void AnimateHover(object? sender, EventArgs e)
	{
		if (_progress != 1 || !Draw(1, null)) StopHover();
	}

	private void StopHover()
	{
		if (!_hovering) return;
		_hovering = false;
		CompositionTarget.Rendering -= AnimateHover;
	}

	internal bool Draw(double progress, TaskViewSource? chosen)
	{
		if (_press != null && progress != 1) StopDrag();
		if (_progress != progress || _lastFrame == 0)
		{
			if (_lastFrame == 0 || (_progress == 1) != (progress == 1))
			{
				_header.IsHitTestVisible = _canvas.IsHitTestVisible = progress == 1;
				_pager.Visibility = progress == 1 ? Visibility.Visible : Visibility.Hidden;
			}
			_slide.Y = -(1 - progress) * TaskViewLayout.Header;
			_progress = progress;
		}
		if (_tiles.Count == 0 || _empty.Visibility == Visibility.Visible)
			_empty.Visibility = _tiles.Count == 0 && progress > 0.8 ? Visibility.Visible : Visibility.Hidden;
		if (_snap == null && progress > 0.8) PrepareSnapBar();
		long now = Stopwatch.GetTimestamp();
		double elapsed = Math.Min(0.033, Stopwatch.GetElapsedTime(_lastFrame, now).TotalSeconds);
		_lastFrame = now;
		bool again = false;
		// Spread template creation and text formatting over the gesture, never ahead of the first frame.
		if (progress is > 0 and <= 0.90 && chosen == null)
		{
			int end = Math.Min(_tiles.Count, _preparedCaptions + 3);
			while (_preparedCaptions < end) _tiles[_preparedCaptions++].PrepareCaption();
		}
		for (int i = _tiles.Count - 1; i >= 0; i--)
		{
			var tile = _tiles[i];
			double amount = chosen == tile.Source ? progress * progress : progress;
			again |= tile.Draw(_hwnd, _scale, amount, elapsed);
		}
		return again;
	}
}
