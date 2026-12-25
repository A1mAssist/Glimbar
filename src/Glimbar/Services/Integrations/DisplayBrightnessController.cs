using System;
using System.Collections.Generic;
using System.Management;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App;
using Glimbar.Core.Displays;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Windows;
using Glimbar.Core.UiSupport;

namespace Glimbar.Services.Integrations;

public sealed class DisplayBrightnessController : IDisposable
{
	private const string _wmiNamespace = "root\\WMI";

	private ManagementEventWatcher? _brightnessWatcher;

	private DdcBrightnessController? _ddcController;

	private volatile bool _hasPanel;
	private volatile bool _disposed;

	private volatile string? _panelScreenName;

	private volatile string? _monitorName;

	private readonly object _targetLock = new object();

	private BrightnessTarget _target = BrightnessTarget.None;

	private int _panelBrightness;

	private int _scanInProgress;
	private int _rescanRequested;

	private readonly NotificationCooldown _scanCooldown = new NotificationCooldown();

	private int _brightnessGeneration;

	private const long _readThrottleMs = 2000L;

	public BrightnessSnapshot Snapshot { get; private set; } = new BrightnessSnapshot(false, 0);

	public event Action? BrightnessChanged;

	private int _pendingBrightness = -1;

	private int _setInProgress;

	private long _lastSetTicks;

	private readonly object _wmiMethodLock = new object();

	private ManagementObject? _wmiMethod;

	private ManagementObjectCollection? _wmiMethods;

	private const long _eventThrottleMs = 800L;

	private BrightnessTarget CurrentTarget
	{
		get
		{
			lock (_targetLock)
			{
				return _target;
			}
		}
	}

	public void Initialize()
	{
		InitializePanel();
		ScanMonitors();
	}

	// Run WMI on the first DDC worker. The scan gate keeps idle polling from racing it.
	internal void BeginInitialize(Action ready) => ScanMonitors(false, ready);

