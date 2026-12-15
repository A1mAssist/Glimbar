using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.CSharp.RuntimeBinder;
using Glimbar.App;
using Glimbar.Core.Common;
using Glimbar.Platform.Interop;
using Glimbar.Windowing;

namespace Glimbar.Platform.Graphics;

internal static class ShellFileReveal
{
	private static readonly string[] _shortcutExtensions = new string[2]
	{
		".lnk",
		".url"
	};

	public static void OpenFileLocation(string path, string displayName)
	{
		TaskbarActivator.AllowForegroundActivation();
		Thread thread = new Thread(() =>
		{
			RevealFile(path, displayName);
		});
		thread.IsBackground = true;
		thread.Name = "Glimbar file location";
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
	}

	private static void RevealFile(string path, string displayName)
	{
		try
		{
			string? targetPath = ResolveTargetPath(path, displayName);
			if (targetPath == null)
			{
				AppLogger.Log("Taskbar: " + displayName + " has no file location to open");
				return;
			}
			OpenInExplorer(targetPath);
			AppLogger.Log("Taskbar: file location of " + displayName + " opened (" + Path.GetFileName(targetPath) + ")");
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: could not open the file location of " + displayName + ": " + exception.Message);
		}
	}

	private static string? ResolveTargetPath(string path, string displayName)
	{
		if (!InstalledAppCatalog.IsAppsFolderPath(path))
		{
			if (!File.Exists(path) && !Directory.Exists(path))
			{
				return null;
			}
			return path;
		}
		var (shortcutName, program) = ReadShortcutTarget(path.Substring("shell:AppsFolder\\".Length));
		return AppTargetResolver.ChooseTarget(FindShortcutByName(shortcutName ?? displayName), ResolveShortcutPath, program, File.Exists);
	}

	private static (string? Name, string? Program) ReadShortcutTarget(string path)
	{
		object? shell = null, folder = null, item = null;
		try
		{
			var type = Type.GetTypeFromProgID("Shell.Application");
			if (type is null || (shell = Activator.CreateInstance(type)) is null) return default;
			folder = ((dynamic)shell).NameSpace("shell:AppsFolder");
			if (folder is null) return default;
			item = ((dynamic)folder).ParseName(path);
			if (item is null) return default;
			string? target = ((dynamic)item).ExtendedProperty("System.Link.TargetParsingPath") as string;
			return (((dynamic)item).Name as string, string.IsNullOrWhiteSpace(target) ? null : target);
		}
		finally
		{
			ReleaseShellObject(item);
			ReleaseShellObject(folder);
			ReleaseShellObject(shell);
		}
	}

	private static void ReleaseShellObject(object? instance)
	{
		if (instance is not null && Marshal.IsComObject(instance)) Marshal.FinalReleaseComObject(instance);
	}

	private static List<string> FindShortcutByName(string displayName)
	{
		List<string> matches = new List<string>();
		EnumerationOptions enumerationOptions = new EnumerationOptions
		{
			RecurseSubdirectories = true,
			IgnoreInaccessible = true
		};
		string[] programFolders = new string[2]
		{
			Environment.GetFolderPath(Environment.SpecialFolder.Programs),
			Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms)
		};
		foreach (string folder in programFolders)
		{
			if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
			{
				matches.AddRange(from path in Directory.EnumerateFiles(folder, "*", enumerationOptions)
								 where _shortcutExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) && string.Equals(Path.GetFileNameWithoutExtension(path), displayName, StringComparison.OrdinalIgnoreCase)
								 select path);
			}
		}
		return matches;
	}

	private static string? ResolveShortcutPath(string path)
	{
		if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		object? shell = null, shortcut = null;
		try
		{
			var type = Type.GetTypeFromProgID("WScript.Shell");
			if (type is null || (shell = Activator.CreateInstance(type)) is null) return null;
			shortcut = ((dynamic)shell).CreateShortcut(path);
			return shortcut is null ? null : ((dynamic)shortcut).TargetPath as string;
		}
		catch (Exception ex) when (ex is COMException or RuntimeBinderException or InvalidCastException or ArgumentException
			or UnauthorizedAccessException or IOException or System.Reflection.TargetInvocationException)
		{
			return null;
		}
		finally
		{
			ReleaseShellObject(shortcut);
			ReleaseShellObject(shell);
		}
	}

	private static void OpenInExplorer(string path)
	{
		if (SHParseDisplayName(path, 0, out var itemIdList, 0u, out var _) == 0 && itemIdList != 0)
		{
			try
			{
				if (SHOpenFolderAndSelectItems(itemIdList, 0u, null, 0u) == 0)
				{
					return;
				}
			}
			finally
			{
				Marshal.FreeCoTaskMem(itemIdList);
			}
		}
		Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"")
		{
			UseShellExecute = false
		})?.Dispose();
	}

	[DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHParseDisplayName")]
	private static extern int SHParseDisplayName(string name, nint bindContext, out nint itemIdList, uint attributes, out uint flags);

	[DllImport("shell32.dll", EntryPoint = "SHOpenFolderAndSelectItems")]
	private static extern int SHOpenFolderAndSelectItems(nint folderItem, uint itemCount, nint[]? items, uint flags);
}
