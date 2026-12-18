using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Glimbar.Core.Clipboard;

namespace Glimbar.Windowing;

internal sealed partial class PopupService
{
	internal void ShowPopupAt(Window window, FrameworkElement anchor, PopupPlacement? placement, bool animate, Action? onShown = null,
		bool showSystemBorder = true)
	{
		if (placement is not { } target)
		{
			window.Close();
			return;
		}

		var request = new PopupPlacementRequest(this)
		{
			PopupWindow = window,
			AnimateOnShow = animate,
			AnimationTarget = anchor,
			OnShown = onShown,
			TargetPlacement = target,
			ShowSystemBorder = showSystemBorder
		};
		window.Closed += request.OnWindowClosed;
		if (animate)
		{
			anchor.RenderTransformOrigin = target.Origin;
			anchor.RenderTransform = new ScaleTransform(0.94, 0.94);
		}
		SetWindowBorderColor(window, false);
		if (!WindowBackdrop.RefreshRegion(window, target.Rect, 150, request.OnBackdropReady))
			request.SchedulePlacement();
	}

	internal void SetWindowBounds(Window window, PixelRect bounds)
	{
		nint handle = new WindowInteropHelper(window).Handle;
		Win32NativeApi.SetWindowPos(handle, Win32NativeApi.TopmostWindow, bounds.Left, bounds.Top, 0, 0, 17u);
		if (Win32NativeApi.GetWindowRect(handle, out var actual) && (actual.Left != bounds.Left || actual.Top != bounds.Top))
		{
			Win32NativeApi.SetWindowPos(handle, Win32NativeApi.TopmostWindow, bounds.Left, bounds.Top, 0, 0, 17u);
		}
	}

	internal void AnimatePopIn(FrameworkElement element)
	{
		CubicEase easing = new()
		{
			EasingMode = EasingMode.EaseOut
		};
		element.RenderTransform.BeginAnimation(ScaleTransform.ScaleXProperty, CreatePopInAnimation(easing));
		element.RenderTransform.BeginAnimation(ScaleTransform.ScaleYProperty, CreatePopInAnimation(easing));
	}

	private static DoubleAnimation CreatePopInAnimation(CubicEase easing)
	{
		return new DoubleAnimation(0.94, 1.0, TimeSpan.FromMilliseconds(150L))
		{
			EasingFunction = easing
		};
	}
}
