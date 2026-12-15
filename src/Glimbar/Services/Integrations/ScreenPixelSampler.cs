using System.Runtime.InteropServices;
using Glimbar.Windowing;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Interop;

namespace Glimbar.Services.Integrations;

internal static class ScreenPixelSampler
{
	private const uint _invalidColor = uint.MaxValue;

	[DllImport("user32.dll", EntryPoint = "GetDC")]
	private static extern nint SampleCursorPixel(nint hwnd);

	[DllImport("user32.dll", EntryPoint = "ReleaseDC")]
	private static extern int ReleaseDC(nint hwnd, nint hdc);

	[DllImport("gdi32.dll", EntryPoint = "GetPixel")]
	private static extern uint GetPixel(nint hdc, int x, int y);

	public static ScreenColor? GetColorAtCursor()
	{
		if (!Win32NativeApi.GetCursorPos(out PixelPoint cursor))
		{
			return null;
		}
		nint screenDc = SampleCursorPixel(0);
		if (screenDc == 0)
		{
			return null;
		}
		try
		{
			uint packedRgb = GetPixel(screenDc, cursor.X, cursor.Y);
			return packedRgb == uint.MaxValue ? null : ScreenColor.FromPackedRgb(packedRgb);
		}
		finally
		{
			ReleaseDC(0, screenDc);
		}
	}
}
