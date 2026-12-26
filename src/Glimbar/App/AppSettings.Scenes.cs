using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Glimbar.App;

public sealed partial record AppSettings
{
	public string SceneMode { get; set; } = "off";

	// The active scene is a projection, not an edit to the user's normal settings.
	[JsonIgnore] internal string ActiveScene { get; init; } = "off";
	[JsonIgnore] internal bool SceneSilenceNotifications => ActiveScene is "work" or "meeting" or "presentation";
	[JsonIgnore] internal bool SceneHideNotificationBody => ActiveScene is "meeting" or "presentation";
	[JsonIgnore] internal bool SceneAutoHideTaskbar => ActiveScene is "game" or "presentation";
	[JsonIgnore] internal bool ScenePrioritizeCall => ActiveScene == "meeting";
	[JsonIgnore] internal IReadOnlyList<DesktopWidget> SceneDesktopWidgets => ActiveScene == "presentation" ? [] : DesktopWidgets;

	internal static string NormalizeScene(string? mode) => mode is "auto" or "work" or "meeting" or "game" or "presentation" ? mode : "off";

	internal static string ResolveScene(string mode, bool slideshow, bool game, bool call, bool focus) => mode == "auto"
		? slideshow ? "presentation" : game ? "game" : call ? "meeting" : focus ? "work" : "off"
		: NormalizeScene(mode);

	internal static bool IsSlideShow(string process, bool fullscreen) => fullscreen &&
		(process.Equals("powerpnt", StringComparison.OrdinalIgnoreCase) || process.Equals("powerpnt.exe", StringComparison.OrdinalIgnoreCase)
		|| process.Equals("wpp", StringComparison.OrdinalIgnoreCase) || process.Equals("wpp.exe", StringComparison.OrdinalIgnoreCase));
}
