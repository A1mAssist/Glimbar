using System;
using System.Diagnostics;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Graphics;

namespace Glimbar.Platform.Windows;

/// <summary>Opens the app a Windows toast belongs to. Toast buttons and inline replies are not reachable through UserNotificationListener.</summary>
internal static class SystemNotificationLauncher
{
	public static bool TryOpen(string appUserModelId, string packageFamilyName = "", string program = "")
	{
		string aumid = (appUserModelId ?? "").Trim();
		try
		{
			NoticeLaunchTarget target = NoticeLaunchTarget.Resolve(aumid, packageFamilyName, string.IsNullOrWhiteSpace(program) ? null : program);
			if (target.CanOpen && TryLaunch(target.ShellPath))
				return true;
		}
		catch (Exception)
		{
		}
		if (aumid.Length is > 0 and <= 160 && !aumid.Contains('|') && !aumid.Contains('\0'))
		{
			try
			{
				if (TryLaunch("shell:AppsFolder\\" + aumid))
					return true;
			}
			catch (Exception)
			{
			}
		}
		try
		{
			return TryLaunch("ms-settings:notifications");
		}
		catch (Exception)
		{
			return false;
		}
	}

	private static bool TryLaunch(string path)
	{
		if (string.IsNullOrWhiteSpace(path))
			return false;
		ShellApplicationLauncher.LaunchWithExplorerFallback(new ProcessStartInfo(path)
		{
			UseShellExecute = true
		});
		return true;
	}
}
