using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using Glimbar.Core.Media.Lyrics;

namespace Glimbar.Windowing;

internal sealed class ChoiceProgressPreview : FrameworkElement
{
	private const double HeartSize = 7.4;
	private const double HeartOutlineThickness = 1.25 * HeartSize / 24.0;

	private readonly string _style;
	private readonly ChoiceProgressAnimator _animator;
	private readonly Color _accent;
	private readonly Color _foreground;
	private readonly float[] _weights;
	private readonly bool _animate;
	private readonly double _speed;
	private readonly SolidColorBrush _accentBrush;
	private readonly SolidColorBrush _foregroundBrush;
	private readonly SolidColorBrush _trackBrush;
	private readonly SolidColorBrush _foreground35Brush;
	private readonly SolidColorBrush _foreground52Brush;
	private readonly SolidColorBrush _foreground31Brush;
	private readonly SolidColorBrush _accent68Brush;
	private SolidColorBrush?[]? _accentAlphaBrushes;
	private readonly Pen _waveTrackPen;
	private readonly Pen _waveAccentPen;
	private readonly Pen _heartOutlinePen;
	private readonly LinearGradientBrush _cometTail;
	private readonly StreamGeometry _waveGeometry = new();
	private readonly StreamGeometry _playedHeartsGeometry = new();
	private readonly StreamGeometry _cursorHeartGeometry = new();
	private readonly StreamGeometry _remainingHeartsGeometry = new();
	private bool _clockRunning;
	private double _lastFrameTicks;
	private double _startedAt;
	private double _seconds = 0.62;

	public ChoiceProgressPreview(ChoiceProgressAnimator animator, string style, Color accent, Color foreground, bool animate, double speed)
	{
		_animator = animator;
		_style = LyricStyleCatalog.NormalizeStyle(style);
		_accent = accent;
		_foreground = foreground;
		_weights = _style == LyricStyleCatalog.Shape ? LyricStyleCatalog.BuildWeights("Glimbar", 36) : [];
		_animate = animate;
		_speed = Math.Clamp(speed, 0.5, 2.0);
		_accentBrush = Brush(_accent);
		_foregroundBrush = Brush(_foreground);
		_trackBrush = Brush(WithAlpha(_foreground, 34));
		_foreground35Brush = Brush(WithAlpha(_foreground, 35));
		_foreground52Brush = Brush(WithAlpha(_foreground, 52));
		_foreground31Brush = Brush(WithAlpha(_foreground, 31));
		_accent68Brush = Brush(WithAlpha(_accent, 68));
		_waveTrackPen = RoundPen(WithAlpha(_foreground, 34), 1.6);
		_waveAccentPen = RoundPen(_accent, 2.3);
		_heartOutlinePen = RoundPen(WithAlpha(_foreground, 86), HeartOutlineThickness);
		_cometTail = new LinearGradientBrush { StartPoint = new Point(0.0, 0.5), EndPoint = new Point(1.0, 0.5) };
		_cometTail.GradientStops.Add(new GradientStop(WithAlpha(_accent, 22), 0.0));
		_cometTail.GradientStops.Add(new GradientStop(WithAlpha(_accent, 144), 0.74));
		_cometTail.GradientStops.Add(new GradientStop(_accent, 1.0));
		_cometTail.Freeze();
		Width = 104.0;
		Height = 34.0;
		HorizontalAlignment = HorizontalAlignment.Stretch;
		VerticalAlignment = VerticalAlignment.Center;
		SnapsToDevicePixels = true;
		Loaded += (_, _) => StartClock();
		Unloaded += (_, _) => StopClock();
		IsVisibleChanged += (_, _) =>
		{
			if (IsVisible)
				StartClock();
			else
				StopClock();
		};
	}

	private void StartClock()
	{
		if (!_animate || _clockRunning)
			return;
		_clockRunning = true;
		_startedAt = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
		_lastFrameTicks = 0L;
		_animator.Add(this);
		InvalidateVisual();
	}

