using System;
using System.Runtime.InteropServices;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;

namespace Glimbar.App;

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
		AppLogger.Log(message);
		LiveWallpaperPlayer.DiagnosticSink?.Invoke(message);
	}

	[DllImport("kernel32.dll")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool K32GetProcessMemoryInfo(nint process, ref ProcessMemoryCountersEx2 counters, uint size);
}
