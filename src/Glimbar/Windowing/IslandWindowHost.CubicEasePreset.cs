using System.Runtime.InteropServices;
using System.Windows.Media.Animation;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	[StructLayout(LayoutKind.Auto)]
	internal struct CubicEasePreset
	{
		public CubicEase EasingFunction;
	}
}
