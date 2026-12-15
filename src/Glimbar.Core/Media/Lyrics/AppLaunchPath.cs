using System;
using Glimbar.Core.Integrations;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Core.Clipboard;

namespace Glimbar.Core.Media.Lyrics;

public static class AppLaunchPath
{
	private const string _appsFolderPrefix = "shell:AppsFolder\\";

	public static string Resolve(string appId, string fallbackPath, Func<string, bool>? inAppsFolder = null)
	{
		string text = (appId ?? "").Trim();
		if (text.Length > 0 && NoticeLaunchTarget.Resolve(text, null, null).Kind == NoticeLaunchKind.Packaged)
		{
			return "shell:AppsFolder\\" + text;
		}
		if (TrayAppResolver.IsChromiumWebAppId(text) && (inAppsFolder == null || inAppsFolder("shell:AppsFolder\\" + text)))
		{
			return "shell:AppsFolder\\" + text;
		}
		return fallbackPath ?? "";
	}
}
