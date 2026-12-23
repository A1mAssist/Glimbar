using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glimbar.App;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Shell.Taskbar;
using static Glimbar.Windowing.GlimbarLocalization;

namespace Glimbar.Windowing;

internal sealed class TaskViewTile : Grid, IDisposable
{
	private readonly DwmThumbnailSession _thumbnail = new();
	private readonly Border _frame;
	private readonly StackPanel _fallback;
	private readonly Grid _caption;
	private readonly Button _close;
	private readonly ThemeService _theme;
	private readonly Image _icon;
	private readonly bool _reduce;
	private bool _disposed;
	private bool _selected;
	private double _zoom;
	private Rect _lastFrame = Rect.Empty;
	internal TaskViewSource Source { get; }
	internal Rect Target { get; }

	internal TaskViewTile(WindowControlFactory controls, TaskViewSource source, Rect target, bool reduce,
		Action choose, Action<TaskViewTile> hover)
	{
		Source = source;
		Target = target;
		_theme = controls.Theme;
		_reduce = reduce;
		Background = Brushes.Transparent;
		Cursor = Cursors.Hand;
		_fallback = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
		_fallback.Children.Add(controls.CreateGlimbarIconShape(GlimbarIcon.AppWindow, 32, _theme.SecondaryTextBrush));
		_fallback.Children.Add(new TextBlock { Text = Translate(source.Minimized ? "Minimized" : "Preview unavailable"),
			Foreground = _theme.SecondaryTextBrush, Margin = new Thickness(0, 9, 0, 0), FontSize = 13 });
		_frame = new Border { BorderThickness = new Thickness(2), BorderBrush = _theme.ControlBorderBrush,
			Background = _theme.RowSubtleBackgroundBrush, CornerRadius = new CornerRadius(8), Child = _fallback,
			VerticalAlignment = VerticalAlignment.Top, ClipToBounds = true };
		Children.Add(_frame);
		var hit = new FrameworkElementFactory(typeof(Border));
		hit.SetValue(Border.BackgroundProperty, Brushes.Transparent);
		var select = new Button { Template = new ControlTemplate(typeof(Button)) { VisualTree = hit }, Focusable = false };
		AutomationProperties.SetName(select, source.Title);
		select.Click += (_, _) => choose();
		Children.Add(select);
		// DWM draws above WPF. Keep both the close target and caption outside the live image.
		_caption = new Grid { Height = TaskViewLayout.Caption, VerticalAlignment = VerticalAlignment.Bottom };
		_icon = new Image { Width = 18, Height = 18, Margin = new Thickness(0, 0, 8, 0), Visibility = Visibility.Collapsed };
		var label = new TextBlock { Text = source.Title, FontWeight = FontWeights.Medium, FontSize = 13,
			VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
		var group = new DockPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(29, 0, 29, 0),
			IsHitTestVisible = false, Children = { _icon, label } };
		_caption.Children.Add(group);
		_close = new Button { Content = controls.CreateGlimbarIconShape(GlimbarIcon.X, 17, _theme.PrimaryTextBrush),
			Width = 28, Height = 28, HorizontalAlignment = HorizontalAlignment.Right, Cursor = Cursors.Hand,
			ToolTip = Translate("Close window"), Visibility = Visibility.Hidden, Template = controls.CreateStartMenuButtonTemplate() };
		AutomationProperties.SetName(_close, Translate("Close window") + ": " + source.Title);
		_close.Click += (_, _) => CloseWindow();
		_caption.Children.Add(_close);
		Children.Add(_caption);
		MouseEnter += (_, _) => hover(this);
		MouseLeave += (_, _) => hover(this);
	}

	internal bool IsCloseTarget => _close.IsMouseOver;
	internal void CloseWindow()
	{
		if (Source.Alive) Win32NativeApi.PostMessage(Source.Handle, 0x0112, 0xF060, 0);
	}

	internal async Task ReadIconAsync()
	{
		try
		{
			var icon = await Task.Run(() =>
			{
				if (!Source.Alive) return null;
				using var image = WindowIconExtractor.GetWindowIcon(Source.Handle, 40);
				using var pixels = image?.PeekPixels();
				if (pixels == null) return null;
				var bitmap = BitmapSource.Create(pixels.Width, pixels.Height, 96, 96, PixelFormats.Pbgra32,
					null, pixels.GetPixels(), pixels.RowBytes * pixels.Height, pixels.RowBytes);
				bitmap.Freeze();
				return bitmap;
			});
			if (_disposed || icon == null) return;
			_icon.Source = icon;
			_icon.Visibility = Visibility.Visible;
		}
		catch (Exception ex) { AppLogger.Log("Task view: window icon unavailable: " + ex.Message); }
	}

	internal void Highlight(bool selected)
	{
		_selected = selected;
		_frame.BorderBrush = selected ? _theme.AccentTextBrush : _theme.ControlBorderBrush;
		_close.Visibility = selected ? Visibility.Visible : Visibility.Hidden;
	}

	internal bool Draw(nint host, double scale, double progress, double elapsed, Point? drag = null)
	{
		double zoom = !_reduce && _selected && IsMouseOver && progress == 1 ? 1 : 0;
		_zoom += (zoom - _zoom) * (1 - Math.Exp(-elapsed * 30));
		if (Math.Abs(_zoom - zoom) < 0.01) _zoom = zoom;
		var frame = TaskViewLayout.Tween(Source.Frame, Target, progress);
		if (drag is { } cursor)
		{
			double ratio = Math.Min(1, 168 / Math.Max(frame.Width, frame.Height));
			frame = new Rect(cursor.X - frame.Width * ratio / 2, cursor.Y + 15, frame.Width * ratio, frame.Height * ratio);
		}
		else if (_zoom > 0)
		{
			double factor = _zoom * Math.Min(0.014, 8 / Math.Max(frame.Width, frame.Height));
			frame.Inflate(factor * frame.Width, factor * frame.Height);
		}
		_caption.Visibility = progress > 0.90 && drag == null ? Visibility.Visible : Visibility.Hidden;
		if (_lastFrame == frame && !(_thumbnail.LastAttemptFailed && Source.Preview)) return zoom != _zoom;
		_lastFrame = frame;
		Canvas.SetLeft(this, frame.X - 4);
		Canvas.SetTop(this, frame.Y - 4);
		Width = frame.Width + 8;
		_frame.Height = frame.Height + 8;
		Height = _frame.Height + TaskViewLayout.Caption;
		var bounds = TaskViewLayout.ToPixels(frame, scale);
		bool live = host != 0 && Source.Preview && bounds.Width > 0 && bounds.Height > 0 &&
			(_thumbnail.IsRegistered() || (Source.Alive && TaskViewSource.CanPreview(Source.Handle))) &&
			_thumbnail.TryUpdateThumbnail(host, Source.Handle, bounds, 255, Source.Minimized);
		if (!live && _thumbnail.IsRegistered()) _thumbnail.ReleaseThumbnail();
		_fallback.Visibility = live ? Visibility.Hidden : Visibility.Visible;
		return zoom != _zoom;
	}

	public void Dispose()
	{
		_disposed = true;
		_thumbnail.Dispose();
	}
}
