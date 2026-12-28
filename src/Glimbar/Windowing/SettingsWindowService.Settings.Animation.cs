using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Glimbar.App;
using Glimbar.Core.Media.Lyrics;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private const double OptionSelectionDurationMs = 190.0;
	private const double OptionHoverDurationMs = 130.0;
	private readonly Dictionary<FrameworkElement, DoubleAnimation> _sectionAnimations = new();

	private void SetSectionExpanded(FrameworkElement section, bool expanded)
	{
		var target = expanded ? Visibility.Visible : Visibility.Collapsed;
		if (!_sectionAnimations.Remove(section) && section.Visibility == target) return;
		double duration = section.IsLoaded && section.Parent is FrameworkElement { IsVisible: true }
			? GetSettingsElementDurationMs(OptionSelectionDurationMs) : 0;
		double from = section.Visibility == Visibility.Collapsed ? 0 : Math.Min(section.ActualHeight, section.MaxHeight);
		section.BeginAnimation(FrameworkElement.MaxHeightProperty, null);
		if (duration == 0)
		{
			section.Visibility = target;
			return;
		}
		section.Visibility = Visibility.Visible;
		section.Measure(new Size(((FrameworkElement)section.Parent).ActualWidth, double.PositiveInfinity));
		var animation = new DoubleAnimation(from, expanded
			? Math.Max(0, section.DesiredSize.Height - section.Margin.Top - section.Margin.Bottom) : 0,
			TimeSpan.FromMilliseconds(duration)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
		_sectionAnimations[section] = animation;
		animation.Completed += (_, _) =>
		{
			// A replaced animation can still have a completion queued on the dispatcher.
			if (_sectionAnimations.GetValueOrDefault(section) != animation) return;
			_sectionAnimations.Remove(section);
			section.Visibility = target;
			section.BeginAnimation(FrameworkElement.MaxHeightProperty, null);
		};
		section.BeginAnimation(FrameworkElement.MaxHeightProperty, animation);
	}

	private double GetSettingsElementDurationMs(double baseMilliseconds)
	{
		AppSettings? settings = _pushedSettings;
		if (SettingValueCoercion.CoerceBool(settings?.ReduceMotion, AccessibilitySettings.AreAnimationsDisabled()))
			return 0.0;
		double speed = settings == null ? 1.0 : Math.Clamp((double)AnimationSpeed.GetMultiplier(settings.AnimationSpeed), 0.5, 2.0);
		return baseMilliseconds / speed;
	}

	private Color GetBrushColor(Brush brush, Color? fallback = null) =>
		brush is SolidColorBrush solid ? solid.Color : fallback ?? Colors.White;

	// ToggleButtons stay the hit targets and automation peers; one shared thumb behind them
	// slides, resizes and cross-fades the selection instead of each pill repainting instantly.
	private sealed class OptionButtonStrip : Panel
	{
		internal SettingsWindowService Owner { get; }

		private readonly StackPanel _panel = new() { Orientation = Orientation.Horizontal };
		private readonly Border _pills;
		private ComboBox? _menu;
		private readonly Border _thumb;
		private readonly TranslateTransform _thumbOffset = new();
		private readonly SolidColorBrush _thumbBrush;
		private readonly List<ToggleButton> _buttons = new();
		private readonly Dictionary<ToggleButton, SolidColorBrush> _foregrounds = new();
		private readonly Action<string> _onSelected;
		private ToggleButton? _selected;
		private bool _arranged;

		public OptionButtonStrip(SettingsWindowService owner, IReadOnlyList<(string Key, string Label)> options, string selected, Action<string> onSelected, double maxWidth)
		{
			Owner = owner;
			MaxWidth = maxWidth;
			VerticalAlignment = VerticalAlignment.Center;
			_onSelected = onSelected;
			_thumbBrush = new SolidColorBrush(Owner.GetBrushColor(Owner._accentBrush));
			_thumb = new Border
			{
				Background = _thumbBrush,
				CornerRadius = new CornerRadius(14.0),
				HorizontalAlignment = HorizontalAlignment.Left,
				VerticalAlignment = VerticalAlignment.Top,
				IsHitTestVisible = false,
				RenderTransform = _thumbOffset,
				Visibility = Visibility.Collapsed
			};

			ControlTemplate template = Owner.CreateOptionButtonTemplate();
			foreach (var (key, label) in options)
			{
				bool initiallySelected = key == selected;
				var foreground = new SolidColorBrush(Owner.GetBrushColor(initiallySelected ? Owner._onAccentTextBrush : Owner._secondaryTextBrush));
				ToggleButton button = new()
				{
					Content = GlimbarLocalization.Translate(label),
					IsChecked = initiallySelected,
					Tag = key,
					Foreground = foreground,
					Padding = new Thickness(12.0, 5.0, 12.0, 5.0),
					Margin = new Thickness(1.0),
					FontFamily = Owner._bodyFontFamily,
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

			_pills = new Border
			{
				BorderBrush = owner._controlBorderBrush,
				BorderThickness = new Thickness(1),
				CornerRadius = new CornerRadius(17),
				Padding = new Thickness(2),
				Child = new Grid { Children = { _thumb, _panel } }
			};
			Children.Add(_pills);
			Loaded += (_, _) =>
			{
				_arranged = true;
				SnapIndicator();
			};
			_pills.IsVisibleChanged += (_, _) =>
			{
				if (_arranged && _pills.IsVisible) SnapIndicator();
			};
			_panel.SizeChanged += (_, _) =>
			{
				if (_arranged) SnapIndicator();
			};
		}

		protected override Size MeasureOverride(Size availableSize)
		{
			// Always measure the translated buttons, not the width of the currently visible picker.
			_pills.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
			if (_pills.DesiredSize.Width <= availableSize.Width) return _pills.DesiredSize;
			_menu ??= CreateMenu();
			double width = Math.Min(availableSize.Width, _menu.MaxWidth);
			_menu.Measure(new Size(width, availableSize.Height));
			return new Size(width, _menu.DesiredSize.Height);
		}

		protected override Size ArrangeOverride(Size finalSize)
		{
			if (_menu != null && _pills.DesiredSize.Width > finalSize.Width)
			{
				_pills.Visibility = Visibility.Hidden;
				_menu.Visibility = Visibility.Visible;
				_menu.Arrange(new Rect(finalSize));
			}
			else
			{
				if (_menu != null)
				{
					_menu.IsDropDownOpen = false;
					_menu.Visibility = Visibility.Hidden;
				}
				_pills.Visibility = Visibility.Visible;
				_pills.Arrange(new Rect(_pills.DesiredSize));
			}
			return finalSize;
		}

		private ComboBox CreateMenu()
		{
			var menu = Owner.CreateOptionComboBox(double.NaN);
			double width = 200;
			foreach (var button in _buttons)
			{
				menu.Items.Add(new ComboBoxItem { Content = button.Content, Tag = button.Tag });
				width = Math.Max(width, button.DesiredSize.Width + 16);
			}
			menu.MaxWidth = width;
			if (AutomationProperties.GetLabeledBy(this) is TextBlock label) Owner.LabelSettingControl(menu, label);
			menu.SelectedIndex = _selected == null ? -1 : _buttons.IndexOf(_selected);
			menu.SelectionChanged += (_, _) =>
			{
				if (menu.SelectedIndex >= 0) _buttons[menu.SelectedIndex].IsChecked = true;
			};
			Children.Add(menu);
			return menu;
		}

		private void HandleChecked(ToggleButton selectedButton)
		{
			foreach (ToggleButton otherButton in _buttons)
			{
				if (otherButton != selectedButton) otherButton.IsChecked = false;
			}
			_selected = selectedButton;
			if (_menu != null) _menu.SelectedIndex = _buttons.IndexOf(selectedButton);
			_onSelected((string)selectedButton.Tag);
			AnimateSelection();
		}

		private void HandleHover(ToggleButton button, bool hovered)
		{
			double duration = Owner.GetSettingsElementDurationMs(OptionHoverDurationMs);
			AnimateBrush(_foregrounds[button], TextColor(button, hovered), duration);
			if (ReferenceEquals(button, _selected))
				AnimateBrush(_thumbBrush, Owner.GetBrushColor(hovered ? Owner._toggleOnTrackBrush : Owner._accentBrush), duration);
		}

		private Color TextColor(ToggleButton button, bool hovered) =>
			Owner.GetBrushColor(ReferenceEquals(button, _selected)
				? (hovered ? Owner._toggleOnTextBrush : Owner._onAccentTextBrush)
				: (hovered ? Owner._primaryTextBrush : Owner._secondaryTextBrush));

		private void AnimateSelection()
		{
			if (_selected == null) return;
			double duration = _pills.IsVisible ? Owner.GetSettingsElementDurationMs(OptionSelectionDurationMs) : 0;
			foreach (ToggleButton button in _buttons)
				AnimateBrush(_foregrounds[button], TextColor(button, button.IsMouseOver), duration);
			AnimateBrush(_thumbBrush,
				Owner.GetBrushColor(_selected.IsMouseOver ? Owner._toggleOnTrackBrush : Owner._accentBrush), duration);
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
			Point origin = button.TranslatePoint(new Point(0.0, 0.0), _panel);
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
