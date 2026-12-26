using System;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.Platform.Interop;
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

	private readonly MessageWindow _powerWindow;

	private readonly object _refreshGate = new object();

	private nint _powerNotification;

	private volatile bool _disposed;

	private bool _lowNotified;

	private bool _criticalNotified;

	public PowerSnapshot Snapshot { get; private set; }

	public event Action<PowerEvent>? PowerChanged;
	public event Action? Resumed;

	private readonly object _gate = new object();

	private bool _polling;

	public PowerStatusMonitor()
	{
		Snapshot = ReadSnapshot(out bool noBattery);
		_lowNotified = Snapshot.PercentKnown && Snapshot.Percent <= LowPercent && !Snapshot.OnAc;
		_criticalNotified = Snapshot.PercentKnown && Snapshot.Percent <= CriticalPercent && !Snapshot.OnAc;
		_polling = !noBattery;
		TimeSpan interval = _polling ? PollInterval : Timeout.InfiniteTimeSpan;
		_timer = new Timer(_ => Poll(), null, interval, interval);
		_powerWindow = new MessageWindow("Power events", OnPowerMessage, RegisterPowerEvents, UnregisterPowerEvents);
		_powerWindow.Start();
	}

	private void RegisterPowerEvents(nint hwnd)
	{
		Guid source = AcDcPowerSource;
		_powerNotification = RegisterPowerSettingNotification(hwnd, ref source, DeviceNotifyWindowHandle);
		if (_powerNotification == 0)
			PlatformLog.Log($"Power: AC line events unavailable ({Marshal.GetLastWin32Error()}); the 60 s check still runs");
	}

	private void UnregisterPowerEvents(nint hwnd)
	{
		nint handle = Interlocked.Exchange(ref _powerNotification, 0);
		if (handle != 0)
			UnregisterPowerSettingNotification(handle);
	}

	private void OnPowerMessage(uint message, nint wParam, nint lParam)
	{
		if (message != WmPowerBroadcast || _disposed)
			return;
		int reason = (int)wParam;
		if (reason is not (PbtPowerSettingChange or PbtApmPowerStatusChange or PbtApmResumeAutomatic or PbtApmResumeSuspend))
			return;
		try
		{
			// ResumeSuspend may follow the automatic broadcast on the same wake.
			if (reason == PbtApmResumeAutomatic) Resumed?.Invoke();
			RefreshStatus();
		}
		catch (Exception exception)
		{
			PlatformLog.Log("Power event read failed: " + exception.Message);
		}
	}

	private void Poll()
	{
		try
		{
			RefreshStatus();
		}
		catch (Exception exception)
		{
			PlatformLog.Log("Battery read failed: " + exception.Message);
		}
	}

	public void RefreshStatus()
	{
		PowerEvent powerEvent;
		lock (_refreshGate)
		{
			if (_disposed)
				return;
			PowerSnapshot previous = Snapshot;
			PowerSnapshot current = ReadSnapshot(out bool noBattery);
			Snapshot = current;
			SetPolling(!noBattery);
			if (!current.HasBattery)
				return;
			powerEvent = PowerEvent.None;
			if (current.OnAc && !previous.OnAc)
			{
				powerEvent = PowerEvent.PluggedIn;
				_lowNotified = (_criticalNotified = false);
			}
			else if (!current.OnAc && previous.OnAc)
			{
				powerEvent = PowerEvent.Unplugged;
			}
			else if (!current.OnAc && current.PercentKnown && current.Percent <= CriticalPercent && !_criticalNotified)
			{
				powerEvent = PowerEvent.CriticalBattery;
				_criticalNotified = true;
				_lowNotified = true;
			}
			else if (!current.OnAc && current.PercentKnown && current.Percent <= LowPercent && !_lowNotified)
			{
				powerEvent = PowerEvent.LowBattery;
				_lowNotified = true;
			}
			if (powerEvent == PowerEvent.None && current.Percent == previous.Percent)
				return;
		}
		try
		{
			PowerChanged?.Invoke(powerEvent);
		}
		catch (Exception exception)
		{
			PlatformLog.Log("Battery change handler: " + exception.Message);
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
		bool percentKnown = status.BatteryPercent != byte.MaxValue;
		int percent = percentKnown ? status.BatteryPercent : 0;
		bool onAc = status.AcLineStatus == 1;
		bool charging = (status.BatteryFlags & 8) != 0;
		return new PowerSnapshot(flagsKnown && !noBattery, percent, onAc, charging, onAc ? -1 : status.BatteryLifeTime, percentKnown);
	}

	public void Dispose()
	{
		if (_disposed)
			return;
		_disposed = true;
		_powerWindow.Dispose();
		lock (_gate)
		{
			_timer.Dispose();
		}
	}

	private const uint WmPowerBroadcast = 0x0218;
	private const int PbtApmPowerStatusChange = 0x000A;
	private const int PbtApmResumeAutomatic = 0x0012;
	private const int PbtApmResumeSuspend = 0x0007;
	private const int PbtPowerSettingChange = 0x8013;
	private const uint DeviceNotifyWindowHandle = 0u;
	private static readonly Guid AcDcPowerSource = new Guid("5D3E9A59-E9D5-4B00-A6BD-FF34FF516548");

	[DllImport("user32.dll", SetLastError = true)]
	private static extern nint RegisterPowerSettingNotification(nint recipient, ref Guid powerSettingGuid, uint flags);

	[DllImport("user32.dll", SetLastError = true)]
	private static extern bool UnregisterPowerSettingNotification(nint handle);

	[DllImport("kernel32.dll", EntryPoint = "GetSystemPowerStatus")]
	private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);
}
