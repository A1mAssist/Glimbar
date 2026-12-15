using System;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed class FlyoutIconButton
	{
		public System.Windows.Media.Color HoverColor;

		public System.Windows.Media.Color IdleColor;

		public bool AnimateHover;

		public required SolidColorBrush BackgroundBrush;

		public required Action<FlyoutPress> OnPress;

		public required FlyoutIcon Icon;

		public required Border ButtonBorder;

		private void SetHovered(bool hovered)
		{
			System.Windows.Media.Color color = (hovered ? HoverColor : IdleColor);
			if (!AnimateHover)
			{
				BackgroundBrush.Color = color;
				return;
			}
			BackgroundBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(color, hovered ? _hoverFadeInDuration : _hoverFadeOutDuration)
			{
				EasingFunction = new CubicEase
				{
					EasingMode = EasingMode.EaseOut
				}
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

		private void DispatchButtonPress(MouseButtonEventArgs e, bool isButtonDown)
		{
			if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
			e.Handled = true;
			OnPress(new FlyoutPress(Icon.Key, e.ChangedButton == MouseButton.Right, isButtonDown,
				GetElementScreenBounds(ButtonBorder), Win32NativeApi.GetForegroundWindow()));
		}

		internal void OnMouseDown(object sender, MouseButtonEventArgs e)
		{
			DispatchButtonPress(e, true);
		}

		internal void OnMouseUp(object sender, MouseButtonEventArgs e)
		{
			DispatchButtonPress(e, false);
		}
	}
}
