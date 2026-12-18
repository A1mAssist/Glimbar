using System.Runtime.InteropServices;

namespace Glimbar.Windowing;

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct MonitorInfoEx
{
	public uint Size;

	public NativeRect Bounds;

	public NativeRect WorkArea;

	public uint Flags;

	[MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
	public string DeviceName;
}
