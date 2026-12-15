using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Glimbar.Platform.Interop;

internal static class ProcessSnapshot
{
	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct ProcessEntry32
	{
		public uint Size;

		public uint UsageCount;

		public uint ProcessId;

		public nuint DefaultHeapId;

		public uint ModuleId;

		public uint ThreadCount;

		public uint ParentProcessId;

		public int BasePriority;

		public uint Flags;

		[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
		public string ExecutableName;
	}

	private const uint SnapshotProcesses = 2u;

	private const int ProcessTreeLimit = 64;

	[DllImport("kernel32.dll", EntryPoint = "CreateToolhelp32Snapshot", SetLastError = true)]
	private static extern nint CreateToolhelp32Snapshot(uint flags, uint processId);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32FirstW")]
	private static extern bool Process32FirstW(nint snapshot, ref ProcessEntry32 entry);

	[DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "Process32NextW")]
	private static extern bool Process32NextW(nint snapshot, ref ProcessEntry32 entry);

	[DllImport("kernel32.dll", EntryPoint = "CloseHandle")]
	private static extern bool CloseHandle(nint handle);

	public static Dictionary<int, (int Parent, string Exe)> ReadProcessTable()
	{
		Dictionary<int, (int, string)> processes = new Dictionary<int, (int, string)>();
		nint snapshot = CreateToolhelp32Snapshot(SnapshotProcesses, 0u);
		if (snapshot == 0 || snapshot == -1)
		{
			return processes;
		}
		try
		{
			ProcessEntry32 entry = new ProcessEntry32
			{
				Size = (uint)Marshal.SizeOf<ProcessEntry32>()
			};
			if (Process32FirstW(snapshot, ref entry))
			{
				do
				{
					processes[(int)entry.ProcessId] = ((int)entry.ParentProcessId, entry.ExecutableName);
				}
				while (Process32NextW(snapshot, ref entry));
			}
		}
		finally
		{
			CloseHandle(snapshot);
		}
		return processes;
	}

	public static IReadOnlyList<int> GetProcessAndDescendantIds(int rootProcessId)
	{
		List<int> processIds = new List<int> { rootProcessId };
		if (rootProcessId <= 0)
		{
			return processIds;
		}
		nint snapshot = CreateToolhelp32Snapshot(SnapshotProcesses, 0u);
		if (snapshot == 0 || snapshot == -1)
		{
			return processIds;
		}
		try
		{
			List<(int, int)> parentChildPairs = new List<(int, int)>();
			ProcessEntry32 entry = new ProcessEntry32
			{
				Size = (uint)Marshal.SizeOf<ProcessEntry32>()
			};
			if (Process32FirstW(snapshot, ref entry))
			{
				do
				{
					parentChildPairs.Add(((int)entry.ParentProcessId, (int)entry.ProcessId));
				}
				while (Process32NextW(snapshot, ref entry));
			}
			for (int index = 0; index < processIds.Count; index++)
			{
				if (processIds.Count >= ProcessTreeLimit)
				{
					break;
				}
				int currentId = processIds[index];
				foreach (var (parentId, childId) in parentChildPairs)
				{
					if (parentId == currentId && childId != currentId && !processIds.Contains(childId))
					{
						processIds.Add(childId);
					}
				}
			}
		}
		finally
		{
			CloseHandle(snapshot);
		}
		return processIds;
	}
}
