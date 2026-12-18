using System;
using System.Windows.Media;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private sealed class FirstDrawTracker
	{
		internal required SettingsWindowService Owner;

		public int RenderedFrameCount;

		internal void OnRendering(object? sender, EventArgs e)
		{
			if (++RenderedFrameCount >= 3)
			{
				CompositionTarget.Rendering -= OnRendering;
				Owner.LogSettingsPageMetrics("it has drawn");
			}
		}
	}
}
