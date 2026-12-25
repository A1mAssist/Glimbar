using System;
using System.Collections.Generic;
using System.Threading;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal sealed partial class WindowIconService
{
	internal void WarmUpInstalledAppIconsFromKeptPins()
	{
		Thread thread = new(() =>
		{
			try
			{
				if (WindowsStartPinsStore.Read() is { Apps.Count: > 0 } kept)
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

	internal void PrewarmInstalledAppIcons(IReadOnlyList<InstalledApp> apps)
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
