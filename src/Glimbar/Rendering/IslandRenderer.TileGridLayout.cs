using System.Runtime.InteropServices;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	[StructLayout(LayoutKind.Auto)]
	internal struct TileGridLayout
	{
		public float GridLeft;
		public float TileWidth;
		public SKRect ContentBounds;
		public float TileHeight;
	}
}
