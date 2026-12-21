using System;
using System.Runtime.InteropServices;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Platform.Windows;

internal static class WindowControlBounds
{
	private const uint CaptionButtonBoundsAttribute = 5;
	private const long CaptionBits = 0x00C00000L;
	private const uint DwmCloakedAttribute = 14;

	public static bool IsCloaked(nint hwnd) =>
		Win32NativeApi.DwmGetWindowAttribute(hwnd, DwmCloakedAttribute, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

	public static bool TryGetCaptionButtons(nint hwnd, out NativeRect bounds)
	{
		bounds = default;
		if (hwnd == 0 || !Win32NativeApi.IsWindowVisible(hwnd) || Win32NativeApi.IsIconic(hwnd) || IsCloaked(hwnd)
			|| !Win32NativeApi.GetWindowRect(hwnd, out NativeRect window))
			return false;
		if (Win32NativeApi.DwmGetWindowAttributeRect(hwnd, CaptionButtonBoundsAttribute, out NativeRect local, Marshal.SizeOf<NativeRect>()) == 0)
		{
			int left = local.Left;
			int top = local.Top;
			int right = local.Right;
			int bottom = local.Bottom;
			int height = bottom - top;
			int inset = window.Width - right;
			if (right == left && height > 0 && top >= 0 && top <= height && inset >= 0 && inset <= height)
			{
				left = right - height * 2;
				bottom += height / 2;
			}
			var projected = new NativeRect
			{
				Left = window.Left + left,
				Top = window.Top + top,
				Right = window.Left + right,
				Bottom = window.Top + bottom
			};
			if (Intersect(projected, window, out bounds))
				return true;
		}
		long style = (long)Win32NativeApi.GetWindowLongPtr(hwnd, -16);
		if ((style & CaptionBits) != CaptionBits)
			return false;
		uint dpi = Math.Max(Win32NativeApi.GetDpiForWindow(hwnd), 96u);
		int groupWidth = (int)Math.Round(138.0 * dpi / 96.0);
		int captionHeight = (int)Math.Round(32.0 * dpi / 96.0);
		var estimate = new NativeRect
		{
			Left = Math.Max(window.Left, window.Right - groupWidth),
			Top = window.Top,
			Right = window.Right,
			Bottom = Math.Min(window.Bottom, window.Top + captionHeight)
		};
		return Intersect(estimate, window, out bounds);
	}

	private static bool Intersect(in NativeRect first, in NativeRect second, out NativeRect result)
	{
		result = new NativeRect
		{
			Left = Math.Max(first.Left, second.Left),
			Top = Math.Max(first.Top, second.Top),
			Right = Math.Min(first.Right, second.Right),
			Bottom = Math.Min(first.Bottom, second.Bottom)
		};
		return result.Width >= 2 && result.Height >= 2;
	}
}
