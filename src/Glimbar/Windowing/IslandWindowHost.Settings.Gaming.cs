using System;
using System.Linq;
using System.Windows.Controls;
using Glimbar.App;
using Glimbar.Core.Media.Lyrics;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed partial class GeneralSettingsPage
	{
		private void BuildGamingSettings()
		{
			var gaming = GetOrCreatePanel("Gaming");
			gaming.Children.Add(CreateSectionHeading("While a game is running"));
			var overlay = BuildToggleRow(Labels.GamerOverlay,
				Current.GamerOverlay, Toggle((state, enabled) => state with { GamerOverlay = enabled }));
			var master = overlay.Children.OfType<ToggleSwitch>().First();
			Border? metrics = null;

			Func<bool, bool> EnableOverlayWith(Func<AppSettings, bool, AppSettings> change) => enabled =>
			{
				if (enabled && master.IsChecked != true)
				{
					// SetChecked suppresses Toggled. Update the dependent controls without a second settings write.
					master.SetChecked(true, true);
					SetElementEnabled(metrics, true);
				}
				Update(current => change(current, enabled) with { GamerOverlay = current.GamerOverlay || enabled });
				return enabled;
			};

			gaming.Children.Add(BuildSettingsSection(
				BuildToggleRow(Labels.HideInFullscreen,
					Current.HideInFullscreen, Toggle((state, enabled) => state with { HideInFullscreen = enabled })),
				overlay,
				BuildToggleRow(Labels.AlwaysShowStrip,
					Current.GameStripEverywhere, EnableOverlayWith((state, enabled) => state with { GameStripEverywhere = enabled })),
				BuildToggleRow(Labels.FullscreenApps,
					Current.GameStripFullscreen, EnableOverlayWith((state, enabled) => state with { GameStripFullscreen = enabled })),
				BuildFpsPermissionRow(Context)));

			gaming = GetOrCreatePanel("Gaming");
			gaming.Children.Add(CreateSectionHeading("What the overlay shows"));
			metrics = BuildOverlayMetrics();
			gaming.Children.Add(metrics);
			SetElementEnabled(metrics, Current.GamerOverlay);
			master.Toggled += enabled => SetElementEnabled(metrics, enabled);
			gaming.Children.Add(BuildSettingsSection(BuildOptionRow(Labels.StripBackground,
				[("black", "Black"), ("glass", "Glass"), ("none", "None")],
				IslandSurfaceMapper.ToSettingValue(IslandSurfaceMapper.ParseBackground(Current.GameStripBackground)),
				choice => Update(current => current with { GameStripBackground = choice }))));
		}

		private Border BuildOverlayMetrics() => BuildSettingsSection(
			BuildToggleRow(Labels.FPS,
				Current.OverlayFps, Toggle((state, enabled) => state with { OverlayFps = enabled })),
			BuildToggleRow(Labels.FrametimeGraph,
				Current.OverlayFrametime, Toggle((state, enabled) => state with { OverlayFrametime = enabled })),
			BuildToggleRow(Labels.CPU, Current.OverlayCpu, Toggle((state, enabled) => state with { OverlayCpu = enabled })),
			BuildToggleRow(Labels.GPU, Current.OverlayGpu, Toggle((state, enabled) => state with { OverlayGpu = enabled })),
			BuildToggleRow(Labels.RAM, Current.OverlayRam, Toggle((state, enabled) => state with { OverlayRam = enabled })),
			BuildToggleRow(Labels.Network,
				Current.OverlayNetwork, Toggle((state, enabled) => state with { OverlayNetwork = enabled })),
			BuildToggleRow(Labels.Upload,
				Current.OverlayUpload, Toggle((state, enabled) => state with { OverlayUpload = enabled })),
			BuildToggleRow(Labels.Clock,
				Current.OverlayClock, Toggle((state, enabled) => state with { OverlayClock = enabled })),
			BuildToggleRow(Labels.UsageBars,
				Current.OverlayBars, Toggle((state, enabled) => state with { OverlayBars = enabled })));
	}
}
