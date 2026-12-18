using System.Runtime.InteropServices;

namespace Glimbar.Windowing;

[StructLayout(LayoutKind.Sequential)]
internal struct NativePoint
{
	public int X;
	public int Y;

	public NativePoint()
	{
		this = default;
	}
}
