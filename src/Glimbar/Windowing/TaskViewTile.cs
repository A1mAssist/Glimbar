using System;
using System.Threading;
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
using SkiaSharp;
using static Glimbar.Windowing.GlimbarLocalization;

namespace Glimbar.Windowing;

internal sealed class TaskViewTile : Grid, IDisposable
{
	private const double FrameInset = 4, CaptionInset = 29;
	private readonly DwmThumbnailSession _thumbnail = new();
	private readonly TranslateTransform _position = new();
	private readonly Border _frame;
	private readonly Grid _caption;
	private readonly ControlTemplate _buttonTemplate;
	private Button? _close;
	private readonly WindowControlFactory _controls;
	private volatile DockPanel? _captionGroup;
	private BitmapSource? _readyIcon;
	private readonly bool _reduce;
	private volatile bool _disposed;
	private bool _selected;
	private bool _iconRequested;
	private double _zoom;
	private Rect _lastFrame = Rect.Empty;
	internal TaskViewSource Source { get; }
	internal Rect Target { get; private set; }

	internal void Retarget(Rect target)
	{
		if (Target == target) return;
		Target = target;
		if (_captionGroup != null) _captionGroup.MaxWidth = Math.Max(0, target.Width + 2 * (FrameInset - CaptionInset));
	}

	internal TaskViewTile(WindowControlFactory controls, TaskViewSource source, Rect target, bool reduce,
		ControlTemplate hitTemplate, ControlTemplate buttonTemplate, Action choose, Action<TaskViewTile> hover)
	{
		Source = source;
		Target = target;
		_controls = controls;
		_buttonTemplate = buttonTemplate;
		var theme = controls.Theme;
		_reduce = reduce;
		RenderTransform = _position;
		Background = Brushes.Transparent;
		Cursor = Cursors.Hand;
		_frame = new Border { BorderThickness = new Thickness(2), BorderBrush = theme.ControlBorderBrush,
			Background = theme.RowSubtleBackgroundBrush, CornerRadius = new CornerRadius(8),
			VerticalAlignment = VerticalAlignment.Top, ClipToBounds = true };
		Children.Add(_frame);
		var select = new Button { Template = hitTemplate, Focusable = false };
		AutomationProperties.SetName(select, source.Title);
		select.Click += (_, _) => choose();
		Children.Add(select);
		// DWM draws above WPF. Keep both the close target and caption outside the live image.
		_caption = new Grid { Height = TaskViewLayout.Caption, VerticalAlignment = VerticalAlignment.Bottom, Visibility = Visibility.Collapsed };
		Children.Add(_caption);
		MouseEnter += (_, _) => hover(this);
		MouseLeave += (_, _) => hover(this);
	}

