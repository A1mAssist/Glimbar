using System;
using System.Collections.Generic;

namespace Glimbar.Core.Diagnostics;

public readonly record struct CpuTemperatureReading(string Sensor, float? Celsius);

public static class CpuTemperatureSelection
{
	public static bool IsValid(float value) => value is >= 15f and <= 125f;

	public static float? Select(IEnumerable<CpuTemperatureReading> readings, bool amd)
	{
		float? combined = null;
		foreach (var sensor in readings)
		{
			if (sensor.Celsius is not float value || !IsValid(value)) continue;
			if (string.Equals(sensor.Sensor, amd ? "Core (Tdie)" : "CPU Package", StringComparison.OrdinalIgnoreCase))
				return value;
			if (amd && string.Equals(sensor.Sensor, "Core (Tctl/Tdie)", StringComparison.OrdinalIgnoreCase))
				combined = value;
		}
		return combined;
	}
}
