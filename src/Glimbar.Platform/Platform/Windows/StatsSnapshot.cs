using System;
using Glimbar.Core.Diagnostics;

namespace Glimbar.Platform.Windows;

public record struct StatsSnapshot(
	float Cpu,
	float? Gpu,
	float Memory,
	double DownBytesPerSec,
	double UpBytesPerSec,
	double UsedGb,
	double TotalGb,
	float? CpuTemp = null,
	float? GpuTemp = null,
	double? GpuMemoryUsedGb = null,
	double? GpuMemoryTotalGb = null,
	double? DiskReadBytesPerSec = null,
	double? DiskWriteBytesPerSec = null,
	float? GpuPowerPercent = null,
	int? GpuFanRpm = null,
	ProcessUsageReading? TopProcess = null,
	StatsUnavailable Unavailable = StatsUnavailable.None,
	long SampledAtUnixMs = 0)
{
	public static readonly StatsSnapshot Empty = new StatsSnapshot(0f, null, 0f, 0.0, 0.0, 0.0, 0.0);

	public bool CpuAvailable => (Unavailable & StatsUnavailable.Cpu) == 0;

	public bool GpuAvailable => (Unavailable & StatsUnavailable.Gpu) == 0;

	public bool MemoryAvailable => (Unavailable & StatsUnavailable.Memory) == 0;

	public bool NetworkAvailable => (Unavailable & StatsUnavailable.Network) == 0;

	public bool GpuMemoryAvailable => (Unavailable & StatsUnavailable.GpuMemory) == 0;

	public bool DiskAvailable => (Unavailable & StatsUnavailable.Disk) == 0;

	public bool GpuPerformanceAvailable => (Unavailable & StatsUnavailable.GpuPerformance) == 0;

	public bool ProcessesAvailable => (Unavailable & StatsUnavailable.Processes) == 0;
}
