namespace Glimbar.Platform.Windows;

public record struct StatsSnapshot(float Cpu, float? Gpu, float Memory, double DownBytesPerSec, double UpBytesPerSec, double UsedGb, double TotalGb, float? CpuTemp = null, float? GpuTemp = null)
{
	public static readonly StatsSnapshot Empty = new StatsSnapshot(0f, null, 0f, 0.0, 0.0, 0.0, 0.0);
}
