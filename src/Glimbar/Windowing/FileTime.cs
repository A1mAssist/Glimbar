namespace Glimbar.Windowing;

internal struct FileTime
{
	public uint LowPart;

	public uint HighPart;

	public readonly ulong ToTicks()
	{
		return ((ulong)HighPart << 32) | LowPart;
	}
}
