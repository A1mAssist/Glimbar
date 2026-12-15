using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Windowing;
using Microsoft.Win32;

namespace Glimbar.Platform.Interop;

internal static class TaskbarStateStore
{
	private const string BuiltinAdministratorsSid = "S-1-5-32-544";

	private const string LocalSystemSid = "S-1-5-18";

	private static readonly Lazy<string> CurrentUserSid = new Lazy<string>(GetCurrentUserSid);

	private static string? SharedStatePath
	{
		get
		{
			if (CurrentUserSid.Value.Length <= 0)
			{
				return null;
			}
			return Path.Combine(GetSharedStateDirectory(), TaskbarPutBackPreference.GetUserStateFileName(CurrentUserSid.Value));
		}
	}

	private static string GetRoamingStatePath()
	{
		return Path.Combine(GlimbarAppDataPaths.RoamingDirectory, "taskbar-before");
	}

	private static string GetSharedStateDirectory()
	{
		return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Glimbar");
	}

	public static bool HasSavedState()
	{
		if (!File.Exists(GetRoamingStatePath()))
		{
			string? sharedPath = SharedStatePath;
			if (sharedPath != null)
			{
				return IsTrustedStateFile(sharedPath);
			}
			return false;
		}
		return true;
	}

	public static int? ReadSavedState()
	{
		string? sharedPath = SharedStatePath;
		return TaskbarPutBackPreference.PreferSharedState((sharedPath != null && IsTrustedStateFile(sharedPath)) ? ReadStateFile(sharedPath) : ((int?)null), ReadStateFile(GetRoamingStatePath()));
	}

	public static void SaveState(int taskbarState)
	{
		string savedState = taskbarState.ToString(CultureInfo.InvariantCulture);
		RunFileOperation(() =>
		{
			File.WriteAllText(GetRoamingStatePath(), savedState);
		}, "not written in Glimbar's own folder");
		string? sharedPath = SharedStatePath;
		if (sharedPath == null)
		{
			return;
		}
		RunFileOperation(() =>
		{
			Directory.CreateDirectory(GetSharedStateDirectory());
			if (IsReparsePoint(GetSharedStateDirectory()) || (FileExistsOrIsReparsePoint(sharedPath) && !IsTrustedStateFile(sharedPath)))
			{
				AppLogger.Log("Taskbar: the shared note's place is not this person's own plain file; only Glimbar's own folder holds the note");
			}
			else
			{
				File.WriteAllText(sharedPath, savedState);
			}
		}, "not written where every copy finds it");
	}

	public static void DeleteSavedState()
	{
		RunFileOperation(() =>
		{
			File.Delete(GetRoamingStatePath());
		}, "not removed from Glimbar's own folder");
		string? sharedPath = SharedStatePath;
		if (sharedPath == null)
		{
			return;
		}
		RunFileOperation(() =>
		{
			if (IsTrustedStateFile(sharedPath))
			{
				File.Delete(sharedPath);
				if (!IsReparsePoint(GetSharedStateDirectory()) && !Directory.EnumerateFileSystemEntries(GetSharedStateDirectory()).Any())
				{
					Directory.Delete(GetSharedStateDirectory());
				}
			}
		}, "not removed from where every copy finds it");
	}

	private static int? ReadStateFile(string path)
	{
		try
		{
			return File.Exists(path) ? TaskbarPutBackPreference.ParseSavedState(File.ReadAllText(path)) : ((int?)null);
		}
		catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
		{
			return null;
		}
	}

	private static bool IsTrustedStateFile(string path)
	{
		try
		{
			if (!FileExistsOrIsReparsePoint(path) || IsReparsePoint(path) || IsReparsePoint(GetSharedStateDirectory()))
			{
				return false;
			}
			string? ownerSid = new FileInfo(path).GetAccessControl(AccessControlSections.Owner)
				.GetOwner(typeof(SecurityIdentifier))?.Value;
			return ownerSid is not null && (ownerSid == CurrentUserSid.Value || ownerSid is BuiltinAdministratorsSid or LocalSystemSid);
		}
		catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is InvalidOperationException || exception is NotSupportedException || exception is IdentityNotMappedException)
		{
			return false;
		}
	}

	private static bool FileExistsOrIsReparsePoint(string path) => new FileInfo(path).Exists || IsReparsePoint(path);

	private static bool IsReparsePoint(string path)
	{
		try
		{
			return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
		}
		catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
		{
			return false;
		}
	}

	private static string GetCurrentUserSid()
	{
		try
		{
			using WindowsIdentity windowsIdentity = WindowsIdentity.GetCurrent();
			return windowsIdentity.User?.Value ?? "";
		}
		catch (Exception exception) when (exception is SecurityException || exception is UnauthorizedAccessException)
		{
			return "";
		}
	}

	private static void RunFileOperation(Action operation, string failureDescription)
	{
		try
		{
			operation();
		}
		catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException || exception is SecurityException)
		{
			AppLogger.Log("Taskbar: the note of Windows' taskbar setting was " + failureDescription + ": " + exception.Message);
		}
	}
}
