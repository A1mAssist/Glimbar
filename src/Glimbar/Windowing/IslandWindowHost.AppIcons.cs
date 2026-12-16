using System;
using System.Collections.Generic;
using System.Threading;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	internal static void WarmUpInstalledAppIconsFromKeptPins()
	{
		if (WindowsStartPinsStore.Read() is not { Apps.Count: > 0 } kept)
		{
			return;
		}
		Thread thread = new(() =>
		{
			try
			{
				PrewarmInstalledAppIcons(kept.Apps);
			}
			catch (Exception exception)
			{
				AppLogger.Log("Start: the pinned-app icon warm-up failed: " + exception.Message);
			}
		})
		{
			IsBackground = true,
			Name = "Glimbar start icon warm-up"
		};
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
	}

	internal static void PrewarmInstalledAppIcons(IReadOnlyList<InstalledApp> apps)
	{
		for (int index = 0; index < apps.Count; index++)
		{
			string path = apps[index].ShellPath;
			if (path.Length != 0 && !TryGetInstalledAppIcon(path, out _))
			{
				GetAppIcon(path);
			}
		}
	}
}
