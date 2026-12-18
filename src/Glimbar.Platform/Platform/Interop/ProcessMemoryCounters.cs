namespace Glimbar.Windowing;

internal struct ProcessMemoryCounters
{
	public uint Size;
	public uint PageFaultCount;
	public nuint PeakWorkingSetSize;
	public nuint WorkingSetSize;
	public nuint PeakPagedPoolUsage;
	public nuint PagedPoolUsage;
	public nuint PeakNonPagedPoolUsage;
	public nuint NonPagedPoolUsage;
	public nuint PagefileUsage;
	public nuint PeakPagefileUsage;
	public nuint PrivateUsage;
	public nuint PrivateWorkingSetSize;
	public ulong SharedCommitUsage;
}
