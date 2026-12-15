using System;
using System.Linq;

namespace Glimbar.Core.Security;

public static class ScreenshotToolDetector
{
	private static readonly string[] _screenshotToolNames = new string[2]
	{
		"snippingtool",
		"screenclippinghost"
	};

	public static bool IsScreenshotTool(string? processName, bool isForeground)
	{
		if (isForeground && !string.IsNullOrEmpty(processName))
		{
			return _screenshotToolNames.Contains(processName, StringComparer.OrdinalIgnoreCase);
		}
		return false;
	}
}
