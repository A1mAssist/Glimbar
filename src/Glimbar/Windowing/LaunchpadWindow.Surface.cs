using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Scene;
using static Glimbar.Windowing.GlimbarLocalization;

namespace Glimbar.Windowing;

internal sealed partial class LaunchpadWindow
{
	private readonly ControlTemplate _tileTemplate = new(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
	private Grid? _folderTitle;
	private Grid _strip = new();
	private readonly TranslateTransform _pan = new();
	private const int WarmPageBudget = 12;
	private double _stride;
	private bool _warmQueued;

	private void BuildBackdrop(string surface)
	{
		var theme = _controls.Theme;
		var glass = new Border { Background = theme.WindowSurfaceBrush, IsHitTestVisible = false };
		_surface.Children.Add(glass);
		if (_contrast)
		{
			glass.Background = theme.LightSurface ? Brushes.White : Brushes.Black;
			return;
		}
		if (theme.LightSurface)
		{
			// The backdrop lets more of a dark desktop through. Keep dark labels on a light base.
			_surface.Background = theme.WindowSurfaceBrush;
			glass.Opacity = 0.4;
		}
		WindowBackdrop.Attach(this, glass, 0, theme.GetSurfaceColor(), isCompact: true);
		if (surface is "pureblack" or "purewhite") return;
		var accent = ((SolidColorBrush)theme.HighlightBrush).Color;
		var glow = new RadialGradientBrush(accent, accent with { A = 0 })
		{
			Opacity = theme.LightSurface ? 0.12 : 0.18,
			Center = new Point(0.71, 0.09), GradientOrigin = new Point(0.71, 0.09), RadiusX = 0.8, RadiusY = 1
		};
		glow.Freeze();
		_surface.Children.Add(new Border { Background = glow, IsHitTestVisible = false });
	}

	private TextBox CreateInput(double fontSize)
	{
		var input = _controls.CreateTextBox("", double.NaN);
		input.FontSize = fontSize;
		input.Foreground = input.CaretBrush = Foreground;
		input.SelectionBrush = _accent;
		input.Background = Brushes.Transparent;
		input.BorderThickness = input.Padding = new Thickness(0);
		input.MaxLength = 128;
		return input;
	}

	private Button IconButton(GlimbarIcon glyph, string label, Action click)
	{
		var button = new Button
		{
			Content = _controls.CreateGlimbarIconShape(glyph, 19, Foreground),
			Width = 34, Height = 34, Cursor = Cursors.Hand, Focusable = false,
			ToolTip = Translate(label), Template = _controls.CreateStartMenuButtonTemplate()
		};
		AutomationProperties.SetName(button, Translate(label));
		button.Click += (_, _) => click();
		return button;
	}

	private Border BuildSearchField(TextBox input, string label)
	{
		var glyph = _controls.CreateGlimbarIconShape(GlimbarIcon.Search, 19, Foreground);
		glyph.HorizontalAlignment = HorizontalAlignment.Left;
		glyph.Margin = new Thickness(17, 0, 0, 0);
		glyph.Opacity = _contrast ? 1 : 0.88;
		input.Margin = new Thickness(46, 0, 42, 0);
		AutomationProperties.SetName(input, Translate(label));
		var hint = new TextBlock
		{
			Text = Translate(label), FontSize = input.FontSize, IsHitTestVisible = false,
			Margin = new Thickness(48, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
			Foreground = Foreground, Opacity = _contrast ? 1 : 0.8
		};
		var clear = IconButton(GlimbarIcon.X, "Clear", () => { input.Clear(); input.Focus(); });
		clear.HorizontalAlignment = HorizontalAlignment.Right;
		clear.Margin = new Thickness(0, 0, 8, 0);
		clear.Visibility = Visibility.Collapsed;
		input.TextChanged += (_, _) =>
		{
			hint.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
			clear.Visibility = input.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
		};
		var header = new Border
		{
			Background = _panelFill, BorderBrush = _edge,
			BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(28),
			Child = new Grid { Children = { glyph, hint, input, clear } }
		};
		input.GotKeyboardFocus += (_, _) => header.BorderBrush = _accent;
		input.LostKeyboardFocus += (_, _) => header.BorderBrush = _edge;
		header.MouseLeftButtonDown += (_, _) => input.Focus();
		return header;
	}

	private void RenderPage(Dictionary<string, Button>? reusable = null)
	{
		double width = _content.ActualWidth, height = _content.ActualHeight;
		if (width < 1 || height < 1) return;
		double top = Math.Clamp(height * 0.078, 12, 96);
		_header.Margin = new Thickness(0, top, 0, 0);
		_header.Width = Math.Min(388, width * 0.76);
		_header.Height = Math.Clamp(height * 0.056, 40, 50);
		double footer = Math.Clamp(height * 0.067, 22, 80);
		_dots.VerticalAlignment = VerticalAlignment.Bottom;
		_dots.Margin = new Thickness(0, 0, 0, footer - 16);
		_add.Margin = new Thickness(0, 0, Math.Max(15, width * 0.043), footer - _add.Height / 2);
		if (_loading) return;

		_failedSearchIcons = null;
		_status.Visibility = _results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
		_status.Text = Translate(Searching ? "No matches" : "No apps found yet");
		_add.Visibility = InFolder ? Visibility.Collapsed : Visibility.Visible;
		int columns = Math.Clamp((int)Math.Round(width / 220), 2, 10);
		int rows = Math.Clamp((int)Math.Round(height / 205), 1, 5);
		double gridTop = top + _header.Height + Math.Clamp(height * 0.06, 10, 75);
		double space = Math.Max(90, height - gridTop - footer - Math.Min(56, height * 0.045));
		double dx = Math.Min(width * 0.86 / columns, 220);
		double dy = Math.Min(space / rows, 195);
		if (InFolder)
		{
			columns = Math.Min(columns, Math.Clamp(_results.Count, 2, 5));
			rows = Math.Clamp((_results.Count + columns - 1) / columns, 1, Math.Max(1, rows - 1));
			dx = Math.Min(dx, 160);
			dy = Math.Min(dy, Math.Max(85, (space - 74) / rows));
		}
		else if (Searching && _results.Count > 0) columns = Math.Min(columns, _results.Count);
		_tiles = new UniformGrid { Columns = columns, Rows = rows };
		int pages = Math.Max(1, (_results.Count + PageSize - 1) / PageSize);
		_page = _selection >= 0 ? _selection / PageSize : Math.Min(_page, pages - 1);
		_strip = new Grid { Width = dx * columns, Height = dy * rows, RenderTransform = _pan };
		_stride = InFolder ? _strip.Width : Math.Ceiling((width + _strip.Width) / 2) + 1;
		ResetPan(-_stride * _page);
		AddPage(_tiles, _page);
		FillPage(_tiles, PageSize, reusable);
		UpdateHighlights();
		DrawDots(pages);
		_pageHost.Margin = new Thickness(0, gridTop, 0, 0);
		_pageHost.VerticalAlignment = VerticalAlignment.Top;
		_pageHost.Height = space;
		_folderTitle = null;
		_pageHost.Children.Clear();
		_pageHost.Children.Add(InFolder ? FolderCard() : _strip);
		if (pages > 1) QueueWarmup();
	}

	private void AddPage(UniformGrid grid, int page)
	{
		grid.Tag = page;
		grid.RenderTransform = new TranslateTransform(page * _stride, 0);
		grid.IsHitTestVisible = page == _page;
		_strip.Children.Add(grid);
	}

	private UniformGrid GetPage(int page)
	{
		foreach (UniformGrid grid in _strip.Children)
			if ((int)grid.Tag == page) return grid;
		var added = new UniformGrid { Columns = _tiles.Columns, Rows = _tiles.Rows };
		AddPage(added, page);
		return added;
	}

	private bool FillPage(UniformGrid grid, int batch, Dictionary<string, Button>? reusable = null)
	{
		int first = (int)grid.Tag * PageSize;
		int last = Math.Min(first + PageSize, _results.Count);
		int start = first + grid.Children.Count;
		if (start >= last && grid != _tiles) return false;
		double dx = _strip.Width / grid.Columns, dy = _strip.Height / grid.Rows;
		double size = TileIconSize(dx, dy, _iconScale);
		for (int i = start; i < Math.Min(last, start + batch); i++)
		{
			if (reusable != null && reusable.Remove(_results[i], out var tile))
			{
				tile.Tag = i;
				grid.Children.Add(tile);
			}
			else grid.Children.Add(BuildTile(i, dx, dy, size));
		}
		if (grid == _tiles) _catalog.PrioritizeIcons(_results.Skip(first).Take(PageSize));
		return start < last;
	}

	// Let input and rendering run between small batches of offscreen tiles.
	private void QueueWarmup()
	{
		if (_warmQueued) return;
		_warmQueued = true;
		Dispatcher.InvokeAsync(() =>
		{
			_warmQueued = false;
			if (_closed || Dismissing || IsPanMoving) return;
			if (WarmClosest()) QueueWarmup();
			else TrimPages();
		}, DispatcherPriority.Background);

		bool WarmClosest()
		{
			int pages = (_results.Count + PageSize - 1) / PageSize;
			for (int distance = 1; distance < pages; distance++)
				if (Warm(_page + distance) || Warm(_page - distance)) return true;
			return false;
		}
		bool Warm(int page) => page >= 0 && page * PageSize < _results.Count && FillPage(GetPage(page), 4);
	}

	private void ShowPage(int page, double? scrollPosition = null, double? carryVelocity = null)
	{
		int previous = _page;
		if (page != previous)
		{
			_tiles.IsHitTestVisible = false;
			_page = page;
			_tiles = GetPage(page);
			FillPage(_tiles, PageSize);
			_tiles.IsHitTestVisible = true;
			UpdateHighlights();
			DrawDots((_results.Count + PageSize - 1) / PageSize);
			QueueWarmup();
		}

		if (scrollPosition is double offset)
		{
			// Follow precision input directly; release momentum takes over when packets stop.
			FollowPanInput(-offset * _stride);
			if (offset != page) FillPage(GetPage(page + Math.Sign(offset - page)), PageSize);
			return;
		}
		double from = _pan.X, to = -page * _stride;
		bool jump = Math.Abs(page - previous) > 1 && Math.Abs(from - to) > _stride;
		if (!_animate || _ghost != null || jump)
		{
			ResetPan(to);
			if (_animate && _ghost == null && jump) _strip.BeginAnimation(OpacityProperty, Tween(0.45, 1, 130));
			TrimPages();
			QueueWarmup();
		}
		else StartPanSpring(to, carryVelocity ?? (_panRendering ? _panSpring.Velocity : 0));
	}

	private void TrimPages()
	{
		if (_strip.Children.Count <= WarmPageBudget) return;
		int pages = (_results.Count + PageSize - 1) / PageSize;
		int start = Math.Clamp(_page - WarmPageBudget / 2, 0, Math.Max(0, pages - WarmPageBudget));
		int first = Math.Min(_page, start), last = Math.Max(_page, start + WarmPageBudget - 1);
		for (int i = _strip.Children.Count - 1; i >= 0; i--)
			if (_strip.Children[i] is UniformGrid { Tag: int index } && (index < first || index > last)) _strip.Children.RemoveAt(i);
		if (_failedSearchIcons != null)
			foreach (var (path, host) in _failedSearchIcons)
				if (!host.IsDescendantOf(_strip)) _failedSearchIcons.Remove(path);
	}

	private void DrawDots(int pages)
	{
		if (_dots.Children.Count != Math.Min(pages, 9)) _dots.Children.Clear();
		if (pages <= 1) return;
		int start = Math.Clamp(_page - 4, 0, Math.Max(0, pages - 9));
		int end = Math.Min(start + 9, pages);
		for (int i = start; i < end; i++)
		{
			bool current = i == _page;
			bool more = !current && ((i == start && start > 0) || (i == end - 1 && end < pages));
			if (_dots.Children.Count == i - start)
			{
				var item = new Button
				{
					Content = new Border { CornerRadius = new CornerRadius(4) }, Cursor = Cursors.Hand, Height = 32,
					Focusable = false, Template = _controls.CreateStartMenuButtonTemplate()
				};
				item.Click += (_, _) => ChangePage((int)item.Tag);
				_dots.Children.Add(item);
			}
			var button = (Button)_dots.Children[i - start];
			var dot = (Border)button.Content;
			dot.Width = current ? 18 : more ? 4 : 7;
			dot.Height = more ? 4 : 7;
			dot.Background = current ? _accent : Foreground;
			dot.Opacity = current || _contrast ? 1 : 0.42;
			button.Width = current ? 30 : 21;
			button.Tag = i;
			AutomationProperties.SetName(button, $"{i + 1} / {pages}");
		}
	}

	private Border FolderCard()
	{
		var title = new Button
		{
			Content = new TextBlock
			{
				Text = StartFolder.ParseEntry(_items[_folder])!.Name, FontSize = 21, FontWeight = FontWeights.SemiBold,
				Foreground = Foreground, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = Math.Max(60, _strip.Width - 90)
			},
			Template = _controls.CreateStartMenuButtonTemplate(), Focusable = false, Cursor = Cursors.IBeam,
			ToolTip = Translate("Rename"), HorizontalAlignment = HorizontalAlignment.Center
		};
		title.Click += (_, _) => BeginRename(_folder);
		var back = IconButton(GlimbarIcon.ArrowLeft, "Back", () => Back());
		back.HorizontalAlignment = HorizontalAlignment.Left;
		_folderTitle = new Grid { Height = 42, Margin = new Thickness(0, 0, 0, 10), Children = { title, back } };
		return new Border
		{
			VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
			CornerRadius = new CornerRadius(32), Background = _panelFill, BorderBrush = _edge,
			BorderThickness = new Thickness(1), Padding = new Thickness(18, 15, 18, 8),
			Child = new StackPanel { Children = { _folderTitle, new Grid { ClipToBounds = true, Children = { _strip } } } }
		};
	}

	private Button BuildTile(int index, double dx, double dy, double size)
	{
		string entry = _results[index];
		var folder = StartFolder.ParseEntry(entry);
		string name = folder?.Name ?? _names[entry];
		var icon = folder == null ? AppIcon(entry, size) : FolderIcon(folder, size);
		double fontSize = TileLabelSize(size);
		double gap = Math.Clamp(dy * 0.058, 5, 10);
		double lines = dy - size - gap >= fontSize * 2.8 + 10 ? 2 : 1;
		var label = new TextBlock
		{
			Text = name, FontSize = fontSize, Foreground = Foreground, FontWeight = FontWeights.Medium,
			TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
			TextWrapping = lines > 1 ? TextWrapping.Wrap : TextWrapping.NoWrap,
			LineStackingStrategy = LineStackingStrategy.BlockLineHeight, LineHeight = fontSize * 1.38,
			Height = Math.Ceiling(fontSize * 1.38 * lines), Margin = new Thickness(7, gap, 7, 0)
		};
		var plate = new Border
		{
			Width = Math.Max(1, dx - 24), Height = Math.Max(1, dy - 12), CornerRadius = new CornerRadius(19),
			BorderThickness = new Thickness(1), Background = Brushes.Transparent,
			Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { icon, label } }
		};
		var tile = new Button
		{
			Content = plate, Tag = index, Template = _tileTemplate, Cursor = Cursors.Hand, Focusable = false,
			ToolTip = name, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
			RenderTransformOrigin = new Point(0.5, 0.5)
		};
		AutomationProperties.SetName(tile, name);
		ToolTipService.SetInitialShowDelay(tile, 920);
		tile.Click += (_, _) => Open((int)tile.Tag);
		tile.PreviewMouseLeftButtonDown += (_, e) =>
		{
			e.Handled = true;
			Press(tile, e.GetPosition(_content));
		};
		tile.MouseEnter += (_, _) => Highlight(tile);
		tile.MouseLeave += (_, _) => Highlight(tile);
		return tile;
	}

	private void UpdateHighlights()
	{
		foreach (Button tile in _tiles.Children) Highlight(tile);
	}

	internal static double TileIconSize(double cellWidth, double cellHeight, double iconScale)
	{
		double scale = Math.Clamp(iconScale, AppSettings.MinLaunchpadIconSize / 100.0, AppSettings.MaxLaunchpadIconSize / 100.0);
		return Math.Clamp(Math.Round(Math.Min(cellWidth, cellHeight) * 0.36 * scale), 36, 128);
	}

	internal static double TileLabelSize(double iconSize) => Math.Clamp(Math.Round(iconSize * 0.235), 13, 18);

	private void Highlight(Button tile)
	{
		var plate = (Border)tile.Content;
		int index = (int)tile.Tag;
		bool target = _ghost != null && index == _target;
		bool selected = _ghost == null && index == _selection;
		plate.Background = target || selected ? _selectionFill
			: tile.IsMouseOver && _ghost == null ? _controls.Theme.RowHoverBackgroundBrush : Brushes.Transparent;
		plate.BorderBrush = selected || target && _group ? _accent : Brushes.Transparent;
		tile.Opacity = _ghost != null && index == _press?.Index ? 0.28 : 1;
	}

	private Border FolderIcon(StartFolder folder, double size)
	{
		var grid = new UniformGrid { Rows = 2, Columns = 2 };
		foreach (string app in folder.Apps.Take(4)) grid.Children.Add(AppIcon(app, Math.Round(size * 0.36)));
		var ink = _controls.Theme.ThemeForegroundColor;
		return new Border
		{
			Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.245), Padding = new Thickness(size * 0.08),
			Background = _contrast ? Brushes.Transparent : new LinearGradientBrush(ink with { A = 72 }, ink with { A = 28 }, 85),
			BorderThickness = new Thickness(1), BorderBrush = _edge, Child = grid
		};
	}