	private void InitializePanel()
	{
		try
		{
			if (ReadPanelBrightness() is int initialBrightness && !_disposed)
			{
				_panelBrightness = initialBrightness;
				_panelScreenName = DisplayConfigApi.GetBuiltInDisplayDeviceName();
				_hasPanel = true;
				AppLogger.Log("Brightness: built-in panel on " + (_panelScreenName ?? "an unnamed screen"));
				StartBrightnessWatcher();
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Brightness: no built-in panel (" + exception.Message + ")");
		}
		UpdateTarget(false);
	}

	private void StartBrightnessWatcher()
	{
		var watcher = new ManagementEventWatcher(new ManagementScope(_wmiNamespace), new EventQuery("SELECT * FROM WmiMonitorBrightnessEvent"));
		watcher.EventArrived += (object sender, EventArrivedEventArgs brightnessEvent) =>
		{
			try
			{
				if (!_disposed && Environment.TickCount64 - Volatile.Read(in _lastSetTicks) >= _eventThrottleMs)
				{
					int panelBrightness = Math.Clamp(Convert.ToInt32(brightnessEvent.NewEvent["Brightness"]), 0, 100);
					Volatile.Write(ref _panelBrightness, panelBrightness);
					if (CurrentTarget.Way == BrightnessWay.Panel)
					{
						Snapshot = new BrightnessSnapshot(true, panelBrightness);
						BrightnessChanged?.Invoke();
					}
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("Brightness event: " + exception.Message);
			}
		};
		try
		{
			watcher.Start();
			lock (_targetLock)
				if (!_disposed) _brightnessWatcher = watcher;
		}
		finally
		{
			if (_brightnessWatcher != watcher) watcher.Dispose();
		}
	}

	public void SetTargetMonitor(string? monitorName)
	{
		if (!string.IsNullOrEmpty(monitorName) && !string.Equals(monitorName, _monitorName, StringComparison.OrdinalIgnoreCase))
		{
			_monitorName = monitorName;
			_scanCooldown.Reset();
			UpdateTarget(true);
		}
	}

	private void UpdateTarget(bool force)
	{
		BrightnessTarget target;
		lock (_targetLock)
		{
			if (_disposed) return;
			IReadOnlyList<string> monitorScreens = _ddcController?.ScreenNames ?? Array.Empty<string>();
			target = (_target = BrightnessTarget.Resolve(_monitorName, _hasPanel, _panelScreenName, monitorScreens));
		}
		switch (target.Way)
		{
			case BrightnessWay.Panel:
				Snapshot = new BrightnessSnapshot(true, Volatile.Read(in _panelBrightness));
				break;
			case BrightnessWay.Monitor:
				if (!Snapshot.Available)
				{
					Snapshot = new BrightnessSnapshot(true, 50);
				}
				if (force && target.Screen is { } screen)
				{
					ReadMonitorBrightness(screen);
				}
				break;
			default:
				Snapshot = new BrightnessSnapshot(false, 0);
				break;
		}
	}

	private void ReadMonitorBrightness(string screen)
	{
		int generation = Volatile.Read(in _brightnessGeneration);
		Task.Run(() =>
		{
			try
			{
				if (_ddcController?.GetBrightness(screen) is int monitorBrightness
					&& Volatile.Read(in _brightnessGeneration) == generation && CurrentTarget.Screen == screen)
				{
					Snapshot = new BrightnessSnapshot(true, Math.Clamp(monitorBrightness, 0, 100));
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("Monitor brightness read failed: " + exception.Message);
			}
		});
	}

	public void ScanMonitors(bool resetCooldown = false) => ScanMonitors(resetCooldown, null);

	private void ScanMonitors(bool resetCooldown, Action? onPanelReady)
	{
		if (resetCooldown)
		{
			_scanCooldown.Reset();
			// A display change during WMI startup or an external brightness read needs one trailing scan.
			Interlocked.Exchange(ref _rescanRequested, 1);
		}
		if (_disposed || Interlocked.CompareExchange(ref _scanInProgress, 1, 0) != 0)
		{
			return;
		}
		Interlocked.Exchange(ref _rescanRequested, 0);
		Task.Run(() =>
		{
			try
			{
				if (_disposed) return;
				if (onPanelReady != null)
				{
					InitializePanel();
					if (_disposed) return;
					StartupProfiler.RecordMilestoneOnce("panel brightness probed");
					onPanelReady();
				}
				else if (_hasPanel)
				{
					_panelScreenName = DisplayConfigApi.GetBuiltInDisplayDeviceName();
				}
				DdcBrightnessController newController = DdcBrightnessController.Create();
				bool available = newController.ScreenNames.Count > 0;
				DdcBrightnessController? previous;
				lock (_targetLock)
				{
					if (_disposed)
					{
						newController.Dispose();
						return;
					}
					previous = Interlocked.Exchange(ref _ddcController, available ? newController : null);
				}
				previous?.Dispose();
				if (!available) newController.Dispose();
				UpdateTarget(true);
			}
			catch (Exception exception)
			{
				AppLogger.Log("Monitor brightness scan failed: " + exception.Message);
			}
			finally
			{
				FinishScan();
			}
		});
	}

	private void FinishScan()
	{
		Volatile.Write(ref _scanInProgress, 0);
		if (Volatile.Read(ref _rescanRequested) != 0) ScanMonitors();
	}

	public void RefreshBrightnessIfDue()
	{
		BrightnessTarget target = CurrentTarget;
		if (target.Way == BrightnessWay.None)
		{
			if (!string.IsNullOrEmpty(_monitorName) && _scanCooldown.TryShow(Environment.TickCount64))
			{
				ScanMonitors(false);
			}
		}
		else
		{
			if (target.Way != BrightnessWay.Monitor || target.Screen is not { } screen || _ddcController == null || Volatile.Read(in _setInProgress) != 0 || Environment.TickCount64 - Volatile.Read(in _lastSetTicks) < 2000 || Interlocked.CompareExchange(ref _scanInProgress, 1, 0) != 0)
			{
				return;
			}
			Task.Run(() =>
			{
				try
				{
					if (_ddcController?.GetBrightness(screen) is int brightnessPercent
						&& Volatile.Read(in _setInProgress) == 0 && CurrentTarget.Screen == screen)
					{
						brightnessPercent = Math.Clamp(brightnessPercent, 0, 100);
						if (brightnessPercent != Snapshot.Percent)
						{
							Snapshot = new BrightnessSnapshot(true, brightnessPercent);
							BrightnessChanged?.Invoke();
						}
					}
				}
				catch (Exception exception)
				{
					AppLogger.Log("Monitor brightness read failed: " + exception.Message);
				}
				finally
				{
					FinishScan();
				}
			});
		}
	}

	public void QueueBrightnessChange(int brightnessPercent)
	{
		brightnessPercent = Math.Clamp(brightnessPercent, 0, 100);
		Interlocked.Increment(ref _brightnessGeneration);
		Volatile.Write(ref _lastSetTicks, Environment.TickCount64);
		if (Snapshot.Available)
		{
			Snapshot = new BrightnessSnapshot(true, brightnessPercent);
		}
		Volatile.Write(ref _pendingBrightness, brightnessPercent);
		if (Interlocked.CompareExchange(ref _setInProgress, 1, 0) != 0)
		{
			return;
		}
		Task.Run(() =>
		{
			try
			{
				int queuedPercent;
				while ((queuedPercent = Interlocked.Exchange(ref _pendingBrightness, -1)) >= 0)
				{
					ApplyBrightness(queuedPercent);
				}
			}
			finally
			{
				Interlocked.Exchange(ref _setInProgress, 0);
				int pendingPercent = Volatile.Read(in _pendingBrightness);
				if (pendingPercent >= 0)
				{
					QueueBrightnessChange(pendingPercent);
				}
			}
		});
	}

	private void ApplyBrightness(int percent)
	{
		BrightnessTarget target = CurrentTarget;
		if (target.Way == BrightnessWay.Monitor)
		{
			if (target.Screen is { } screen)
			{
				if (_ddcController is { } ddc && !ddc.SetBrightness(screen, percent))
					return;
			}
			Snapshot = new BrightnessSnapshot(true, percent);
		}
		else
		{
			if (target.Way != BrightnessWay.Panel)
			{
				return;
			}
			try
			{
				if (SetWmiBrightness(percent))
				{
					Volatile.Write(ref _panelBrightness, percent);
					Snapshot = new BrightnessSnapshot(true, percent);
				}
			}
			catch (Exception exception)
			{
				ResetWmiMethod();
				AppLogger.Log("Set brightness failed: " + exception.Message);
			}
		}
	}

	// The WMI method object answers every brightness change; building it per key press is pure overhead.
	private bool SetWmiBrightness(int percent)
	{
		lock (_wmiMethodLock)
		{
			if (_wmiMethod == null)
			{
				ManagementObjectSearcher searcher = new ManagementObjectSearcher("root\\WMI", "SELECT * FROM WmiMonitorBrightnessMethods");
				ManagementObjectCollection collection = searcher.Get();
				ManagementObjectCollection.ManagementObjectEnumerator enumerator = collection.GetEnumerator();
				if (!enumerator.MoveNext())
				{
					collection.Dispose();
					searcher.Dispose();
					return false;
				}
				_wmiMethod = (ManagementObject)enumerator.Current;
				_wmiMethods = collection;
				searcher.Dispose();
			}
			_wmiMethod.InvokeMethod("WmiSetBrightness", new object[2]
			{
				1u,
				(byte)percent
			});
			return true;
		}
	}

	private void ResetWmiMethod()
	{
		lock (_wmiMethodLock)
		{
			_wmiMethod?.Dispose();
			_wmiMethods?.Dispose();
			_wmiMethod = null;
			_wmiMethods = null;
		}
	}

	/// <summary>Steps a DDC/CI monitor's brightness for a brightness key. Returns false when the built-in panel (Windows itself) owns the key.</summary>
	public bool HandleBrightnessKey(bool increase)
	{
		if (CurrentTarget.Way != BrightnessWay.Monitor)
			return false;
		int current = Snapshot.Available ? Snapshot.Percent : 50;
		int next = BrightnessKeyLevel.Apply(current, increase);
		if (next != current)
			QueueBrightnessChange(next);
		return true;
	}

	private static int? ReadPanelBrightness()
	{
		using ManagementObjectSearcher managementObjectSearcher = new ManagementObjectSearcher("root\\WMI", "SELECT CurrentBrightness FROM WmiMonitorBrightness");
		using (ManagementObjectCollection.ManagementObjectEnumerator managementObjectEnumerator = managementObjectSearcher.Get().GetEnumerator())
		{
			if (managementObjectEnumerator.MoveNext())
			{
				ManagementBaseObject current = managementObjectEnumerator.Current;
				using (current)
				{
					return Math.Clamp(Convert.ToInt32(current["CurrentBrightness"]), 0, 100);
				}
			}
		}
		return null;
	}

	public void Dispose()
	{
		lock (_targetLock)
		{
			if (_disposed) return;
			_disposed = true;
		}
		try
		{
			_brightnessWatcher?.Stop();
		}
		catch (Exception error)
		{
			AppLogger.Log($"Brightness watcher stop failed (0x{error.HResult:X8}). Disposing the watcher.");
		}
		_brightnessWatcher?.Dispose();
		ResetWmiMethod();
		Interlocked.Exchange(ref _ddcController, null)?.Dispose();
	}
}
