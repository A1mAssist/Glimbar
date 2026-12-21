using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Platform.Interop;

internal static class InstalledAppCatalog
{
	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct ShellFileInfo
	{
		public nint Icon;

		public int IconIndex;

		public uint Attributes;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
		public string DisplayName;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
		public string TypeName;
	}

	public const string AppsFolderPrefix = "shell:AppsFolder\\";

	private const uint IconFlag = 256u;

	private const uint DisplayNameFlag = 512u;

	private const uint PidlFlag = 8u;

	private const uint SystemIconIndexFlag = 16384u;

	private const uint TransparentIcon = 1u;

	public static bool IsAppsFolderPath(string path)
	{
		return path.StartsWith(AppsFolderPrefix, StringComparison.OrdinalIgnoreCase);
	}

	public static IReadOnlyList<InstalledApp> GetInstalledApps()
	{
		var apps = new List<InstalledApp>();
		object? shell = null;
		object? folder = null;
		try
		{
			Type? shellType = Type.GetTypeFromProgID("Shell.Application");
			if (shellType is null)
				return apps;
			shell = Activator.CreateInstance(shellType);
			if (shell is null)
				return apps;
			folder = ((dynamic)shell).NameSpace("shell:AppsFolder");
			if (folder is null)
				return apps;

			IEnumerable? entries = ((dynamic)folder).Items();
			if (entries is not null)
				ReadEntries(entries, apps);
		}
		catch (Exception exception)
		{
			PlatformLog.Log($"Installed apps unavailable after {apps.Count} of them: {exception.Message}");
		}
		finally
		{
			if (folder is not null && Marshal.IsComObject(folder))
				Marshal.FinalReleaseComObject(folder);
			if (shell is not null && Marshal.IsComObject(shell))
				Marshal.FinalReleaseComObject(shell);
		}
		return apps.DistinctBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase)
			.OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
	}

	internal static void ReadEntries(IEnumerable entries, List<InstalledApp> apps)
	{
		int failures = 0;
		foreach (dynamic entry in entries)
		{
			string? name;
			string? path;
			try
			{
				name = entry.Name;
				path = entry.Path;
			}
			catch (Exception exception)
			{
				if (failures++ == 0)
					PlatformLog.Log("Installed apps: an entry could not be read and is left out: " + exception.Message);
				continue;
			}
			if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(path) && StartMenuShortcutFilter.IsEligibleShortcutName(name))
				apps.Add(new InstalledApp(name, AppsFolderPrefix + path));
		}
		if (failures > 1)
			PlatformLog.Log($"Installed apps: {failures} entries could not be read; {apps.Count} apps listed.");
	}

	public static string? GetDisplayName(string shellPath)
	{
		ShellFileInfo fileInfo = default;
		nint itemIdList = ParseShellPath(shellPath);
		if (itemIdList == 0)
		{
			return null;
		}
		try
		{
			return (SHGetFileInfo(itemIdList, 0u, ref fileInfo, (uint)Marshal.SizeOf<ShellFileInfo>(), PidlFlag | DisplayNameFlag) != 0) ? fileInfo.DisplayName : null;
		}
		finally
		{
			Marshal.FreeCoTaskMem(itemIdList);
		}
	}

	public static nint LoadIconHandle(string shellPath)
	{
		shellPath = StartMenuPinPath.Expand(shellPath);
		ShellFileInfo fileInfo = default;
		nint itemIdList = ParseShellPath(shellPath);
		if (itemIdList == 0)
		{
			return 0;
		}
		try
		{
			if (shellPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
			{
				nint systemImageList = SHGetFileInfo(itemIdList, 0u, ref fileInfo, (uint)Marshal.SizeOf<ShellFileInfo>(), PidlFlag | SystemIconIndexFlag);
				if (systemImageList != 0)
				{
					nint icon = ImageListGetIcon(systemImageList, fileInfo.IconIndex, TransparentIcon);
					if (icon != 0)
					{
						return icon;
					}
				}
			}
			return (SHGetFileInfo(itemIdList, 0u, ref fileInfo, (uint)Marshal.SizeOf<ShellFileInfo>(), PidlFlag | IconFlag) != 0) ? fileInfo.Icon : 0;
		}
		finally
		{
			Marshal.FreeCoTaskMem(itemIdList);
		}
	}

	/// <summary>
	/// The shell's own generic folder glyph, the one Explorer and Windows' Start list use.
	/// </summary>
	public static nint LoadFolderIconHandle(int pixelSize)
	{
		nint itemIdList = ParseShellPath(KnownFolderPath);
		if (itemIdList == 0)
		{
			return 0;
		}
		try
		{
			ShellFileInfo fileInfo = default;
			return SHGetFileInfo(itemIdList, 0u, ref fileInfo, (uint)Marshal.SizeOf<ShellFileInfo>(), PidlFlag | IconFlag) != 0
				? fileInfo.Icon : 0;
		}
		finally
		{
			Marshal.FreeCoTaskMem(itemIdList);
		}
	}

	private const string KnownFolderPath = @"C:\Users\Public";

	private static nint ParseShellPath(string shellPath)
	{
		try
		{
			return SHParseDisplayName(shellPath, 0, out var itemIdList, 0u, out _) == 0 ? itemIdList : 0;
		}
		catch (Exception)
		{
			return 0;
		}
	}

	[DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHParseDisplayName")]
	private static extern int SHParseDisplayName(string name, nint bindContext, out nint itemIdList, uint attributes, out uint flags);

	[DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHGetFileInfo")]
	private static extern nint SHGetFileInfo(nint path, uint attributes, ref ShellFileInfo fileInfo, uint fileInfoSize, uint flags);

	[DllImport("comctl32.dll", EntryPoint = "ImageList_GetIcon")]
	private static extern nint ImageListGetIcon(nint imageList, int index, uint flags);
}
