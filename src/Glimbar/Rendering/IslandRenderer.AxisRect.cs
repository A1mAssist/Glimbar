using System.Runtime.InteropServices;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	[StructLayout(LayoutKind.Auto)]
	internal struct AxisRect
	{
		public bool IsVertical;
		public SKRect Bounds;
	}
}
