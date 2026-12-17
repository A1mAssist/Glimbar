using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Protocol;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private const string NotificationPackageHint = "Mirroring notifications requires a Windows package identity.";

	private sealed partial class GeneralSettingsPage
	{
		private void BuildNotificationAndClipboardSettings()
		{
			var panel = GetOrCreatePanel("Panels");
			panel.Children.Add(CreateSectionHeading("Notifications"));
			bool available = Context.IsPackaged && Context.NotificationsAllowed;
			var duration = BuildSliderRow(Labels.NotificationTime,
				ColumnCountClamp.ClampNotificationSeconds(Current.NotificationSeconds), ColumnCountClamp.MinNotificationSeconds, ColumnCountClamp.MaxNotificationSeconds,
				seconds => Update(current => current with { NotificationSeconds = seconds }), " s");
			SetElementEnabled(duration, available && Current.MirrorNotifications);
			TextBlock durationNote = AddRowNote(duration,
				"Turn on Mirror notifications to set how long they stay.", !(available && Current.MirrorNotifications));
			SetSettingHelp(duration, available && Current.MirrorNotifications ? null
				: available ? "Turn on Mirror notifications to set how long they stay."
				: Labels.MirrorNotifications(Context).Description);
			panel.Children.Add(BuildSettingsSection(
				BuildToggleRow(Labels.MirrorNotifications(Context), available && Current.MirrorNotifications, enabled =>
				{
					Update(current => current with { MirrorNotifications = enabled });
					SetElementEnabled(duration, available && enabled);
					durationNote.Visibility = available && enabled ? Visibility.Collapsed : Visibility.Visible;
					SetSettingHelp(duration, available && enabled ? null
						: available ? "Turn on Mirror notifications to set how long they stay."
						: Labels.MirrorNotifications(Context).Description);
					return enabled;
				}, available),
				duration,
				BuildSettingRow(Labels.OnlyInTheIsland,
					CreateTextButton("Open Windows settings", () => OpenUrl("ms-settings:notifications")), true),
				BuildToggleRow(Labels.NotificationsTab,
					Current.NotificationsPanel, Toggle((state, enabled) => state with { NotificationsPanel = enabled })),
				BuildToggleRow(Labels.ClockTimes,
					Current.NoticeClockTime, Toggle((state, enabled) => state with { NoticeClockTime = enabled }))));
			BuildClipboardSettings();
		}

		private void BuildClipboardSettings()
		{
			var panel = GetOrCreatePanel("Panels");
			panel.Children.Add(CreateSectionHeading("Files and clipboard"));
			Button clearClipboard = CreateTextButton("Clear");
			clearClipboard.IsEnabled = Context.ClearClipboardHistory != null;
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
					choice => Update(current => current with { PowerRow = choice }))));
		}

		private void BuildLauncherSettings()
		{
			var panel = GetOrCreatePanel("Panels");
			panel.Children.Add(CreateSectionHeading("Launcher"));
			panel.Children.Add(BuildSettingsSection(
				BuildToggleRow(Labels.LauncherTab,
					Current.LauncherPanel, Toggle((state, enabled) => state with { LauncherPanel = enabled }))));
			panel.Children.Add(CreateTextBlock("Six slots: pick any app from your Start menu, or a file, folder or shortcut. An empty slot in the card opens the same list.",
				_secondaryTextBrush, 11.5));
			UIElement[] slots = Enumerable.Range(0, 6).Select(index => BuildLauncherSlotRow(index,
				Current.LaunchApps.ElementAtOrDefault(index) ?? "", Current,
				choice => Update(current => current with { LaunchApps = ReplaceListItem(current.LaunchApps, index, choice) }))).ToArray();
			panel.Children.Add(BuildSettingsSection(slots));
		}
	}
}
