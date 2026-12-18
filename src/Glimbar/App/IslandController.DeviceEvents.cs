using System;
using Glimbar.Windowing;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Platform.Windows;
using Glimbar.Services.Integrations;
using Glimbar.Core.UiSupport;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private void HandlePowerEvent(PowerEvent powerEvent)
	{
		if (_settings.ShowBatteryHud)
		{
			switch (powerEvent)
			{
				case PowerEvent.PluggedIn:
					ShowHud(HudKind.Charging, _islandMetrics.BatteryHudSeconds, "");
					break;
				case PowerEvent.Unplugged:
					ShowHud(HudKind.Unplugged, _islandMetrics.BatteryHudSeconds, "");
					break;
				case PowerEvent.LowBattery:
				case PowerEvent.CriticalBattery:
					ShowHud(HudKind.LowBattery, _islandMetrics.BatteryHudSeconds * 2f, "");
					break;
				default:
					InvalidateIsland();
					break;
			}
		}
	}

	private void HandleBluetoothEvent(BluetoothEvent bluetoothEvent, BluetoothDeviceInfo device)
	{
		if (bluetoothEvent != BluetoothEvent.BatteryChanged)
		{
			bool canNotify = _notificationRateLimiter.TryAcquire(device.Id, (double)Environment.TickCount64 / 1000.0);
			if (_notificationRateLimiter.RateLimited)
			{
				AppLogger.Log($"Bluetooth: {device.Name} keeps connecting and disconnecting; its notices are left out until it has been still for {15.0:0} minutes");
			}
			if (canNotify && _settings.ShowBluetoothHud)
			{
				_connectedBluetoothDevice = device;
				ShowHud((bluetoothEvent == BluetoothEvent.Connected) ? HudKind.DeviceConnected : HudKind.DeviceDisconnected, _islandMetrics.BatteryHudSeconds, "");
			}
		}
	}

	private void ShowPowerModeNotice()
	{
		string? text = PowerModeService.CycleToNextMode();
		NotificationItem notification = new NotificationItem(0u, GlimbarLocalization.Translate("Power"), "", text ?? GlimbarLocalization.Translate("Power mode unavailable"), (text == null) ? GlimbarLocalization.Translate("This PC has no power mode slider.") : GlimbarLocalization.Translate("Windows power mode"), null, NoticeGlyph.Power, null, "", "");
		_noticeQueue.Enqueue(notification);
		EnqueueHudNotice(notification, null);
		ShowHud(HudKind.Notification, _islandMetrics.HudSeconds, "");
	}

	private (int Seconds, string Language, string Text) _batteryEstimate;

	private string GetBatteryTimeText()
	{
		if (!_settings.ShowBatteryEstimate)
		{
			return "";
		}
		int seconds = _powerStatusMonitor.Snapshot.SecondsRemaining;
		string language = GlimbarLocalization.CurrentLanguage.Code;
		if (seconds != _batteryEstimate.Seconds || language != _batteryEstimate.Language)
			_batteryEstimate = (seconds, language, FormatMinutes(seconds));
		return _batteryEstimate.Text;
	}

	private static string FormatMinutes(int minutes)
	{
		if (minutes < 0)
		{
			return "";
		}
		int totalMinutes = Math.Max(1, (int)Math.Round((double)minutes / 60.0));
		if (totalMinutes < 60)
		{
			return GlimbarLocalization.TranslateFormat("{0} min left", totalMinutes);
		}
		int hours = totalMinutes / 60;
		int remainingMinutes = totalMinutes % 60;
		if (remainingMinutes != 0)
		{
			return GlimbarLocalization.TranslateFormat("{0} h {1} min left", hours, remainingMinutes);
		}
		return GlimbarLocalization.TranslateFormat("{0} h left", hours);
	}

	private void WarnCreativeAppNightLight(double nowSeconds)
	{
		if (!_settings.ColorWorkWarning || nowSeconds < _nextNightLightWarningAt)
		{
			return;
		}
		_nextNightLightWarningAt = nowSeconds + 2.0;
		string text = IslandWindow.ForegroundWatcher.ForegroundProcessName;
		if (!CreativeAppCatalog.IsCreativeApp(text))
		{
			_lastNightLightWarningApp = "";
		}
		else
		{
			if (text == _lastNightLightWarningApp || !NightLightService.IsEnabled())
			{
				return;
			}
			_lastNightLightWarningApp = text;
			string appName = CreativeAppCatalog.GetDisplayName(text);
			NotificationItem notification = new NotificationItem(0u, GlimbarLocalization.Translate("Colour"), "", GlimbarLocalization.Translate("Night light is on"), GlimbarLocalization.TranslateFormat("{0} sees warmer colours than the file. Click to turn it off.", appName), null, NoticeGlyph.Colour, null, "", "");
			Action action = () =>
			{
				bool? nightLightEnabled = NightLightService.Toggle();
				if (nightLightEnabled.HasValue)
				{
					bool valueOrDefault = nightLightEnabled == true;
					_nightLightEnabled = valueOrDefault;
					InvalidateIsland();
				}
			};
			_noticeQueue.Enqueue(notification, action);
			EnqueueHudNotice(notification, action);
			ShowHud(HudKind.Notification, 10f, "");
		}
	}

	private void TickLockKeyState(double nowSeconds)
	{
		if (nowSeconds < _nextLockKeyCheckAt)
		{
			return;
		}
		_nextLockKeyCheckAt = nowSeconds + 0.1;
		LockState lockState;
		if (Win32NativeApi.GetKeyboardState(_keyboardStateBuffer))
		{
			lockState = new LockState(
				(_keyboardStateBuffer[20] & 1) != 0,
				(_keyboardStateBuffer[144] & 1) != 0,
				(_keyboardStateBuffer[145] & 1) != 0);
		}
		else
		{
			lockState = new LockState(IsKeyDown(20), IsKeyDown(144), IsKeyDown(145));
		}
		LockChange? lockChange = LockChangeDetector.DetectChange(_lastLockState, lockState);
		_lastLockState = lockState;
		if (lockChange.HasValue)
		{
			LockChange valueOrDefault = lockChange.GetValueOrDefault();
			if (_settings.ShowLockKeysHud && !_systemStats.IsOverlayStripVisible())
			{
				_lastLockChange = valueOrDefault;
				ShowHud(HudKind.LockKey, _islandMetrics.HudSeconds, "");
			}
		}
	}

	private static bool IsKeyDown(int virtualKey)
	{
		return (Win32NativeApi.GetKeyState(virtualKey) & 1) != 0;
	}
}
