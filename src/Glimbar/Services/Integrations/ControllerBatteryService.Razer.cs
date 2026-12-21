using System;
using System.Threading;
using Glimbar.App;
using Glimbar.Core.Devices;
using Glimbar.Core.Protocol;
using Glimbar.Platform.Interop;

namespace Glimbar.Services.Integrations;

public sealed partial class ControllerBatteryService
{
	internal sealed class BatteryProbeState
	{
		public required RazerPeripheralCatalog.Entry _entry;

		public bool _probeStarted;

		public int? _batteryPercent;

		public bool _charging;

		public DateTime _lastProbeAt;
	}

	// Mirrors OpenSynapse's Razer feature transport: reissue a rejected or silent request,
	// keep polling while the device reports busy, and only accept a reply that echoes the
	// request with a valid checksum.
	private const int MaxQueryAttempts = 3;

	private const int MaxReadPolls = 10;

	private const int ReadPollDelayMs = 5;

	private const int QueryRetryDelayMs = 10;

	private void ProbeRazerDongle(string devicePath, BatteryProbeState state)
	{
		RazerAnswer? batteryReply = SendRazerRequest(devicePath, state._entry.TransactionId, RazerReportCodec.BatteryLevelCommand);
		if (!batteryReply.HasValue)
		{
			return;
		}
		RazerAnswer reply = batteryReply.Value;
		if (reply.Status == RazerStatus.NotSupported)
		{
			state._probeStarted = true;
			AppLogger.Log("Dongle batteries: " + state._entry.Name + " has no battery to read");
			return;
		}
		if (reply.Status != RazerStatus.Done)
		{
			// The mouse is asleep or the receiver is busy; keep the last reading and retry on the next sweep.
			return;
		}
		bool firstReading = !state._batteryPercent.HasValue;
		state._batteryPercent = RazerReportCodec.GetBatteryPercent(reply);
		state._lastProbeAt = DateTime.UtcNow;
		if (state._entry.SupportsCharging)
		{
			RazerAnswer? chargingReply = SendRazerRequest(devicePath, state._entry.TransactionId, RazerReportCodec.ChargingStatusCommand);
			if (chargingReply is { Status: RazerStatus.Done } chargeStatus)
			{
				state._charging = RazerReportCodec.IsCharging(chargeStatus);
			}
		}
		if (firstReading)
		{
			AppLogger.Log($"Dongle batteries: {state._entry.Name} answers (Razer, id 0x{state._entry.TransactionId:X2}): {state._batteryPercent}%{(state._charging ? ", charging" : "")}");
		}
	}

	private static RazerAnswer? SendRazerRequest(string devicePath, byte transactionId, byte command)
	{
		byte[] request = RazerReportCodec.CreateRequest(transactionId, 2, RazerReportCodec.BatteryCommandClass, command);
		byte[] response = new byte[RazerReportCodec.ReportLength];
		for (int attempt = 0; attempt < MaxQueryAttempts; attempt++)
		{
			if (attempt > 0)
			{
				Thread.Sleep(QueryRetryDelayMs);
			}
			if (!HidDeviceService.TryExchangeFeatureReport(devicePath, request, response))
			{
				return null;
			}
			for (int poll = 0; poll < MaxReadPolls; poll++)
			{
				if (poll > 0)
				{
					Thread.Sleep(ReadPollDelayMs);
					if (!HidDeviceService.TryReadFeatureReport(devicePath, response))
					{
						return null;
					}
				}
				if (!RazerReportCodec.MatchesResponse(request, response))
				{
					continue;
				}
				RazerStatus status = (RazerStatus)response[1];
				if (status == RazerStatus.Busy)
				{
					continue;
				}
				if (status is RazerStatus.Done or RazerStatus.NotSupported)
				{
					return RazerReportCodec.TryParseAnswer(response);
				}
				break;
			}
		}
		return null;
	}
}
