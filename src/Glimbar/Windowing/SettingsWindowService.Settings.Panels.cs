using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Proxy;
using Glimbar.Core.Protocol;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
		private void BuildCallSettings()
		{
			var calls = GetOrCreatePanel("Panels");
			calls.Children.Add(CreateSectionHeading("Calls"));
			calls.Children.Add(BuildSettingsSection(
				BuildToggleRow(Labels.CallTimer,
					Current.ShowCallActivity, Toggle((state, enabled) => state with { ShowCallActivity = enabled })),
				BuildToggleRow(Labels.MicrophoneHUD,
					Current.ShowMicHud, Toggle((state, enabled) => state with { ShowMicHud = enabled })),
				BuildToggleRow(Labels.CallTab,
					Current.CameraEnabled, Toggle((state, enabled) => state with { CameraEnabled = enabled })),
				BuildToggleRow(Labels.MeetingClock,
					Current.MeetingCountdown, Toggle((state, enabled) => state with { MeetingCountdown = enabled }))));
		}

		private void BuildNotificationSettings()
		{
			var panel = GetOrCreatePanel("Notifications");
			panel.Children.Add(CreateSectionHeading("On the island"));
			UIElement[] screenOptions = Context.MonitorCount > 1
				? [BuildToggleRow(Labels.SmartNotificationScreens, Current.SmartNotificationScreens,
					Toggle((state, enabled) => state with { SmartNotificationScreens = enabled }))]
				: [];
			panel.Children.Add(BuildSettingsSection([
				BuildToggleRow(Labels.NotificationsTab,
					Current.NotificationsPanel, Toggle((state, enabled) => state with { NotificationsPanel = enabled })),
				BuildToggleRow(Labels.ClockTimes,
					Current.NoticeClockTime, Toggle((state, enabled) => state with { NoticeClockTime = enabled })),
				BuildToggleRow(Labels.NotificationsInFullscreen,
					Current.NotificationsInFullscreen, Toggle((state, enabled) => state with { NotificationsInFullscreen = enabled })),
				BuildToggleRow(Labels.NotificationsInGames,
					Current.NotificationsInGames, Toggle((state, enabled) => state with { NotificationsInGames = enabled })),
				.. screenOptions,
				BuildToggleRow(Labels.FullscreenNotificationSummary, Current.FullscreenNotificationSummary,
					Toggle((state, enabled) => state with { FullscreenNotificationSummary = enabled })),
				BuildToggleRow(Labels.NotificationMuteMenu, Current.NotificationMuteMenu,
					Toggle((state, enabled) => state with { NotificationMuteMenu = enabled }))]));
			BuildWindowsNotificationSettings(panel);
		}

		private void BuildClipboardSettings()
		{
			var panel = GetOrCreatePanel("Panels");
			panel.Children.Add(CreateSectionHeading("Files and clipboard"));
			Button clearClipboard = CreateTextButton("Clear");
			clearClipboard.Click += (_, _) =>
			{
				if (!ShowBlockingMessageDialog("Clear clipboard history?",
					"This removes every saved clipboard item, including pinned items. Your current clipboard is not changed.",
					"Clear history", "Cancel"))
					return;
				Context.ClearClipboardHistory?.Invoke();
				ShowSaveButtonConfirmation(clearClipboard, "Cleared");
			};
			panel.Children.Add(BuildSettingsSection(
				BuildToggleRow(Labels.FilesTab,
					Current.ShelfEnabled, Toggle((state, enabled) => state with { ShelfEnabled = enabled })),
				BuildToggleRow(Labels.RememberPinnedShelfItems, Current.RememberPinnedShelfItems,
					Toggle((state, enabled) => state with { RememberPinnedShelfItems = enabled,
						PinnedShelfPaths = enabled ? state.PinnedShelfPaths : [] })),
				BuildToggleRow(Labels.SendToPhone,
					Current.PhoneShare, Toggle((state, enabled) => state with { PhoneShare = enabled })),
				BuildToggleRow(Labels.CopiedTextOnThePhone,
					Current.PhoneShareCopiedText, Toggle((state, enabled) => state with { PhoneShareCopiedText = enabled })),
				BuildToggleRow(Labels.ClipboardHistory,
					Current.ClipboardEnabled, Toggle((state, enabled) => state with { ClipboardEnabled = enabled })),
				BuildSettingRow(Labels.ClearClipboardHistory, clearClipboard, Context.ClearClipboardHistory != null),
				BuildToggleRow(Labels.CopyNotice,
					Current.ClipboardCopiedPeek, Toggle((state, enabled) => state with { ClipboardCopiedPeek = enabled })),
				BuildOptionRow(Labels.ClipboardLayout,
					[("cards", "Cards"), ("list", "List")], Current.ClipboardList ? "list" : "cards",
					choice => Update(current => current with { ClipboardList = choice == "list" })),
				BuildNumberFieldRow(Labels.EntriesToKeep,
					Current.ClipboardHistorySize, 3, 50, value => Update(current => current with { ClipboardHistorySize = value })),
				BuildNumberFieldRow(Labels.HoursToKeepThem,
					Current.ClipboardKeepHours, 1, 720, value => Update(current => current with { ClipboardKeepHours = value }))));
			panel.Children.Add(CreateSectionHeading("Snippets"));
			panel.Children.Add(BuildSnippetsEditor(() => Latest.Snippets, items => Update(current => current with { Snippets = items })));
		}

		private void BuildControlsSettings()
		{
			var panel = GetOrCreatePanel("Panels");
			panel.Children.Add(CreateSectionHeading("Controls"));
			panel.Children.Add(BuildSettingsSection(
				BuildToggleRow(Labels.ControlsTab,
					Current.ControlsPanel, Toggle((state, enabled) => state with { ControlsPanel = enabled })),
				_powerPlanRow = BuildOptionRow(Labels.PowerButtons,
					[("auto", "Automatic"), ("modes", "Power modes"), ("plans", "Power plans")], PowerPlanSettings.NormalizeMode(Current.PowerRow),
					choice => Update(current => current with { PowerRow = choice }), optionHelp: Labels.PowerButtonsOptionHelp)));
		}

		private void BuildLauncherSettings()
		{
			var panel = GetOrCreatePanel("Panels");
			panel.Children.Add(CreateSectionHeading("Launcher"));
			panel.Children.Add(BuildSettingsSection(
				BuildToggleRow(Labels.LauncherTab,
					Current.LauncherPanel, Toggle((state, enabled) => state with { LauncherPanel = enabled }))));
			UIElement[] slots = Enumerable.Range(0, 6).Select(index => BuildLauncherSlotRow(index,
				Current.LaunchApps.ElementAtOrDefault(index) ?? "", Current,
				choice => Update(current => current with { LaunchApps = ReplaceListItem(current.LaunchApps, index, choice) }))).ToArray();
			panel.Children.Add(BuildSettingsSection(slots));
		}

		private void BuildProxySettings()
		{
			var panel = GetOrCreatePanel("Panels");
			panel.Children.Add(CreateSectionHeading("Proxy"));
			panel.Children.Add(BuildSettingsSection(
				BuildToggleRow(Labels.ProxyTab,
					Current.ProxyPanel, Toggle((state, enabled) => state with { ProxyPanel = enabled })),
				BuildTextFieldRow(Labels.ProxyController,
					Current.ProxyController,
					value => Update(current => current with { ProxyController = value }),
					normalize: value => value.Length == 0 ? "" : ProxyConfigParser.NormalizeControllerAddress(value)),
				BuildPasswordRow(Labels.ProxySecret,
					DpapiStringProtector.Unprotect(Current.ProxySecretProtected),
					value => Update(current => current with { ProxySecretProtected = DpapiStringProtector.Protect(value) }))));
		}
}
