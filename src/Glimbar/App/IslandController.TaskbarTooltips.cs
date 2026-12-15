using System;
using System.Globalization;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private string? GetTaskbarSlotTooltip(TaskbarSlot slot, TaskbarScene scene)
	{
		return slot.Kind switch
		{
			TaskbarSlotKind.Start => GlimbarLocalization.Translate("Start"),
			TaskbarSlotKind.App when slot.Index < scene.Apps.Count => CanAttemptTaskbarPreview() && scene.Apps[slot.Index].IsRunning
				? null : GetTaskbarAppDisplayName(scene.Apps[slot.Index]),
			TaskbarSlotKind.Extra when slot.Index == 0 => FormatTaskbarMediaTooltip(_mediaSession.Snapshot),
			TaskbarSlotKind.Extra => GlimbarLocalization.Translate("Focus timer"),
			TaskbarSlotKind.Tray when slot.Index < scene.Tray.Count => CollapseMultilineText(scene.Tray[slot.Index].Title),
			TaskbarSlotKind.TrayMore => GlimbarLocalization.Translate("Show hidden icons"),
			TaskbarSlotKind.AppsMore => GlimbarLocalization.Translate("More apps"),
			TaskbarSlotKind.Quick => FormatQuickStatusTooltip(scene.Quick, _powerStatusMonitor.Snapshot.SecondsRemaining),
			TaskbarSlotKind.Clock => scene.Now.ToString("D", CultureInfo.CurrentCulture),
			TaskbarSlotKind.Bell => GlimbarLocalization.Translate("Notifications"),
			TaskbarSlotKind.Input => GetKeyboardLayoutName(),
			TaskbarSlotKind.Desktop => GlimbarLocalization.Translate("Show desktop"),
			_ => null
		};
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

		string remaining = FormatMinutes(batterySeconds);
		return string.IsNullOrEmpty(remaining) ? $"{summary} · {battery}" : $"{battery} · {remaining} · {summary}";
	}

	private static string GetTaskbarAppDisplayName(TaskbarApp app)
	{
		return app.Windows.Count switch
		{
			0 => app.Name,
			1 => CollapseMultilineText(app.Windows[0].Title),
			_ => GlimbarLocalization.TranslateFormat("{0} · {1} windows", app.Name, app.Windows.Count),
		};
	}

	private static string CollapseMultilineText(string text)
	{
		return string.Join(" · ", text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
	}
}
