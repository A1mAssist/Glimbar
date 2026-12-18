using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Glimbar.App;
using Glimbar.Windowing;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using Glimbar.Platform.Windows;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Clipboard;
using Glimbar.Core.UiSupport;

namespace Glimbar.Services.Integrations;

public sealed class AudioOutputService : IMMNotificationClient, IDisposable
{
	private readonly object _deviceLock = new object();

	private MMDeviceEnumerator? _deviceEnumerator;

	private MMDevice? _defaultDevice;

	private volatile bool _disposed;

	private int _callbackRefreshInProgress;

	private int _deviceScanInProgress;

	private int _meterPollInProgress;

	private float _cachedPeakLevel;

	private readonly object _pendingVolumeLock = new object();

	private (float Level, bool Unmute)? _pendingVolume;

	private const double _fullRefreshSeconds = 300.0;

	private const double _deviceRefreshSeconds = 30.0;

	private const float _audiblePeakThreshold = 0.001f;

	private const double _activeScanIntervalSeconds = 1.0;

	private const double _quietScanIntervalSeconds = 5.0;

	private const int _activeScanIntervalMilliseconds = 1000;

	private int _scanIntervalMilliseconds = _activeScanIntervalMilliseconds;

	private List<MMDevice> _devices = new List<MMDevice>();

	private readonly HashSet<string> _knownDeviceIds = new HashSet<string>();

	private HashSet<string> _rejectedDeviceIds = new HashSet<string>();

	private readonly HashSet<string> _reportedDeviceIds = new HashSet<string>();

	private readonly HashSet<string> _reportedMicrophoneIds = new HashSet<string>();

	private readonly Dictionary<string, double> _lastAudibleAt = new Dictionary<string, double>();

	private readonly Dictionary<string, float> _peakLevels = new Dictionary<string, float>();

	private MMDevice? _playingDevice;

	private double _nextScanAt;

	private double _nextDeviceRefreshAt;

	private volatile bool _needsDeviceRefresh = true;

	private readonly object _readoutLock = new object();

	private VolumeReadout? _readout;

	private VolumeSnapshot _snapshot = new VolumeSnapshot(0f, false);

	private static readonly Guid _notificationGuid = new Guid("6b1f3c2e-9a47-4d0b-8f61-2c5e7a90d4b3");

	private LogKindStat _popupLogStat = LogKindStat.Create(10.0);

	private volatile string _defaultDeviceName = "the default output";

	public event Action? VolumePopupRequested;

	public event Action? ReadoutChanged;

	public event Action? DefaultDeviceChanged;

	public VolumeSnapshot VolumeSnapshot
	{
		get
		{
			if (Volatile.Read(in _readout)?.Shown is { } shown)
			{
				return new VolumeSnapshot(shown.Level, shown.Muted);
			}
			return _snapshot;
		}
	}

	public void StartMonitoring()
	{
		SoundDispatcher.Instance.Enqueue("the outputs' start", () =>
		{
			try
			{
				_deviceEnumerator = new MMDeviceEnumerator();
				_deviceEnumerator.RegisterEndpointNotificationCallback(this);
				BindDefaultDevice();
			}
			catch (Exception exception)
			{
				AppLogger.Log("AudioService unavailable: " + exception.Message);
			}
		});
	}

	public void QueueDefaultDeviceRefresh()
	{
		if (_disposed || Interlocked.Exchange(ref _callbackRefreshInProgress, 1) != 0)
		{
			return;
		}
		SoundDispatcher.Instance.Enqueue("a new default output", () =>
		{
			Volatile.Write(ref _callbackRefreshInProgress, 0);
			if (!_disposed)
			{
				BindDefaultDevice();
			}
		});
	}

