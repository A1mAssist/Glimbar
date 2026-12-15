using System;
using System.Collections.Generic;
using Glimbar.Core.Rules;

namespace Glimbar.Core.Media.Lyrics;

public static class GpuPreferenceReader
{
	public const string RegistryKeyPath = "Software\\Microsoft\\DirectX\\UserGpuPreferences";

	public static WindowsGpuChoice Parse(string? preferenceValue)
	{
		if (string.IsNullOrWhiteSpace(preferenceValue))
			return WindowsGpuChoice.None;

		WindowsGpuChoice fallback = WindowsGpuChoice.None;
		foreach (string setting in preferenceValue.Split(';'))
		{
			int separator = setting.IndexOf('=');
			if (separator < 0)
				continue;
			string name = setting[..separator].Trim();
			if (name.Equals("SpecificAdapter", StringComparison.OrdinalIgnoreCase))
				fallback = WindowsGpuChoice.Other;
			if (!name.Equals("GpuPreference", StringComparison.OrdinalIgnoreCase))
				continue;
			if (!long.TryParse(setting[(separator + 1)..].Trim(), out long value))
				return fallback;
			return value switch
			{
				0 => fallback,
				1 => WindowsGpuChoice.PowerSaving,
				2 => WindowsGpuChoice.HighPerformance,
				_ => WindowsGpuChoice.Other
			};
		}
		return fallback;
	}

	public static string? FindExecutable(IEnumerable<string> entries, string executablePath, string processName)
	{
		string? packagePrefix = processName.Length > 0 ? $"{processName}!" : null;
		string? package = null;
		foreach (string entry in entries)
		{
			if (executablePath.Length > 0 && entry.Equals(executablePath, StringComparison.OrdinalIgnoreCase))
				return entry;
			if (package is null && packagePrefix is not null && entry.StartsWith(packagePrefix, StringComparison.OrdinalIgnoreCase))
				package = entry;
		}
		return package;
	}
}
