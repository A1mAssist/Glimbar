using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal sealed class FlyoutIconButton
{
	private static readonly Duration _hoverFadeInDuration = TimeSpan.FromMilliseconds(110L);
	private static readonly Duration _hoverFadeOutDuration = TimeSpan.FromMilliseconds(170L);

	public System.Windows.Media.Color HoverColor;

	public System.Windows.Media.Color IdleColor;

	public bool AnimateHover;

	public required SolidColorBrush BackgroundBrush;

	public required Action<FlyoutPress> OnPress;

	public Action<FlyoutHover>? OnHover;

	public required FlyoutIcon Icon;

	public required Border ButtonBorder;

	public IconFlyoutDrag? Drag;

	private PixelPoint _pressPoint;
	private bool _pressedLeft;
	private bool _dragging;
	private bool _releasingCapture;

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
		DispatchHover(FlyoutHoverPhase.Enter);
	}

	internal void OnMouseLeave(object sender, MouseEventArgs e)
	{
		SetHovered(false);
		DispatchHover(FlyoutHoverPhase.Leave);
	}

	private void DispatchHover(FlyoutHoverPhase phase)
	{
		if (OnHover == null || _dragging || Drag?.IsActive == true) return;
		Win32NativeApi.GetCursorPos(out PixelPoint point);
		OnHover(new FlyoutHover(Icon.Key, phase, PopupPlacementLogic.GetElementScreenBounds(ButtonBorder), point.X, point.Y));
	}

	private void DispatchButtonPress(MouseButtonEventArgs e, bool isButtonDown)
	{
		if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
		e.Handled = true;
		OnPress(new FlyoutPress(Icon.Key, e.ChangedButton == MouseButton.Right, isButtonDown,
			PopupPlacementLogic.GetElementScreenBounds(ButtonBorder), Win32NativeApi.GetForegroundWindow()));
	}

	internal void OnMouseDown(object sender, MouseButtonEventArgs e)
	{
		if (Drag != null && e.ChangedButton == MouseButton.Left)
		{
			e.Handled = true;
			Win32NativeApi.GetCursorPos(out _pressPoint);
			_pressedLeft = true;
			_dragging = false;
			ButtonBorder.CaptureMouse();
			return;
		}
		DispatchButtonPress(e, true);
	}

	internal void OnMouseUp(object sender, MouseButtonEventArgs e)
	{
		if (e.ChangedButton == MouseButton.Left && _pressedLeft)
		{
			e.Handled = true;
			bool wasDragging = _dragging;
			_pressedLeft = false;
			_dragging = false;
			ReleaseCapture();
			Win32NativeApi.GetCursorPos(out PixelPoint point);
			if (wasDragging)
			{
				Drag?.End(Icon.Key, point);
			}
			else
			{
				DispatchButtonPress(e, true);
				DispatchButtonPress(e, false);
			}
			return;
		}
		DispatchButtonPress(e, false);
	}

	internal void OnMouseMove(object sender, MouseEventArgs e)
	{
		if (!_pressedLeft) DispatchHover(FlyoutHoverPhase.Move);
		if (!_pressedLeft || Drag == null) return;
		Win32NativeApi.GetCursorPos(out PixelPoint point);
		if (!_dragging)
		{
			if (Math.Abs(point.X - _pressPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
				Math.Abs(point.Y - _pressPoint.Y) < SystemParameters.MinimumVerticalDragDistance) return;
			_dragging = Drag.Begin(Icon.Key, point);
			if (!_dragging)
			{
				_pressedLeft = false;
				ReleaseCapture();
				return;
			}
		}
		Drag.Move(Icon.Key, point);
		e.Handled = true;
	}

	internal void OnLostMouseCapture(object sender, MouseEventArgs e)
	{
		if (_releasingCapture || !_pressedLeft) return;
		bool wasDragging = _dragging;
		_pressedLeft = false;
		_dragging = false;
		if (wasDragging) Drag?.CancelCaptured();
	}

	private void ReleaseCapture()
	{
		if (!ButtonBorder.IsMouseCaptured) return;
		_releasingCapture = true;
		ButtonBorder.ReleaseMouseCapture();
		_releasingCapture = false;
	}
}
