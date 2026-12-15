using System;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.App;
using Glimbar.Services;

namespace Glimbar.Platform.Windows;

public sealed class PowerStatusMonitor : IDisposable
{
	private struct SystemPowerStatus
	{
		public byte AcLineStatus;

		public byte BatteryFlags;

		public byte BatteryPercent;

		public byte SystemStatus;

		public int BatteryLifeTime;

		public int BatteryFullLifeTime;
	}

	private const int LowPercent = 20;

	private const int CriticalPercent = 10;

	private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(60L);

	private readonly Timer _timer;

	private bool _lowNotified;

	private bool _criticalNotified;

	public PowerSnapshot Snapshot { get; private set; }

	public event Action<PowerEvent>? PowerChanged;

	private readonly object _gate = new object();

	private bool _polling;

	private bool _disposed;

	public PowerStatusMonitor()
	{
		Snapshot = ReadSnapshot(out bool noBattery);
		_lowNotified = Snapshot.Percent <= LowPercent && !Snapshot.OnAc;
		_criticalNotified = Snapshot.Percent <= CriticalPercent && !Snapshot.OnAc;
		_polling = !noBattery;
		TimeSpan interval = _polling ? PollInterval : Timeout.InfiniteTimeSpan;
		_timer = new Timer(_ => Poll(), null, interval, interval);
	}

	private void Poll()
	{
		try
		{
			RefreshStatus();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Battery read failed: " + exception.Message);
		}
	}

	public void RefreshStatus()
	{
		PowerSnapshot previous = Snapshot;
		PowerSnapshot current = ReadSnapshot(out bool noBattery);
		Snapshot = current;
		SetPolling(!noBattery);
		if (!current.HasBattery)
		{
			return;
		}
		PowerEvent powerEvent = PowerEvent.None;
		if (current.OnAc && !previous.OnAc)
		{
			powerEvent = PowerEvent.PluggedIn;
			_lowNotified = (_criticalNotified = false);
		}
		else if (!current.OnAc && previous.OnAc)
		{
			powerEvent = PowerEvent.Unplugged;
		}
		else if (!current.OnAc && current.Percent <= CriticalPercent && !_criticalNotified)
		{
			powerEvent = PowerEvent.CriticalBattery;
			_criticalNotified = true;
		}
		else if (!current.OnAc && current.Percent <= LowPercent && !_lowNotified)
		{
			powerEvent = PowerEvent.LowBattery;
			_lowNotified = true;
		}
		if (powerEvent == PowerEvent.None && current.Percent == previous.Percent)
		{
			return;
		}
		try
		{
			PowerChanged?.Invoke(powerEvent);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Battery change handler: " + exception.Message);
		}
	}

	private void SetPolling(bool enabled)
	{
		lock (_gate)
		{
			if (!_disposed && _polling != enabled)
			{
				_polling = enabled;
				TimeSpan timeSpan = (enabled ? PollInterval : Timeout.InfiniteTimeSpan);
				_timer.Change(timeSpan, timeSpan);
			}
		}
	}

	private static PowerSnapshot ReadSnapshot(out bool noBattery)
	{
		noBattery = false;
		if (!GetSystemPowerStatus(out var status))
			return new PowerSnapshot(false, 0, true, false);

		// Unknown flags keep polling enabled so the next sample can recover.
		bool flagsKnown = status.BatteryFlags != byte.MaxValue;
		noBattery = flagsKnown && (status.BatteryFlags & 0x80) != 0;
		int percent = status.BatteryPercent == byte.MaxValue ? 0 : status.BatteryPercent;
		bool onAc = status.AcLineStatus == 1;
		bool charging = (status.BatteryFlags & 8) != 0;
		return new PowerSnapshot(flagsKnown && !noBattery, percent, onAc, charging, onAc ? -1 : status.BatteryLifeTime);
	}

	public void Dispose()
	{
		lock (_gate)
		{
			_disposed = true;
			_timer.Dispose();
		}
	}

	[DllImport("kernel32.dll", EntryPoint = "GetSystemPowerStatus")]
	private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);
}
