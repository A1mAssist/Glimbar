using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Glimbar.App;
using Glimbar.Core.Devices;
using Glimbar.Core.Protocol;
using Glimbar.Platform.Interop;
using Windows.Devices.Enumeration;

namespace Glimbar.Services.Integrations;

public sealed partial class ControllerBatteryService : IDisposable
{
	private const string _razerVendorId = "1532";

	private const string _hidInterfaceSelector = "System.Devices.InterfaceClassGuid:=\"{4d1e55b2-f16f-11cf-88cb-001111000030}\" AND System.Devices.InterfaceEnabled:=System.StructuredQueryType.Boolean#True";

	private static readonly TimeSpan _initialDelay = TimeSpan.FromSeconds(8L);

	private static readonly TimeSpan _staleProbeAge = TimeSpan.FromMinutes(30L);

	private readonly LogitechHidBatteryReader _logitechReader = new LogitechHidBatteryReader();

	private readonly Dictionary<string, BatteryProbeState> _dongleStates = new Dictionary<string, BatteryProbeState>();

	private readonly object _gate = new();

	private IReadOnlyList<BluetoothDeviceInfo> _lastDevices = Array.Empty<BluetoothDeviceInfo>();

	private DeviceWatcher? _deviceWatcher;
	private DateTime _nextScheduledScanAt = DateTime.MaxValue;
	private DateTime? _requestedScanAt;
	private double _lastScanStartedSeconds = double.NegativeInfinity;
	private double _lastScanCompletedSeconds = double.NegativeInfinity;
	private double _lastViewerSeconds = double.NegativeInfinity;
	private bool _started;
	private bool _stopped;

	public event Action? DevicesChanged;

	private bool _controllerLogged;

	public IReadOnlyList<BluetoothDeviceInfo> GetDevices()
	{
		lock (_gate)
		{
			if (_started && !_stopped)
			{
				double now = NowSeconds;
				if (ControllerBatteryScanPolicy.ShouldRefreshForViewer(now, _lastViewerSeconds, _lastScanCompletedSeconds))
				{
					RequestScanLocked(DateTime.UtcNow);
				}
				_lastViewerSeconds = now;
			}
			return _lastDevices;
		}
	}

	public void StartMonitoring() => StartMonitoring(_initialDelay, ScanControllers);

	internal void StartMonitoring(TimeSpan initialDelay, Func<IReadOnlyList<BluetoothDeviceInfo>> scan)
	{
		lock (_gate)
		{
			if (_started || _stopped) return;
			_started = true;
			_nextScheduledScanAt = DateTime.UtcNow + initialDelay;
			var worker = new Thread(() => WorkerLoop(scan))
			{
				IsBackground = true,
				Name = "Dongle batteries",
				Priority = ThreadPriority.BelowNormal,
			};
			worker.Start();
		}
		StartDeviceWatcher();
	}

	private void StartDeviceWatcher()
	{
		try
		{
			DeviceWatcher? watcher = DeviceInformation.CreateWatcher(_hidInterfaceSelector);
			watcher.Added += (_, _) => RequestScanFromDeviceEvent();
			watcher.Removed += (_, _) => RequestScanFromDeviceEvent();
			lock (_gate)
			{
				if (_stopped)
				{
					watcher = null;
				}
				else
				{
					_deviceWatcher = watcher;
				}
			}
			watcher?.Start();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Controller batteries: device watch: " + exception.Message);
		}
	}

	private void RequestScanFromDeviceEvent()
	{
		lock (_gate)
		{
			// The watcher reports every interface once at startup; the first scan
			// already covers those, so only real changes after it starts count.
			if (_stopped || !_started || _lastScanStartedSeconds == double.NegativeInfinity) return;
			_requestedScanAt = DateTime.UtcNow + TimeSpan.FromSeconds(ControllerBatteryScanPolicy.DeviceEventCoalesceSeconds);
			Monitor.PulseAll(_gate);
		}
	}

	private void RequestScanLocked(DateTime dueAtUtc)
	{
		if (_requestedScanAt is null || dueAtUtc < _requestedScanAt.Value)
		{
			_requestedScanAt = dueAtUtc;
			Monitor.PulseAll(_gate);
		}
	}

	private static double NowSeconds => (double)Environment.TickCount64 / 1000.0;

