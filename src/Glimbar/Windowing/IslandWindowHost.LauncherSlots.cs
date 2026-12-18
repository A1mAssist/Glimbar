using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Glimbar.App;
using Glimbar.Services.Integrations;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public static void ShowAppSlotPicker(AppSettings settings, string prompt, Action<string> onSelected) =>
		_applicationPickerService.ShowAppSlotPicker(settings, prompt, onSelected);

	private static Grid BuildLauncherSlotRow(int slotIndex, string text, AppSettings settings, Action<string> onChanged)
	{
		var slotRow = new LauncherSlotRow
		{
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

	private static ImageSource? GetAppIcon(string appPath) => _windowIconService.GetAppIcon(appPath);

	internal static bool TryGetInstalledAppIcon(string appPath, out ImageSource? value) =>
		_windowIconService.TryGetInstalledAppIcon(appPath, out value);

	internal static ImageSource? GetFolderIcon() => _windowIconService.GetFolderIcon();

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
