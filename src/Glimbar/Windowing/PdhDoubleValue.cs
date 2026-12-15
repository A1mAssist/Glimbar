using System.Runtime.InteropServices;

namespace Glimbar.Windowing;

[StructLayout(LayoutKind.Explicit)]
internal struct PdhDoubleValue
{
	[FieldOffset(0)] public uint Status;
	[FieldOffset(8)] public double Data;
}