	private void BindDefaultDevice()
	{
		lock (_deviceLock)
		{
			try
			{
				if (_defaultDevice != null)
				{
					_defaultDevice.AudioEndpointVolume.OnVolumeNotification -= OnVolumeNotification;
					_defaultDevice.Dispose();
					_defaultDevice = null;
				}
				_defaultDevice = _deviceEnumerator?.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
				if (_defaultDevice == null)
				{
					return;
				}
				AudioEndpointVolume audioEndpointVolume = _defaultDevice.AudioEndpointVolume;
				audioEndpointVolume.NotificationGuid = _notificationGuid;
				audioEndpointVolume.OnVolumeNotification += OnVolumeNotification;
				_defaultDeviceName = GetFriendlyName(_defaultDevice);
				_playingDevice = null;
				string deviceId = _defaultDevice.ID;
				VolumeReading reading = ReadVolume(_defaultDevice);
				lock (_readoutLock)
				{
					_readout = _readout?.ResetForDefaultOutput(deviceId, reading) ?? VolumeReadout.FromDefaultOutput(deviceId, reading);
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("Audio bind failed: " + exception.Message);
				_snapshot = new VolumeSnapshot(0f, true);
				lock (_readoutLock)
				{
					_readout = null;
				}
			}
		}
		ReadoutChanged?.Invoke();
	}

	private void OnVolumeNotification(AudioVolumeNotificationData data)
	{
		VolumeReading reading = new VolumeReading(data.MasterVolume, data.Muted);
		Guid eventContext = data.EventContext;
		string kind;
		string source;
		if (eventContext == _notificationGuid)
		{
			kind = "default-island";
			source = "the island";
		}
		else if (eventContext == Guid.Empty)
		{
			kind = "default-unmarked";
			source = "a key, Windows or a program (no mark)";
		}
		else
		{
			kind = $"default-{eventContext}";
			source = $"a key, Windows or a program (mark {eventContext})";
		}
		string deviceName = _defaultDeviceName;
		ApplyReadoutChange(readout => readout.OnDefaultVolumeChanged(reading), "Windows reports the default output set",
			previous => (Kind: kind, Line: $"\"{deviceName}\" (the default output) was set by {source}: {FormatVolume(previous.Default)} -> {FormatVolume(reading)}"));
	}

	private void ApplyReadoutChange(Func<VolumeReadout, (VolumeReadout Next, bool PopUp)> step, string reason, Func<VolumeReadout, (string Kind, string Line)>? cause = null)
	{
		string? popupLog = null;
		VolumeReading previousReading;
		bool showPopup;
		VolumeReading shownReading;
		lock (_readoutLock)
		{
			VolumeReadout? previousReadout = _readout;
			if (previousReadout is null)
			{
				return;
			}
			previousReading = previousReadout.Shown;
			(VolumeReadout nextReadout, showPopup) = step(previousReadout);
			shownReading = nextReadout.Shown;
			_readout = nextReadout;
			if (showPopup && cause != null)
			{
				var (kind, line) = cause(previousReadout);
				(_popupLogStat, popupLog) = _popupLogStat.AppendLine(kind, line, (double)Environment.TickCount64 / 1000.0);
			}
		}
		if (popupLog != null)
		{
			AppLogger.Log("Volume pop-up due: " + popupLog);
		}
		bool readingChanged = shownReading.DiffersFrom(previousReading);
		if (TaskbarActivator.LoopDebugEnabled && (showPopup | readingChanged))
		{
			AppLogger.Log($"Volume: {reason}: shows {shownReading.Level:P0}{(shownReading.Muted ? ", muted" : "")}; {(showPopup ? "the pop-up is due" : "no pop-up")}");
		}
		if (showPopup)
		{
			VolumePopupRequested?.Invoke();
		}
		else if (readingChanged)
		{
			ReadoutChanged?.Invoke();
		}
	}

	private static string FormatVolume(VolumeReading reading)
	{
		return $"{reading.Level:P0}{(reading.Muted ? " muted" : "")}";
	}

	private static VolumeReading ReadVolume(MMDevice device)
	{
		return new VolumeReading(device.AudioEndpointVolume.MasterVolumeLevelScalar, device.AudioEndpointVolume.Mute);
	}

	public float PollPeakLevel()
	{
		if (!_disposed && Interlocked.Exchange(ref _meterPollInProgress, 1) == 0)
		{
			SoundDispatcher.Instance.Enqueue("the speaker's level", () =>
			{
				Volatile.Write(ref _cachedPeakLevel, ReadPeakLevel());
				Volatile.Write(ref _meterPollInProgress, 0);
			});
		}
		return Volatile.Read(in _cachedPeakLevel);
	}

	private float ReadPeakLevel()
	{
		lock (_deviceLock)
		{
			if (_disposed)
			{
				return 0f;
			}
			try
			{
				return (_playingDevice ?? _defaultDevice)?.AudioMeterInformation.MasterPeakValue ?? 0f;
			}
			catch (Exception)
			{
				return 0f;
			}
		}
	}

	public void QueueVolumeChange(float level, bool unmute = false)
	{
		lock (_pendingVolumeLock)
		{
			var pending = _pendingVolume;
			_pendingVolume = (level, unmute || (pending?.Unmute ?? false));
			if (pending.HasValue)
			{
				return;
			}
		}
		SoundDispatcher.Instance.Enqueue("a volume set", ApplyPendingVolume);
	}

	private void ApplyPendingVolume()
	{
		(float Level, bool Unmute) change;
		lock (_pendingVolumeLock)
		{
			if (_pendingVolume is not { } pending)
			{
				return;
			}
			change = pending;
			_pendingVolume = null;
		}
		if (_disposed)
		{
			return;
		}
		lock (_deviceLock)
		{
			try
			{
				MMDevice? targetDevice = _playingDevice ?? _defaultDevice;
				if (targetDevice != null)
				{
					targetDevice.AudioEndpointVolume.NotificationGuid = _notificationGuid;
					targetDevice.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(change.Level, 0f, 1f);
					if (change.Unmute && targetDevice.AudioEndpointVolume.Mute)
					{
						targetDevice.AudioEndpointVolume.Mute = false;
					}
					if (targetDevice != _defaultDevice)
					{
						ApplyPlayingDevice(targetDevice);
					}
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("Set volume failed: " + exception.Message);
			}
		}
	}

	public void QueueMuteToggle()
	{
		SoundDispatcher.Instance.Enqueue("a mute", ApplyMuteToggle);
	}

	private void ApplyMuteToggle()
	{
		if (_disposed)
		{
			return;
		}
		lock (_deviceLock)
		{
			try
			{
				MMDevice? targetDevice = _playingDevice ?? _defaultDevice;
				if (targetDevice != null)
				{
					targetDevice.AudioEndpointVolume.NotificationGuid = _notificationGuid;
					targetDevice.AudioEndpointVolume.Mute = !targetDevice.AudioEndpointVolume.Mute;
					if (targetDevice != _defaultDevice)
					{
						ApplyPlayingDevice(targetDevice);
					}
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("Toggle mute failed: " + exception.Message);
			}
		}
	}

	public void QueueDeviceScanIfDue(double nowSeconds, bool keepShowingDefault)
	{
		if (_disposed)
		{
			return;
		}
		if (keepShowingDefault && Volatile.Read(ref _scanIntervalMilliseconds) != _activeScanIntervalMilliseconds)
		{
			Volatile.Write(ref _scanIntervalMilliseconds, _activeScanIntervalMilliseconds);
			_nextScanAt = nowSeconds;
		}
		if (nowSeconds < _nextScanAt)
		{
			return;
		}
		_nextScanAt = nowSeconds + Volatile.Read(ref _scanIntervalMilliseconds) / 1000.0;
		if (Interlocked.Exchange(ref _deviceScanInProgress, 1) == 0)
			QueueDeviceScan(nowSeconds, keepShowingDefault);
	}

	private void QueueDeviceScan(double nowSeconds, bool keepShowingDefault)
	{
		SoundDispatcher.Instance.Enqueue("a look at the outputs", () =>
		{
			Volatile.Write(ref _deviceScanInProgress, 0);
			RefreshDevices(nowSeconds, keepShowingDefault);
		});
	}

	private void RefreshDevices(double nowSeconds, bool keepShowingDefault)
	{
		if (_disposed)
		{
			return;
		}
		lock (_deviceLock)
		{
			try
			{
				if (_deviceEnumerator == null || _defaultDevice == null)
				{
					return;
				}
				if (_needsDeviceRefresh || nowSeconds >= _nextDeviceRefreshAt)
				{
					ReloadDeviceList(nowSeconds, nowSeconds >= _nextDeviceRefreshAt);
				}
				string defaultDeviceId = _defaultDevice.ID;
				Dictionary<string, float> peakLevels = _peakLevels;
				peakLevels.Clear();
				bool anyAudible = false;
				foreach (MMDevice endpoint in _devices)
				{
					try
					{
						peakLevels[endpoint.ID] = endpoint.AudioMeterInformation.MasterPeakValue;
					}
					catch (Exception)
					{
						_knownDeviceIds.Add(endpoint.ID);
						_needsDeviceRefresh = true;
						continue;
					}
					if (peakLevels[endpoint.ID] > 0.001f)
					{
						_lastAudibleAt[endpoint.ID] = nowSeconds;
						anyAudible = true;
					}
				}
				bool recentlyAudible = anyAudible;
				if (!recentlyAudible)
				{
					foreach (double last in _lastAudibleAt.Values)
					{
						if (nowSeconds - last < 3.0)
						{
							recentlyAudible = true;
							break;
						}
					}
				}
				Volatile.Write(ref _scanIntervalMilliseconds,
					(int)Math.Round((keepShowingDefault || recentlyAudible ? _activeScanIntervalSeconds : _quietScanIntervalSeconds) * 1000.0));
				string? selectedId = ChooseDevice(defaultDeviceId, peakLevels, nowSeconds);
				MMDevice? selected = FindDeviceById(selectedId);
				if (selected == _playingDevice)
				{
					if (_playingDevice is { } playing)
					{
						VolumeReading reading = ReadVolume(playing);
						ApplyReadoutChange(readout => readout.ApplyTargetReading(reading, keepShowingDefault), "the playing output looked at", loggedReadout =>
						{
							string name = GetFriendlyName(playing);
							return (Kind: "read-" + name, Line: $"\"{name}\" (the output that plays) was changed by a program or Windows: {FormatVolume(loggedReadout.Target)} -> {FormatVolume(reading)}");
						});
					}
				}
				else
				{
					_playingDevice = selected;
					AppLogger.Log(selected is null ? "Volume: the slider moves the default output again" : $"Volume: the default output is quiet and \"{GetFriendlyName(selected)}\" plays; the slider moves that one");
					string? playingId = selected?.ID;
					VolumeReading reading = ReadVolume(selected ?? _defaultDevice);
					ApplyReadoutChange(readout => readout.SelectTargetOutput(playingId, reading), "the slider took up another output");
				}
			}
			catch (Exception scanError)
			{
				AppLogger.Log("Volume: the playing output could not be found: " + scanError.Message);
				_playingDevice = null;
				RestoreDefaultReadout();
			}
		}
	}

	private void ApplyPlayingDevice(MMDevice device)
	{
		VolumeReading reading = ReadVolume(device);
		string deviceName = GetFriendlyName(device);
		ApplyReadoutChange(readout => readout.OnTargetVolumeSet(reading), "the island set the playing output",
			previous => (Kind: "target-island", Line: $"\"{deviceName}\" (the output that plays) was set by the island: {FormatVolume(previous.Target)} -> {FormatVolume(reading)}"));
	}

	private void RestoreDefaultReadout()
	{
		try
		{
			if (_defaultDevice != null)
			{
				VolumeReading defaultReading = ReadVolume(_defaultDevice);
				ApplyReadoutChange((VolumeReadout volumeReadout) => volumeReadout.SelectTargetOutput(null, defaultReading), "the slider is the default output's again");
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Volume: the default output could not be read: " + exception.Message);
		}
	}

	private string? ChooseDevice(string defaultId, Dictionary<string, float> levels, double nowSeconds)
	{
		string? candidateId;
		while (true)
		{
			candidateId = MicrophoneDetector.ChooseDevice(defaultId, _lastAudibleAt, levels, _playingDevice?.ID, nowSeconds, _rejectedDeviceIds);
			if (candidateId == null || !_reportedDeviceIds.Add(candidateId))
			{
				return candidateId;
			}
			MMDevice? candidate = FindDeviceById(candidateId);
			if (candidate == null || !IsMicrophoneOutput(candidate))
			{
				break;
			}
			HashSet<string> hashSet = new HashSet<string>();
			foreach (string item in _rejectedDeviceIds)
			{
				hashSet.Add(item);
			}
			hashSet.Add(candidateId);
			_rejectedDeviceIds = hashSet;
		}
		return candidateId;
	}

	private void ReloadDeviceList(double nowSeconds, bool force)
	{
		_needsDeviceRefresh = false;
		_nextDeviceRefreshAt = nowSeconds + 30.0;
		if (_deviceEnumerator == null)
		{
			return;
		}
		Dictionary<string, MMDevice> reusableDevices = (force ? new Dictionary<string, MMDevice>() : _devices.Where((MMDevice device) => !_knownDeviceIds.Contains(device.ID)).ToDictionary((MMDevice device) => device.ID));
		List<MMDevice> activeDevices = new List<MMDevice>();
		foreach (MMDevice endpoint in _deviceEnumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
		{
			if (!reusableDevices.Remove(endpoint.ID, out var existingDevice))
			{
				activeDevices.Add(endpoint);
				continue;
			}
			DisposeDevice(endpoint);
			activeDevices.Add(existingDevice);
		}
		string? playingDeviceId = _playingDevice?.ID;
		foreach (MMDevice removedDevice in _devices.Except(activeDevices))
		{
			DisposeDevice(removedDevice);
		}
		_devices = activeDevices;
		_playingDevice = FindDeviceById(playingDeviceId);
		_knownDeviceIds.Clear();
		_nextDeviceRefreshAt = nowSeconds + 300.0;
	}

	private MMDevice? FindDeviceById(string? deviceId)
	{
		if (deviceId is null)
		{
			return null;
		}
		foreach (MMDevice device in _devices)
		{
			if (device.ID == deviceId)
			{
				return device;
			}
		}
		return null;
	}

	private bool IsMicrophoneOutput(MMDevice device)
	{
		string text = GetFriendlyName(device);
		string? deviceName;
		try
		{
			deviceName = device.DeviceFriendlyName;
		}
		catch (Exception)
		{
			deviceName = null;
		}
		if (!MicrophoneDetector.IsMicrophone(text, deviceName))
		{
			return false;
		}
		if (_reportedMicrophoneIds.Add(device.ID))
		{
			AppLogger.Log("Volume: \"" + text + "\" carries a microphone; it never takes the slider");
		}
		return true;
	}

	private static string GetFriendlyName(MMDevice device)
	{
		try
		{
			return device.FriendlyName;
		}
		catch (Exception)
		{
			return "another output";
		}
	}

	private static void DisposeDevice(MMDevice device)
	{
		try
		{
			device.Dispose();
		}
		catch (Exception error)
		{
			AppLogger.Log($"Audio endpoint disposal failed (0x{error.HResult:X8}).");
		}
	}

	public void OnDefaultDeviceChanged(DataFlow dataFlow, Role role, string deviceId)
	{
		if (dataFlow == DataFlow.Render && role == Role.Multimedia && !_disposed)
		{
			DefaultDeviceChanged?.Invoke();
		}
	}

	public void OnDeviceStateChanged(string deviceId, DeviceState newState)
	{
		_needsDeviceRefresh = true;
	}

	public void OnDeviceAdded(string deviceId)
	{
		_needsDeviceRefresh = true;
	}

	public void OnDeviceRemoved(string deviceId)
	{
		_needsDeviceRefresh = true;
	}

	public void OnPropertyValueChanged(string deviceId, PropertyKey propertyKey)
	{
	}

	public void Dispose()
	{
		if (!_disposed)
		{
			_disposed = true;
			SoundDispatcher.Instance.Enqueue("the outputs' end", DisposeDevices);
		}
	}

	private void DisposeDevices()
	{
		lock (_deviceLock)
		{
			try
			{
				if (_defaultDevice != null)
				{
					_defaultDevice.AudioEndpointVolume.OnVolumeNotification -= OnVolumeNotification;
					_defaultDevice.Dispose();
				}
				foreach (MMDevice item in _devices)
				{
					DisposeDevice(item);
				}
				_devices = new List<MMDevice>();
				_playingDevice = null;
				_deviceEnumerator?.UnregisterEndpointNotificationCallback(this);
				_deviceEnumerator?.Dispose();
			}
			catch (Exception error)
			{
				AppLogger.Log($"Audio output shutdown incomplete (0x{error.HResult:X8}).");
			}
		}
	}
}
