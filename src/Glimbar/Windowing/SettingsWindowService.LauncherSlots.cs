using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using Glimbar.App;
using Glimbar.Services.Integrations;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private sealed class LauncherSlotRow
	{
		internal required SettingsWindowService Owner;

		public required Action<string> OnPathChanged;

		public required TextBlock SlotCaption;

		public required Button ClearButton;

		public required AppSettings PickerSettings;

		public int SlotIndex;

		internal void SetSlotPath(string appPath)
		{
			OnPathChanged(appPath);
			ColorEmojiText.SetText(SlotCaption, GetLauncherSlotCaption(appPath));
			SlotCaption.Foreground = ((appPath.Length == 0) ? Owner._secondaryTextBrush : Owner._primaryTextBrush);
			SlotCaption.ToolTip = appPath;
			ClearButton.Visibility = ((appPath.Length == 0) ? Visibility.Collapsed : Visibility.Visible);
		}

		internal void OnClearSlotClick(object sender, RoutedEventArgs e)
		{
			SetSlotPath("");
		}

		internal void ChooseSlotApp()
		{
			Owner._applicationPickerService.ShowAppSlotPicker(PickerSettings, $"Slot {SlotIndex + 1}", SetSlotPath);
		}
	}

	private Grid BuildLauncherSlotRow(int slotIndex, string text, AppSettings settings, Action<string> onChanged)
	{
		var slotRow = new LauncherSlotRow
		{
			Owner = this,
			OnPathChanged = onChanged,
			PickerSettings = settings,
			SlotIndex = slotIndex,
			SlotCaption = CreateTextBlock(GetLauncherSlotCaption(text), (text.Length == 0) ? _secondaryTextBrush : _primaryTextBrush, 12.5),
			ClearButton = CreateTextButton("Clear")
		};
		slotRow.SlotCaption.VerticalAlignment = VerticalAlignment.Center;
		slotRow.SlotCaption.Margin = new Thickness(0.0, 0.0, 10.0, 0.0);
		slotRow.SlotCaption.MaxWidth = 170.0;
		slotRow.SlotCaption.TextWrapping = TextWrapping.NoWrap;
		slotRow.SlotCaption.TextTrimming = TextTrimming.CharacterEllipsis;
		slotRow.SlotCaption.ToolTip = text;
		slotRow.ClearButton.Margin = new Thickness(6.0, 0.0, 0.0, 0.0);
		slotRow.ClearButton.Visibility = ((text.Length == 0) ? Visibility.Collapsed : Visibility.Visible);
		slotRow.ClearButton.Click += slotRow.OnClearSlotClick;
		Button choose = CreateTextButton("Choose app", slotRow.ChooseSlotApp);
		DockPanel.SetDock(slotRow.ClearButton, Dock.Right);
		DockPanel.SetDock(choose, Dock.Right);
		var controls = new DockPanel
		{
			VerticalAlignment = VerticalAlignment.Center,
			Children = { slotRow.ClearButton, choose, slotRow.SlotCaption }
		};
		return BuildSettingRow(GlimbarLocalization.TranslateFormat("Slot {0}", slotRow.SlotIndex + 1), "", controls, true);
	}

	private static IReadOnlyList<string> ReplaceListItem(IReadOnlyList<string> items, int index, string value)
	{
		string[] slots = new string[6];
		for (int slotIndex = 0; slotIndex < slots.Length; slotIndex++)
		{
			slots[slotIndex] = ((slotIndex < items.Count) ? items[slotIndex] : "");
		}
		slots[index] = value;
		return slots;
	}

	internal static string GetLauncherSlotCaption(string appPath)
	{
		if (appPath.Length != 0)
		{
			return PinnedAppLauncher.GetAppLabel(appPath);
		}
		return GlimbarLocalization.Translate("Empty");
	}
}