	private void CreateCaption()
	{
		var label = new TextBlock { Text = Source.Title, FontWeight = FontWeights.Medium, FontSize = 13,
			VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
		// Keep the ellipsis stable as the preview shrinks; smaller previews still constrain the text.
		_captionGroup = new DockPanel { HorizontalAlignment = HorizontalAlignment.Center,
			Margin = new Thickness(CaptionInset, 0, CaptionInset, 0), MaxWidth = Math.Max(0, Target.Width + 2 * (FrameInset - CaptionInset)),
			IsHitTestVisible = false, Children = { label } };
		_caption.Children.Add(_captionGroup);
		_close = new Button { Content = _controls.CreateGlimbarIconShape(GlimbarIcon.X, 17, _controls.Theme.PrimaryTextBrush),
			Width = 28, Height = 28, HorizontalAlignment = HorizontalAlignment.Right, Cursor = Cursors.Hand,
			ToolTip = Translate("Close window"), Visibility = _selected ? Visibility.Visible : Visibility.Hidden, Template = _buttonTemplate };
		AutomationProperties.SetName(_close, Translate("Close window") + ": " + Source.Title);
		_close.Click += (_, _) => CloseWindow();
		_caption.Children.Add(_close);
		ApplyReadyIcon();
	}

	internal bool IsCloseTarget => _close?.IsMouseOver == true;

	private Viewbox CreatePlaceholder()
	{
		var brush = _controls.Theme.SecondaryTextBrush;
		var content = new StackPanel();
		content.Children.Add(_controls.CreateGlimbarIconShape(GlimbarIcon.AppWindow, 32, brush));
		content.Children.Add(new TextBlock { Text = Translate(Source.Minimized ? "Minimized" : "Preview unavailable"),
			Foreground = brush, Margin = new Thickness(0, 9, 0, 0), FontSize = 13 });
		// Measure the placeholder at its natural size, independent of the moving frame.
		return new Viewbox { Stretch = Stretch.None, Child = content,
			HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
	}

	internal void CloseWindow()
	{
		if (Source.Alive) Win32NativeApi.PostMessage(Source.Handle, 0x0112, 0xF060, 0);
	}

	internal void QueueIconRead(Action ready)
	{
		if (_iconRequested) return;
		_iconRequested = true;
		ThreadPool.QueueUserWorkItem(static item => item.Tile.ReadIcon(item.Ready), (Tile: this, Ready: ready), preferLocal: false);
	}

	private void ReadIcon(Action ready)
	{
		try
		{
			if (_disposed || !Source.Alive) return;
			using var image = WindowIconExtractor.GetWindowIcon(Source.Handle, 40);
			if (_disposed || image == null || CopyIcon(image) is not { } bitmap) return;
			Interlocked.Exchange(ref _readyIcon, bitmap);
			// CreateCaption consumes early results itself, with no extra dispatcher callback.
			if (!_disposed && _captionGroup != null) ready();
		}
		catch (Exception ex) { AppLogger.Log("Task view: window icon unavailable: " + ex.Message); }
	}

	internal static BitmapSource? CopyIcon(SKImage image)
	{
		// Encoded images may be lazy; ReadPixels also normalizes their channels and alpha for WPF.
		using var pixels = new SKBitmap(image.Width, image.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
		if (!image.ReadPixels(pixels.Info, pixels.GetPixels(), pixels.RowBytes)) return null;
		var bitmap = BitmapSource.Create(pixels.Width, pixels.Height, 96, 96, PixelFormats.Pbgra32,
			null, pixels.GetPixels(), pixels.RowBytes * pixels.Height, pixels.RowBytes);
		bitmap.Freeze();
		return bitmap;
	}

	internal void ApplyReadyIcon()
	{
		if (_captionGroup == null || Interlocked.Exchange(ref _readyIcon, null) is not { } icon || _disposed || !Source.Alive) return;
		_captionGroup.Children.Insert(0, new Image { Source = icon, Width = 18, Height = 18, Margin = new Thickness(0, 0, 8, 0) });
	}

	internal void Highlight(bool selected)
	{
		if (_selected == selected) return;
		_selected = selected;
		_frame.BorderBrush = selected ? _controls.Theme.AccentTextBrush : _controls.Theme.ControlBorderBrush;
		if (_close != null) _close.Visibility = selected ? Visibility.Visible : Visibility.Hidden;
	}

	internal void PrepareCaption()
	{
		if (_caption.Visibility != Visibility.Collapsed) return;
		if (_captionGroup == null) CreateCaption();
		_caption.Width = Target.Width + 2 * FrameInset;
		_caption.Visibility = Visibility.Hidden;
	}

	internal bool Draw(nint host, double scale, double progress, double elapsed, Point? drag = null)
	{
		double zoom = !_reduce && _selected && IsMouseOver && progress == 1 ? 1 : 0;
		_zoom += (zoom - _zoom) * (1 - Math.Exp(-elapsed * 30));
		if (Math.Abs(_zoom - zoom) < 0.01) _zoom = zoom;
		var frame = progress == 1 ? Target : TaskViewLayout.Tween(Source.Frame, Target, progress);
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
		if (progress > 0.90 && drag == null)
		{
			if (_caption.Visibility != Visibility.Visible)
			{
				if (_captionGroup == null) CreateCaption();
				_caption.ClearValue(WidthProperty);
				_caption.Visibility = Visibility.Visible;
			}
		}
		else if (_caption.Visibility == Visibility.Visible) _caption.Visibility = Visibility.Collapsed;
		if (_lastFrame == frame && !(_thumbnail.LastAttemptFailed && Source.Preview)) return zoom != _zoom;
		var bounds = TaskViewLayout.ToPixels(frame, scale);
		// A drag moves one image. Canvas.Left/Top would arrange every tile on each pointer event.
		_position.X = bounds.Left / scale - FrameInset;
		_position.Y = bounds.Top / scale - FrameInset;
		if (_lastFrame.Size != frame.Size)
		{
			Width = frame.Width + FrameInset * 2;
			_frame.Height = frame.Height + FrameInset * 2;
			Height = _frame.Height + TaskViewLayout.Caption;
		}
		_lastFrame = frame;
		bool live = host != 0 && Source.Preview && bounds.Width > 0 && bounds.Height > 0 &&
			(_thumbnail.IsRegistered() || (Source.Alive && TaskViewSource.CanPreview(Source.Handle))) &&
			_thumbnail.TryUpdateThumbnail(host, Source.Handle, bounds, 255, Source.Minimized);
		if (!live && _thumbnail.IsRegistered()) _thumbnail.ReleaseThumbnail();
		if (!live) _frame.Child ??= CreatePlaceholder();
		if (_frame.Child is { } placeholder) placeholder.Visibility = live ? Visibility.Collapsed : Visibility.Visible;
		return zoom != _zoom;
	}

	public void Dispose()
	{
		_disposed = true;
		_thumbnail.Dispose();
	}
}
