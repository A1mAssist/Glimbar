using Glimbar.Core.Diagnostics;
using Glimbar.Core.Media.Lyrics;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class SystemStatsModelTests
{
	[Fact]
	public void CpuTemperatureUsesPackageOrBestAmdDieSensorAndRejectsInvalidValues()
	{
		CpuTemperatureReading[] intel = [new("CPU Package", 0f), new("Core Max", 92f)];
		CpuTemperatureReading[] amd = [new("Core (Tctl/Tdie)", 77f), new("Core (Tdie)", 68f)];
		CpuTemperatureReading[] invalid = [new("CPU Package", float.NaN), new("CPU Package", 0f)];

		Assert.Null(CpuTemperatureSelection.Select(intel, amd: false));
		Assert.Equal(54f, CpuTemperatureSelection.Select([new("CPU Package", 54f)], amd: false));
		Assert.Equal(68f, CpuTemperatureSelection.Select(amd, amd: true));
		Assert.Equal(77f, CpuTemperatureSelection.Select([amd[0], new("Core (Tdie)", 150f)], amd: true));
		Assert.Null(CpuTemperatureSelection.Select([new("Core (Tctl)", 85f), new("CCD1 (Tdie)", 46f)], amd: true));
		Assert.Null(CpuTemperatureSelection.Select(invalid, amd: false));
	}

	[Fact]
	public void ProcessCpuPercentUsesElapsedTimeAndLogicalProcessors()
	{
		Assert.Equal(25f, ProcessUsageRanker.CpuPercent(10_000_000L, 2.0, 2), 3);
		Assert.Equal(0f, ProcessUsageRanker.CpuPercent(-1L, 2.0, 2));
		Assert.Equal(0f, ProcessUsageRanker.CpuPercent(10_000_000L, 0.0, 2));
		Assert.Equal(0f, ProcessUsageRanker.CpuPercent(10_000_000L, 2.0, 0));
	}

	[Fact]
	public void TopProcessesPreferCpuThenWorkingSetAndSkipIdle()
	{
		ProcessUsageReading[] readings =
		[
			new(0, "Idle", 99f, 1),
			new(10, "same-cpu-small", 20f, 1_000),
			new(20, "same-cpu-large", 20f, 2_000),
			new(30, "busy", 45f, 500),
			new(40, "broken", float.NaN, -10)
		];

		IReadOnlyList<ProcessUsageReading> top = ProcessUsageRanker.SelectTop(readings, 3);

		Assert.Equal([30, 20, 10], top.Select(item => item.ProcessId));
		ProcessUsageReading broken = ProcessUsageRanker.SelectTop(readings, 4)[3];
		Assert.Equal(0f, broken.CpuPercent);
		Assert.Equal(0L, broken.WorkingSetBytes);
	}

	[Fact]
	public void GpuMemoryInstancesAggregateByLuidAndPreferPrimary()
	{
		(string Instance, double Bytes)[] samples =
		[
			("luid_0x00000000_0x00000002_phys_0", 100),
			("luid_0x00000000_0x00000002_phys_0", 50),
			("luid_0x00000000_0x00000001_phys_0", 400),
			("not-an-instance", 999)
		];

		IReadOnlyList<GpuMemoryInstance> instances = GpuMemoryUsageParser.Aggregate(samples);

		Assert.Equal(2, instances.Count);
		Assert.Equal(new GpuMemoryInstance(1, 400), instances[0]);
		Assert.Equal(new GpuMemoryInstance(2, 150), instances[1]);
		Assert.Equal<GpuMemoryInstance?>(new GpuMemoryInstance(2, 150), GpuMemoryUsageParser.SelectPrimary(instances, 2));
		Assert.Equal<GpuMemoryInstance?>(new GpuMemoryInstance(1, 400), GpuMemoryUsageParser.SelectPrimary(instances));
	}

	[Fact]
	public void ProcessLoopbackUsesSupportedBuildBackoffAndFirstLiveId()
	{
		Assert.False(AudioLoopbackPolicy.SupportsProcessLoopback(20347));
		Assert.True(AudioLoopbackPolicy.SupportsProcessLoopback(20348));
		Assert.Equal(22, AudioLoopbackPolicy.SelectTargetProcess([0, -1, 22, 23]));
		Assert.Equal(0, AudioLoopbackPolicy.SelectTargetProcess(null));
		Assert.True(AudioLoopbackPolicy.ShouldAttemptProcess(true, true, false, 10, 0));
		Assert.False(AudioLoopbackPolicy.ShouldAttemptProcess(true, false, false, 10, 0));
		Assert.False(AudioLoopbackPolicy.ShouldAttemptProcess(true, true, true, 10, 20));
		Assert.True(AudioLoopbackPolicy.ShouldAttemptProcess(true, true, true, 20, 20));
	}
}
