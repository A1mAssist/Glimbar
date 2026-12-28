using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Notifications;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Services.Integrations;

namespace Glimbar.Windowing;

internal sealed record SettingsContext
{
	public bool IsPackaged { get; set; }

	public Func<bool> IsStartupEnabled { get; set; }

	public Func<bool, StartupChangeResult> SetStartup { get; set; }

	public Func<SystemNotificationAccessStatus>? WindowsNotificationAccess { get; set; }

	public Func<bool> IsFocusAssistAvailable { get; init; } = FocusAssistController.IsFocusAssistAvailable;

	public Func<Task<SystemNotificationAccessStatus>>? RequestWindowsNotificationAccess { get; init; }

	public Func<IReadOnlyList<SystemNotificationApp>>? WindowsNotificationApps { get; set; }

	public int MonitorCount { get; set; }

	public Func<bool> HasFpsPermission { get; set; }

	public Func<bool> IsFpsGroupMember { get; set; }

	public Func<bool> GrantFpsPermission { get; set; }
	internal CpuTemperatureMonitor? CpuTemperature { get; init; }

	public Func<WidgetTiles, Task<TilePicture?>>? WidgetPreview { get; set; }

	public Action? ClearDesktopWidgets { get; set; }

	public Action? ArrangeDesktopWidgets { get; set; }

	public Action<string>? RunCaptureAction { get; init; }

	public Action? RequestUpdateRestart { get; init; }

	internal Func<AppSettings, SettingsStore.StagedImport, AppSettings?>? CommitImport { get; init; }

	public Func<bool>? SaveFrameTimings { get; init; }

	public Action? ClearClipboardHistory { get; init; }

	public Action? StartTour { get; init; }

	public Action? OpenLaunchpad { get; init; }

	public Func<IReadOnlyDictionary<string, HotkeyRegistrationResult>>? HotkeyRegistrations { get; init; }

	public Func<IReadOnlyList<string>>? MediaApps { get; set; }

	public Func<IReadOnlyList<string>>? PrivacyApps { get; set; }

	public Func<bool>? IsVolumeFlyoutHidden { get; set; }

	public Func<AppSettings, Reminder, AppSettings>? AddReminder { get; init; }

	public Action<AppSettings, Action<Reminder>, string, Action?>? ShowReminderEditor { get; init; }

	public SettingsContext(
		bool isPackaged,
		Func<bool> isStartupEnabled,
		Func<bool, StartupChangeResult> setStartup,
		int monitorCount,
		Func<bool> hasFpsPermission,
		Func<bool> isFpsGroupMember,
		Func<bool> grantFpsPermission,
		Func<WidgetTiles, Task<TilePicture?>>? widgetPreview = null,
		Action? clearDesktopWidgets = null,
		Func<IReadOnlyList<string>>? mediaApps = null,
		Func<IReadOnlyList<string>>? privacyApps = null,
		Func<bool>? isVolumeFlyoutHidden = null)
	{
		IsPackaged = isPackaged;
		IsStartupEnabled = isStartupEnabled;
		SetStartup = setStartup;
		MonitorCount = monitorCount;
		HasFpsPermission = hasFpsPermission;
		IsFpsGroupMember = isFpsGroupMember;
		GrantFpsPermission = grantFpsPermission;
		WidgetPreview = widgetPreview;
		ClearDesktopWidgets = clearDesktopWidgets;
		MediaApps = mediaApps;
		PrivacyApps = privacyApps;
		IsVolumeFlyoutHidden = isVolumeFlyoutHidden;
	}

	public void Deconstruct(
		out bool isPackaged,
		out Func<bool> isStartupEnabled,
		out Func<bool, StartupChangeResult> setStartup,
		out int monitorCount,
		out Func<bool> hasFpsPermission,
		out Func<bool> isFpsGroupMember,
		out Func<bool> grantFpsPermission,
		out Func<WidgetTiles, Task<TilePicture?>>? widgetPreview,
		out Action? clearDesktopWidgets,
		out Func<IReadOnlyList<string>>? mediaApps,
		out Func<IReadOnlyList<string>>? privacyApps,
		out Func<bool>? isVolumeFlyoutHidden)
	{
		isPackaged = IsPackaged;
		isStartupEnabled = IsStartupEnabled;
		setStartup = SetStartup;
		monitorCount = MonitorCount;
		hasFpsPermission = HasFpsPermission;
		isFpsGroupMember = IsFpsGroupMember;
		grantFpsPermission = GrantFpsPermission;
		widgetPreview = WidgetPreview;
		clearDesktopWidgets = ClearDesktopWidgets;
		mediaApps = MediaApps;
		privacyApps = PrivacyApps;
		isVolumeFlyoutHidden = IsVolumeFlyoutHidden;
	}
}