	private void WorkerLoop(Func<IReadOnlyList<BluetoothDeviceInfo>> scan)
	{
		int emptyScans = 0;
		while (true)
		{
			lock (_gate)
			{
				while (!_stopped)
				{
					DateTime due = _nextScheduledScanAt;
					bool byRequest = false;
					if (_requestedScanAt is DateTime requested && requested < due)
					{
						due = requested;
						byRequest = true;
					}
					TimeSpan wait = due - DateTime.UtcNow;
					if (wait <= TimeSpan.Zero)
					{
						if (byRequest)
						{
							_requestedScanAt = null;
						}
						else if (_lastScanStartedSeconds != double.NegativeInfinity && _lastDevices.Count == 0
							&& NowSeconds - _lastViewerSeconds >= ControllerBatteryScanPolicy.ViewerIdleSeconds)
						{
							// Nothing is connected and nobody is looking at batteries: skip the sweep
							// until someone opens the battery view or a device arrives.
							_nextScheduledScanAt = DateTime.UtcNow + TimeSpan.FromSeconds(ControllerBatteryScanPolicy.IdleIntervalSeconds);
							continue;
						}
						break;
					}
					Monitor.Wait(_gate, wait);
				}
				if (_stopped) return;
			}
			lock (_gate)
			{
				_lastScanStartedSeconds = NowSeconds;
			}
			try
			{
				var devices = scan();
				lock (_gate)
				{
					if (_stopped) return;
					_lastScanCompletedSeconds = NowSeconds;
					if (!_lastDevices.SequenceEqual(devices))
					{
						_lastDevices = devices;
						// Keep publication and notification atomic with Dispose so no callback can
						// begin after shutdown has returned. Scanning itself stays outside the lock.
						DevicesChanged?.Invoke();
					}
					emptyScans = devices.Count > 0 ? 0 : Math.Min(emptyScans + 1, 100);
					_nextScheduledScanAt = DateTime.UtcNow + TimeSpan.FromSeconds(ControllerBatteryScanPolicy.GetNextDelaySeconds(devices.Count, emptyScans));
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("Dongle batteries: " + exception.Message);
				lock (_gate)
				{
					if (_stopped) return;
					_lastScanCompletedSeconds = NowSeconds;
					emptyScans = Math.Min(emptyScans + 1, 100);
					_nextScheduledScanAt = DateTime.UtcNow + TimeSpan.FromSeconds(ControllerBatteryScanPolicy.GetNextDelaySeconds(0, emptyScans));
				}
			}
		}
	}

	private IReadOnlyList<BluetoothDeviceInfo> ScanControllers()
	{
		List<HidInterface> dongles = (from entry in HidDeviceService.EnumerateVendorInterfaces(_razerVendorId)
									  where entry.FeatureLength == RazerReportCodec.ReportLength && RazerPeripheralCatalog.TryResolve(entry.Path, out _)
									  select entry).ToList();
		foreach (string missingPath in _dongleStates.Keys.Except(dongles.Select((HidInterface hidInterface) => hidInterface.Path)).ToList())
		{
			_dongleStates.Remove(missingPath);
		}
		foreach (HidInterface dongle in dongles)
		{
			if (!RazerPeripheralCatalog.TryResolve(dongle.Path, out RazerPeripheralCatalog.Entry razer))
			{
				continue;
			}
			if (!_dongleStates.TryGetValue(dongle.Path, out BatteryProbeState? probe))
			{
				probe = new BatteryProbeState
				{
					_entry = razer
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
											 select new BluetoothDeviceInfo("dongle:" + entry.Key, entry.Value._entry.Name, entry.Value._batteryPercent, false, entry.Value._entry.Kind, entry.Value._charging)).ToList();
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
		DeviceWatcher? watcher;
		lock (_gate)
		{
			// A hardware read may outlast shutdown. Wake an idle worker and let an
			// in-flight scan finish without waiting for it or publishing its result.
			_stopped = true;
			watcher = _deviceWatcher;
			_deviceWatcher = null;
			Monitor.PulseAll(_gate);
		}
		if (watcher != null)
		{
			try
			{
				watcher.Stop();
			}
			catch (Exception exception)
			{
				AppLogger.Log("Controller batteries: device watch stop: " + exception.Message);
			}
		}
	}
}
