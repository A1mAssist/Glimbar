using System;
using System.Globalization;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Media;
using Glimbar.App.Runtime;
using Glimbar.Configuration;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Taskbar;

// Tooltip labels and compact status strings shown by the taskbar and its app flyouts.
internal sealed class TaskbarTooltipCoordinator
{
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly MediaCoordinator _media;
	private readonly PowerCoordinator _power;
	private readonly QuickSettingsCoordinator _quickSettings;
	private TaskbarPreviewCoordinator _taskbarPreviews = null!;

	internal TaskbarTooltipCoordinator(
		RuntimeSettingsStore settingsStore,
		MediaCoordinator media,
		PowerCoordinator power,
		QuickSettingsCoordinator quickSettings)
	{
		_settingsStore = settingsStore;
		_media = media;
		_power = power;
		_quickSettings = quickSettings;
	}

	internal void AttachTaskbarPreviews(TaskbarPreviewCoordinator taskbarPreviews) => _taskbarPreviews = taskbarPreviews;

	internal string? GetTaskbarSlotTooltip(TaskbarOverlayController bar, TaskbarSlot slot, TaskbarScene scene)
	{
		return slot.Kind switch
		{
			TaskbarSlotKind.Start => GlimbarLocalization.Translate("Start"),
			TaskbarSlotKind.Launchpad => GlimbarLocalization.Translate("Launchpad"),
			TaskbarSlotKind.App when slot.Index < scene.Apps.Count => IsTaskbarPreviewShowing(bar, scene.Apps[slot.Index])
				? null : GetTaskbarAppDisplayName(scene.Apps[slot.Index]),
			TaskbarSlotKind.Extra when slot.Index == 0 => FormatTaskbarMediaTooltip(_media.Session.Snapshot),
			TaskbarSlotKind.Extra => scene.Extras.TimerPaused
				? GlimbarLocalization.Translate("Focus timer") + " · " + GlimbarLocalization.Translate("paused")
				: GlimbarLocalization.Translate("Focus timer"),
			TaskbarSlotKind.Tray when slot.Index < scene.Tray.Count => scene.Tray[slot.Index].Title,
			TaskbarSlotKind.TrayMore when bar.TaskbarRenderer.CompactDock => GlimbarLocalization.Translate("Open tray"),
			TaskbarSlotKind.TrayMore => GlimbarLocalization.Translate("Show hidden icons"),
			TaskbarSlotKind.AppsMore => GlimbarLocalization.Translate("More apps"),
			TaskbarSlotKind.Quick => FormatQuickStatusTooltip(scene.Quick, _power.Snapshot.SecondsRemaining),
			TaskbarSlotKind.Clock => scene.Now.ToString("D", CultureInfo.CurrentCulture),
			TaskbarSlotKind.Bell => GlimbarLocalization.Translate("Notifications"),
			TaskbarSlotKind.Input => _quickSettings.KeyboardLayoutName,
			TaskbarSlotKind.Desktop => GlimbarLocalization.Translate("Show desktop"),
			_ => null
		};
	}

	private bool IsTaskbarPreviewShowing(TaskbarOverlayController bar, TaskbarApp app)
	{
		return _settingsStore.Current.TaskbarPreviews && app.IsRunning && app.Windows.Count > 0
			&& _taskbarPreviews.Controller?.IsOpenOrOnScreen() == true
			&& _taskbarPreviews.ActiveTarget is { } target
			&& ReferenceEquals(target.Bar, bar)
			&& string.Equals(target.AppKey, app.AppKey, StringComparison.Ordinal);
	}

	internal static string? FormatTaskbarMediaTooltip(MediaSnapshot? media)
	{
		if (media?.Title is not { Length: > 0 } title)
			return null;
		return media.Artist.Length > 0 ? $"{title} – {media.Artist}" : title;
	}

	internal static string FormatQuickStatusTooltip(QuickStatus status, int batterySeconds)
	{
		string network = status.Network.Kind switch
		{
			NetworkKind.Ethernet => GlimbarLocalization.Translate("Ethernet"),
			NetworkKind.Wifi => GlimbarLocalization.Translate("Wi-Fi"),
			NetworkKind.Other => GlimbarLocalization.Translate("Connected"),
			_ => GlimbarLocalization.Translate("No internet"),
		};
		string volume = status.Muted ? GlimbarLocalization.Translate("Muted")
			: GlimbarLocalization.TranslateFormat("Volume {0}%", (int)MathF.Round(status.Volume * 100f));
		string summary = $"{network} · {volume}";
		if (!status.HasBattery)
			return summary;

		string battery = $"{GlimbarLocalization.Translate("Battery")} {status.BatteryPercent}%";
		if (status.Charging)
			return $"{summary} · {battery} · {GlimbarLocalization.Translate("Charging")}";
		if (status.PluggedIn)
			return $"{summary} · {battery} · {GlimbarLocalization.Translate("Plugged in")}";

		string remaining = PowerCoordinator.FormatMinutes(batterySeconds);
		return string.IsNullOrEmpty(remaining) ? $"{summary} · {battery}" : $"{battery} · {remaining} · {summary}";
	}

	internal static string GetTaskbarAppDisplayName(TaskbarApp app)
	{
		return app.Windows.Count switch
		{
			0 => app.Name,
			1 => string.IsNullOrWhiteSpace(app.Windows[0].Title) ? app.Name : app.Windows[0].Title,
			_ => GlimbarLocalization.TranslateFormat("{0} · {1} windows", app.Name, app.Windows.Count),
		};
	}
}
