using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed class HoverTextChip
	{
		public System.Windows.Media.Color HoverColor;

		public System.Windows.Media.Color IdleColor;

		public bool AnimateHover;

		public required SolidColorBrush BackgroundBrush;

		public required TranslateTransform TextOffset;

		public required Action<int> OnCommand;

		public int CommandId;

		internal void SetHovered(bool hovered)
		{
			System.Windows.Media.Color color = (hovered ? HoverColor : IdleColor);
			double toValue = (hovered ? 2.0 : 0.0);
			if (!AnimateHover)
			{
				BackgroundBrush.Color = color;
				return;
			}
			Duration duration = (hovered ? _hoverFadeInDuration : _hoverFadeOutDuration);
			CubicEase easingFunction = new CubicEase
			{
				EasingMode = EasingMode.EaseOut
			};
			BackgroundBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(color, duration)
			{
				EasingFunction = easingFunction
			});
			TextOffset.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(toValue, duration)
			{
				EasingFunction = easingFunction
			});
		}

		internal void OnMouseEnter(object sender, MouseEventArgs e)
		{
			SetHovered(true);
		}

		internal void OnMouseLeave(object sender, MouseEventArgs e)
		{
			SetHovered(false);
		}

		internal void OnChipClick(object sender, MouseButtonEventArgs e)
		{
			e.Handled = true;
			OnCommand(CommandId);
		}
	}
}
