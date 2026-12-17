using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Windows.Input;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Windowing;
using Glimbar.Core.Taskbar;
using SkiaSharp;
using Glimbar.Shell.Taskbar;
using Glimbar.Services.Integrations;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Graphics;
using Glimbar.Taskbar;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private const int QuickMenuPrimary = 1, QuickMenuSecondary = 2;

	private static bool IsWindowUnderCursor(nint window)
	{
		if (Win32NativeApi.GetCursorPos(out PixelPoint cursorPosition))
		{
			return Win32NativeApi.MonitorFromPoint(cursorPosition, 2u) == window;
		}
		return false;
	}

	private void CycleKeyboardLayout(bool modeClicked)
	{
		nint foregroundWindow = TaskbarActivator.GetForeignForegroundWindow();
		if (foregroundWindow == 0)
			foregroundWindow = ActiveTaskbarOverlay?.LastPolledForegroundWindow ?? 0;
		EnsureTaskbarShellHost(foregroundWindow);
		long[] array = KeyboardLayoutService.GetLoadedLayouts();
		if (foregroundWindow != 0 && (modeClicked || array.Length == 1)
			&& LanguageTag.IsSimplifiedChineseLayout(KeyboardLayoutService.GetWindowLayout(foregroundWindow)))
		{
			if (KeyboardLayoutService.TryToggleChineseInputMode(foregroundWindow))
			{
				_keyboardLayoutCheckedAt = double.NegativeInfinity;
				_nextKeyboardLayoutsRefreshAt = double.NegativeInfinity;
			}
			return;
		}
		if (foregroundWindow != 0 && array.Length >= 2)
		{
			long currentLayoutId = KeyboardLayoutService.GetWindowLayout(foregroundWindow);
			long nextLayoutId = LanguageTag.NextId(array, currentLayoutId);
			bool requestSent = KeyboardLayoutService.TryRequestLayoutChange(foregroundWindow, nextLayoutId);
			_keyboardLayoutCheckedAt = double.NegativeInfinity;
			_nextKeyboardLayoutsRefreshAt = double.NegativeInfinity;
			AppLogger.Log($"Taskbar: input language 0x{currentLayoutId:X8} -> 0x{nextLayoutId:X8} for {TaskbarActivator.GetProcessName(foregroundWindow)}{(requestSent ? "" : " (not sent)")}");
		}
	}

	private string? GetKeyboardLayoutName()
	{
		if (_keyboardLayoutId == 0L)
		{
			return null;
		}
		(long, string) cacheKey = (_keyboardLayoutId, GlimbarLocalization.CurrentLanguage.Code);
		if (_keyboardLayoutCache is { } cachedLayout && cachedLayout.Key == cacheKey)
		{
			return cachedLayout.Text;
		}
		string languageName;
		try
		{
			languageName = GetCultureDisplayName(CultureInfo.GetCultureInfo((int)(_keyboardLayoutId & 0xFFFF)));
		}
		catch (CultureNotFoundException)
		{
			languageName = GlimbarLocalization.Translate("Input language");
		}
		_keyboardLayoutCache = (cacheKey, languageName);
		return languageName;
	}

	private static string GetCultureDisplayName(CultureInfo culture)
	{
		CultureInfo currentUICulture = CultureInfo.CurrentUICulture;
		try
		{
			CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(GlimbarLocalization.CurrentLanguage.Code);
			return culture.DisplayName;
		}
		catch (CultureNotFoundException)
		{
			return culture.DisplayName;
		}
		finally
		{
			CultureInfo.CurrentUICulture = currentUICulture;
		}
	}

	private void EnsureTaskbarShellHost(nint? targetWindow = null)
	{
		nint? foregroundWindow = targetWindow ?? ActiveTaskbarOverlay?.LastPolledForegroundWindow;
		if (foregroundWindow.HasValue)
		{
			nint valueOrDefault = foregroundWindow.GetValueOrDefault();
			if (valueOrDefault != 0 && !TaskbarActivator.IsMinimized(valueOrDefault))
			{
				TaskbarActivator.ActivateWindow(valueOrDefault);
			}
		}
	}

	private void HandleQuickSettingsClick(TaskbarScene scene, TaskbarPress press)
	{
		bool rightButton = press.Button == TaskbarButton.Right;
		if (!ShouldSendQuickIconClick(QuickPartLayout.UsesLegacyFlyouts(QuickSettingsWindowsBuild), press.Button))
		{
			_quickSettingsWindowPlacer.BeginPlacement(ActiveTaskbarOverlay, press.SlotOnScreen);
			ShellPanelLauncher.OpenQuickSettings();
			return;
		}
		SKRectI slotBounds = press.SlotOnScreen;
		var (part, scale) = HitTestQuickPart(scene, press, ActiveTaskbarOverlay?.IsVertical() ?? false);
		QuickSlotGeometry geometry = TaskbarOverlayRenderer.GetQuickSlotGeometry();
		float glyphLeft = (float)slotBounds.Left + geometry.GetGlyphOffset((int)part) * scale;
		SKRectI glyphBounds = SKRectI.Round(new SKRect(glyphLeft, slotBounds.Top,
			glyphLeft + geometry.GetGlyphWidth((int)part) * scale, slotBounds.Bottom));
		if (rightButton)
		{
			ShowTaskbarPopupMenu(BuildQuickSettingsContextMenuItems(part),
				command => HandleQuickSettingsContextMenuCommand(part, command),
				new PixelPoint { X = press.Point.X, Y = press.Point.Y });
			return;
		}
		string settingsUri = QuickPartLayout.GetSettingsUri(part);
		TaskbarOverlayController? placementBar = ActiveTaskbarOverlay;
		SKRectI placementSlot = press.SlotOnScreen;
		_notificationCenterWindowPlacer.BeginPlacement(placementBar, placementSlot);
		AppLogger.Log($"Taskbar: legacy quick action {part} starts notification-centre placement");
		TaskbarActivator.AllowForegroundActivation();
		TaskbarShellHost? shellHost = _taskbarShellHost;
		Action openFallback = () =>
		{
			AppLogger.Log($"Taskbar: legacy quick action {part} fell back to {settingsUri} / Action Center");
			// The tray-click probe waits two seconds, so re-arm the placement before the fallback opens Action Center.
			PostToMainThread(() => _notificationCenterWindowPlacer.BeginPlacement(placementBar, placementSlot));
			ShellPanelLauncher.OpenPanelOrNotificationCenter(settingsUri);
		};
		if (shellHost != null)
		{
			shellHost.ClickQuickSettingsIcon(part, glyphBounds, MouseButton.Left, openFallback);
		}
		else
		{
			openFallback();
		}
	}

	internal static List<TrayMenuItem> BuildQuickSettingsContextMenuItems(QuickPart part)
	{
		return part switch
		{
			QuickPart.Network =>
			[
				new TrayMenuItem(QuickMenuPrimary, GlimbarLocalization.Translate("Network & internet settings")),
				TrayMenuItem.Separator,
				new TrayMenuItem(QuickMenuSecondary, GlimbarLocalization.Translate("Diagnose network problems"))
			],
			QuickPart.Volume =>
			[
				new TrayMenuItem(QuickMenuPrimary, GlimbarLocalization.Translate("Open volume mixer")),
				new TrayMenuItem(QuickMenuSecondary, GlimbarLocalization.Translate("Sound settings"))
			],
			_ =>
			[
				new TrayMenuItem(QuickMenuPrimary, GlimbarLocalization.Translate("Power & battery settings"))
			]
		};
	}

	private static void HandleQuickSettingsContextMenuCommand(QuickPart part, int command)
	{
		if (command == QuickMenuPrimary)
		{
			TaskbarShellHost.StartApp(QuickPartLayout.GetContextMenuUri(part));
			return;
		}
		if (part == QuickPart.Network && command == QuickMenuSecondary)
		{
			StartNetworkDiagnostics();
		}
		else if (part == QuickPart.Volume && command == QuickMenuSecondary)
		{
			TaskbarShellHost.StartApp(QuickPartLayout.GetSettingsUri(part));
		}
	}

	private static void StartNetworkDiagnostics()
	{
		try
		{
			ShellApplicationLauncher.LaunchWithExplorerFallback(new ProcessStartInfo("msdt.exe", "/id NetworkDiagnosticsNetworkAdapter")
			{
				UseShellExecute = true
			});
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: the network troubleshooter could not start: " + exception.Message);
			ShellPanelLauncher.OpenPanelOrNotificationCenter(QuickPartLayout.GetContextMenuUri(QuickPart.Network));
		}
	}

	internal static bool ShouldSendQuickIconClick(bool usesLegacyFlyouts, TaskbarButton button)
	{
		return usesLegacyFlyouts || button == TaskbarButton.Right;
	}

	private static (QuickPart Part, float Scale) HitTestQuickPart(TaskbarScene scene, TaskbarPress press, bool vertical)
	{
		SKRectI slotBounds = press.SlotOnScreen;
		int slotExtent = (vertical ? slotBounds.Height : slotBounds.Width);
		int pointerOffset = (vertical ? (press.Point.Y - slotBounds.Top) : (press.Point.X - slotBounds.Left));
		float scale = ((press.Slot.Width > 0f) ? ((float)slotExtent / press.Slot.Width) : 1f);
		return (Part: TaskbarOverlayRenderer.GetQuickSlotGeometry().HitTestPart((float)pointerOffset / scale, scene.Quick.HasBattery), Scale: scale);
	}

	private void HandleQuickVolumeWheel(TaskbarOverlayController bar, TaskbarPress press, int delta)
	{
		if (press.Slot.Kind != TaskbarSlotKind.Quick)
		{
			return;
		}
		TaskbarScene? scene = GetTaskbarScene(bar);
		if (scene is null)
		{
			return;
		}
		if (HitTestQuickPart(scene, press, bar.IsVertical()).Part != QuickPart.Volume)
		{
			_quickVolumeWheelRemainder = 0;
			return;
		}
		_quickVolumeWheelRemainder += delta;
		int wheelSteps = _quickVolumeWheelRemainder / 120;
		if (wheelSteps != 0)
		{
			_quickVolumeWheelRemainder -= wheelSteps * 120;
			VolumeSnapshot volume = _audioOutputService.VolumeSnapshot;
			float newLevel = QuickPartLayout.ApplyVolumeSteps(volume.Level, wheelSteps);
			if (TaskbarActivator.LoopDebugEnabled)
			{
				AppLogger.Log($"Taskbar: the wheel over the speaker, {wheelSteps} notch(es): {volume.Level:P0} -> {newLevel:P0}{((volume.Muted && wheelSteps > 0) ? ", unmuted" : "")}");
			}
			_audioOutputService.QueueVolumeChange(newLevel, wheelSteps > 0 && volume.Muted);
		}
	}
}
