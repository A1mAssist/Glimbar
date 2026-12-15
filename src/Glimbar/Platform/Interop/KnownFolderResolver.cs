using System;
using System.Runtime.InteropServices;
using Glimbar.App;

namespace Glimbar.Platform.Interop;

internal static class KnownFolderResolver
{
	private static readonly Guid DownloadsFolderId = new Guid("374DE290-123F-4565-9164-39C4925E467B");

	public static string? GetDownloadsPath()
	{
		return GetFolderPath(DownloadsFolderId);
	}

	public static string? GetFolderPath(Guid folderId)
	{
		nint path = 0;
		try
		{
			if (SHGetKnownFolderPath(in folderId, 0, 0, out path) != 0)
			{
				return null;
			}
			return Marshal.PtrToStringUni(path);
		}
		catch (Exception exception)
		{
			AppLogger.Log($"Known folder {folderId} could not be resolved: " + exception.Message);
			return null;
		}
		finally
		{
			if (path != 0)
			{
				Marshal.FreeCoTaskMem(path);
			}
		}
	}

	[DllImport("shell32.dll", EntryPoint = "SHGetKnownFolderPath", ExactSpelling = true)]
	private static extern int SHGetKnownFolderPath(in Guid id, uint flags, nint token, out nint path);
}
