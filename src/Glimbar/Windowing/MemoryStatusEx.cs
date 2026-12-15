namespace Glimbar.Windowing;

internal struct MemoryStatusEx
{
	public uint Size;

	public uint MemoryLoadPercent;

	public ulong TotalPhysicalBytes;

	public ulong AvailablePhysicalBytes;

	public ulong TotalPageFileBytes;

	public ulong AvailablePageFileBytes;

	public ulong TotalVirtualBytes;

	public ulong AvailableVirtualBytes;

	public ulong AvailableExtendedVirtualBytes;
}
