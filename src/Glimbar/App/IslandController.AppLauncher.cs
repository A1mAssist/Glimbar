using Glimbar.Windowing;
using Glimbar.Scene;
using Glimbar.Services.Integrations;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void LaunchPinnedApp(int index)
	{
		LaunchSlot slot = ((index < _pinnedAppLauncher.Slots.Count) ? _pinnedAppLauncher.Slots[index] : LaunchSlot.Empty);
		if (slot.IsEmpty)
		{
			AppLogger.Log($"Hotkey: launcher slot {index + 1} is empty");
		}
		else if (!PinnedAppLauncher.TryLaunch(slot))
		{
			_notifications.Show(GlimbarLocalization.Translate("Could not open"), slot.Label, null, 0f, NoticeGlyph.Warning);
		}
	}

	private void SetPinnedAppSlot(int index)
	{
		LaunchSlot slot = ((index < _pinnedAppLauncher.Slots.Count) ? _pinnedAppLauncher.Slots[index] : LaunchSlot.Empty);
		if (!slot.IsEmpty)
		{
			foreach (IslandWindow window in _islandWindows)
			{
				window.CloseUntilPointerLeaves();
			}
			if (!PinnedAppLauncher.TryLaunch(slot))
			{
				_notifications.Show(GlimbarLocalization.Translate("Could not open"), slot.Label, null, 0f, NoticeGlyph.Warning);
			}
			return;
		}
		foreach (IslandWindow window in _islandWindows)
		{
			window.CloseUntilPointerLeaves();
		}
		WindowServices.ApplicationPicker.ShowAppSlotPicker(_settings, GlimbarLocalization.TranslateFormat("Slot {0}", index + 1), (string selectedPath) =>
		{
			_pendingSettingsUpdates.Enqueue((AppSettings appSettings) =>
			{
				string[] launchApps = new string[6];
				for (int slotIndex = 0; slotIndex < launchApps.Length; slotIndex++)
				{
					launchApps[slotIndex] = ((slotIndex < appSettings.LaunchApps.Count) ? appSettings.LaunchApps[slotIndex] : "");
				}
				launchApps[index] = selectedPath;
				return appSettings with { LaunchApps = launchApps };
			});
			InvalidateIsland();
		});
	}
}
