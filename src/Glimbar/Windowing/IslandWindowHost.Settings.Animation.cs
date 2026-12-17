using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Glimbar.App;
using Glimbar.Core.Media.Lyrics;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private const double OptionSelectionDurationMs = 190.0;
	private const double OptionHoverDurationMs = 130.0;

	private static double GetSettingsElementDurationMs(double baseMilliseconds)
	{
		AppSettings? settings = _pushedSettings;
		if (SettingValueCoercion.CoerceBool(settings?.ReduceMotion, AccessibilitySettings.AreAnimationsDisabled()))
			return 0.0;
		double speed = settings == null ? 1.0 : Math.Clamp((double)AnimationSpeed.GetMultiplier(settings.AnimationSpeed), 0.5, 2.0);
		return baseMilliseconds / speed;
	}

	private static Color GetBrushColor(Brush brush, Color? fallback = null) =>
		brush is SolidColorBrush solid ? solid.Color : fallback ?? Colors.White;

	private static SolidColorBrush CreateAlphaBrush(Brush source, byte alpha)
	{
		Color color = GetBrushColor(source);
		SolidColorBrush brush = new(Color.FromArgb(alpha, color.R, color.G, color.B));
		brush.Freeze();
		return brush;
	}

	// ToggleButtons stay the hit targets and automation peers; one shared thumb behind them
	// slides, resizes and cross-fades the selection instead of each pill repainting instantly.
	private sealed class OptionButtonStrip : Grid
	{
		private readonly WrapPanel _panel;
		private readonly Border _thumb;
		private readonly TranslateTransform _thumbOffset = new();
		private readonly SolidColorBrush _thumbBrush;
		private readonly Color _thumbIdleColor;
		private readonly Color _thumbHoverColor;
		private readonly List<ToggleButton> _buttons = new();
		private readonly Dictionary<ToggleButton, SolidColorBrush> _foregrounds = new();
		private readonly Action<string> _onSelected;
		private ToggleButton? _selected;
		private bool _arranged;

		public WrapPanel ButtonPanel => _panel;

		public double PreferredWidth { get; }

		public OptionButtonStrip(IReadOnlyList<(string Key, string Label)> options, string selected, Action<string> onSelected, double maxWidth)
		{
			_panel = new WrapPanel
			{
				Orientation = Orientation.Horizontal,
				VerticalAlignment = VerticalAlignment.Center
			};
			_onSelected = onSelected;
			Color accentColor = GetBrushColor(_accentTextBrush);
			_thumbIdleColor = Color.FromArgb(34, accentColor.R, accentColor.G, accentColor.B);
			_thumbHoverColor = Color.FromArgb(58, accentColor.R, accentColor.G, accentColor.B);
			_thumbBrush = new SolidColorBrush(_thumbIdleColor);
			_thumb = new Border
			{
				Background = _thumbBrush,
				BorderBrush = CreateAlphaBrush(_accentTextBrush, 140),
				BorderThickness = new Thickness(1.0),
				CornerRadius = new CornerRadius(10.0),
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				IsHitTestVisible = false,
				RenderTransform = _thumbOffset,
				Visibility = Visibility.Collapsed
			};

			ControlTemplate template = CreateOptionButtonTemplate();
			foreach (var (key, label) in options)
			{
				bool initiallySelected = key == selected;
				Color foregroundColor = GetBrushColor(initiallySelected ? _primaryTextBrush : _secondaryTextBrush);
				var foreground = new SolidColorBrush(foregroundColor);
				FocusAwareToggleButton button = new()
				{
					Content = GlimbarLocalization.Translate(label),
					IsChecked = initiallySelected,
					Tag = key,
					Foreground = foreground,
					Padding = new Thickness(13.0, 6.0, 13.0, 6.0),
					Margin = new Thickness(1.0),
					FontFamily = _bodyFontFamily,
					FontSize = 12.5,
					FontWeight = FontWeights.SemiBold,
					Cursor = Cursors.Hand,
					Template = template
				};
				_buttons.Add(button);
				_foregrounds[button] = foreground;
				if (initiallySelected) _selected = button;
				button.Checked += (obj, _) => HandleChecked((ToggleButton)obj);
				button.Unchecked += (obj, _) =>
				{
					if (_buttons.TrueForAll(candidate => candidate.IsChecked != true))
						((ToggleButton)obj).IsChecked = true;
				};
				button.MouseEnter += (obj, _) => HandleHover((ToggleButton)obj, true);
				button.MouseLeave += (obj, _) => HandleHover((ToggleButton)obj, false);
				_panel.Children.Add(button);
			}
			_panel.Measure(new Size(maxWidth, double.PositiveInfinity));
			PreferredWidth = Math.Min(maxWidth, Math.Ceiling(_panel.DesiredSize.Width) + 2.0);

			Children.Add(_thumb);
			Children.Add(_panel);
			Loaded += (_, _) =>
			{
				_arranged = true;
				SnapIndicator();
			};
			SizeChanged += (_, _) =>
			{
				if (_arranged) SnapIndicator();
			};
			_panel.SizeChanged += (_, _) =>
			{
				if (_arranged) SnapIndicator();
			};
		}

		private void HandleChecked(ToggleButton selectedButton)
		{
			foreach (ToggleButton otherButton in _buttons)
			{
				if (otherButton != selectedButton) otherButton.IsChecked = false;
			}
			_selected = selectedButton;
			_onSelected((string)selectedButton.Tag);
			AnimateSelection();
		}

		private void HandleHover(ToggleButton button, bool hovered)
		{
			double duration = GetSettingsElementDurationMs(OptionHoverDurationMs);
			AnimateBrush(_foregrounds[button], TextColor(button, hovered), duration);
			if (ReferenceEquals(button, _selected))
				AnimateBrush(_thumbBrush, hovered ? _thumbHoverColor : _thumbIdleColor, duration);
		}

		private Color TextColor(ToggleButton button, bool hovered) =>
			GetBrushColor(ReferenceEquals(button, _selected)
				? _primaryTextBrush
				: (hovered ? _primaryTextBrush : _secondaryTextBrush));

		private void AnimateSelection()
		{
			if (_selected == null) return;
			double duration = GetSettingsElementDurationMs(OptionSelectionDurationMs);
			foreach (ToggleButton button in _buttons)
				AnimateBrush(_foregrounds[button], TextColor(button, button.IsMouseOver), duration);
			AnimateBrush(_thumbBrush, _selected.IsMouseOver ? _thumbHoverColor : _thumbIdleColor, duration);
			AnimateIndicator(_selected, duration);
		}

		private static void AnimateBrush(SolidColorBrush brush, Color target, double durationMs)
		{
			Color current = brush.Color;
			brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
			brush.Color = current;
			if (current == target) return;
			if (durationMs <= 0.0)
			{
				brush.Color = target;
				return;
			}
			brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(current, target, TimeSpan.FromMilliseconds(durationMs))
			{
				EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
				FillBehavior = FillBehavior.HoldEnd
			});
		}

		private Rect IndicatorRect(ToggleButton button)
		{
			Point origin = button.TranslatePoint(new Point(0.0, 0.0), this);
			return new Rect(origin.X, origin.Y, button.ActualWidth, button.ActualHeight);
		}

		private void SnapIndicator()
		{
			_thumb.BeginAnimation(WidthProperty, null);
			_thumb.BeginAnimation(HeightProperty, null);
			_thumbOffset.BeginAnimation(TranslateTransform.XProperty, null);
			_thumbOffset.BeginAnimation(TranslateTransform.YProperty, null);
			if (_selected == null || !IsVisible || _selected.ActualWidth <= 0.0)
			{
				_thumb.Visibility = Visibility.Collapsed;
				return;
			}
			Rect target = IndicatorRect(_selected);
			_thumb.Width = target.Width;
			_thumb.Height = target.Height;
			_thumbOffset.X = target.X;
			_thumbOffset.Y = target.Y;
			_thumb.Visibility = Visibility.Visible;
		}

		private void AnimateIndicator(ToggleButton button, double durationMs)
		{
			if (!_arranged || button.ActualWidth <= 0.0)
			{
				SnapIndicator();
				return;
			}
			double fromX = _thumbOffset.X;
			double fromY = _thumbOffset.Y;
			double fromWidth = double.IsNaN(_thumb.Width) ? _thumb.ActualWidth : _thumb.Width;
			double fromHeight = double.IsNaN(_thumb.Height) ? _thumb.ActualHeight : _thumb.Height;
			if (durationMs <= 0.0 || _thumb.Visibility != Visibility.Visible || fromWidth <= 0.0)
			{
				SnapIndicator();
				return;
			}
			Rect target = IndicatorRect(button);
			if (Math.Abs(fromX - target.X) < 0.01 && Math.Abs(fromY - target.Y) < 0.01
				&& Math.Abs(fromWidth - target.Width) < 0.01 && Math.Abs(fromHeight - target.Height) < 0.01)
			{
				SnapIndicator();
				return;
			}

			_thumb.BeginAnimation(WidthProperty, null);
			_thumb.BeginAnimation(HeightProperty, null);
			_thumbOffset.BeginAnimation(TranslateTransform.XProperty, null);
			_thumbOffset.BeginAnimation(TranslateTransform.YProperty, null);
			// Keep the pre-animation values as the base until the clock takes over,
			// otherwise a layout pass before the first animation tick flashes the target.
			_thumb.Width = fromWidth;
			_thumb.Height = fromHeight;
			_thumbOffset.X = fromX;
			_thumbOffset.Y = fromY;
			Duration duration = TimeSpan.FromMilliseconds(durationMs);
			CubicEase Ease() => new() { EasingMode = EasingMode.EaseOut };
			_thumb.BeginAnimation(WidthProperty,
				new DoubleAnimation(fromWidth, target.Width, duration) { EasingFunction = Ease(), FillBehavior = FillBehavior.HoldEnd });
			_thumb.BeginAnimation(HeightProperty,
				new DoubleAnimation(fromHeight, target.Height, duration) { EasingFunction = Ease(), FillBehavior = FillBehavior.HoldEnd });
			_thumbOffset.BeginAnimation(TranslateTransform.XProperty,
				new DoubleAnimation(fromX, target.X, duration) { EasingFunction = Ease(), FillBehavior = FillBehavior.HoldEnd });
			_thumbOffset.BeginAnimation(TranslateTransform.YProperty,
				new DoubleAnimation(fromY, target.Y, duration) { EasingFunction = Ease(), FillBehavior = FillBehavior.HoldEnd });
		}
	}
}
