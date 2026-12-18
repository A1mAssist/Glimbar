using System.IO;
using Glimbar.Core.Security;
using Glimbar.Windowing;

namespace Glimbar.Platform.Graphics;

internal static class GameWindowDetector
{
	public static bool IsTopmostScreenshotTool(nint hwnd)
	{
		if (((ulong)Win32NativeApi.GetWindowLongPtr(hwnd, -20) & 8uL) == 0L)
		{
			return false;
		}
		Win32NativeApi.GetWindowThreadProcessId(hwnd, out var processId);
		if (processId == 0)
		{
			return false;
		}
		return ScreenshotToolDetector.IsScreenshotTool(Path.GetFileNameWithoutExtension(GameProcessDetector.QueryProcessImagePath((int)processId)), true);
	}
}
