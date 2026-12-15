using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;

namespace Glimbar.Shell.Taskbar;

internal static class TrayIconTitleResolver
{
	internal const string FallbackTitle = "(no name)";

	private const int CacheLimit = 512;

	private static readonly char[] InvalidFileNameCharacters = Path.GetInvalidFileNameChars();

	private static readonly ConcurrentDictionary<string, string> FallbackTitles = new(StringComparer.Ordinal);

	internal static string Resolve(string? title, string? path)
	{
		if (!string.IsNullOrWhiteSpace(title))
		{
			return title;
		}
		string trimmedPath = (path ?? "").Trim();
		if (trimmedPath.Length == 0)
		{
			return FallbackTitle;
		}
		if (FallbackTitles.TryGetValue(trimmedPath, out string? cached))
		{
			return cached;
		}
		string fallback = BuildFallbackTitle(trimmedPath);
		if (FallbackTitles.Count >= CacheLimit)
		{
			FallbackTitles.Clear();
		}
		FallbackTitles.TryAdd(trimmedPath, fallback);
		return fallback;
	}

	private static string BuildFallbackTitle(string path)
	{
		string? filePath = ExtractFilePath(path);
		if (filePath == null)
		{
			return FallbackTitle;
		}
		string? versionName = TryGetVersionName(filePath);
		if (versionName != null)
		{
			return versionName;
		}
		string? fileName = TryGetFileNameWithoutExtension(filePath);
		return fileName == null ? FallbackTitle : PrettifyFileName(fileName);
	}

	private static string? ExtractFilePath(string path)
	{
		if (path.StartsWith("id:", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		if (!path.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
		{
			return path;
		}
		string fileName = path.Substring("file:".Length);
		int idSeparator = fileName.LastIndexOf('|');
		if (idSeparator >= 0)
		{
			fileName = fileName.Substring(0, idSeparator);
		}
		fileName = fileName.Trim();
		return fileName.Length == 0 ? null : fileName;
	}

	private static string? TryGetVersionName(string filePath)
	{
		try
		{
			if (!File.Exists(filePath))
			{
				return null;
			}
			FileVersionInfo version = FileVersionInfo.GetVersionInfo(filePath);
			string description = (version.FileDescription ?? "").Trim();
			if (description.Length != 0)
			{
				return description;
			}
			string product = (version.ProductName ?? "").Trim();
			if (product.Length != 0)
			{
				return product;
			}
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException
			or NotSupportedException or SecurityException or Win32Exception or InvalidOperationException)
		{
			// A tray icon path is untrusted input; an unreadable file falls back to its name.
		}
		return null;
	}

	private static string? TryGetFileNameWithoutExtension(string filePath)
	{
		try
		{
			string fileName = (Path.GetFileNameWithoutExtension(filePath) ?? "").Trim();
			if (fileName.Length == 0 || fileName is "." or ".." || fileName.IndexOfAny(InvalidFileNameCharacters) >= 0)
			{
				return null;
			}
			return fileName;
		}
		catch (Exception exception) when (exception is ArgumentException or NotSupportedException or SecurityException)
		{
			return null;
		}
	}

	private static string PrettifyFileName(string fileName)
	{
		if (!char.IsLower(fileName[0]))
		{
			return fileName;
		}
		foreach (char character in fileName)
		{
			if (char.IsWhiteSpace(character) || char.IsUpper(character))
			{
				return fileName;
			}
		}
		return char.ToUpperInvariant(fileName[0]) + fileName.Substring(1);
	}
}