	private void StopClock()
	{
		if (!_clockRunning)
			return;
		_clockRunning = false;
		_animator.Remove(this);
	}

	internal void Advance(double now)
	{
		if (now - _lastFrameTicks < 1.0 / 30.0)
			return;
		_lastFrameTicks = now;
		_seconds = (now - _startedAt) * _speed;
		InvalidateVisual();
	}

	private static Color WithAlpha(Color color, byte alpha) => Color.FromArgb(alpha, color.R, color.G, color.B);

	private static SolidColorBrush Brush(Color color)
	{
		SolidColorBrush brush = new(color);
		brush.Freeze();
		return brush;
	}

	private SolidColorBrush AccentBrush(byte alpha)
	{
		if (alpha == 255)
			return _accentBrush;
		if (alpha == 68)
			return _accent68Brush;
		SolidColorBrush?[] brushes = _accentAlphaBrushes ??= new SolidColorBrush?[256];
		SolidColorBrush? brush = brushes[alpha];
		if (brush != null)
			return brush;
		brush = Brush(WithAlpha(_accent, alpha));
		brushes[alpha] = brush;
		return brush;
	}

	private static Pen RoundPen(Color color, double thickness)
	{
		Pen pen = new(Brush(color), thickness)
		{
			StartLineCap = PenLineCap.Round,
			EndLineCap = PenLineCap.Round,
			LineJoin = PenLineJoin.Round
		};
		pen.Freeze();
		return pen;
	}

	protected override void OnRender(DrawingContext drawingContext)
	{
		if (ActualWidth <= 0.0 || ActualHeight <= 0.0)
			return;
		double left = 6.0;
		double right = Math.Max(left + 24.0, ActualWidth - 6.0);
		double width = right - left;
		double centerY = ActualHeight / 2.0;
		double head = left + width * 0.62;
		double seconds = _animate ? _seconds : 0.62;
		switch (_style)
		{
			case LyricStyleCatalog.Pixels:
				DrawPixels(drawingContext, left, right, centerY, head, seconds);
				break;
			case LyricStyleCatalog.Comet:
				DrawComet(drawingContext, left, right, centerY, head, seconds);
				break;
			case LyricStyleCatalog.Shape:
				DrawShape(drawingContext, left, right, centerY, head, seconds);
				break;
			case LyricStyleCatalog.Simple:
				DrawSimple(drawingContext, left, width, centerY, head);
				break;
			case LyricStyleCatalog.Hearts:
				DrawHearts(drawingContext, left, width, centerY, seconds);
				break;
			default:
				DrawWave(drawingContext, left, right, centerY, head, seconds);
				break;
		}
	}

	private void DrawSimple(DrawingContext drawingContext, double left, double width, double centerY, double head)
	{
		drawingContext.DrawRoundedRectangle(
			_trackBrush, null,
			new Rect(left, centerY - 2.0, width, 4.0), 2.0, 2.0);
		drawingContext.DrawRoundedRectangle(
			_accentBrush, null,
			new Rect(left, centerY - 2.0, Math.Max(4.0, head - left), 4.0), 2.0, 2.0);
	}

	private void DrawWave(DrawingContext drawingContext, double left, double right, double centerY, double head, double seconds)
	{
		if (head + 5.0 < right)
			drawingContext.DrawLine(_waveTrackPen, new Point(head + 5.0, centerY), new Point(right, centerY));
		_waveGeometry.Clear();
		using (StreamGeometryContext context = _waveGeometry.Open())
		{
			bool started = false;
			for (double x = left; x <= head; x += 1.5)
			{
				double taper = Math.Clamp((head - x) / 10.0, 0.0, 1.0);
				double y = centerY + Math.Sin((x - left) / 18.0 * Math.PI * 2.0 - seconds * 4.4) * 2.5 * taper;
				if (!started)
				{
					context.BeginFigure(new Point(x, y), false, false);
					started = true;
				}
				else
				{
					context.LineTo(new Point(x, y), true, true);
				}
			}
			if (started)
				context.LineTo(new Point(head, centerY), true, true);
		}
		drawingContext.DrawGeometry(null, _waveAccentPen, _waveGeometry);
		drawingContext.DrawRoundedRectangle(
			_foregroundBrush, null,
			new Rect(head - 1.7, centerY - 5.5, 3.4, 11.0), 1.7, 1.7);
	}

