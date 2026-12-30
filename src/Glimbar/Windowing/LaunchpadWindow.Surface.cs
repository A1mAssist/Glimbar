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
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Scene;
using static Glimbar.Windowing.GlimbarLocalization;

namespace Glimbar.Windowing;

internal sealed partial class LaunchpadWindow
{
	private readonly ControlTemplate _buttonTemplate;
	private readonly List<Button> _dotButtons = [];
	private Grid? _folderTitle;
	private Grid _strip = new();
	private readonly TranslateTransform _pan = new();
	private (double Width, double Height, double Dpi) _cell;
	private double TileWidth => Math.Max(1, _cell.Width - 24);
	private double _stride;

	private void BuildBackdrop(string surface)
	{
		var theme = _controls.Theme;
		var glass = new Border { IsHitTestVisible = false };
		_surface.Children.Add(glass);
		if (_contrast)
		{
			glass.Background = theme.LightSurface ? Brushes.White : Brushes.Black;
			return;
		}
		// Let DWM show the desktop through the tint until the first blurred picture is ready.
		var tint = theme.GetSurfaceColor() with { A = 170 };
		glass.Background = new SolidColorBrush(tint);
		if (theme.LightSurface)
		{
			// The backdrop lets more of a dark desktop through. Keep dark labels on a light base.
			_surface.Background = theme.WindowSurfaceBrush;
			glass.Opacity = 0.4;
		}
		WindowBackdrop.Attach(this, glass, 0, tint, isCompact: true);
		if (BackdropGlow(theme, surface) is { } glow)
			_surface.Children.Add(new Border { Background = glow, IsHitTestVisible = false });
	}

	internal static Brush? BackdropGlow(ThemeService theme, string surface)
	{
		if (surface is "pureblack" or "purewhite") return null;
		var accent = ((SolidColorBrush)theme.HighlightBrush).Color;
		var glow = new RadialGradientBrush(accent, accent with { A = 0 })
		{
			Opacity = theme.LightSurface ? 0.12 : 0.18,
			Center = new Point(0.71, 0.09), GradientOrigin = new Point(0.71, 0.09), RadiusX = 0.8, RadiusY = 1
		};
		glow.Freeze();
		return glow;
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
			ToolTip = Translate(label), Template = _buttonTemplate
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

	private void RenderPage(bool reuseTiles = false)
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
		int pageSize = columns * rows;
		int pages = Math.Max(1, (_results.Count + pageSize - 1) / pageSize);
		_page = _selection >= 0 ? _selection / pageSize : Math.Min(_page, pages - 1);
		var cell = (dx, dy, VisualTreeHelper.GetDpi(this).DpiScaleX);
		reuseTiles &= _cell == cell && !InFolder && _folderTitle == null;
		_cell = cell;
		if (!reuseTiles)
		{
			_previousStrip = null;
			_readyIcons.Clear();
			_strip = new Grid { RenderTransform = _pan };
		}
		else if (_strip.HasAnimatedProperties) _strip.BeginAnimation(OpacityProperty, null);
		_strip.Width = dx * columns;
		_strip.Height = dy * rows;
		_stride = InFolder ? _strip.Width : Math.Ceiling((width + _strip.Width) / 2) + 1;
		ResetPan(-_stride * _page);
		_direction = 1;
		if (reuseTiles) ReuseSearchPage(columns, rows);
		else
		{
			_tiles = new TilePage { Columns = columns, Rows = rows };
			AddPage(_tiles, _page);
		}
		FillPage(_tiles, PageSize);
		UpdateHighlights();
		DrawDots(pages);
		if (!reuseTiles)
		{
			_pageHost.Margin = new Thickness(0, gridTop, 0, 0);
			_pageHost.VerticalAlignment = VerticalAlignment.Top;
			_pageHost.Height = space;
			_folderTitle = null;
			_pageHost.Children.Clear();
			_pageHost.Children.Add(InFolder ? FolderCard() : _strip);
		}
		FinishPaging();
	}

	private void DrawDots(int pages)
	{
		int count = pages <= 1 ? 0 : Math.Min(pages, 9);
		if (_dots.Children.Count > count) _dots.Children.RemoveRange(count, _dots.Children.Count - count);
		int start = Math.Clamp(_page - 4, 0, Math.Max(0, pages - 9));
		int end = start + count;
		for (int i = start; i < end; i++)
		{
			bool current = i == _page;
			bool more = !current && ((i == start && start > 0) || (i == end - 1 && end < pages));
			if (_dotButtons.Count == i - start)
			{
				var item = new Button
				{
					Content = new Border { CornerRadius = new CornerRadius(4) }, Cursor = Cursors.Hand, Height = 32,
					Focusable = false, Template = _buttonTemplate
				};
				item.Click += (_, _) => ChangePage((int)item.Tag);
				_dotButtons.Add(item);
			}
			var button = _dotButtons[i - start];
			if (_dots.Children.Count == i - start) _dots.Children.Add(button);
			var dot = (Border)button.Content;
			double width = current ? 18 : more ? 4 : 7;
			if (dot.Width != width)
			{
				dot.Width = width;
				dot.Height = more ? 4 : 7;
				dot.Background = current ? _accent : Foreground;
				dot.Opacity = current || _contrast ? 1 : 0.42;
				button.Width = current ? 30 : 21;
			}
			button.Tag = i;
			AutomationProperties.SetName(button, $"{i + 1} / {pages}");
		}
	}

