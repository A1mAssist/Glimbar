using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Glimbar.App;
using Glimbar.Core.Devices;
using Glimbar.Core.Protocol;
using Glimbar.Platform.Interop;

namespace Glimbar.Services.Integrations;

internal sealed class LogitechHidBatteryReader
{
	internal sealed class LogitechDeviceBattery
	{
		public string Name = "Logitech device";

		public BatteryDevice DeviceKind = BatteryDevice.Other;

		public byte FeatureIndex;

		public ushort FeatureId;

		public int? BatteryPercent;

		public bool IsCharging;

		public DateTime LastReadingUtc;
	}

	private const string LogitechVendorId = "046D";

	private const ushort HidppUsagePage = 65280;

	private const ushort HidppUsage = 2;

	private const int RequestTimeoutMs = 300;

	private static readonly TimeSpan ProbeRetryInterval = TimeSpan.FromMinutes(10L);

	private static readonly TimeSpan MaxReadingAge = TimeSpan.FromMinutes(30L);

	private static readonly byte[] DeviceSlots = new byte[7] { 255, 1, 2, 3, 4, 5, 6 };

	private readonly Dictionary<(string Path, byte Slot), LogitechDeviceBattery> _batteriesBySlot = new Dictionary<(string, byte), LogitechDeviceBattery>();

	private readonly Dictionary<(string Path, byte Slot), DateTime> _nextProbeAt = new Dictionary<(string, byte), DateTime>();

	public List<BluetoothDeviceInfo> ReadDeviceBatteries()
	{
		var interfaces = HidDeviceService.EnumerateVendorInterfaces(LogitechVendorId)
			.Where(device => device.UsagePage == HidppUsagePage && device.Usage == HidppUsage)
			.ToList();
		var presentPaths = interfaces.Select(device => device.Path).ToHashSet();
		foreach (var key in _batteriesBySlot.Keys.Where(key => !presentPaths.Contains(key.Path)).ToList())
			_batteriesBySlot.Remove(key);

		foreach (var device in interfaces)
		{
			DateTime probeNow = DateTime.UtcNow;
			bool needsWork = false;
			// Cached slots are refreshed every pass. Opening the channel is skipped only when
			// every slot is uncached and still cooling down from a failed probe.
			foreach (byte slot in DeviceSlots)
			{
				var key = (device.Path, slot);
				if (_batteriesBySlot.ContainsKey(key)
					|| !(_nextProbeAt.TryGetValue(key, out DateTime retryAt) && probeNow < retryAt))
				{
					needsWork = true;
					break;
				}
			}
			if (!needsWork)
				continue;
			using var channel = DeviceFileChannel.TryOpen(device.Path, Math.Max(device.InputLength, HidppProtocol.ReportLength));
			if (channel == null)
				continue;
			foreach (byte slot in DeviceSlots)
				RefreshSlot(channel, device.Path, slot);
		}

		DateTime now = DateTime.UtcNow;
		return _batteriesBySlot
			.Where(entry => entry.Value.BatteryPercent.HasValue && now - entry.Value.LastReadingUtc < MaxReadingAge)
			.Select(entry => new BluetoothDeviceInfo($"logi:{entry.Key.Path}:{entry.Key.Slot}", entry.Value.Name,
				entry.Value.BatteryPercent, false, entry.Value.DeviceKind, entry.Value.IsCharging))
			.ToList();
	}

	private void RefreshSlot(DeviceFileChannel channel, string path, byte slot)
	{
		var key = (path, slot);
		if (_batteriesBySlot.TryGetValue(key, out var existing))
		{
			RefreshBatteryReading(channel, slot, existing);
			return;
		}
		if (_nextProbeAt.TryGetValue(key, out var retryAt) && DateTime.UtcNow < retryAt)
			return;

		var battery = ProbeBatteryFeature(channel, slot);
		if (battery == null)
		{
			_nextProbeAt[key] = DateTime.UtcNow + ProbeRetryInterval;
			return;
		}
		_batteriesBySlot[key] = battery;
		_nextProbeAt.Remove(key);
		RefreshBatteryReading(channel, slot, battery);
		string slotName = slot == byte.MaxValue ? "direct" : slot.ToString();
		AppLogger.Log($"Logitech batteries: {battery.Name} answers (slot {slotName}, feature 0x{battery.FeatureId:X4}): {battery.BatteryPercent?.ToString() ?? "?"}%");
	}

