using System;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Glimbar.Core.Common;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static void TrackPopupDismiss(Window window, (int Left, int Top, int Right, int Bottom)? opener = null, nint ownerHwnd = 0, bool keepTopmost = false,
		Func<bool>? keepForForeground = null, Func<bool>? suspendDismiss = null)
	{
		int previousButtons = ReadMouseButtonMask();
		bool escapeWasDown = Win32NativeApi.GetAsyncKeyState(27) < 0;
		nint initialForeground = Win32NativeApi.GetForegroundWindow();
		nint popupHandle = new WindowInteropHelper(window).Handle;
		DispatcherTimer timer = new DispatcherTimer(DispatcherPriority.Input)
		{
			Interval = TimeSpan.FromMilliseconds(30L)
		};
		window.Closed += delegate
		{
			timer.Stop();
		};
		timer.Tick += delegate
		{
			if (!window.IsVisible)
			{
				timer.Stop();
				return;
			}
			int buttons = ReadMouseButtonMask();
			bool pressed = (buttons & ~previousButtons) != 0;
			previousButtons = buttons;
			bool escapeDown = Win32NativeApi.GetAsyncKeyState(27) < 0;
			bool escapePressed = escapeDown && !escapeWasDown;
			escapeWasDown = escapeDown;
			bool overPopup = Win32NativeApi.GetCursorPos(out var point) &&
				(Win32NativeApi.GetAncestor(Win32NativeApi.WindowFromPoint(point), 2u) == popupHandle ||
				 Win32NativeApi.GetWindowRect(popupHandle, out var bounds) &&
				 bounds.ContainsPoint(point.X, point.Y));
			bool overOpener = IsOverPopupOpener(opener, point.X, point.Y);
			nint foreground = Win32NativeApi.GetForegroundWindow();
			// A tray program's right-click menu is a takeover by that app, not a dismissal of the panel.
			bool lostFocus = foreground != initialForeground && foreground != popupHandle &&
				(ownerHwnd == 0 || foreground != ownerHwnd) &&
				!(keepForForeground is { } keepsOpen && keepsOpen());
			if (!(suspendDismiss is { } suspended && suspended()) && StandstillEligibility.IsEligible(pressed && !overPopup && !overOpener, escapePressed,
				lostFocus, lostFocus && Win32NativeApi.IsWindowVisible(foreground), keepTopmost))
			{
				timer.Stop();
				window.Close();
			}
		};
		timer.Start();
	}

	internal static bool IsOverPopupOpener((int Left, int Top, int Right, int Bottom)? opener, int x, int y)
	{
		if (opener is not { } target)
			return false;
		var bounds = new NativeRect { Left = target.Left, Top = target.Top, Right = target.Right, Bottom = target.Bottom };
		return bounds.ContainsPoint(x, y);
	}

	private static int ReadMouseButtonMask()
	{
		int mask = 0;
		for (int i = 0; i < _mouseButtonKeys.Length; i++)
		{
			if (Win32NativeApi.GetAsyncKeyState(_mouseButtonKeys[i]) < 0)
				mask |= 1 << i;
		}
		return mask;
	}
}
