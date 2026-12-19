using System;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace Glimbar.Platform.Windows;

/// <summary>
/// Reads the icon a window sets for itself: WM_GETICON, its window class icon, then WM_QUERYDRAGICON.
/// Windows draws that icon on the window's taskbar button and Alt+Tab card and only falls back to the
/// executable's shell icon when the window has none of its own. Apps such as WinRAR publish their
/// archive theme icon this way, so the executable alone is not the icon Windows shows.
/// </summary>
internal static class WindowIconExtractor
{
	private const uint WmGetIcon = 0x007F;

	private const uint WmQueryDragIcon = 0x0037;

	private const int IconSmall = 0;

	private const int IconBig = 1;

	private const int IconSmall2 = 2;

	private const int GclpHicon = -14;

	private const int GclpHiconSmall = -34;

	private const uint SmtoAbortIfHung = 2u;

	private const uint MessageTimeoutMs = 100u;

	[DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true)]
	private static extern nint SendMessageTimeout(nint window, uint message, nint wParam, nint lParam, uint flags, uint timeout, out nint result);

	[DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")]
	private static extern nint GetClassLongPtr(nint window, int index);

	[DllImport("user32.dll", EntryPoint = "GetIconInfo")]
	private static extern bool GetIconInfo(nint icon, out IconInfo info);

	[DllImport("gdi32.dll", EntryPoint = "DeleteObject")]
	private static extern bool DeleteObject(nint gdiObject);

	public static SKImage? GetWindowIcon(nint window, int outputSize)
	{
		nint icon = ReadWindowIcon(window);
		if (icon == 0 || !GetIconInfo(icon, out IconInfo info))
		{
			return null;
		}
		try
		{
			if (info.ColorBitmap == 0)
			{
				return null;
			}
			return ShellIconExtractor.ConvertIconBitmap(info.ColorBitmap, outputSize, outputSize);
		}
		finally
		{
			if (info.ColorBitmap != 0)
			{
				DeleteObject(info.ColorBitmap);
			}
			if (info.MaskBitmap != 0)
			{
				DeleteObject(info.MaskBitmap);
			}
		}
	}

	private static nint ReadWindowIcon(nint window)
	{
		if (window == 0)
		{
			return 0;
		}
		nint icon = SendIconMessage(window, WmGetIcon, IconBig);
		if (icon != 0)
		{
			return icon;
		}
		icon = GetClassLongPtr(window, GclpHicon);
		if (icon != 0)
		{
			return icon;
		}
		icon = SendIconMessage(window, WmGetIcon, IconSmall2);
		if (icon != 0)
		{
			return icon;
		}
		icon = SendIconMessage(window, WmGetIcon, IconSmall);
		if (icon != 0)
		{
			return icon;
		}
		icon = GetClassLongPtr(window, GclpHiconSmall);
		if (icon != 0)
		{
			return icon;
		}
		return SendIconMessage(window, WmQueryDragIcon, 0);
	}

	private static nint SendIconMessage(nint window, uint message, nint wParam)
	{
		return SendMessageTimeout(window, message, wParam, 0, SmtoAbortIfHung, MessageTimeoutMs, out nint result) != 0 ? result : 0;
	}

	[StructLayout(LayoutKind.Sequential)]
	private struct IconInfo
	{
		public int IsIcon;

		public int XHotspot;

		public int YHotspot;

		public nint MaskBitmap;

		public nint ColorBitmap;
	}
}
