using System;
using System.Runtime.InteropServices;
using Glimbar.Windowing;

namespace Glimbar.Platform.Interop;

internal static class ProcessMemoryReader
{
	// PROCESS_MEMORY_COUNTERS_EX2 in psapi.h ends with a fixed-width ULONG64.
	[StructLayout(LayoutKind.Sequential)]
	internal struct ProcessMemoryCountersEx2
	{
		public uint Size;
		public uint PageFaultCount;
		public nuint PeakWorkingSetSize;
		public nuint WorkingSetSize;
		public nuint QuotaPeakPagedPoolUsage;
		public nuint QuotaPagedPoolUsage;
		public nuint QuotaPeakNonPagedPoolUsage;
		public nuint QuotaNonPagedPoolUsage;
		public nuint PagefileUsage;
		public nuint PeakPagefileUsage;
		public nuint PrivateUsage;
		public nuint PrivateWorkingSetSize;
		public ulong SharedCommitUsage;
	}

	public static readonly bool DebugEnabled = Environment.GetEnvironmentVariable("GLIMBAR_MEM_DEBUG") == "1";
	public static readonly bool IsLowEndHardware = Environment.GetEnvironmentVariable("GLIMBAR_LOW_END") == "1" ||
		Glimbar.Core.Media.Lyrics.HardwareCapabilityGate.IsAllowed(Environment.ProcessorCount, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);

	public static bool IsUnderPressure()
	{
		var status = new MemoryStatusEx { Size = (uint)Marshal.SizeOf<MemoryStatusEx>() };
		return Win32NativeApi.GlobalMemoryStatusEx(ref status) && HasLowHeadroom(status);
	}

	internal static bool HasLowHeadroom(MemoryStatusEx status) =>
		status.TotalPhysicalBytes > 0 && (status.MemoryLoadPercent >= 90 || status.AvailablePhysicalBytes <= 512UL * 1024 * 1024);

	internal static bool TryRead(nint process, out ProcessMemoryCountersEx2 counters)
	{
		counters = new ProcessMemoryCountersEx2 { Size = (uint)Marshal.SizeOf<ProcessMemoryCountersEx2>() };
		return K32GetProcessMemoryInfo(process, ref counters, counters.Size);
	}

	internal static bool TryReadCurrent(out ProcessMemoryCountersEx2 counters) =>
		TryRead(Win32NativeApi.GetCurrentProcess(), out counters);

	public static long GetPrivateWorkingSetBytes() =>
		TryReadCurrent(out var counters) ? (long)counters.PrivateWorkingSetSize : 0L;

	public static void LogWallpaperDecodeMemory(string context)
	{
		if (!DebugEnabled || !TryReadCurrent(out var counters))
			return;

		string message = $"wall decode: {context}: committed {counters.PrivateUsage / 1048576.0:0} MB, in RAM {counters.PrivateWorkingSetSize / 1048576.0:0} MB";
		PlatformLog.Log(message);
		PlatformLog.DiagnosticSink?.Invoke(message);
	}

	[DllImport("kernel32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool K32GetProcessMemoryInfo(nint process, ref ProcessMemoryCountersEx2 counters, uint size);
}
