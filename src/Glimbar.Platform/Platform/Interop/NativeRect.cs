using System.Runtime.InteropServices;

namespace Glimbar.Windowing;

[StructLayout(LayoutKind.Sequential)]
internal struct NativeRect
{
	public int Left;
	public int Top;
	public int Right;
	public int Bottom;

	public readonly int Width => Right - Left;
	public readonly int Height => Bottom - Top;

	public readonly bool ContainsPoint(int x, int y) =>
		x >= Left && x < Right && y >= Top && y < Bottom;
}
