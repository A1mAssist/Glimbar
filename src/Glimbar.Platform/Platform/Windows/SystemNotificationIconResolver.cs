using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Glimbar.Core.Clipboard;
using SkiaSharp;

namespace Glimbar.Platform.Windows;

/// <summary>Resolves the real app icon for mirrored Windows toasts from their AUMID or program path.</summary>
internal static class SystemNotificationIconResolver
{
	private const int IconSize = 64;

	private static readonly ConcurrentDictionary<string, byte[]> _pngCache = new(StringComparer.OrdinalIgnoreCase);

	public static IReadOnlyList<string> GetCandidates(string? appUserModelId, string? packageFamilyName = null, string? program = null)
	{
		var candidates = new List<string>(2);
		string programPath = (program ?? "").Trim();
		if (programPath.Length > 0 && File.Exists(programPath))
			Add(candidates, programPath);
		string aumid = (appUserModelId ?? "").Trim();
		if (aumid.Length == 0)
			return candidates;
		if (aumid.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) || File.Exists(aumid))
		{
			Add(candidates, aumid);
			return candidates;
		}
		NoticeLaunchTarget target = NoticeLaunchTarget.Resolve(aumid, packageFamilyName, null);
		if (target.CanOpen && target.ShellPath.Length > 0)
			Add(candidates, target.ShellPath);
		// Desktop apps with a plain AUMID (for example "QQ") live directly under AppsFolder.
		if (!aumid.Contains('\\') && !aumid.Contains('/'))
		{
			Add(candidates, "shell:AppsFolder\\" + aumid);
			if (!aumid.Contains('!'))
				AddRunningProcesses(candidates, aumid);
		}
		return candidates;
	}

	public static SKImage? LoadIcon(string? appUserModelId, string? packageFamilyName = null, string? program = null)
	{
		byte[]? png = LoadPng(appUserModelId, packageFamilyName, program);
		return png == null ? null : SKImage.FromEncodedData(png);
	}

	public static byte[]? LoadPng(string? appUserModelId, string? packageFamilyName = null, string? program = null)
	{
		IReadOnlyList<string> candidates = GetCandidates(appUserModelId, packageFamilyName, program);
		if (candidates.Count == 0)
			return null;
		string key = string.Join("\n", candidates);
		byte[] cached = _pngCache.GetOrAdd(key, _ => ResolvePng(candidates) ?? Array.Empty<byte>());
		return cached.Length > 0 ? cached : null;
	}

	private static byte[]? ResolvePng(IReadOnlyList<string> candidates)
	{
		foreach (string candidate in candidates)
		{
			SKImage? image = ShellIconExtractor.GetShellIcon(candidate, IconSize);
			if (image == null)
				continue;
			if (ShellIconExtractor.IsBlankShortcutIcon(candidate, image))
			{
				image.Dispose();
				continue;
			}
			using (image)
			using (SKData? data = image.Encode(SKEncodedImageFormat.Png, 100))
			{
				if (data != null)
					return data.ToArray();
			}
		}
		return null;
	}

	private static void Add(List<string> candidates, string path)
	{
		if (!candidates.Exists(existing => string.Equals(existing, path, StringComparison.OrdinalIgnoreCase)))
			candidates.Add(path);
	}

	private static void AddRunningProcesses(List<string> candidates, string aumid)
	{
		string processName = aumid.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? aumid[..^4] : aumid;
		if (processName.Length == 0)
			return;
		try
		{
			foreach (Process process in Process.GetProcessesByName(processName))
			{
				using (process)
				{
					try
					{
						string? path = process.MainModule?.FileName;
						if (!string.IsNullOrEmpty(path))
							Add(candidates, path);
					}
					catch (Exception)
					{
						// The process may be elevated or exiting; another instance or candidate may still resolve.
					}
				}
			}
		}
		catch (Exception)
		{
		}
	}
}
