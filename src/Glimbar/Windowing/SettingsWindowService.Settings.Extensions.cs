using System;
using System.Linq;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	// Stable IDs are shared with tray, demo and widget links. Only the display text is localized.
	private string SettingsPageTitleKey(string id) => id switch
	{
		"Panels" => "Card & tabs",
		"Gaming" => "Performance monitoring",
		"Wallpaper" => "Desktop visuals",
		_ => id
	};

	private string SettingsPageNavigationKey(string id) =>
		id == "Gaming" ? "Performance" : SettingsPageTitleKey(id);

	// The former Extensions drawer is now represented by its pages in the Features group.
	private string NormalizeSettingsPage(string id) => id == "Extensions" ? "General" : id;

		private bool IsSettingsPage(string id) => PageOrder.Contains(NormalizeSettingsPage(id));
}
