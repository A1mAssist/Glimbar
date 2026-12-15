using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Glimbar.Core.Activities;

namespace Glimbar.Core.Agents.Activity;

public static class SensorActivityReader
{
	public static readonly TimeSpan RecentFileWindow = TimeSpan.FromDays(30);

	private static readonly string[] _systemProcesses = new string[8]
	{
		"svchost",
		"audiodg",
		"dllhost",
		"taskhostw",
		"rundll32",
		"runtimebroker",
		"backgroundtaskhost",
		"wudfhost"
	};

	public static string NormalizeProcessId(string processId)
	{
		return processId.Replace('#', '\\');
	}

	public static string NormalizeProcessName(string processName)
	{
		string name = processName.Trim();
		int lastSeparator = name.LastIndexOfAny(new char[3] { '\\', '/', '#' });
		if (lastSeparator >= 0)
		{
			name = name.Substring(lastSeparator + 1);
		}
		name = name.ToLowerInvariant();
		if (!name.EndsWith(".exe", StringComparison.Ordinal))
		{
			return name;
		}
		return name.Substring(0, name.Length - 4);
	}

	public static bool ContainsProcess(IReadOnlyCollection<string> processes, string processName)
	{
		if (processes.Count == 0)
		{
			return false;
		}
		string stringValue = NormalizeProcessName(processName);
		if (stringValue.Length > 0)
		{
			return processes.Any((string text) => NormalizeProcessName(text) == stringValue);
		}
		return false;
	}

	public static IReadOnlyList<SensorUse> FilterIgnoredProcesses(IReadOnlyList<SensorUse> uses, IReadOnlyCollection<string> ignoredProcesses)
	{
		if (ignoredProcesses.Count != 0)
		{
			return uses.Where((SensorUse sensorUse) => !ContainsProcess(ignoredProcesses, sensorUse.Id)).ToArray();
		}
		return uses;
	}

	public static int FindFirstAllowedIndex(IReadOnlyList<string> processNames, IReadOnlyCollection<string> ignoredProcesses)
	{
		for (int index = 0; index < processNames.Count; index++)
		{
			if (!ContainsProcess(ignoredProcesses, processNames[index]))
			{
				return index;
			}
		}
		return -1;
	}

	public static bool IsSystemProcess(string processName)
	{
		string text = NormalizeProcessName(processName);
		if (text.Length > 0)
		{
			return _systemProcesses.Contains(text);
		}
		return false;
	}

	public static int FindFirstUserIndex(IReadOnlyList<string> processNames, IReadOnlyCollection<string> ignoredProcesses)
	{
		for (int index = 0; index < processNames.Count; index++)
		{
			if (!ContainsProcess(ignoredProcesses, processNames[index]) && !IsSystemProcess(processNames[index]))
			{
				return index;
			}
		}
		return -1;
	}

	public static PrivacySnapshot ToPrivacySnapshot(IReadOnlyList<SensorUse> uses)
	{
		return new PrivacySnapshot(uses.Any((SensorUse microphoneUse) => microphoneUse.Sensor == Sensor.Microphone), uses.Any((SensorUse cameraUse) => cameraUse.Sensor == Sensor.Camera), uses.Any((SensorUse screenUse) => screenUse.Sensor == Sensor.Screen));
	}

	public static IReadOnlyList<(Sensor Sensor, IReadOnlyList<string> Apps)> GroupBySensor(IReadOnlyList<SensorUse> uses, Func<string, string> displayName)
	{
		List<(Sensor, IReadOnlyList<string>)> groups = new List<(Sensor, IReadOnlyList<string>)>();
		Sensor[] sensorOrder = new Sensor[3]
		{
			Sensor.Screen,
			Sensor.Camera,
			Sensor.Microphone
		};
		foreach (Sensor sensor in sensorOrder)
		{
			string[] appNames = DistinctProcesses(from usage in uses
												  where usage.Sensor == sensor
												  select usage.Id).Select((string processId) =>
											  {
												  string resolvedName = displayName(processId);
												  return (resolvedName == null || resolvedName.Length <= 0) ? GetFriendlyName(processId) : resolvedName;
											  }).Distinct(StringComparer.CurrentCultureIgnoreCase).ToArray();
			if (appNames.Length != 0)
			{
				groups.Add((sensor, appNames));
			}
		}
		return groups;
	}

	public static IReadOnlyList<string> DistinctProcesses(IEnumerable<string> processNames)
	{
		HashSet<string> seenNames = new HashSet<string>(StringComparer.Ordinal);
		List<string> distinctProcesses = new List<string>();
		foreach (string process in processNames)
		{
			string normalizedName = NormalizeProcessName(process);
			if (normalizedName.Length > 0 && seenNames.Add(normalizedName))
			{
				distinctProcesses.Add(process);
			}
		}
		return distinctProcesses;
	}

	public static bool IsRecentFileTime(long fileTime, DateTimeOffset now)
	{
		if (fileTime == 0L)
		{
			return true;
		}
		if (fileTime < 0 || fileTime > DateTime.MaxValue.ToFileTime())
		{
			return false;
		}
		DateTimeOffset dateTimeOffset = DateTimeOffset.FromFileTime(fileTime);
		if (dateTimeOffset <= now)
		{
			return now - dateTimeOffset <= RecentFileWindow;
		}
		return false;
	}

	public static string GetFriendlyName(string processName)
	{
		string name = processName.Trim();
		int lastSeparator = name.LastIndexOfAny(new char[3] { '\\', '/', '#' });
		if (lastSeparator >= 0)
		{
			name = name.Substring(lastSeparator + 1);
		}
		if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
		{
			return Capitalize(name.Substring(0, name.Length - 4));
		}
		if (lastSeparator >= 0 || !name.Contains('_'))
		{
			return Capitalize(name);
		}
		string packageName = name.Split('_')[0];
		int lastDot = packageName.LastIndexOf('.');
		return SplitCamelCase((lastDot >= 0 && lastDot < packageName.Length - 1) ? packageName.Substring(lastDot + 1) : packageName);
	}

	private static string SplitCamelCase(string text)
	{
		StringBuilder stringBuilder = new StringBuilder(text.Length + 4);
		for (int index = 0; index < text.Length; index++)
		{
			if (index > 0 && char.IsUpper(text[index]) && char.IsLower(text[index - 1]))
			{
				stringBuilder.Append(' ');
			}
			stringBuilder.Append(text[index]);
		}
		return Capitalize(stringBuilder.ToString());
	}

	private static string Capitalize(string text)
	{
		if (text.Length != 0)
		{
			return char.ToUpperInvariant(text[0]) + text.Substring(1);
		}
		return text;
	}
}
