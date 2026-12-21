using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Glimbar.Core.Diagnostics;

public readonly record struct GpuMemoryInstance(long Luid, double Bytes);

public static class GpuMemoryUsageParser
{
	public static bool TryParseLuid(string? instanceName, out long luid)
	{
		luid = 0L;
		if (string.IsNullOrEmpty(instanceName))
			return false;
		string[] parts = instanceName.Split('_', StringSplitOptions.RemoveEmptyEntries);
		for (int index = 0; index + 2 < parts.Length; index++)
		{
			if (!string.Equals(parts[index], "luid", StringComparison.OrdinalIgnoreCase))
				continue;
			if (!TryParseHex(parts[index + 1], out ulong high) || !TryParseHex(parts[index + 2], out ulong low) ||
				high > uint.MaxValue || low > uint.MaxValue)
				return false;
			luid = (long)((high << 32) | low);
			return true;
		}
		return false;
	}

	public static IReadOnlyList<GpuMemoryInstance> Aggregate(IEnumerable<(string Instance, double Bytes)> samples)
	{
		var totals = new Dictionary<long, double>();
		foreach (var (instance, bytes) in samples)
		{
			if (!double.IsFinite(bytes) || bytes < 0.0 || !TryParseLuid(instance, out long luid))
				continue;
			totals[luid] = totals.GetValueOrDefault(luid) + bytes;
		}
		return totals
			.Select(pair => new GpuMemoryInstance(pair.Key, pair.Value))
			.OrderBy(instance => instance.Luid)
			.ToArray();
	}

	public static GpuMemoryInstance? SelectPrimary(IReadOnlyList<GpuMemoryInstance> instances, long? preferredLuid = null)
	{
		GpuMemoryInstance? highest = null;
		foreach (GpuMemoryInstance instance in instances)
		{
			if (preferredLuid is long preferred && instance.Luid == preferred)
				return instance;
			if (!highest.HasValue || instance.Bytes > highest.Value.Bytes)
				highest = instance;
		}
		return highest;
	}

	private static bool TryParseHex(string text, out ulong value)
	{
		value = 0uL;
		ReadOnlySpan<char> digits = text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? text.AsSpan(2) : text.AsSpan();
		return digits.Length > 0 && ulong.TryParse(digits, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
	}
}
