using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Diagnostics;

[Flags]
public enum StatsUnavailable
{
	None = 0,
	Cpu = 1 << 0,
	Gpu = 1 << 1,
	Memory = 1 << 2,
	Network = 1 << 3,
	CpuTemperature = 1 << 4,
	GpuTemperature = 1 << 5,
	GpuMemory = 1 << 6,
	Disk = 1 << 7,
	GpuPerformance = 1 << 8,
	Processes = 1 << 9
}

public readonly record struct ProcessUsageReading(int ProcessId, string Name, float CpuPercent, long WorkingSetBytes);

public static class ProcessUsageRanker
{
	public const int DefaultTopCount = 3;

	public static float CpuPercent(long cpuTimeDeltaTicks, double elapsedSeconds, int logicalProcessorCount)
	{
		if (cpuTimeDeltaTicks <= 0 || !double.IsFinite(elapsedSeconds) || elapsedSeconds <= 0.0 || logicalProcessorCount <= 0)
			return 0f;
		double seconds = cpuTimeDeltaTicks / 10_000_000.0 / elapsedSeconds / logicalProcessorCount * 100.0;
		return (float)Math.Clamp(seconds, 0.0, 999.0);
	}

	public static IReadOnlyList<ProcessUsageReading> SelectTop(IEnumerable<ProcessUsageReading> readings, int count = DefaultTopCount)
	{
		if (count <= 0)
			return Array.Empty<ProcessUsageReading>();
		return readings
			.Where(reading => reading.ProcessId > 0)
			.Select(reading => reading with
			{
				CpuPercent = float.IsFinite(reading.CpuPercent) ? Math.Clamp(reading.CpuPercent, 0f, 999f) : 0f,
				WorkingSetBytes = Math.Max(0L, reading.WorkingSetBytes)
			})
			.OrderByDescending(reading => reading.CpuPercent)
			.ThenByDescending(reading => reading.WorkingSetBytes)
			.ThenBy(reading => reading.ProcessId)
			.Take(count)
			.ToArray();
	}
}