	private static LogitechDeviceBattery? ProbeBatteryFeature(DeviceFileChannel channel, byte slot)
	{
		ushort[] featureIds = HidppProtocol.BatteryFeatureIds;
		foreach (ushort featureId in featureIds)
		{
			HidppAnswer? response = SendHidppRequest(channel, HidppProtocol.BuildShortReport(slot, featureId), slot, 0, 0);
			if (!response.HasValue)
			{
				return null;
			}
			if (!response.Value.IsError && response.Value.Params[0] != 0)
			{
				LogitechDeviceBattery battery = new LogitechDeviceBattery
				{
					FeatureId = featureId,
					FeatureIndex = response.Value.Params[0]
				};
				ReadDeviceIdentity(channel, slot, battery);
				return battery;
			}
		}
		return null;
	}

	private static void ReadDeviceIdentity(DeviceFileChannel channel, byte slot, LogitechDeviceBattery battery)
	{
		var lookup = HidppProtocol.BuildShortReport(slot, HidppProtocol.DeviceNameFeatureId);
		if (SendHidppRequest(channel, lookup, slot, 0, 0) is not { IsError: false } reply || reply.Params[0] == 0)
			return;

		byte feature = reply.Params[0];
		var lengthRequest = HidppProtocol.BuildReport(slot, feature, 0);
		if (SendHidppRequest(channel, lengthRequest, slot, feature, 0) is { IsError: false } lengthReply &&
			lengthReply.Params[0] is > 0 and <= 64)
		{
			int length = lengthReply.Params[0];
			var name = new List<byte>(length);
			while (name.Count < length)
			{
				var request = HidppProtocol.BuildReport(slot, feature, 1, (byte)name.Count);
				if (SendHidppRequest(channel, request, slot, feature, 1) is not { IsError: false } part)
					break;
				byte[] chunk = part.Params.TakeWhile(b => b != 0).Take(length - name.Count).ToArray();
				if (chunk.Length == 0)
					break;
				name.AddRange(chunk);
			}
			if (name.Count > 0)
				battery.Name = "Logitech " + Encoding.UTF8.GetString(name.ToArray()).Trim();
		}

		var kindRequest = HidppProtocol.BuildReport(slot, feature, 2);
		if (SendHidppRequest(channel, kindRequest, slot, feature, 2) is { IsError: false } kindReply)
			battery.DeviceKind = HidppProtocol.GetDeviceKind(kindReply.Params[0]);
	}

	private static void RefreshBatteryReading(DeviceFileChannel channel, byte slot, LogitechDeviceBattery battery)
	{
		byte function = battery.FeatureId == HidppProtocol.UnifiedBatteryFeatureId ? (byte)1 : (byte)0;
		var request = HidppProtocol.BuildReport(slot, battery.FeatureIndex, function);
		if (SendHidppRequest(channel, request, slot, battery.FeatureIndex, function) is { IsError: false } reply &&
			HidppProtocol.TryParseBattery(battery.FeatureId, reply.Params) is { } reading)
		{
			battery.BatteryPercent = reading.Percent;
			battery.IsCharging = reading.Charging;
			battery.LastReadingUtc = DateTime.UtcNow;
		}
	}

	private static HidppAnswer? SendHidppRequest(DeviceFileChannel channel, byte[] request, byte slot, byte feature, byte function)
	{
		HidppAnswer? response = null;
		channel.SendAndWaitForReport(request, report =>
		{
			if (HidppProtocol.TryParseAnswer(report) is not { } answer ||
				answer.Device != slot || answer.Feature != feature || answer.Function != function)
				return false;
			response = answer;
			return true;
		}, RequestTimeoutMs);
		return response;
	}
}