	private void DrawPixels(DrawingContext drawingContext, double left, double right, double centerY, double head, double seconds)
	{
		const double spacing = 5.0;
		const double pixel = 3.2;
		int count = Math.Max(1, (int)Math.Floor((right - left) / spacing));
		double startX = left + ((right - left) - count * spacing) / 2.0 + (spacing - pixel) / 2.0;
		int headIndex = Math.Clamp((int)Math.Floor((head - left) / spacing), 0, count - 1);
		for (int index = 0; index < count; index++)
		{
			double centerX = startX + index * spacing + pixel / 2.0;
			bool played = centerX <= head;
			double intensity = played
				? 0.62 + 0.38 * (0.5 + 0.5 * Math.Sin(seconds * 5.0 - index * 0.45))
				: 0.17;
			SolidColorBrush brush = played
				? AccentBrush((byte)(255.0 * Math.Clamp(intensity, 0.0, 1.0)))
				: _foreground35Brush;
			drawingContext.DrawRectangle(brush, null, new Rect(startX + index * spacing, centerY - 1.6, pixel, pixel));
		}
		double headX = startX + headIndex * spacing - 0.4;
		double pulse = 0.5 + 0.5 * Math.Sin(seconds * 4.0);
		drawingContext.DrawRectangle(
			AccentBrush((byte)(55 + 45 * pulse)), null,
			new Rect(headX - 1.2, centerY - 3.0, 5.6, 5.6));
		drawingContext.DrawRectangle(_foregroundBrush, null, new Rect(headX, centerY - 1.8, 3.8, 3.8));
		drawingContext.DrawRectangle(_foregroundBrush, null, new Rect(headX, centerY - 5.8, 3.8, 3.2));
	}

	private void DrawComet(DrawingContext drawingContext, double left, double right, double centerY, double head, double seconds)
	{
		drawingContext.DrawRoundedRectangle(
			_foreground31Brush, null,
			new Rect(left, centerY - 1.6, right - left, 3.2), 1.6, 1.6);
		drawingContext.DrawRoundedRectangle(
			_cometTail, null,
			new Rect(left, centerY - 1.7, Math.Max(3.0, head - left), 3.4), 1.7, 1.7);
		for (int index = 0; index < 6; index++)
		{
			double age = (seconds * 0.9 + index * 0.173) % 1.0;
			double x = head - age * 27.0;
			double y = centerY + Math.Sin(index * 1.9 + age * 8.0) * 6.0 * age;
			drawingContext.DrawRectangle(
				AccentBrush((byte)Math.Clamp(205.0 * (1.0 - age), 0.0, 255.0)), null,
				new Rect(x, y, 1.5, 1.5));
		}
		double pulse = Math.Pow(Math.Max(0.0, Math.Sin(seconds * Math.PI * 2.0)), 10.0);
		drawingContext.DrawEllipse(
			_accent68Brush, null,
			new Point(head, centerY), 6.2 + 1.8 * pulse, 6.2 + 1.8 * pulse);
		drawingContext.DrawEllipse(
			_foregroundBrush, null,
			new Point(head, centerY), 3.1 + 0.5 * pulse, 3.1 + 0.5 * pulse);
	}