	private Border FolderCard()
	{
		var folder = StartFolder.ParseEntry(_items[_folder])!;
		var title = new Button
		{
			Content = new TextBlock
			{
				Text = folder.Name, FontSize = 21, FontWeight = FontWeights.SemiBold,
				Foreground = Foreground, TextTrimming = TextTrimming.CharacterEllipsis
			},
			Template = _buttonTemplate, Focusable = false, Cursor = Cursors.IBeam, Margin = new Thickness(8, 0, 8, 0),
			ToolTip = Translate("Rename"), HorizontalAlignment = HorizontalAlignment.Center
		};
		title.Click += (_, _) => BeginRename(_folder);
		var back = IconButton(GlimbarIcon.ArrowLeft, "Back", () => Back());
		string label = TranslateFormat("Launch all ({0})", folder.Apps.Count);
		var launch = _controls.CreateTextButton(label, () => LaunchFolder(_folder));
		launch.Padding = new Thickness(10, 5, 10, 5);
		launch.Foreground = Foreground;
		launch.BorderBrush = _edge;
		launch.ToolTip = label;
		AutomationProperties.SetName(launch, label);
		if (_strip.Width < 260) launch.Content = _controls.CreateGlimbarIconShape(GlimbarIcon.Play, 16, Foreground);
		Grid.SetColumn(title, 1);
		Grid.SetColumn(launch, 2);
		_folderTitle = new Grid
		{
			Width = _strip.Width, Height = 42, Margin = new Thickness(0, 0, 0, 10),
			ColumnDefinitions = { new() { Width = GridLength.Auto }, new(), new() { Width = GridLength.Auto } },
			Children = { title, back, launch }
		};
		return new Border
		{
			VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
			CornerRadius = new CornerRadius(32), Background = _panelFill, BorderBrush = _edge,
			BorderThickness = new Thickness(1), Padding = new Thickness(18, 15, 18, 8),
			Child = new StackPanel { Children = { _folderTitle, new Grid { ClipToBounds = true, Children = { _strip } } } }
		};
	}

	private sealed class TileButton(LaunchpadWindow owner, string entry, TextBlock label, Border icon) : Button
	{
		// The content is always the finished tile; host it directly instead of templating a presenter per app.
		protected override int VisualChildrenCount => Content is Visual ? 1 : 0;
		protected override Visual GetVisualChild(int index) => index == 0 && Content is Visual child ? child : throw new ArgumentOutOfRangeException(nameof(index));

		protected override void OnContentChanged(object oldContent, object newContent)
		{
			base.OnContentChanged(oldContent, newContent);
			if (oldContent is Visual old) RemoveVisualChild(old);
			if (newContent is Visual next) AddVisualChild(next);
		}

		internal string Entry { get; private set; } = entry;
		internal int BindingId { get; private set; }
		internal Border Icon => icon;
		internal bool RetryIcon;

		protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
		{
			base.OnPreviewMouseLeftButtonDown(e);
			e.Handled = true;
			owner.Press(this, e.GetPosition(owner._content));
		}

		protected override void OnMouseEnter(MouseEventArgs e)
		{
			base.OnMouseEnter(e);
			owner.Highlight(this);
		}

		protected override void OnMouseLeave(MouseEventArgs e)
		{
			base.OnMouseLeave(e);
			owner.Highlight(this);
		}

		internal void Rebind(string path, string name)
		{
			Entry = path;
			BindingId++;
			ToolTip = label.Text = name;
			AutomationProperties.SetName(this, name);
		}
	}

