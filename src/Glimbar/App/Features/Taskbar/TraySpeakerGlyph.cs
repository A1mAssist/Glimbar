using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Glimbar.Scene;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Taskbar;

internal sealed class TraySpeakerGlyph : Grid
{
	private readonly FrameworkElement _audible;
	private readonly FrameworkElement _muted;
	private bool? _mutedState;

	internal TraySpeakerGlyph(WindowControlFactory controls, double size, Brush audibleBrush, Brush mutedBrush)
	{
		Width = 24;
		HorizontalAlignment = HorizontalAlignment.Center;
		VerticalAlignment = VerticalAlignment.Center;
		Background = Brushes.Transparent;
		_audible = controls.CreateGlimbarIconShape(GlimbarIcon.Volume, size, audibleBrush);
		_muted = controls.CreateGlimbarIconShape(GlimbarIcon.VolumeX, size, mutedBrush);
		_audible.Opacity = 1;
		_muted.Opacity = 0;
		Children.Add(_audible);
		Children.Add(_muted);
	}

	internal void SetMuted(bool muted, bool animate)
	{
		if (_mutedState == muted)
			return;
		bool first = _mutedState is null;
		_mutedState = muted;
		TimeSpan duration = first || !animate ? TimeSpan.Zero : TimeSpan.FromMilliseconds(180);
		Fade(_audible, muted ? 0 : 1, duration);
		Fade(_muted, muted ? 1 : 0, duration);
	}

	private static void Fade(UIElement element, double target, TimeSpan duration)
	{
		if (duration <= TimeSpan.Zero)
		{
			element.BeginAnimation(OpacityProperty, null);
			element.Opacity = target;
			return;
		}
		double from = element.Opacity;
		var animation = new DoubleAnimation(from, target, duration)
		{
			EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
		};
		element.BeginAnimation(OpacityProperty, animation);
	}
}
