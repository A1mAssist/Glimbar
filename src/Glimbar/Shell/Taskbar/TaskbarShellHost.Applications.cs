using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using ManagedShell.WindowsTasks;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Windows;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class TaskbarShellHost
{
	private const int ErrorCancelled = 1223;
	private const string ExplorerAppId = "Microsoft.Windows.Explorer";
	private const uint ProcessQueryLimitedInformation = 4096u;

	public void CloseTaskWindow(nint windowHandle)
	{
		PostToShellDispatcher(() =>
		{
			FindWindow(windowHandle)?.Close();
		});
	}

	public static void StartAppFromTaskbar(string path, nint taskbarWindow)
	{
		StartApp(path);
	}

	public static void StartApp(string path)
	{
		QueueAppLaunch(path, false);
	}

	public static void StartAppAsAdministrator(string path)
	{
		QueueAppLaunch(path, true);
	}

	private static void QueueAppLaunch(string path, bool runAsAdmin)
	{
		Thread thread = new Thread(() =>
		{
			LaunchApp(path, runAsAdmin);
		});
		thread.IsBackground = true;
		thread.Name = "Glimbar app start";
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
	}

	private static void LaunchApp(string path, bool runAsAdmin)
	{
		try
		{
			path = StartMenuPinPath.Expand(path);
			string arguments = "";
			if (AppLaunchPathResolver.GetSquirrelFallbackCommand(path, File.Exists) is { } replacement)
			{
				AppLogger.Log("Taskbar: " + path + " is gone (an update moved the app); its own updater starts it");
				(path, arguments) = replacement;
			}
			ProcessStartInfo startInfo;
			if (runAsAdmin)
			{
				startInfo = new ProcessStartInfo(path, arguments)
				{
					UseShellExecute = true,
					Verb = "runas"
				};
			}
			else
			{
				startInfo = (path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) ? new ProcessStartInfo("explorer.exe", path) : new ProcessStartInfo(path, arguments)
				{
					UseShellExecute = true
				});
			}
			ShellApplicationLauncher.LaunchWithExplorerFallback(startInfo);
			if (runAsAdmin)
			{
				AppLogger.Log("Taskbar: " + Path.GetFileName(path) + " started as administrator");
			}
		}
		catch (Win32Exception exception) when (runAsAdmin && exception.NativeErrorCode == ErrorCancelled)
		{
			AppLogger.Log("Taskbar: " + Path.GetFileName(path) + " was not started as administrator: Windows' question was answered no");
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: could not start " + Path.GetFileName(path) + (runAsAdmin ? " as administrator: " : ": ") + exception.Message);
		}
	}

	private ApplicationWindow? FindWindow(nint handle)
	{
		if (!_stopped)
		{
			Tasks? tasks = ShellTasks;
			if (tasks == null)
			{
				return null;
			}
			return tasks.GroupedWindows.Cast<ApplicationWindow>().FirstOrDefault((ApplicationWindow applicationWindow) => applicationWindow.Handle == handle);
		}
		return null;
	}

	private string GetAppKey(ApplicationWindow window)
	{
		return TrayAppResolver.GetAppKey(GetWindowAppId(window), ResolveWindowPath(window));
	}

	private string? ResolveWindowPath(ApplicationWindow window)
	{
		string winFileName = window.WinFileName;
		if (string.IsNullOrEmpty(winFileName))
		{
			return winFileName;
		}
		if (!_resolvedLaunchPaths.TryGetValue(winFileName, out string? value))
		{
			value = (_resolvedLaunchPaths[winFileName] = AppLaunchPathResolver.NormalizeSquirrelExecutablePath(winFileName, File.Exists) ?? winFileName);
		}
		return value;
	}

	private string? GetWindowAppId(ApplicationWindow window)
	{
		if (string.IsNullOrWhiteSpace(window.AppUserModelID))
		{
			if (!IsExplorer(window.WinFileName))
			{
				return GetProcessAppId(window.ProcId);
			}
			return ExplorerAppId;
		}
		return window.AppUserModelID;
	}

	private static bool IsExplorer(string? path)
	{
		return string.Equals(path, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), StringComparison.OrdinalIgnoreCase);
	}

	internal static PinnedApp? FindPinnedApp(IReadOnlyList<PinnedApp> pinnedApps, string appKey)
	{
		for (int index = 0; index < pinnedApps.Count; index++)
		{
			if (string.Equals(pinnedApps[index].AppKey, appKey, StringComparison.OrdinalIgnoreCase))
			{
				return pinnedApps[index];
			}
		}
		return null;
	}

	internal static bool CanUseWindowPublishedIcon(string? iconSource, PinnedApp? pinned)
	{
		return pinned is null && iconSource?.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) != true;
	}

	private string? ResolveIconSource(ApplicationWindow window)
	{
		return TrayAppResolver.ResolveLaunchPath(GetProcessAppId(window.ProcId), window.AppUserModelID, window.WinFileName, HasShellIcon);
	}

	private bool HasShellIcon(string path)
	{
		if (!_shellIconAvailability.TryGetValue(path, out var value))
		{
			value = (_shellIconAvailability[path] = ShellIconExtractor.CanCreateImageFactory(path));
		}
		return value;
	}

	private static string GetAppDisplayName(ApplicationWindow window)
	{
		if (TrayAppResolver.IsApplicationFrameHost(window.WinFileName) && !string.IsNullOrWhiteSpace(window.Title))
		{
			return window.Title;
		}
		if (string.IsNullOrWhiteSpace(window.WinFileDescription))
		{
			return Path.GetFileNameWithoutExtension(window.WinFileName ?? "");
		}
		return window.WinFileDescription;
	}

	private string? GetProcessAppId(uint? processId)
	{
		if (processId.HasValue)
		{
			uint id = processId.GetValueOrDefault();
			if (_processAppIds.TryGetValue(id, out string? value))
			{
				return value;
			}
			nint process = OpenProcess(ProcessQueryLimitedInformation, false, id);
			if (process == 0)
			{
				return null;
			}
			try
			{
				uint length = 256u;
				char[] buffer = new char[length];
				string? appId = GetApplicationUserModelId(process, ref length, buffer) == 0 ? new string(buffer, 0, (int)(length - 1)) : null;
				_processAppIds[id] = appId;
				return appId;
			}
			finally
			{
				CloseHandle(process);
			}
		}
		return null;
	}

	[DllImport("kernel32.dll", EntryPoint = "OpenProcess")]
	private static extern nint OpenProcess(uint access, bool inheritHandle, uint processId);

	[DllImport("kernel32.dll", EntryPoint = "CloseHandle")]
	private static extern bool CloseHandle(nint handle);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetApplicationUserModelId")]
	private static extern int GetApplicationUserModelId(nint process, ref uint length, [Out] char[] appId);
}
