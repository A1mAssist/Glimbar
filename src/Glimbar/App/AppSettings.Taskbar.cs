using System;
using System.Collections.Generic;
using Glimbar.Core.Motion;
using Glimbar.Core.Protocol;
using Glimbar.Platform.Graphics;
using Glimbar.Windowing;

namespace Glimbar.App;

public sealed record TaskbarMonitorLayout(int? Scale = null, int? IconScale = null, bool? AutoHide = null);

public sealed partial record AppSettings
{
	internal static bool IsFloatingTaskbar(string? style) => style is "island" or "compact";
	internal bool CompactTaskbar => !MacMenuBar && TaskbarStyle == "compact";
	public bool LaunchpadOnDock { get; set; }
	internal bool ShowLaunchpadButton => LaunchpadEnabled && (MacMenuBar ? LaunchpadOnDock : LaunchpadOnTaskbar);

	public string TaskbarPanelStyle { get; set; } = "glimbar";
	public string TaskbarSurface { get; set; } = "inherit";
	internal static string NormalizeTaskbarSurface(string? value) => value switch
	{
		"transparent" or "glass" => value,
		"acrylic" when AcrylicWindowTarget.IsSupported() => value,
		_ => "inherit"
	};

	internal string SafetySurface => CustomTaskbar && !SurfaceRollout.IsKnownSurface(Surface) && SurfaceRollout.IsKnownSurface(TaskbarSurface)
		? TaskbarSurface : Surface;

	internal ThemePalette ResolveTaskbarTheme(ThemePalette appearance, bool recording = false) => TaskbarSurface switch
	{
		"transparent" when HigherContrast == true || AccessibilitySettings.IsHighContrastEnabled() => ThemePalette.Resolve("pureblack", Accent, AccentCustom),
		"transparent" => new("transparent", SkiaSharp.SKColors.Transparent, false, appearance.Accent),
		"glass" or "acrylic" => ThemePalette.Resolve(recording ? ThemePalette.DefaultSurfaceKey : TaskbarSurface, Accent, AccentCustom),
		_ => appearance
	};

	public bool TaskbarAppProgress { get; set; } = true;
	public IReadOnlyDictionary<string, TaskbarMonitorLayout> TaskbarMonitorLayouts { get; set; } =
		new Dictionary<string, TaskbarMonitorLayout>(StringComparer.OrdinalIgnoreCase);

	internal (int Scale, int IconScale, bool AutoHide) TaskbarLayoutFor(string device)
	{
		var layout = TaskbarMonitorLayouts.GetValueOrDefault(device);
		return (layout?.Scale ?? TaskbarScale, layout?.IconScale ?? TaskbarIconScale, layout?.AutoHide ?? TaskbarAutoHide);
	}

	internal bool TaskbarAutoHideFor(string device) => SceneAutoHideTaskbar || TaskbarLayoutFor(device).AutoHide;

	internal bool CompactMenuBar => !CustomTaskbar && !HideTaskbar && MenuBarCoexistence == "compact";
	internal bool MenuBarAutoHidesWindowsTaskbar => MacMenuBar && !CustomTaskbar && !HideTaskbar && MenuBarCoexistence == "smart";

	// The clock's calendar is a second way into the notification centre.
	internal bool UsesTaskbarNotificationFeed => NotificationsPanel && (MacMenuBar
		? !CompactMenuBar && (MenuBarShowNotifications || MenuBarShowClock)
		: CustomTaskbar && !CompactTaskbar && TaskbarPanelStyle == "glimbar");

	internal AppSettings WithTaskbarLayout(string device, TaskbarMonitorLayout? layout) =>
		this with { TaskbarMonitorLayouts = NormalizeTaskbarLayouts(device, layout) };

	private Dictionary<string, TaskbarMonitorLayout> NormalizeTaskbarLayouts(string? edited = null, TaskbarMonitorLayout? value = null)
	{
		var layouts = new Dictionary<string, TaskbarMonitorLayout>(StringComparer.OrdinalIgnoreCase);
		void Add(string device, TaskbarMonitorLayout? layout)
		{
			if (layout == null || string.IsNullOrWhiteSpace(device)) return;
			layouts[device.Trim()] = layout with
			{
				Scale = layout.Scale is int scale ? NormalizeTaskbarScale(scale) : null,
				IconScale = layout.IconScale is int icon ? NormalizeTaskbarIconScale(icon) : null
			};
		}

		if (edited != null) Add(edited, value);
		if (TaskbarMonitorLayouts != null)
			foreach (var (device, layout) in TaskbarMonitorLayouts)
			{
				if (layouts.Count >= IslandPlacementResolver.MaxMonitorPlacements) break;
				if (!string.Equals(device.Trim(), edited?.Trim(), StringComparison.OrdinalIgnoreCase)) Add(device, layout);
			}
		return layouts;
	}
}
