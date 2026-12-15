using System;
using System.Threading;
using Glimbar.App;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Storage.Streams;
using Glimbar.Core.Deck.Protocol;

namespace Glimbar.Services.Integrations;

internal sealed class PeripheralBatteryMonitor : IDisposable
{
	private const short _minRssi = -65;

	private static readonly TimeSpan _scanDuration = TimeSpan.FromSeconds(10L);

	private static readonly TimeSpan _scanInterval = TimeSpan.FromMinutes(2L);

	private readonly Func<bool> _isEnabled;

	private readonly Action<AppleBattery> _onBattery;

	private readonly ITimer _timer;
	private readonly ITimer _scanEnd;
	private bool _disposed;

	private readonly Lock _syncRoot = new Lock();

	private BluetoothLEAdvertisementWatcher? _watcher;

	private (AppleBattery Battery, short Rssi)? _bestReading;

	public PeripheralBatteryMonitor(Func<bool> isEnabled, Action<AppleBattery> onBattery)
		: this(isEnabled, onBattery, TimeProvider.System) { }

	internal PeripheralBatteryMonitor(Func<bool> isEnabled, Action<AppleBattery> onBattery, TimeProvider clock)
	{
		_isEnabled = isEnabled;
		_onBattery = onBattery;
		_scanEnd = clock.CreateTimer(_ => FinishScan(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
		_timer = clock.CreateTimer(_ => ScanOnce(), null, TimeSpan.FromSeconds(5L), _scanInterval);
	}

	public void Start()
	{
		lock (_syncRoot)
		{
			if (!_disposed) _timer.Change(TimeSpan.FromSeconds(2L), _scanInterval);
		}
	}

	private void ScanOnce()
	{
		lock (_syncRoot)
		{
			if (_disposed || _watcher != null || !_isEnabled()) return;
			_bestReading = null;
			try
			{
				_watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Passive };
				_watcher.Received += OnAdvertisementReceived;
				_watcher.Start();
				_scanEnd.Change(_scanDuration, Timeout.InfiniteTimeSpan);
			}
			catch (Exception exception)
			{
				StopWatcher();
				AppLogger.Log("Apple batteries: could not listen (" + exception.Message + ")");
			}
		}
	}

	private void FinishScan()
	{
		lock (_syncRoot)
		{
			if (_disposed || _watcher == null) return;
			StopWatcher();
			if (_bestReading is { } best) _onBattery(best.Battery);
		}
	}

	private void OnAdvertisementReceived(BluetoothLEAdvertisementWatcher watcher, BluetoothLEAdvertisementReceivedEventArgs args)
	{
		short rssi = args.RawSignalStrengthInDBm;
		if (rssi < _minRssi)
		{
			return;
		}
		foreach (BluetoothLEManufacturerData manufacturerDatum in args.Advertisement.ManufacturerData)
		{
			if (manufacturerDatum.CompanyId != AppleBatteryParser.AppleCompanyId)
			{
				continue;
			}
			var data = manufacturerDatum.Data;
			byte[] array = new byte[data.Length];
			using var reader = DataReader.FromBuffer(data);
			reader.ReadBytes(array);
			if (AppleBatteryParser.ParseReport(array) is not { Level: not null } battery)
			{
				continue;
			}
			using (_syncRoot.EnterScope())
			{
				if (!ReferenceEquals(watcher, _watcher)) return;
				if (_bestReading is not { } best || rssi > best.Rssi)
				{
					_bestReading = (battery, rssi);
				}
			}
		}
	}

	private void StopWatcher()
	{
		if (_watcher is not { } watcher) return;
		_watcher = null;
		try
		{
			watcher.Received -= OnAdvertisementReceived;
		}
		catch (Exception error)
		{
			AppLogger.Log($"Bluetooth advertisement unsubscribe failed (0x{error.HResult:X8}).");
		}
		try
		{
			watcher.Stop();
		}
		catch (Exception error)
		{
			AppLogger.Log($"Bluetooth advertisement watcher stop failed (0x{error.HResult:X8}).");
		}
	}

	public void Dispose()
	{
		lock (_syncRoot)
		{
			if (_disposed) return;
			_disposed = true;
			_timer.Dispose();
			_scanEnd.Dispose();
			StopWatcher();
		}
	}
}
