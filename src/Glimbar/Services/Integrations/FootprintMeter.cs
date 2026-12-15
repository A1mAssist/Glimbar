using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Glimbar.Windowing;

namespace Glimbar.Services.Integrations;

internal sealed class FootprintMeter
{
	private const double _bytesPerMegabyte = 1048576.0;

	private TimeSpan _lastCpuTime;

	private long _lastTimestamp;

	public FootprintMeter()
	{
		Reset();
	}

	public void Reset()
	{
		_lastCpuTime = Environment.CpuUsage.TotalTime;
		_lastTimestamp = Stopwatch.GetTimestamp();
	}

	public FootprintSample Sample()
	{
		TimeSpan totalTime = Environment.CpuUsage.TotalTime;
		long timestamp = Stopwatch.GetTimestamp();
		TimeSpan elapsedTime = Stopwatch.GetElapsedTime(_lastTimestamp, timestamp);
		double value = ((elapsedTime > TimeSpan.Zero) ? ((totalTime - _lastCpuTime) / elapsedTime / (double)Environment.ProcessorCount * 100.0) : 0.0);
		_lastCpuTime = totalTime;
		_lastTimestamp = timestamp;
		return new FootprintSample((double)GetWorkingSetBytes() / 1048576.0, Math.Clamp(value, 0.0, 100.0));
	}

	private static long GetWorkingSetBytes()
	{
		ProcessMemoryCounters counters = new ProcessMemoryCounters
		{
			Size = (uint)Marshal.SizeOf<ProcessMemoryCounters>()
		};
		if (!Win32NativeApi.GetProcessMemoryInfo(Win32NativeApi.GetCurrentProcess(), ref counters, counters.Size))
		{
			return Environment.WorkingSet;
		}
		return (long)((counters.PrivateWorkingSetSize != 0) ? counters.PrivateWorkingSetSize : counters.WorkingSetSize);
	}
}
