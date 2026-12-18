using System;
using System.Windows;
using System.Windows.Controls;
using Glimbar.App;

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
			SlotCaption.Text = GetLauncherSlotCaption(appPath);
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
}
