namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private struct LayeredWindowBitmapInfo
	{
		public uint Size;

		public int Width;

		public int Height;

		public ushort Planes;

		public ushort BitCount;

		public uint Compression;

		public uint ImageSize;

		public int XPixelsPerMeter;

		public int YPixelsPerMeter;

		public uint ColorsUsed;

		public uint ColorsImportant;
	}
}