	private Border AppIcon(string path, double size)
	{
		var host = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.23) };
		_ = FillIconAsync(host, path, size);
		return host;
	}

	private async Task FillIconAsync(Border host, string path, double size)
	{
		var pixels = (int)Math.Ceiling(size * VisualTreeHelper.GetDpi(this).DpiScaleX * _controls.Theme.UiScale);
		var pending = _catalog.GetIconAsync(path, pixels);
		if (!pending.IsCompleted && host.Child == null)
		{
			if (_icons.TryGetInstalledAppIcon(path, out var small) && small != null)
				host.Child = new Image { Source = small };
			else host.Background = _controls.Theme.RowHoverBackgroundBrush;
		}
		var source = await pending;
		if (_closed) return;
		while (IsPanMoving && host.IsDescendantOf(_strip) && !_closed) await Task.Delay(24);
		if (_closed) return;
		if (source == null && Searching && host.IsDescendantOf(_strip)) (_failedSearchIcons ??= [])[path] = host;
		if (source != null)
		{
			host.Background = null;
			// The catalog already scales icons to the requested device pixels.
			host.Child = new Image { Source = source, Stretch = Stretch.Uniform };
		}
		else if (host.Child == null)
		{
			if (!_names.TryGetValue(path, out string? name)) name = Path.GetFileNameWithoutExtension(path);
			host.Background = _panelFill;
			host.Child = new TextBlock
			{
				Text = StringInfo.GetNextTextElement(name).ToUpperInvariant(), FontSize = size * 0.48, Foreground = Foreground,
				VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
			};
		}
	}
}
