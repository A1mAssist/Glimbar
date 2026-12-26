using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Glimbar.App;
using Glimbar.Core.Protocol;
using Glimbar.Platform.Graphics;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private Grid BuildSceneSelector()
	{
		static string T(string text) => GlimbarLocalization.Translate(text);
		return BuildComboBoxRow(new SettingText("Smart scenes",
			"Auto follows games, calls, focus timers and full-screen PowerPoint or WPS slides. It restores your usual layout when they end."),
			[("off", T("Off")), ("auto", T("Automatic")), ("work", T("Work · quiet alerts")),
			 ("game", T("Game · hide the bar")), ("meeting", T("Meeting · calls first")),
			 ("presentation", T("Present · hide overlays"))], Current.SceneMode,
			choice => Update(s => s with { SceneMode = choice }));
	}

	private void BuildAppearancePresets(StackPanel panel)
	{
		panel.Children.Add(CreateSectionHeading("Appearance presets"));
		bool ready = Current.DayAppearance is { Supported: true } && Current.NightAppearance is { Supported: true };
		var schedule = BuildToggleRow(new SettingText("Switch by time", ready
			? "Uses local time. Manual edits last until the next switch."
			: "Save both looks first. Each includes the island, taskbar and widget styles."),
			Current.ScheduleAppearance, enabled =>
			{
				if (enabled && (!ready || !ConfirmPresetSurface(Latest.DayAppearance!, Latest.NightAppearance!))) return false;
				Update(s => s with { ScheduleAppearance = enabled });
				RefreshSettingsWindow();
				return enabled;
			}, ready);
		panel.Children.Add(BuildSettingsSection(BuildPresetRow(true), BuildPresetRow(false), schedule));
		if (Current.ScheduleAppearance)
		{
			Grid Hours(bool day) => BuildComboBoxRow(new SettingText(day ? "Day starts" : "Night starts"),
				Enumerable.Range(day ? 0 : 12, 12).Select(hour => (hour.ToString(CultureInfo.InvariantCulture), $"{hour:00}:00")).ToArray(),
				(day ? Current.DayStartHour : Current.NightStartHour).ToString(CultureInfo.InvariantCulture),
				key => Update(s => day ? s with { DayStartHour = int.Parse(key, CultureInfo.InvariantCulture) }
					: s with { NightStartHour = int.Parse(key, CultureInfo.InvariantCulture) }));
			panel.Children.Add(BuildSettingsSection(Hours(true), Hours(false)));
		}
	}

	private Grid BuildPresetRow(bool day)
	{
		var preset = day ? Current.DayAppearance : Current.NightAppearance;
		var buttons = new StackPanel { Orientation = Orientation.Horizontal };
		buttons.Children.Add(CreateTextButton("Save look", () =>
		{
			if (preset != null && !ShowBlockingMessageDialog("Replace this look?", "This saves the current appearance over this preset.", "Replace", "Cancel")) return;
			var look = AppearancePreset.Capture(Latest);
			Update(s => day ? s with { DayAppearance = look } : s with { NightAppearance = look });
			RefreshSettingsWindow();
		}));
		string detail = "Not saved yet";
		if (preset is { Supported: true })
		{
			string surface = ThemePalette.SurfaceOptions.First(item => item.Key == preset.Surface).Label;
			detail = GlimbarLocalization.TranslateFormat("{0} · Island {1}% · Taskbar {2}%", GlimbarLocalization.Translate(surface), preset.Size, preset.TaskbarScale);
			var apply = CreateTextButton("Apply look", () =>
			{
				if (!ConfirmPresetSurface(preset)) return;
				if (Latest.Surface != preset.Surface) SurfaceSafetyGuard.RecordFailure(preset.Surface);
				Update(preset.Apply);
				RefreshSettingsWindow();
			});
			apply.Margin = new Thickness(8, 0, 0, 0);
			buttons.Children.Add(apply);
		}
		else if (preset != null) detail = "This surface is not available on this PC.";
		return BuildSettingRow(day ? "Day preset" : "Night preset", detail, buttons);
	}

	private bool ConfirmPresetSurface(params AppearancePreset[] looks) =>
		SurfaceRollout.IsKnownSurface(Latest.Surface) || !looks.Any(look => SurfaceRollout.IsKnownSurface(look.Surface))
		|| ConfirmSeeThroughSurface();

	private bool ConfirmSeeThroughSurface() => ShowBlockingMessageDialog("See-through surface",
		"See-through surfaces use more graphics memory and may capture the background. On a PC with limited resources this can make Glimbar close. Use it anyway?", "Use it", "Cancel");
}