	private TileButton BuildTile(int index)
	{
		var (dx, dy, _) = _cell;
		double size = TileIconSize(dx, dy, _iconScale);
		string entry = _results[index];
		var folder = StartFolder.ParseEntry(entry);
		string name = folder?.Name ?? _names[entry];
		var icon = IconHost(size);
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
			Width = TileWidth, Height = Math.Max(1, dy - 12), CornerRadius = new CornerRadius(19),
			BorderThickness = new Thickness(1), Background = Brushes.Transparent,
			Child = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { icon, label } }
		};
		var tile = new TileButton(this, entry, label, icon)
		{
			Template = null, OverridesDefaultStyle = true, Content = plate, Tag = index, Cursor = Cursors.Hand, Focusable = false,
			ToolTip = name, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
			RenderTransformOrigin = new Point(0.5, 0.5)
		};
		if (folder == null) _ = FillIconAsync(icon, entry, tile);
		else FillFolderIcon(tile, folder, size);
		AutomationProperties.SetName(tile, name);
		ToolTipService.SetInitialShowDelay(tile, 920);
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
		var background = target || selected ? _selectionFill
			: tile.IsMouseOver && _ghost == null ? _controls.Theme.RowHoverBackgroundBrush : Brushes.Transparent;
		var edge = selected || target && _group ? _accent : Brushes.Transparent;
		double opacity = _ghost != null && index == _press?.Index ? 0.28 : 1;
		if (plate.Background != background) plate.Background = background;
		if (plate.BorderBrush != edge) plate.BorderBrush = edge;
		if (tile.Opacity != opacity) tile.Opacity = opacity;
	}

	private void FillFolderIcon(TileButton tile, StartFolder folder, double size)
	{
		var grid = new UniformGrid { Rows = 2, Columns = 2 };
		foreach (string app in folder.Apps.Take(4)) grid.Children.Add(AppIcon(app, Math.Round(size * 0.36), tile));
		var ink = _controls.Theme.ThemeForegroundColor;
		var icon = tile.Icon;
		icon.CornerRadius = new CornerRadius(size * 0.245);
		icon.Padding = new Thickness(size * 0.08);
		icon.Background = _contrast ? Brushes.Transparent : new LinearGradientBrush(ink with { A = 72 }, ink with { A = 28 }, 85);
		icon.BorderThickness = new Thickness(1);
		icon.BorderBrush = _edge;
		icon.Child = grid;
	}

	private static Border IconHost(double size) => new() { Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.23) };

	private Border AppIcon(string path, double size, TileButton? tile = null)
	{
		var host = IconHost(size);
		_ = FillIconAsync(host, path, tile);
		return host;
	}

	private readonly record struct ReadyIcon(TileButton Tile, int BindingId, Border Host, string Path, ImageSource? Source);
	private readonly Dictionary<UniformGrid, List<ReadyIcon>> _readyIcons = [];
	private int _pendingIcons;

	private void RetryFailedIcons()
	{
		foreach (UniformGrid grid in _strip.Children)
			foreach (TileButton tile in grid.Children)
				if (tile.RetryIcon) _ = FillIconAsync(tile.Icon, tile.Entry, tile, retry: true);
	}

	private async Task FillIconAsync(Border host, string path, TileButton? tile, bool retry = false)
	{
		var pixels = (int)Math.Ceiling(host.Width * VisualTreeHelper.GetDpi(this).DpiScaleX * _controls.Theme.UiScale);
		var pending = _catalog.GetIconAsync(path, pixels);
		if (tile != null) tile.RetryIcon = false;
		if (pending.IsCompletedSuccessfully)
		{
			if (pending.Result == null && !retry) host.Child = null;
			ApplyIcon(tile, host, path, pending.Result);
			return;
		}
		if (!retry)
		{
			if (_icons.TryGetInstalledAppIcon(path, out var small) && small != null)
			{
				host.Background = null;
				host.Child = new Image { Source = small };
			}
			else
			{
				host.Child = null;
				host.Background = _controls.Theme.RowHoverBackgroundBrush;
			}
		}
		int bindingId = tile?.BindingId ?? 0;
		// Even if the shell finishes during placeholder setup, let BuildTile attach the button first.
		_pendingIcons++;
		var source = await pending.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.ForceYielding);
		_pendingIcons--;
		if (_closed || Dismissing) return;
		if (tile != null)
		{
			if (tile.BindingId != bindingId || tile.Parent is not TilePage page || page.Parent != _strip) return;
			if (IsPanMoving)
			{
				if (!_readyIcons.TryGetValue(page, out var ready)) _readyIcons[page] = ready = [];
				ready.Add(new(tile, bindingId, host, path, source));
				return;
			}
		}
		ApplyIcon(tile, host, path, source);
	}

	private void CommitIcons(UniformGrid page)
	{
		if (!_readyIcons.Remove(page, out var ready)) return;
		foreach (var (tile, bindingId, host, path, source) in ready)
			if (tile.Parent == page && tile.BindingId == bindingId) ApplyIcon(tile, host, path, source);
	}

	private void ApplyIcon(TileButton? tile, Border host, string path, ImageSource? source)
	{
		if (tile != null && tile.Icon == host) tile.RetryIcon = source == null;
		if (source != null)
		{
			host.Background = null;
			// The catalog already scales icons to the requested device pixels.
			if (host.Child is Image image) image.Source = source;
			else host.Child = new Image { Source = source, Stretch = Stretch.Uniform };
		}
		else if (host.Child == null)
		{
			if (!_names.TryGetValue(path, out string? name)) name = Path.GetFileNameWithoutExtension(path);
			host.Background = _panelFill;
			host.Child = new TextBlock
			{
				Text = StringInfo.GetNextTextElement(name).ToUpperInvariant(), FontSize = host.Width * 0.48, Foreground = Foreground,
				VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center
			};
		}
	}
}
