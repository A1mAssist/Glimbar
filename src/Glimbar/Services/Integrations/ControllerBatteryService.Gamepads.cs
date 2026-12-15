using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Glimbar.App;
using Glimbar.Core.Deck.Protocol;
using Glimbar.Core.Devices;
using Glimbar.Platform.Interop;
using Windows.Devices.Power;
using Windows.Gaming.Input;
using Windows.System.Power;

namespace Glimbar.Services.Integrations;

public sealed partial class ControllerBatteryService
{
	private struct BatteryReading
	{
		public byte _batteryType;

		public byte _batteryLevel;
	}

	private readonly HashSet<string> _loggedSonyDevices = new HashSet<string>();

	private static List<BluetoothDeviceInfo> ReadXInputControllers()
	{
		var controllers = new List<BluetoothDeviceInfo>();
		try
		{
			for (int index = 0; index < 4; index++)
			{
				if (XInputGetBatteryInformation((uint)index, 0, out var reading) != 0)
					continue;
				if (BatteryDeviceClassifier.MapLevelToPercent(reading._batteryType, reading._batteryLevel) is int percent)
				{
					string name = index == 0 ? "Controller" : $"Controller {index + 1}";
					controllers.Add(new BluetoothDeviceInfo("xinput:" + index, name, percent, false, BatteryDevice.Controller));
				}
			}
		}
		catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
		{
			// XInput is optional. Keep any controllers already found.
			return controllers;
		}
		return controllers;
	}

	[DllImport("xinput1_4.dll", EntryPoint = "XInputGetBatteryInformation")]
	private static extern uint XInputGetBatteryInformation(uint userIndex, byte deviceType, out BatteryReading battery);

	private List<BluetoothDeviceInfo> ReadSonyControllers()
	{
		List<BluetoothDeviceInfo> controllers = new List<BluetoothDeviceInfo>();
		foreach (HidInterface controller in from device in HidDeviceService.EnumerateVendorInterfaces("054C")
											where device.UsagePage == 1 && device.Usage == 5 && device.InputLength > 0
											select device)
		{
			int productId = SonyBatteryParser.ExtractProductId(controller.Path);
			if (!SonyBatteryParser.DualSenseProductIds.Contains(productId) && !SonyBatteryParser.DualShock4ProductIds.Contains(productId))
			{
				continue;
			}
			using DeviceFileChannel? channel = DeviceFileChannel.TryOpen(controller.Path, controller.InputLength);
			byte[]? report = channel?.ReadReport(250);
			if (report == null)
			{
				continue;
			}
			(int, bool)? reading = SonyBatteryParser.Parse(productId, report);
			if (reading.HasValue)
			{
				(int, bool) battery = reading.GetValueOrDefault();
				string name;
				if (string.IsNullOrWhiteSpace(controller.Product))
				{
					name = (SonyBatteryParser.DualSenseProductIds.Contains(productId) ? "DualSense" : "DualShock 4");
				}
				else
				{
					name = controller.Product.Trim();
				}
				controllers.Add(new BluetoothDeviceInfo("sony:" + controller.Path, name, battery.Item1, false, BatteryDevice.Controller, battery.Item2));
				if (_loggedSonyDevices.Add(controller.Path))
				{
					AppLogger.Log($"Sony controller batteries: {name} {battery.Item1}%{(battery.Item2 ? ", charging" : "")}");
				}
			}
		}
		return controllers;
	}

	private List<BluetoothDeviceInfo> ReadWindowsGameControllers()
	{
		List<BluetoothDeviceInfo> controllers = new List<BluetoothDeviceInfo>();
		try
		{
			foreach (RawGameController rawGameController in RawGameController.RawGameControllers)
			{
				if (!rawGameController.IsWireless)
				{
					continue;
				}
				BatteryReport batteryReport = rawGameController.TryGetBatteryReport();
				if (batteryReport is not null && batteryReport.Status != BatteryStatus.NotPresent)
				{
					int? percent = BatteryDeviceClassifier.ComputePercent(batteryReport.RemainingCapacityInMilliwattHours, batteryReport.FullChargeCapacityInMilliwattHours);
					if (percent.HasValue)
					{
						int batteryPercent = percent.GetValueOrDefault();
						string displayName = (string.IsNullOrWhiteSpace(rawGameController.DisplayName) ? "Controller" : rawGameController.DisplayName.Trim());
						controllers.Add(new BluetoothDeviceInfo("pad:" + rawGameController.NonRoamableId, displayName, batteryPercent, false, BatteryDevice.Controller, batteryReport.Status == BatteryStatus.Charging));
					}
				}
			}
			if (controllers.Count == 0)
			{
				controllers.AddRange(ReadXInputControllers());
			}
			if (controllers.Count > 0 && !_controllerLogged)
			{
				_controllerLogged = true;
				AppLogger.Log("Controller batteries: " + string.Join(", ", controllers.Select((BluetoothDeviceInfo device) =>
				{
					return $"{device.Name} {device.BatteryPercent}%";
				})));
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Controller batteries: " + exception.Message);
		}
		return controllers;
	}
}
