using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Glimbar.App;
using Glimbar.Core.Notifications;
using Glimbar.Platform.Interop;
using Microsoft.Win32;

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
		bool canTakeOver = allowed && context.IsFocusAssistAvailable();
		bool trayCard = !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) && settings.CustomTaskbar
			&& settings.TaskbarPosition == "bottom" && settings.NotificationsPanel;
		var rows = new List<UIElement>();

		TextBlock status = CreateTextBlock(WindowsNotificationAccessStatusText(access), _secondaryTextBrush, 11.5);
		status.Margin = new Thickness(0.0, 3.0, 0.0, 0.0);
		var takeover = BuildToggleRow(Labels.WindowsNotificationTakeover, settings.WindowsNotificationTakeover,
			Toggle((state, enabled) => state with { WindowsNotificationTakeover = enabled }));
		var hideBody = BuildToggleRow(Labels.WindowsNotificationHideBody, settings.WindowsNotificationHideBody,
			Toggle((state, enabled) => state with { WindowsNotificationHideBody = enabled }));
		void RefreshRows(bool mirror)
		{
			SetElementEnabled(takeover, canTakeOver && mirror);
			SetElementEnabled(hideBody, allowed && (mirror || trayCard));
		}
		RefreshRows(settings.WindowsNotificationMirror);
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
					SetToggleChecked(takeover, false);
				RefreshRows(enabled);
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

		rows.Add(takeover);
		rows.Add(hideBody);
		rows.Add(BuildToggleRow(Labels.WindowsNotificationEvents, settings.WindowsNotificationEvents,
			Toggle((state, enabled) => state with { WindowsNotificationEvents = enabled })));
		rows.Add(BuildToggleRow(Labels.TaskbarFlashAlerts, settings.TaskbarFlashAlerts,
			Toggle((state, enabled) => state with { TaskbarFlashAlerts = enabled })));

		var appRows = new StackPanel();
		appRows.Loaded += (_, _) =>
		{
			var discovered = context.WindowsNotificationApps?.Invoke() ?? [];
			var blocked = Latest.WindowsNotificationBlockedApps;
			_uiThreadService.RunOnDedicatedThread(appRows.Dispatcher,
				() => AvailableNotificationApps(discovered, blocked, InstalledAppCatalog.GetInstalledApps(),
					ProcessSnapshot.ReadProcessTable().Values.Select(p => p.Exe)),
				apps =>
				{
					if (!appRows.IsLoaded) return;
					RebuildSearchableRows(appRows, status, () => appRows.Children.Add(BuildNotificationAppList(apps)));
				}, "Notification apps");
		};
		rows.Add(appRows);
		return rows.ToArray();
	}

	private static readonly TaskbarFlashApp[] FlashAlertApps =
		[TaskbarFlashApp.WeChat, TaskbarFlashApp.QQ, TaskbarFlashApp.WeCom, TaskbarFlashApp.Feishu, TaskbarFlashApp.DingTalk];

	internal static IReadOnlyList<SystemNotificationApp> AvailableNotificationApps(IReadOnlyList<SystemNotificationApp> discovered,
		IReadOnlyList<string> blocked, IEnumerable<InstalledApp> installed, IEnumerable<string> running)
	{
		var present = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		void Add(string id, string name)
		{
			present.TryAdd(id, name);
			if (id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
				present.TryAdd(Path.GetFileNameWithoutExtension(id), name);
		}
		foreach (var app in installed)
		{
			Add(app.Name, app.Name);
			Add(InstalledAppCatalog.IsAppsFolderPath(app.ShellPath) ? app.ShellPath[InstalledAppCatalog.AppsFolderPrefix.Length..] : app.ShellPath, app.Name);
		}
		foreach (string exe in running) Add(exe, Path.GetFileNameWithoutExtension(exe));

		var known = new List<SystemNotificationApp>(discovered);
		foreach (var app in FlashAlertApps)
		{
			string name = TaskbarFlashApps.DisplayNameKey(app);
			if (!present.ContainsKey(GlimbarLocalization.Translate(name)) && !TaskbarFlashApps.ProcessNames(app).Any(present.ContainsKey))
				continue;
			string id = TaskbarFlashApps.IdentityKey(app);
			present[id] = name;
			known.Add(new SystemNotificationApp(id, name));
		}
		var visible = new List<SystemNotificationApp>();
		foreach (var app in SystemNotificationApps.Merge(known, blocked))
		{
			string id = app.AppUserModelId;
			if (present.TryGetValue(id, out var name))
				visible.Add(app.DisplayName == id ? app with { DisplayName = name } : app);
			else if (present.ContainsKey(app.DisplayName))
				visible.Add(app);
			else if (Guid.TryParse(id, out var guid) && RegisteredNotificationName(guid) is { } registered && present.ContainsKey(registered))
				visible.Add(app with { DisplayName = registered });
		}
		return visible;
	}

	// A saved Windows App SDK notification ID can be a GUID, unrelated to the app's Start menu entry.
	private static string? RegisteredNotificationName(Guid id)
	{
		try
		{
			return Registry.GetValue($@"HKEY_CURRENT_USER\Software\Classes\AppUserModelId\{id:B}", "DisplayName", null) as string;
		}
		catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException)
		{
			return null;
		}
	}

	private UIElement BuildNotificationAppList(IReadOnlyList<SystemNotificationApp> apps)
	{
		if (apps.Count == 0)
			return BuildSettingRow(Labels.WindowsNotificationNoApps, new Border { Width = 0.0 });
		var rows = new List<UIElement> { BuildSettingRow(Labels.WindowsNotificationApps, new Border { Width = 0.0 }) };
		foreach (SystemNotificationApp app in apps)
		{
			string appId = app.AppUserModelId;
			bool blocked = SystemNotificationApps.IsBlocked(Latest.WindowsNotificationBlockedApps, appId);
			bool flash = FlashAlertApps.Any(kind => TaskbarFlashApps.IdentityKey(kind).Equals(appId, StringComparison.OrdinalIgnoreCase));
			rows.Add(BuildToggleRow(new SettingText(app.DisplayName, flash ? "New-message alert" : appId), !blocked, Toggle((current, enabled) => current with
			{
				WindowsNotificationBlockedApps = SystemNotificationApps.SetBlocked(current.WindowsNotificationBlockedApps, appId, !enabled)
			})));
		}
		var section = BuildSettingsSection(rows.ToArray());
		section.BorderThickness = new Thickness(0);
		return section;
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
