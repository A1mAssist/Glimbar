using System;
using System.Globalization;
using Glimbar.App.Features.Connectivity;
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
	private readonly Func<AppSettings> _settings;
	private readonly Func<MediaSnapshot> _mediaSnapshot;
	private readonly Func<int> _batterySeconds;
	private readonly Func<string?> _keyboardLayoutName;
	private readonly Func<TaskbarPreviewController?> _taskbarPreviewController;
	private readonly Func<PreviewTarget?> _activePreviewTarget;

	internal TaskbarTooltipCoordinator(
		Func<AppSettings> settings,
		Func<MediaSnapshot> mediaSnapshot,
		Func<int> batterySeconds,
		Func<string?> keyboardLayoutName,
		Func<TaskbarPreviewController?> taskbarPreviewController,
		Func<PreviewTarget?> activePreviewTarget)
	{
		_settings = settings;
		_mediaSnapshot = mediaSnapshot;
		_batterySeconds = batterySeconds;
		_keyboardLayoutName = keyboardLayoutName;
		_taskbarPreviewController = taskbarPreviewController;
		_activePreviewTarget = activePreviewTarget;
	}

	internal string? GetTaskbarSlotTooltip(TaskbarOverlayController bar, TaskbarSlot slot, TaskbarScene scene)
	{
		return slot.Kind switch
		{
			TaskbarSlotKind.Start => GlimbarLocalization.Translate("Start"),
			TaskbarSlotKind.App when slot.Index < scene.Apps.Count => IsTaskbarPreviewShowing(bar, scene.Apps[slot.Index])
				? null : GetTaskbarAppDisplayName(scene.Apps[slot.Index]),
			TaskbarSlotKind.Extra when slot.Index == 0 => FormatTaskbarMediaTooltip(_mediaSnapshot()),
			TaskbarSlotKind.Extra => GlimbarLocalization.Translate("Focus timer"),
			TaskbarSlotKind.Tray when slot.Index < scene.Tray.Count => scene.Tray[slot.Index].Title,
			TaskbarSlotKind.TrayMore => GlimbarLocalization.Translate("Show hidden icons"),
			TaskbarSlotKind.AppsMore => GlimbarLocalization.Translate("More apps"),
			TaskbarSlotKind.Quick => FormatQuickStatusTooltip(scene.Quick, _batterySeconds()),
			TaskbarSlotKind.Clock => scene.Now.ToString("D", CultureInfo.CurrentCulture),
			TaskbarSlotKind.Bell => GlimbarLocalization.Translate("Notifications"),
			TaskbarSlotKind.Input => _keyboardLayoutName(),
			TaskbarSlotKind.Desktop => GlimbarLocalization.Translate("Show desktop"),
			_ => null
		};
	}

	private bool IsTaskbarPreviewShowing(TaskbarOverlayController bar, TaskbarApp app)
	{
		return _settings().TaskbarPreviews && app.IsRunning && app.Windows.Count > 0
			&& _taskbarPreviewController()?.IsOpenOrOnScreen() == true
			&& _activePreviewTarget() is { } target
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