	private void DrawShape(DrawingContext drawingContext, double left, double right, double centerY, double head, double seconds)
	{
		int count = _weights.Length;
		double step = (right - left) / count;
		for (int index = 0; index < count; index++)
		{
			double barLeft = left + index * step;
			double barWidth = Math.Max(1.5, step - 1.15);
			double centerX = barLeft + barWidth / 2.0;
			double pulse = Math.Max(0.0, 1.0 - Math.Abs(centerX - head) / 9.0) * 0.38 * Math.Abs(Math.Sin(seconds * 9.0 + index));
			double height = Math.Max(2.2, _weights[index] * 11.2 + pulse);
			SolidColorBrush brush = centerX <= head ? _accentBrush : _foreground52Brush;
			drawingContext.DrawRoundedRectangle(
				brush, null,
				new Rect(barLeft, centerY - height / 2.0, barWidth, height), barWidth / 2.0, barWidth / 2.0);
		}
	}

	private void DrawHearts(DrawingContext drawingContext, double left, double width, double centerY, double seconds)
	{
		int count = Math.Max(4, (int)(width / 14.5));
		double spacing = width / (count - 1);
		int playedCount = (int)Math.Round((count - 1) * 0.62);
		if (playedCount > 0)
		{
			_playedHeartsGeometry.Clear();
			using (StreamGeometryContext context = _playedHeartsGeometry.Open())
			{
				for (int index = 0; index < playedCount; index++)
				{
					double lift = Math.Sin(seconds * 4.0 - index * 0.5) * 1.3;
					AppendHeart(context, left + index * spacing, centerY + lift, HeartSize);
				}
			}
			drawingContext.DrawGeometry(_accentBrush, null, _playedHeartsGeometry);
		}
		if (playedCount < count)
		{
			_cursorHeartGeometry.Clear();
			using (StreamGeometryContext context = _cursorHeartGeometry.Open())
			{
				double pulse = 1.0 + 0.14 * Math.Max(0.0, Math.Sin(seconds * 7.5));
				AppendHeart(context, left + playedCount * spacing, centerY, 9.8 * pulse);
			}
			drawingContext.DrawGeometry(_foregroundBrush, null, _cursorHeartGeometry);
		}
		if (playedCount + 1 < count)
		{
			_remainingHeartsGeometry.Clear();
			using (StreamGeometryContext context = _remainingHeartsGeometry.Open())
			{
				for (int index = playedCount + 1; index < count; index++)
					AppendHeart(context, left + index * spacing, centerY, HeartSize);
			}
			drawingContext.DrawGeometry(null, _heartOutlinePen, _remainingHeartsGeometry);
		}
	}

	private static void AppendHeart(StreamGeometryContext context, double centerX, double centerY, double size)
	{
		double scale = size / 24.0;
		double offsetX = centerX - 12.0 * scale;
		double offsetY = centerY - 11.25 * scale;
		Point Map(double x, double y) => new(offsetX + x * scale, offsetY + y * scale);
		context.BeginFigure(Map(12.0, 21.0), true, true);
		context.BezierTo(Map(10.0, 19.0), Map(8.0, 17.0), Map(5.6, 14.8), true, true);
		context.BezierTo(Map(2.5, 11.8), Map(0.5, 9.25), Map(0.5, 6.8), true, true);
		context.BezierTo(Map(0.5, 3.7), Map(2.9, 1.5), Map(5.8, 1.5), true, true);
		context.BezierTo(Map(8.1, 1.5), Map(10.4, 2.9), Map(12.0, 5.1), true, true);
		context.BezierTo(Map(13.6, 2.9), Map(15.9, 1.5), Map(18.2, 1.5), true, true);
		context.BezierTo(Map(21.1, 1.5), Map(23.5, 3.7), Map(23.5, 6.8), true, true);
		context.BezierTo(Map(23.5, 9.25), Map(21.5, 11.8), Map(18.4, 14.8), true, true);
		context.BezierTo(Map(16.0, 17.0), Map(14.0, 19.0), Map(12.0, 21.0), true, true);
	}
}
