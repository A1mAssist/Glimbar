using System;
using System.Threading;
using Glimbar.App;
using Glimbar.Core.Deck.Protocol;
using Glimbar.Core.Devices;
using Glimbar.Platform.Interop;

namespace Glimbar.Services.Integrations;

public sealed partial class ControllerBatteryService
{
	internal sealed class BatteryProbeState
	{
		public required string _name;

		public required BatteryDevice _deviceKind;

		public byte? _transactionId;

		public bool _probeStarted;

		public int? _batteryPercent;

		public bool _charging;

		public DateTime _lastProbeAt;
	}

	private const int MaxStatusPolls = 8;

	private const int StatusPollIntervalMs = 50;

	private void ProbeRazerDongle(string devicePath, BatteryProbeState state)
	{
		byte[] transactionIds = state._transactionId is byte knownId ? [knownId] : RazerReportCodec.FallbackTransactionIds;
		int unsupportedCount = 0;
		foreach (byte transactionId in transactionIds)
		{
			RazerAnswer? batteryReply = SendRazerRequest(devicePath, transactionId, 128);
			if (!batteryReply.HasValue)
			{
				continue;
			}
			switch (batteryReply.Value.Status)
			{
				case RazerStatus.Done:
					{
						bool firstReading = !state._batteryPercent.HasValue;
						state._transactionId = transactionId;
						state._batteryPercent = RazerReportCodec.GetBatteryPercent(batteryReply.Value);
						state._lastProbeAt = DateTime.UtcNow;
						RazerAnswer? chargingReply = SendRazerRequest(devicePath, transactionId, 132);
						if (chargingReply.HasValue)
						{
							RazerAnswer chargeStatus = chargingReply.GetValueOrDefault();
							if (chargeStatus.Status == RazerStatus.Done)
							{
								state._charging = RazerReportCodec.IsCharging(chargeStatus);
							}
						}
						if (firstReading)
						{
							AppLogger.Log($"Dongle batteries: {state._name} answers (Razer, id 0x{transactionId:X2}): {state._batteryPercent}%{(state._charging ? ", charging" : "")}");
						}
						return;
					}
				case RazerStatus.TimedOut:
					{
						state._transactionId ??= transactionId;
						return;
					}
				case RazerStatus.NotSupported:
					unsupportedCount++;
					break;
			}
		}
		if (unsupportedCount == transactionIds.Length && !state._transactionId.HasValue)
		{
			state._probeStarted = true;
			AppLogger.Log("Dongle batteries: " + state._name + " has no battery to read");
		}
	}

	private static RazerAnswer? SendRazerRequest(string devicePath, byte transactionId, byte command)
	{
		byte[] response = new byte[91];
		if (!HidDeviceService.TryExchangeFeatureReport(devicePath, RazerReportCodec.CreateRequest(transactionId, 7, command, 2), response))
		{
			return null;
		}
		for (int index = 0; index < MaxStatusPolls; index++)
		{
			if (response[1] != 1)
			{
				break;
			}
			Thread.Sleep(StatusPollIntervalMs);
			if (!HidDeviceService.TryReadFeatureReport(devicePath, response))
			{
				return null;
			}
		}
		return RazerReportCodec.TryParseAnswer(response);
	}

	private static BatteryDevice ClassifyHidDevice(HidInterface device)
	{
		ushort usagePage = device.UsagePage;
		ushort usage = device.Usage;
		if (usagePage == 1)
		{
			switch (usage)
			{
				case 2:
					return BatteryDevice.Mouse;
				case 6:
					return BatteryDevice.Keyboard;
				case 4:
				case 5:
					return BatteryDevice.Controller;
			}
		}
		return BatteryDevice.Other;
	}

	private static string NormalizeDeviceName(string name)
	{
		string deviceName = name.Trim();
		string[] suffixes = new string[3]
		{
			" Dongle",
			" Receiver",
			" Wireless Receiver"
		};
		foreach (string suffix in suffixes)
		{
			if (deviceName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
			{
				deviceName = deviceName[..^suffix.Length];
			}
		}
		return deviceName.Length == 0 ? "Razer device" : deviceName;
	}
}
