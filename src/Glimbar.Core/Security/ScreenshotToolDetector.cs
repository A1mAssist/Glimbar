using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Security;

public static class ScreenshotToolDetector
{
	private static readonly string[] _screenshotToolNames = new string[2]
	{
		"snippingtool",
		"screenclippinghost"
	};

	private static readonly HashSet<string> _captureOverlayProcessNames = new(StringComparer.OrdinalIgnoreCase)
	{
		"snippingtool",
		"screenclippinghost",
		"screensketch",
		"sharex",
		"snipaste",
		"pixpin",
		"picpick",
		"greenshot",
		"lightshot",
		"fscapture",
		"flameshot",
		"screenpresso",
		"snagit",
		"snagit32",
		"snagiteditor",
		"snagitcapture",
		"qq",
		"qqnt",
		"qqscreenshot",
		"wechat",
		"weixin",
		"tim",
		"wxwork",
		"dingtalk",
		"feishu",
		"lark"
	};

	public static bool IsScreenshotTool(string? processName, bool isForeground)
	{
		if (isForeground && !string.IsNullOrEmpty(processName))
		{
			return _screenshotToolNames.Contains(processName, StringComparer.OrdinalIgnoreCase);
		}
		return false;
	}

	public static bool IsCaptureOverlayProcess(string? processName)
	{
		return !string.IsNullOrEmpty(processName) && _captureOverlayProcessNames.Contains(processName);
	}
}
