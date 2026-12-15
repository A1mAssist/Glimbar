using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Glimbar.App;
using Glimbar.Platform.Interop;

namespace Glimbar.Services.Integrations;

public sealed partial class ControllerBatteryService : IDisposable
{
	private const string _razerVendorId = "1532";

	private static readonly TimeSpan _initialDelay = TimeSpan.FromSeconds(8L);

	private static readonly TimeSpan _scanInterval = TimeSpan.FromMinutes(2L);

	private static readonly TimeSpan _staleProbeAge = TimeSpan.FromMinutes(30L);

	private readonly LogitechHidBatteryReader _logitechReader = new LogitechHidBatteryReader();

	private readonly Dictionary<string, BatteryProbeState> _dongleStates = new Dictionary<string, BatteryProbeState>();

	private readonly object _gate = new();

	private IReadOnlyList<BluetoothDeviceInfo> _lastDevices = Array.Empty<BluetoothDeviceInfo>();

	private bool _started;
	private bool _stopped;

	public event Action? DevicesChanged;

	private bool _controllerLogged;

	public IReadOnlyList<BluetoothDeviceInfo> GetDevices()
	{
		lock (_gate)
		{
			return _lastDevices;
		}
	}

	public void StartMonitoring() => StartMonitoring(_initialDelay, ScanControllers);

	internal void StartMonitoring(TimeSpan initialDelay, Func<IReadOnlyList<BluetoothDeviceInfo>> scan)
	{
		lock (_gate)
		{
			if (_started || _stopped) return;
			new Thread(() => WorkerLoop(initialDelay, scan))
			{
				IsBackground = true,
				Name = "Dongle batteries"
			}.Start();
			_started = true;
		}
	}

	private void WorkerLoop(TimeSpan delay, Func<IReadOnlyList<BluetoothDeviceInfo>> scan)
	{
		while (true)
		{
			lock (_gate)
			{
				if (!_stopped) Monitor.Wait(_gate, delay);
				if (_stopped) return;
			}
			delay = _scanInterval;
			try
			{
				var devices = scan();
				lock (_gate)
				{
					if (_stopped) return;
					if (_lastDevices.SequenceEqual(devices)) continue;
					_lastDevices = devices;
					// Keep publication and notification atomic with Dispose so no callback can
					// begin after shutdown has returned. Scanning itself stays outside the lock.
					DevicesChanged?.Invoke();
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("Dongle batteries: " + exception.Message);
			}
		}
	}

	private IReadOnlyList<BluetoothDeviceInfo> ScanControllers()
	{
		List<HidInterface> dongles = (from entry in HidDeviceService.EnumerateVendorInterfaces(_razerVendorId)
									  where entry.FeatureLength == 91
									  select entry).ToList();
		foreach (string missingPath in _dongleStates.Keys.Except(dongles.Select((HidInterface hidInterface) => hidInterface.Path)).ToList())
		{
			_dongleStates.Remove(missingPath);
		}
		foreach (HidInterface dongle in dongles)
		{
			if (!_dongleStates.TryGetValue(dongle.Path, out BatteryProbeState? probe))
			{
				probe = new BatteryProbeState
				{
					_name = NormalizeDeviceName(dongle.Product),
					_deviceKind = ClassifyHidDevice(dongle)
				};
				_dongleStates[dongle.Path] = probe;
			}
			if (!probe._probeStarted)
			{
				ProbeRazerDongle(dongle.Path, probe);
			}
		}
		DateTime now = DateTime.UtcNow;
		List<BluetoothDeviceInfo> devices = (from entry in _dongleStates.Where((KeyValuePair<string, BatteryProbeState> batteryStateEntry) =>
			{
				int? percent = batteryStateEntry.Value._batteryPercent;
				return percent.HasValue && now - batteryStateEntry.Value._lastProbeAt < _staleProbeAge;
			})
											 select new BluetoothDeviceInfo("dongle:" + entry.Key, entry.Value._name, entry.Value._batteryPercent, false, entry.Value._deviceKind, entry.Value._charging)).ToList();
		devices.AddRange(ReadWindowsGameControllers());
		try
		{
			devices.AddRange(ReadSonyControllers());
		}
		catch (Exception exception)
		{
			AppLogger.Log("Sony controller batteries: " + exception.Message);
		}
		try
		{
			devices.AddRange(_logitechReader.ReadDeviceBatteries());
		}
		catch (Exception logitechError)
		{
			AppLogger.Log("Logitech batteries: " + logitechError.Message);
		}
		return devices;
	}

	public void Dispose()
	{
		// A hardware read may outlast shutdown. Wake an idle worker and let an
		// in-flight scan finish without waiting for it or publishing its result.
		lock (_gate)
		{
			_stopped = true;
			Monitor.PulseAll(_gate);
		}
	}
}
