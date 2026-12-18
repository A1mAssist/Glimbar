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
	private static readonly Duration _thumbAnimationDuration = new Duration(TimeSpan.FromMilliseconds(160L));
	private readonly ToggleTheme _theme;

	private const double ThumbTravel = 20.0;

	private Border? _trackBorder;

	private Ellipse? _thumb;

	private TranslateTransform? _thumbTransform;

	private bool _suppressToggleCallback;

	public event Action<bool>? Toggled;

	public ToggleSwitch(bool isChecked, ToggleTheme? theme = null)
	{
		_theme = theme ?? ToggleTheme.CreateDefault();
		Width = 46.0;
		Height = 26.0;
		Cursor = Cursors.Hand;
		Background = Brushes.Transparent;
		BorderThickness = new Thickness(0.0);
		Focusable = true;
		IsChecked = isChecked;
		Template = CreateSwitchTemplate();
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
			_trackBorder.Background = (isChecked ? _theme.CheckedTrack : Brushes.Transparent);
			_trackBorder.BorderBrush = (isChecked ? _theme.CheckedTrack : _theme.UncheckedBorder);
			_trackBorder.Effect = null;
		}
		if (_thumb != null)
		{
			_thumb.Fill = (isChecked ? _theme.CheckedThumb : _theme.UncheckedThumb);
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
		track.SetValue(Border.BackgroundProperty, Brushes.Transparent);
		// OnApplyTemplate applies the current theme to this switch's own parts.
		track.SetValue(Border.BorderThicknessProperty, new Thickness(1.0));
		track.AppendChild(knob);
		return new ControlTemplate(typeof(ToggleSwitch))
		{
			VisualTree = track
		};
	}
}
