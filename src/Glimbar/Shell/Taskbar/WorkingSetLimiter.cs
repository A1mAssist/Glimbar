using System;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.Core.Common;
using Glimbar.App;

namespace Glimbar.Shell.Taskbar;

internal static class WorkingSetLimiter
{
	private sealed class WorkingSetTrimLease(nuint minimum, nuint maximum, uint flags) : IDisposable
	{
		private int _disposed;

		public void Dispose()
		{
			if (Interlocked.Exchange(ref _disposed, 1) == 0)
			{
				uint restoreFlags = (flags & 0xC) == 0 ? flags | _hardMaxDisable : flags;
				if (!SetProcessWorkingSetSizeEx(GetCurrentProcess(), minimum, maximum, restoreFlags))
				{
					AppLogger.Log($"Memory: the wake's working set ceiling could not be taken off (error {Marshal.GetLastWin32Error()})");
				}
				Volatile.Write(ref _leaseActive, 0);
			}
		}
	}

	private struct ProcessMemoryCounters
	{
		public uint _size;

		public uint _pageFaultCount;

		public nuint _peakWorkingSetSize;

		public nuint _workingSetSize;

		public nuint _quotaPeakPagedPoolUsage;

		public nuint _quotaPagedPoolUsage;

		public nuint _quotaPeakNonPagedPoolUsage;

		public nuint _quotaNonPagedPoolUsage;

		public nuint _pagefileUsage;

		public nuint _peakPagefileUsage;

		public nuint _privateUsage;

		public nuint _privateWorkingSetSize;

		public nuint _sharedCommitUsage;
	}

	private static int _leaseActive;

	private const uint _hardMinEnable = 1u;

	private const uint _hardMaxEnable = 2u;

	private const uint _hardMinDisable = 4u;

	private const uint _hardMaxDisable = 8u;

	public static IDisposable? TryLimitWorkingSet(long maxBytes)
	{
		if (maxBytes <= 0)
		{
			return null;
		}
		if (Interlocked.CompareExchange(ref _leaseActive, 1, 0) != 0)
		{
			return null;
		}
		nint process = GetCurrentProcess();
		var counters = new ProcessMemoryCounters
		{
			_size = (uint)Marshal.SizeOf<ProcessMemoryCounters>()
		};
		if (!K32GetProcessMemoryInfo(process, ref counters, counters._size)
			|| !GetProcessWorkingSetSizeEx(process, out var minimum, out var maximum, out var flags))
		{
			return CancelLeaseAcquisition();
		}
		long workingSet = (long)counters._workingSetSize;
		long privateBytes = (long)counters._privateWorkingSetSize;
		if (WallpaperTiming.ComputeWorkingSetCeiling(workingSet, privateBytes, maxBytes, (long)minimum) is not { } ceiling)
		{
			return CancelLeaseAcquisition();
		}
		if (!SetProcessWorkingSetSizeEx(process, minimum, (nuint)ceiling, 4u | (flags & 3u)))
		{
			AppLogger.Log($"Memory: the wake's working set ceiling was refused (error {Marshal.GetLastWin32Error()})");
			return CancelLeaseAcquisition();
		}
		AppLogger.Log($"Memory: the wake's working set held under {ceiling / 1048576.0:0} MB ({(workingSet - privateBytes) / 1048576.0:0} MB shared + {maxBytes / 1048576.0:0} MB own)");
		return new WorkingSetTrimLease(minimum, maximum, flags);
	}

	private static IDisposable? CancelLeaseAcquisition()
	{
		Volatile.Write(ref _leaseActive, 0);
		return null;
	}

	[DllImport("kernel32.dll", EntryPoint = "K32GetProcessMemoryInfo")]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool K32GetProcessMemoryInfo(nint process, ref ProcessMemoryCounters counters, uint size);

	[DllImport("kernel32.dll", EntryPoint = "GetProcessWorkingSetSizeEx", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool GetProcessWorkingSetSizeEx(nint processHandle, out nuint minimumBytes, out nuint maximumBytes, out uint flags);

	[DllImport("kernel32.dll", EntryPoint = "SetProcessWorkingSetSizeEx", SetLastError = true)]
	[return: MarshalAs(UnmanagedType.Bool)]
	private static extern bool SetProcessWorkingSetSizeEx(nint processHandle, nuint minimumWorkingSetSize, nuint maximumWorkingSetSize, uint flags);

	[DllImport("kernel32.dll", EntryPoint = "GetCurrentProcess")]
	private static extern nint GetCurrentProcess();
}
