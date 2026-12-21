using System;
using System.Globalization;

namespace Glimbar.Core.Devices;

public static class UsbVolumeText
{
	public static string Format(string label, char driveLetter, long totalBytes)
	{
		string name = string.IsNullOrWhiteSpace(label) ? "USB drive" : label.Trim();
		string drive = char.ToUpperInvariant(driveLetter) + ":";
		if (totalBytes <= 0)
			return $"{name} ({drive})";
		double gigabytes = totalBytes / 1073741824.0;
		string size = gigabytes >= 1.0
			? gigabytes.ToString("0.#", CultureInfo.InvariantCulture) + " GB"
			: Math.Max(1.0, totalBytes / 1048576.0).ToString("0", CultureInfo.InvariantCulture) + " MB";
		return $"{name} ({drive}) · {size}";
	}
}
