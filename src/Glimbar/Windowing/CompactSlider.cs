using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Media;

namespace Glimbar.Windowing;

internal sealed class CompactSlider : FrameworkElement
{
	private static Brush _trackBrush = CreateBrush(Color.FromArgb(36, 239, 237, 232));

	private static Brush _accentBrush = CreateBrush(Color.FromRgb(10, 132, byte.MaxValue));

	private static Pen _thumbPen = new Pen(CreateBrush(Color.FromRgb(12, 12, 14)), 3.0);

	private const double TrackHeight = 5.0;

	private const double ThumbRadius = 9.0;
	private const int SmallStep = 1;
	private const int LargeStep = 10;

	private readonly int _minimum;

	private readonly int _maximum;

	private int _value;

	private bool _isDragging;

	public event Action<int>? ValueChanged;

	public static void SetAccentColor(Color color)
	{
		_accentBrush = CreateBrush(color);
	}

	public static void SetDarkTheme(bool isDark)
	{
		_trackBrush = CreateBrush(isDark ? Color.FromArgb(36, 0, 0, 0) : Color.FromArgb(36, 239, 237, 232));
		_thumbPen = new Pen(CreateBrush(isDark ? Colors.White : Color.FromRgb(12, 12, 14)), 3.0);
		_thumbPen.Freeze();
	}

	public CompactSlider(int value, int minimum, int maximum)
	{
		_minimum = minimum;
		_maximum = maximum;
		_value = Math.Clamp(value, minimum, maximum);
		Width = 170.0;
		Height = 24.0;
		Focusable = true;
		Cursor = Cursors.Hand;
		if (!_thumbPen.IsFrozen)
		{
			_thumbPen.Freeze();
		}
	}

	public int Value
	{
		get => _value;
		set
		{
			int clamped = Math.Clamp(value, _minimum, _maximum);
			if (_value == clamped) return;
			int previous = _value;
			_value = clamped;
			InvalidateVisual();
			ValueChanged?.Invoke(clamped);
			UIElementAutomationPeer.FromElement(this)?.RaisePropertyChangedEvent(
				RangeValuePatternIdentifiers.ValueProperty, (double)previous, (double)clamped);
		}
	}

	protected override AutomationPeer OnCreateAutomationPeer() => new SliderPeer(this);

	private sealed class SliderPeer(CompactSlider slider) : FrameworkElementAutomationPeer(slider), IRangeValueProvider
	{
		protected override string GetClassNameCore() => nameof(CompactSlider);
		protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
		public override object? GetPattern(PatternInterface patternInterface) =>
			patternInterface == PatternInterface.RangeValue ? this : base.GetPattern(patternInterface);

		public bool IsReadOnly => !slider.IsEnabled;
		public double Minimum => slider._minimum;
		public double Maximum => slider._maximum;
		public double SmallChange => SmallStep;
		public double LargeChange => LargeStep;
		public double Value => slider.Value;

		public void SetValue(double value)
		{
			if (!slider.IsEnabled) throw new ElementNotEnabledException();
			if (!double.IsFinite(value) || value < Minimum || value > Maximum)
				throw new ArgumentOutOfRangeException(nameof(value));
			slider.Value = (int)Math.Round(value);
		}
	}

	private double TrackWidth => Math.Max(0, ActualWidth - 2 * ThumbRadius);

	private void SetValueFromPosition(double x)
	{
		double fraction = Math.Clamp((x - ThumbRadius) / Math.Max(1, TrackWidth), 0, 1);
		Value = (int)Math.Round(_minimum + fraction * ((double)_maximum - _minimum));
	}

	protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
	{
		Focus();
		_isDragging = true;
		CaptureMouse();
		SetValueFromPosition(e.GetPosition(this).X);
		e.Handled = true;
	}

	protected override void OnMouseMove(MouseEventArgs e)
	{
		if (_isDragging)
		{
			SetValueFromPosition(e.GetPosition(this).X);
		}
	}

	protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
	{
		_isDragging = false;
		ReleaseMouseCapture();
		e.Handled = true;
	}

	protected override void OnLostMouseCapture(MouseEventArgs e)
	{
		_isDragging = false;
		base.OnLostMouseCapture(e);
	}

	protected override void OnKeyDown(KeyEventArgs e)
	{
		int step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? LargeStep : SmallStep;
		switch (e.Key)
		{
			case Key.Left:
			case Key.Down:
				Value = Value - step;
				e.Handled = true;
				break;
			case Key.Up:
			case Key.Right:
				Value = Value + step;
				e.Handled = true;
				break;
			case Key.Home:
				Value = _minimum;
				e.Handled = true;
				break;
			case Key.End:
				Value = _maximum;
				e.Handled = true;
				break;
		}
	}

	protected override void OnRender(DrawingContext context)
	{
		double centerY = ActualHeight / 2;
		double fraction = ((double)_value - _minimum) / Math.Max(1, (double)_maximum - _minimum);
		double filled = fraction * TrackWidth;
		var thumb = new Point(ThumbRadius + filled, centerY);
		const double radius = TrackHeight / 2;
		context.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
		context.DrawRoundedRectangle(_trackBrush, null, new Rect(ThumbRadius, centerY - radius, TrackWidth, TrackHeight), radius, radius);
		if (filled > 0)
			context.DrawRoundedRectangle(_accentBrush, null, new Rect(ThumbRadius, centerY - radius, filled, TrackHeight), radius, radius);
		context.DrawEllipse(_accentBrush, _thumbPen, thumb, ThumbRadius, ThumbRadius);
		if (IsKeyboardFocused) context.DrawEllipse(null, new Pen(_accentBrush, 1.5), thumb, 12, 12);
	}

	protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
	{
		InvalidateVisual();
		base.OnGotKeyboardFocus(e);
	}

	protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
	{
		InvalidateVisual();
		base.OnLostKeyboardFocus(e);
	}

	private static Brush CreateBrush(Color color)
	{
		SolidColorBrush brush = new SolidColorBrush(color);
		brush.Freeze();
		return brush;
	}
}
