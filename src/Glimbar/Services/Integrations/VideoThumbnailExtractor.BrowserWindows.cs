using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using Glimbar.Core.UiSupport;
using Glimbar.Platform.Interop;

namespace Glimbar.Services.Integrations;

internal static partial class VideoThumbnailExtractor
{
	private delegate bool EnumWindowsProc(nint window, nint callbackData);

	private const string ChromiumWindowClass = "Chrome_WidgetWin_1";

	private static string? FindVideoUrl(string title)
	{
		foreach (nint window in GetVisibleChromiumWindows())
		{
			if (YouTubeUrlParser.ContainsIgnoreCase(GetWindowTitle(window), title))
			{
				AutomationElement addressField = AutomationElement.FromHandle(window).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
				if (addressField is not null && addressField.TryGetCurrentPattern(ValuePattern.Pattern, out var patternObject))
				{
					return ((ValuePattern)patternObject).Current.Value;
				}
			}
		}
		return null;
	}

	[DllImport("user32.dll", EntryPoint = "EnumWindows")]
	private static extern bool EnumWindows(EnumWindowsProc callback, nint callbackData);

	[DllImport("user32.dll", EntryPoint = "IsWindowVisible")]
	private static extern bool IsWindowVisible(nint window);

	[DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")]
	private static extern int GetClassNameW(nint window, StringBuilder buffer, int capacity);

	private static List<nint> GetVisibleChromiumWindows()
	{
		List<nint> windows = new List<nint>();
		EnumWindows((nint windowHandle, nint callbackData) =>
		{
			if (!IsWindowVisible(windowHandle))
			{
				return true;
			}
			StringBuilder className = new StringBuilder(64);
			GetClassNameW(windowHandle, className, className.Capacity);
			if (className.ToString() == ChromiumWindowClass)
			{
				windows.Add(windowHandle);
			}
			return true;
		}, 0);
		return windows;
	}

	private static string GetWindowTitle(nint window)
	{
		StringBuilder title = new StringBuilder(512);
		WindowTitleReader.Read(window, title);
		return title.ToString();
	}
}
