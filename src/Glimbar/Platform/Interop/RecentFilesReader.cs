using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Glimbar.App;

namespace Glimbar.Platform.Interop;

internal static class RecentFilesReader
{
	public const int DefaultRecentFileCount = 60;

	public static IReadOnlyList<RecentFile> GetRecentFiles(int maxCount)
	{
		string folderPath = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
		if (string.IsNullOrEmpty(folderPath) || !Directory.Exists(folderPath))
		{
			return Array.Empty<RecentFile>();
		}
		try
		{
			var recentFiles = new DirectoryInfo(folderPath).EnumerateFiles("*.lnk")
				.Select(shortcut => (File: shortcut, Name: Path.GetFileNameWithoutExtension(shortcut.Name)))
				.Where(entry => Path.HasExtension(entry.Name))
				.OrderByDescending(entry => entry.File.LastWriteTimeUtc)
				.Take(maxCount)
				.Select(entry => new RecentFile(entry.File.FullName, entry.Name, entry.File.LastWriteTime))
				.ToList();
			return recentFiles.AsReadOnly();
		}
		catch (Exception exception) when (exception is IOException || exception is UnauthorizedAccessException)
		{
			AppLogger.Log("Start: the recent files did not read (" + exception.GetType().Name + ")");
			return Array.Empty<RecentFile>();
		}
	}
}
