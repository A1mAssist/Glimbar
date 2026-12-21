using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Glimbar.App;
using Glimbar.Core.Notifications;
using Glimbar.Services.Integrations;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private void BuildWindowsNotificationSettings(StackPanel panel)
	{
		panel.Children.Add(CreateSectionHeading("Windows notifications"));
		panel.Children.Add(BuildSettingsSection(BuildWindowsNotificationRows()));
	}

	private UIElement[] BuildWindowsNotificationRows()
	{
		SettingsContext context = Context;
		AppSettings settings = Current;
		SystemNotificationAccessStatus access = context.WindowsNotificationAccess?.Invoke() ?? SystemNotificationAccessStatus.Unavailable;
		bool allowed = access == SystemNotificationAccessStatus.Allowed;
		bool supported = access != SystemNotificationAccessStatus.Unavailable && context.RequestWindowsNotificationAccess is not null;
		bool focusAssistAvailable = FocusAssistController.IsFocusAssistAvailable();
		var rows = new List<UIElement>();

		TextBlock status = CreateTextBlock(WindowsNotificationAccessStatusText(access), _secondaryTextBrush, 11.5);
		status.Margin = new Thickness(0.0, 3.0, 0.0, 0.0);
		ToggleSwitch? hideBody = null;
		ToggleSwitch? takeover = null;
		if (allowed)
		{
			ToggleSwitch mirrorToggle = new ToggleSwitch(settings.WindowsNotificationMirror, _themeService.ToggleTheme)
			{
				VerticalAlignment = VerticalAlignment.Center
			};
			mirrorToggle.Toggled += enabled =>
			{
				Update(current => current with
				{
					WindowsNotificationMirror = enabled,
					WindowsNotificationTakeover = enabled && current.WindowsNotificationTakeover
				});
				if (!enabled)
					takeover?.SetChecked(false, true);
				SetElementEnabled(takeover, enabled && focusAssistAvailable);
				SetElementEnabled(hideBody, enabled);
			};
			rows.Add(BuildSettingRow(Labels.WindowsNotificationMirror, mirrorToggle, true, status));
		}
		else
		{
			Button allow = CreateTextButton(supported ? "Turn on and allow" : "Unavailable on this PC");
			allow.IsEnabled = supported;
			allow.Click += async (_, _) =>
			{
				if (context.RequestWindowsNotificationAccess is not { } request)
					return;
				allow.IsEnabled = false;
				SystemNotificationAccessStatus result = SystemNotificationAccessStatus.Unavailable;
				try
				{
					result = await request();
				}
				catch (Exception)
				{
					result = SystemNotificationAccessStatus.Unavailable;
				}
				if (result == SystemNotificationAccessStatus.Allowed)
				{
					Update(current => current with { WindowsNotificationMirror = true });
					RefreshSettingsWindow();
					// The app list fills in after the forced poll that follows authorization.
					await Task.Delay(900);
					RefreshSettingsWindow();
					return;
				}
				allow.IsEnabled = true;
				status.Text = GlimbarLocalization.Translate(WindowsNotificationAccessStatusText(result));
				if (result == SystemNotificationAccessStatus.Denied &&
					ShowBlockingMessageDialog("Windows notifications",
						"Glimbar cannot read Windows notifications right now. Allow notification access for Glimbar in Windows Settings.",
						"Open Windows notification settings", "OK", false))
				{
					OpenWindowsNotificationSettings();
				}
			};
			rows.Add(BuildSettingRow(Labels.WindowsNotificationMirror, allow, true, status));
		}

		if (!allowed)
		{
			Button openSettings = CreateTextButton("Open Windows notification settings");
			openSettings.Click += (_, _) => OpenWindowsNotificationSettings();
			rows.Add(BuildSettingRow(Labels.WindowsNotificationAccess, openSettings, true));
		}

		takeover = new ToggleSwitch(settings.WindowsNotificationTakeover, _themeService.ToggleTheme)
		{
			VerticalAlignment = VerticalAlignment.Center,
			IsEnabled = allowed && settings.WindowsNotificationMirror && focusAssistAvailable
		};
		takeover.Toggled += enabled => Update(current => current with { WindowsNotificationTakeover = enabled });
		rows.Add(BuildSettingRow(Labels.WindowsNotificationTakeover, takeover, allowed && settings.WindowsNotificationMirror && focusAssistAvailable));

		hideBody = new ToggleSwitch(settings.WindowsNotificationHideBody, _themeService.ToggleTheme)
		{
			VerticalAlignment = VerticalAlignment.Center,
			IsEnabled = allowed
		};
		hideBody.Toggled += enabled => Update(current => current with { WindowsNotificationHideBody = enabled });
		rows.Add(BuildSettingRow(Labels.WindowsNotificationHideBody, hideBody, allowed));

		ToggleSwitch flashAlerts = new ToggleSwitch(settings.TaskbarFlashAlerts, _themeService.ToggleTheme)
		{
			VerticalAlignment = VerticalAlignment.Center
		};
		flashAlerts.Toggled += enabled => Update(current => current with { TaskbarFlashAlerts = enabled });
		rows.Add(BuildSettingRow(Labels.TaskbarFlashAlerts, flashAlerts, true));

		IReadOnlyList<SystemNotificationApp> discovered = context.WindowsNotificationApps?.Invoke() ?? Array.Empty<SystemNotificationApp>();
		// Taskbar-flash alerts work without notification permission, so their apps must always be blockable here.
		var flashApps = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "wechat", "wecom", "feishu", "dingtalk" };
		var known = new List<SystemNotificationApp>(discovered)
		{
			new("wechat", "WeChat"), new("wecom", "WeCom"), new("feishu", "Feishu"), new("dingtalk", "DingTalk")
		};
		IReadOnlyList<SystemNotificationApp> apps = SystemNotificationApps.Merge(known, settings.WindowsNotificationBlockedApps);
		if (apps.Count == 0)
		{
			rows.Add(BuildSettingRow(Labels.WindowsNotificationNoApps, new Border { Width = 0.0 }));
			return rows.ToArray();
		}
		rows.Add(BuildSettingRow(Labels.WindowsNotificationApps, new Border { Width = 0.0 }));
		foreach (SystemNotificationApp app in apps)
		{
			string appId = app.AppUserModelId;
			string appLabel = app.DisplayName.Length > 0 ? app.DisplayName : app.AppUserModelId;
			bool blocked = SystemNotificationApps.IsBlocked(settings.WindowsNotificationBlockedApps, appId);
			string detail = flashApps.Contains(appId) ? GlimbarLocalization.Translate("New-message alert") : appId;
			ToggleSwitch appToggle = new ToggleSwitch(!blocked, _themeService.ToggleTheme)
			{
				VerticalAlignment = VerticalAlignment.Center
			};
			appToggle.Toggled += enabled => Update(current => current with
			{
				WindowsNotificationBlockedApps = SystemNotificationApps.SetBlocked(current.WindowsNotificationBlockedApps, appId, !enabled)
			});
			rows.Add(BuildSettingRow(appLabel, detail, appToggle));
		}
		return rows.ToArray();
	}

	private static string WindowsNotificationAccessStatusText(SystemNotificationAccessStatus status) => status switch
	{
		SystemNotificationAccessStatus.Allowed => "Allowed in Windows",
		SystemNotificationAccessStatus.Denied => "Not allowed — turn it on in Windows Settings",
		SystemNotificationAccessStatus.Unspecified => "Not allowed yet",
		_ => "Unavailable on this PC"
	};

	private static void OpenWindowsNotificationSettings()
	{
		try
		{
			Process? started = Process.Start(new ProcessStartInfo("ms-settings:notifications")
			{
				UseShellExecute = true
			});
			started?.Dispose();
		}
		catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
		{
			AppLogger.Log("Could not open Windows notification settings: " + exception.Message);
		}
	}
}
