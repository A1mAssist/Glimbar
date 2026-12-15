using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace Glimbar.Windowing;

internal sealed class ToggleSwitch : ToggleButton
{
	private static Brush _checkedTrackBrush = CreateBrush(10, 132, byte.MaxValue);

	private static readonly Brush _uncheckedTrackBrush = Brushes.Transparent;

	private static Brush _uncheckedBorderBrush = CreateBrush(58, 58, 64);

	private static Effect? _checkedGlowEffect;

	private static Brush _checkedThumbBrush = Brushes.White;

	private static Brush _uncheckedThumbBrush = CreateBrush(125, 123, 118);

	private static readonly Duration _thumbAnimationDuration = new Duration(TimeSpan.FromMilliseconds(160L));
	[ThreadStatic] private static ControlTemplate? _template;

	private const double ThumbTravel = 20.0;

	private Border? _trackBorder;

	private Ellipse? _thumb;

	private TranslateTransform? _thumbTransform;

	private bool _suppressToggleCallback;

	public event Action<bool>? Toggled;

	public static void ApplyTheme(bool isDark)
	{
		_uncheckedBorderBrush = (isDark ? CreateBrush(199, 198, 194) : CreateBrush(58, 58, 64));
		_uncheckedThumbBrush = (isDark ? CreateBrush(142, 140, 136) : CreateBrush(125, 123, 118));
	}

	public static void ApplyAccentColors(Color accentColor, Color contrastColor)
	{
		_checkedTrackBrush = CreateBrush(accentColor.R, accentColor.G, accentColor.B);
		_checkedGlowEffect = null;
		_checkedThumbBrush = ((0.299 * (double)(int)accentColor.R + 0.587 * (double)(int)accentColor.G + 0.114 * (double)(int)accentColor.B > 150.0) ? CreateBrush(contrastColor.R, contrastColor.G, contrastColor.B) : Brushes.White);
	}

	public ToggleSwitch(bool isChecked)
	{
		Width = 46.0;
		Height = 26.0;
		Cursor = Cursors.Hand;
		Background = Brushes.Transparent;
		BorderThickness = new Thickness(0.0);
		Focusable = true;
		IsChecked = isChecked;
		Template = _template ??= CreateSwitchTemplate();
		Checked += delegate
		{
			HandleToggled(true);
		};
		Unchecked += delegate
		{
			HandleToggled(false);
		};
	}

	public bool IsOn => IsChecked == true;

	public void SetChecked(bool isChecked, bool animate)
	{
		if (IsOn != isChecked)
		{
			_suppressToggleCallback = true;
			try { IsChecked = isChecked; }
			finally { _suppressToggleCallback = false; }
			ApplyVisualState(isChecked, animate);
		}
	}

	public override void OnApplyTemplate()
	{
		base.OnApplyTemplate();
		_trackBorder = GetTemplateChild("Track") as Border;
		if (GetTemplateChild("Knob") is Ellipse ellipse)
		{
			_thumb = ellipse;
			_thumbTransform = new TranslateTransform(IsOn ? ThumbTravel : 0.0, 0.0);
			ellipse.RenderTransform = _thumbTransform;
		}
		ApplyVisualState(IsOn, false);
	}

	private void HandleToggled(bool isChecked)
	{
		ApplyVisualState(isChecked, true);
		if (!_suppressToggleCallback)
		{
			Toggled?.Invoke(isChecked);
		}
	}

	private void ApplyVisualState(bool isChecked, bool animate)
	{
		if (_trackBorder != null)
		{
			_trackBorder.Background = (isChecked ? _checkedTrackBrush : _uncheckedTrackBrush);
			_trackBorder.BorderBrush = (isChecked ? _checkedTrackBrush : _uncheckedBorderBrush);
			_trackBorder.Effect = (isChecked ? _checkedGlowEffect : null);
		}
		if (_thumb != null)
		{
			_thumb.Fill = (isChecked ? _checkedThumbBrush : _uncheckedThumbBrush);
		}
		if (_thumbTransform != null)
		{
			if (animate)
			{
				_thumbTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(isChecked ? ThumbTravel : 0.0, _thumbAnimationDuration)
				{
					EasingFunction = new CubicEase
					{
						EasingMode = EasingMode.EaseOut
					}
				});
			}
			else
			{
				_thumbTransform.BeginAnimation(TranslateTransform.XProperty, null);
				_thumbTransform.X = (isChecked ? ThumbTravel : 0.0);
			}
		}
	}

	private static ControlTemplate CreateSwitchTemplate()
	{
		FrameworkElementFactory knob = new FrameworkElementFactory(typeof(Ellipse), "Knob");
		knob.SetValue(FrameworkElement.WidthProperty, 18.0);
		knob.SetValue(FrameworkElement.HeightProperty, 18.0);
		knob.SetValue(Shape.FillProperty, Brushes.White);
		knob.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
		knob.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
		knob.SetValue(FrameworkElement.MarginProperty, new Thickness(3.0, 0.0, 0.0, 0.0));
		FrameworkElementFactory track = new FrameworkElementFactory(typeof(Border), "Track");
		track.SetValue(Border.CornerRadiusProperty, new CornerRadius(13.0));
		track.SetValue(Border.BackgroundProperty, _uncheckedTrackBrush);
		// OnApplyTemplate applies the current theme to this switch's own parts.
		track.SetValue(Border.BorderThicknessProperty, new Thickness(1.0));
		track.AppendChild(knob);
		return new ControlTemplate(typeof(ToggleSwitch))
		{
			VisualTree = track
		};
	}

	private static Brush CreateBrush(byte red, byte green, byte blue)
	{
		SolidColorBrush brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
		brush.Freeze();
		return brush;
	}
}
