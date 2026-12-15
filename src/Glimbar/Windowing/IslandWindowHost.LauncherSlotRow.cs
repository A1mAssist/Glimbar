using System;
using System.Windows;
using System.Windows.Controls;
using Glimbar.App;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed class LauncherSlotRow
	{
		public required Action<string> OnPathChanged;

		public required TextBlock SlotCaption;

		public required Button ClearButton;

		public required AppSettings PickerSettings;

		public int SlotIndex;

		internal void SetSlotPath(string appPath)
		{
			OnPathChanged(appPath);
			SlotCaption.Text = GetLauncherSlotCaption(appPath);
			SlotCaption.Foreground = ((appPath.Length == 0) ? _secondaryTextBrush : _primaryTextBrush);
			SlotCaption.ToolTip = appPath;
			ClearButton.Visibility = ((appPath.Length == 0) ? Visibility.Collapsed : Visibility.Visible);
		}

		internal void OnClearSlotClick(object sender, RoutedEventArgs e)
		{
			SetSlotPath("");
		}

		internal void ChooseSlotApp()
		{
			ShowAppSlotPicker(PickerSettings, $"Slot {SlotIndex + 1}", SetSlotPath);
		}
	}
}
