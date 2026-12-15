using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Media.Lyrics;

public static class AudioDeviceFilter
{
	public static bool IsUsbAudioPath(string? devicePath) => !string.IsNullOrEmpty(devicePath) &&
		NameEqualsAny(GetEnumerator(StripEnumPrefix(devicePath)), "ROOT", "SWD", "SW");

	public static bool IsUsbAudioDevice(IReadOnlyList<string> devicePathParts)
	{
		if (devicePathParts.Count == 0)
			return false;
		if (IsUsbAudioPath(devicePathParts[0]))
			return true;
		return EqualsIgnoreCase(GetEnumerator(devicePathParts[^1]), "HTREE") && !devicePathParts.Any(IsPciOrAcpiDevice);
	}

	private static bool IsPciOrAcpiDevice(string deviceId) =>
		NameEqualsAny(GetEnumerator(deviceId), "PCI", "ACPI", "ACPI_HAL") ||
		deviceId.StartsWith(@"USB\ROOT_HUB", StringComparison.OrdinalIgnoreCase);

	public static string SelectDevice(string preferredId, IReadOnlyList<MicState> devices, IReadOnlyList<string> runningApps)
	{
		MicState preferred = devices.FirstOrDefault(mic => EqualsIgnoreCase(mic.Id, preferredId));
		if (!preferred.Software || string.IsNullOrEmpty(preferred.Device) ||
			devices.Count(mic => EqualsIgnoreCase(mic.Device, preferred.Device)) <= 1)
			return preferredId;

		int Priority(MicState mic) => !mic.Muted ? 0 : runningApps.Any(id => EqualsIgnoreCase(id, mic.Id)) ? 1 : 2;
		return devices.Where(mic => !mic.Software).OrderBy(Priority).Select(mic => mic.Id).FirstOrDefault() ?? preferredId;
	}

	private static bool EqualsIgnoreCase(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

	public static string StripEnumPrefix(string deviceId)
	{
		int end = deviceId.StartsWith('{') ? deviceId.IndexOf("}.", StringComparison.Ordinal) : -1;
		return end > 0 ? deviceId[(end + 2)..] : deviceId;
	}

	private static string GetEnumerator(string devicePath)
	{
		int separator = devicePath.IndexOf('\\');
		return separator > 0 ? devicePath[..separator] : "";
	}

	private static bool NameEqualsAny(string name, params ReadOnlySpan<string> names)
	{
		foreach (string candidate in names)
		{
			if (EqualsIgnoreCase(name, candidate))
				return true;
		}
		return false;
	}
}
