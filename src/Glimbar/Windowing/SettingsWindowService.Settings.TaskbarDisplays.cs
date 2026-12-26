using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Glimbar.App;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private Border BuildTaskbarDisplaySettings()
	{
		var screens = BuildMonitorOptions("").Where(item => item.Key is not ("" or "*every"))
			.Prepend((Key: "", Label: GlimbarLocalization.Translate("Global"))).ToList();
		foreach (string device in Current.TaskbarMonitorLayouts.Keys)
			if (!screens.Any(item => string.Equals(item.Key, device, StringComparison.OrdinalIgnoreCase)))
				screens.Add((device, GlimbarLocalization.TranslateFormat("{0} (not connected)", NormalizeMonitorLabel(device))));

		string selected = "";
		void Edit(Func<TaskbarMonitorLayout, TaskbarMonitorLayout> change)
		{
			// The controller can replay this edit after the user has selected a different screen.
			string device = selected;
			Update(current =>
			{
				if (device.Length != 0)
					return current.TaskbarMonitorLayouts.TryGetValue(device, out var saved)
						? current.WithTaskbarLayout(device, change(saved)) : current;
				var next = change(new TaskbarMonitorLayout());
				return current with
				{
					TaskbarScale = next.Scale ?? current.TaskbarScale,
					TaskbarIconScale = next.IconScale ?? current.TaskbarIconScale,
					TaskbarAutoHide = next.AutoHide ?? current.TaskbarAutoHide
				};
			});
		}

		var scale = BuildSliderRow(Labels.TaskbarScale, Current.TaskbarScale, AppSettings.MinTaskbarScale, AppSettings.MaxTaskbarScale,
			value => Edit(layout => layout with { Scale = value }), out var showScale, "%", step: AppSettings.TaskbarScaleStep);
		var icons = BuildSliderRow(Labels.TaskbarIconScale, Current.TaskbarIconScale, AppSettings.MinTaskbarIconScale, AppSettings.MaxTaskbarIconScale,
			value => Edit(layout => layout with { IconScale = value }), out var showIcons, "%", step: AppSettings.TaskbarIconScaleStep);
		var hide = BuildToggleRow(Labels.HideOverMaximizedWindows, Current.TaskbarAutoHide, enabled =>
		{
			Edit(layout => layout with { AutoHide = enabled });
			return enabled;
		});
		Grid custom = null!;
		void Refresh()
		{
			var layout = Latest.TaskbarLayoutFor(selected);
			bool overridden = Latest.TaskbarMonitorLayouts.ContainsKey(selected);
			custom.Visibility = selected.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
			SetToggleChecked(custom, overridden);
			showScale(layout.Scale);
			showIcons(layout.IconScale);
			SetToggleChecked(hide, layout.AutoHide);
			bool editable = selected.Length == 0 || overridden;
			SetElementEnabled(scale, editable);
			SetElementEnabled(icons, editable);
			SetElementEnabled(hide, editable);
		}

		custom = BuildToggleRow(Labels.CustomizeTaskbarDisplay, false, enabled =>
		{
			string device = selected;
			Update(current => current.WithTaskbarLayout(device, enabled
				? new TaskbarMonitorLayout(current.TaskbarScale, current.TaskbarIconScale, current.TaskbarAutoHide) : null));
			Refresh();
			return enabled;
		});
		var screen = BuildComboBoxRow(Labels.TaskbarDisplay, screens, selected, choice =>
		{
			RunDeferredActions("Taskbar");
			selected = choice;
			Refresh();
			_taskbarPreview?.SelectDisplay(selected, Latest);
		});
		if (screens.Count == 1) screen.Visibility = Visibility.Collapsed;
		Refresh();
		return BuildSettingsSection(screen, custom, scale, icons, hide);
	}
}
