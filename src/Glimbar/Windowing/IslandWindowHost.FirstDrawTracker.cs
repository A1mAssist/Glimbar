using System;
using System.Windows.Media;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed class FirstDrawTracker
	{
		public int RenderedFrameCount;

		internal void OnRendering(object? sender, EventArgs e)
		{
			if (++RenderedFrameCount >= 3)
			{
				CompositionTarget.Rendering -= OnRendering;
				LogSettingsPageMetrics("it has drawn");
			}
		}
	}
}
