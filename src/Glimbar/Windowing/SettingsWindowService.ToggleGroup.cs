using System;
using System.Collections.Generic;
using System.Windows;
using Glimbar.App;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private sealed class ToggleGroup
	{
		public required List<FrameworkElement> DependentControls;

		public required Action<Func<AppSettings, AppSettings>> UpdateSettings;

		internal void SetEnabled(bool enabled)
		{
			foreach (FrameworkElement item in DependentControls)
			{
				item.IsEnabled = enabled;
				item.Opacity = (enabled ? 1.0 : 0.45);
			}
		}
	}
}
