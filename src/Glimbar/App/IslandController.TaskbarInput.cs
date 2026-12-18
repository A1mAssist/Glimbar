using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Windowing;
using Glimbar.Core.Taskbar;
using Glimbar.Taskbar;
using Glimbar.Shell.Taskbar;
using Glimbar.Platform.Interop;
using SkiaSharp;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private IEnumerable<TaskWindow> EnumerateTaskWindows()
	{
		return (_taskbarScene?.Apps ?? Array.Empty<TaskbarApp>()).Concat(_taskbarScenesByOverlay.Values.SelectMany((TaskbarScene taskbarScene) => taskbarScene.Apps)).SelectMany((TaskbarApp taskbarApp) => taskbarApp.Windows);
	}

	internal static bool InputClickTogglesMode(global::Glimbar.Core.Common.LanguageTag.LanguageTagValue? input,
		float clickX, float slotMidX)
	{
		if (input is not { IsCompact: true } value)
		{
			return false;
		}
		// Pinyin shows two glyphs: the mode glyph toggles Chinese/English, while the
		// IME glyph switches keyboards. Other compact labels are a single mode glyph.
		return value.InputMethod != "拼" || clickX < slotMidX;
	}

	internal static bool SlotUsesNativeRightClick(TaskbarSlotKind kind)
	{
		return kind is TaskbarSlotKind.Quick or TaskbarSlotKind.Input;
	}

	private void HandleTaskbarClick(TaskbarPress press)
	{
		TaskbarScene? scene = ActiveTaskbarScene;
		if (scene is null)
		{
			return;
		}
		TaskbarSlot slot = press.Slot;
		if (slot.Kind != TaskbarSlotKind.Start)
		{
			_pendingStartLaunch = null;
		}
		if (slot.Kind == TaskbarSlotKind.Tray)
		{
			HandleTaskbarThumbnailClick(scene, slot.Index, press);
		}
		else
		{
			if (press.Down)
			{
				return;
			}
			if (press.Button == TaskbarButton.Right && !SlotUsesNativeRightClick(slot.Kind))
			{
				HandleTaskbarSlotContextMenu(scene, slot, press.Point);
				return;
			}
			switch (slot.Kind)
			{
				case TaskbarSlotKind.Start:
					OpenStartMenu();
					break;
				case TaskbarSlotKind.App:
					if (slot.Index < scene.Apps.Count)
					{
						HandleTaskbarAppHover(scene.Apps[slot.Index]);
					}
					break;
				case TaskbarSlotKind.Extra:
					if (slot.Index == 0)
					{
						_mediaSession.TogglePlayPause();
						EnsureTaskbarShellHost();
					}
					else
					{
						_focus.Toggle();
						EnsureTaskbarShellHost();
					}
					break;
				case TaskbarSlotKind.TrayMore:
					_taskbarFlyouts.ShowTrayIconFlyout(scene, press);
					break;
				case TaskbarSlotKind.AppsMore:
					_taskbarFlyouts.ShowAppIconFlyout(scene, press);
					break;
				case TaskbarSlotKind.Quick:
					_quickSettings.HandleQuickSettingsClick(scene, press);
					break;
				case TaskbarSlotKind.Clock:
				case TaskbarSlotKind.Bell:
					_taskbarFlyouts.BeginNotificationCenterPlacement(ActiveTaskbarOverlay, press.SlotOnScreen);
					ShellPanelLauncher.OpenNotificationCenter();
					break;
				case TaskbarSlotKind.Input:
					if (press.Button == TaskbarButton.Right)
						ShowInputIndicatorContextMenu(press.Point);
					else
						_quickSettings.CycleKeyboardLayout(InputClickTogglesMode(scene.Input, press.Point.X, press.SlotOnScreen.MidX));
					break;
				case TaskbarSlotKind.Desktop:
					TaskbarDesktopMinimizer.MinimizeFullscreenWindows(EnumerateTaskWindows());
					break;
				case TaskbarSlotKind.Divider:
				case TaskbarSlotKind.Tray:
					break;
			}
		}
	}

	private void ShowInputIndicatorContextMenu(SKPointI clickPoint)
	{
		const int languagePreferences = 1;
		ShowTaskbarPopupMenu(
		[
			new TrayMenuItem(languagePreferences, GlimbarLocalization.Translate("Language preferences"))
		], command =>
		{
			if (command == languagePreferences)
				TaskbarShellHost.StartApp("ms-settings:regionlanguage");
		}, new PixelPoint { X = clickPoint.X, Y = clickPoint.Y });
	}

	private void ActivateTaskbarSlot(TaskbarOverlayController bar, TaskbarSlot slot)
	{
		TaskbarScene? scene = GetTaskbarScene(bar);
		if (scene is null)
		{
			return;
		}
		switch (slot.Kind)
		{
			case TaskbarSlotKind.App:
				if (slot.Index >= 0 && slot.Index < scene.Apps.Count)
				{
					nint? activationTarget = global::Glimbar.Core.Taskbar.Model.TrayAppResolver.GetActivationTargetIfInactive(scene.Apps[slot.Index]);
					if (activationTarget.HasValue)
					{
						nint targetWindow = activationTarget.GetValueOrDefault();
						AppLogger.Log("Taskbar: a drag held over " + scene.Apps[slot.Index].Name + ": its window comes forward");
						TaskbarActivator.ActivateWindow(targetWindow);
					}
				}
				break;
			case TaskbarSlotKind.Desktop:
				AppLogger.Log("Taskbar: a drag held over the desktop button: the desktop shows");
				TaskbarDesktopMinimizer.MinimizeFullscreenWindows(EnumerateTaskWindows());
				break;
		}
	}

	private bool IsTaskbarAppRunning(TaskbarOverlayController bar, TaskbarSlot slot)
	{
		if (slot.Kind == TaskbarSlotKind.App)
		{
			TaskbarScene? scene = GetTaskbarScene(bar);
			if (scene is not null && slot.Index >= 0 && slot.Index < scene.Apps.Count)
			{
				return scene.Apps[slot.Index].IsPinned;
			}
		}
		return false;
	}

	private TaskbarScene? GetTaskbarScene(TaskbarOverlayController? bar)
	{
		if (bar == null || !_taskbarScenesByOverlay.TryGetValue(bar, out TaskbarScene? value))
		{
			return _taskbarScene;
		}
		return value;
	}

	private nint GetTaskbarWindowHandle()
	{
		return ActiveTaskbarOverlay?.GetMonitorHandle() ?? 0;
	}

	private void ReorderTaskbarPins(int from, int toIndex)
	{
		TaskbarScene? scene = ActiveTaskbarScene;
		if (scene is null)
		{
			return;
		}
		string[] pinnedKeys = (from app in scene.Apps
							   where app.IsPinned
							   select app.AppKey).ToArray();
		if (from < pinnedKeys.Length && toIndex < pinnedKeys.Length)
		{
			IReadOnlyList<string> reorderedKeys = global::Glimbar.Core.Taskbar.Model.TaskbarSlotSorter.MoveItem(pinnedKeys, from, toIndex);
			AppLogger.Log($"Taskbar: pin {(from app in scene.Apps
										   where app.IsPinned
										   select app).ElementAt(from).Name} moved from place {from + 1} to {toIndex + 1}");
			MutateTaskbarPins((IReadOnlyList<TaskbarPin> pins) => global::Glimbar.Core.Taskbar.Model.TaskbarSlotSorter.OrderByKeySequence(pins, TaskbarPinStore.GetFirstPinnedAppKey, reorderedKeys));
			EnsureTaskbarShellHost();
		}
	}

	private void UnpinTaskbarSlot(TaskbarSlot slot)
	{
		TaskbarScene? scene = ActiveTaskbarScene;
		if (scene is not null && slot.Kind == TaskbarSlotKind.App && slot.Index >= 0 && slot.Index < scene.Apps.Count)
		{
			TaskbarApp app = scene.Apps[slot.Index];
			if (app.IsPinned)
			{
				AppLogger.Log("Taskbar: pin " + app.Name + " dragged off the bar: unpinned");
				PinOrUnpinTaskbarApp(app, null);
				EnsureTaskbarShellHost();
			}
		}
	}

	private void PinDroppedTaskbarApps(IReadOnlyList<string> paths, int insertionIndex)
	{
		string[] pinnedKeys = ActiveTaskbarScene?.Apps.Where((TaskbarApp app) => app.IsPinned).Select((TaskbarApp app) => app.AppKey)
			.ToArray() ?? Array.Empty<string>();
		string? insertBefore = ((insertionIndex >= 0 && insertionIndex < pinnedKeys.Length) ? pinnedKeys[insertionIndex] : null);
		TaskbarPin[] droppedPins = paths.Select(TaskbarPinStore.CreatePin).OfType<TaskbarPin>().ToArray();
		if (droppedPins.Length != 0)
		{
			AppLogger.Log($"Taskbar: {droppedPins.Length} app(s) dropped on the bar to pin, at place {insertionIndex + 1} ({string.Join(", ", droppedPins.Select((TaskbarPin taskbarPin) => taskbarPin.Name))})");
			MutateTaskbarPins((IReadOnlyList<TaskbarPin> pins) => global::Glimbar.Core.Common.TaskbarItemLayout.MergeUnique(pins, droppedPins, insertBefore, GetTaskbarPinName));
		}
	}

	private static string GetTaskbarPinName(TaskbarPin pin)
	{
		string text = TaskbarPinStore.GetFirstPinnedAppKey(pin);
		if (text == null || text.Length <= 0)
		{
			return pin.Path;
		}
		return text;
	}
}
