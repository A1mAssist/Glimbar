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

public sealed partial class AudioOutputService : IMMNotificationClient, IDisposable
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

	private List<OutputEndpoint> _devices = new List<OutputEndpoint>();

	private readonly HashSet<string> _knownDeviceIds = new HashSet<string>();

	private HashSet<string> _rejectedDeviceIds = new HashSet<string>();

	private readonly HashSet<string> _reportedDeviceIds = new HashSet<string>();

	private readonly HashSet<string> _reportedMicrophoneIds = new HashSet<string>();

	private readonly Dictionary<string, double> _lastAudibleAt = new Dictionary<string, double>();

	private OutputEndpoint? _playingDevice;

	private double _nextScanAt;

	private double _nextDeviceRefreshAt;

	private volatile bool _needsDeviceRefresh = true;

	private readonly object _readoutLock = new object();

	private VolumeReadout? _readout;

	private VolumeSnapshot _snapshot = new VolumeSnapshot(0f, false);

	private static readonly Guid _notificationGuid = new Guid("6b1f3c2e-9a47-4d0b-8f61-2c5e7a90d4b3");

	private LogKindStat _popupLogStat = LogKindStat.Create(10.0);

	private volatile string _defaultDeviceName = "the default output";

	private string _defaultDeviceId = "";

	// NAudio asks Windows for the device id and name properties on every read; keep them once per endpoint.
	private sealed class OutputEndpoint
	{
		private string? _friendlyName;

		private string? _deviceFriendlyName;

		public MMDevice Device { get; }

		public string Id { get; }

		public OutputEndpoint(MMDevice device)
		{
			Device = device;
			Id = device.ID;
		}

		public string FriendlyName
		{
			get
			{
				if (_friendlyName is null)
				{
					try
					{
						_friendlyName = Device.FriendlyName;
					}
					catch (Exception)
					{
						return "another output";
					}
				}
				return _friendlyName;
			}
		}

		public string? DeviceFriendlyName
		{
			get
			{
				if (_deviceFriendlyName is null)
				{
					try
					{
						_deviceFriendlyName = Device.DeviceFriendlyName;
					}
					catch (Exception)
					{
						return null;
					}
				}
				return _deviceFriendlyName;
			}
		}
	}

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

	public void StartMonitoring() => SoundDispatcher.Instance.Enqueue("the outputs' start", BindOutputs);

	private void BindOutputs()
	{
		if (_disposed || _deviceEnumerator != null) return;
		try
		{
			_deviceEnumerator = new MMDeviceEnumerator();
			_deviceEnumerator.RegisterEndpointNotificationCallback(this);
			BindDefaultDevice();
			ObservePlaybackDevices(resuming: true);
		}
		catch (Exception exception)
		{
			DisposeDevices();
			AppLogger.Log("AudioService unavailable: " + exception.Message);
		}
	}

	internal void ResumeMonitoring() => SoundDispatcher.Instance.Enqueue("the outputs' resume", () =>
	{
		if (_disposed) return;
		DisposeDevices();
		_needsDeviceRefresh = true;
		_lastAudibleAt.Clear();
		BindOutputs();
	});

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
				ReleaseDefaultDevice();
				_defaultDevice = _deviceEnumerator?.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
				if (_defaultDevice == null)
				{
					_defaultDeviceId = "";
					return;
				}
				AudioEndpointVolume audioEndpointVolume = _defaultDevice.AudioEndpointVolume;
				audioEndpointVolume.NotificationGuid = _notificationGuid;
				audioEndpointVolume.OnVolumeNotification += OnVolumeNotification;
				_defaultDeviceName = GetFriendlyName(_defaultDevice);
				_playingDevice = null;
				string deviceId = _defaultDevice.ID;
				_defaultDeviceId = deviceId;
				VolumeReading reading = ReadVolume(_defaultDevice);
				lock (_readoutLock)
				{
					_readout = _readout?.ResetForDefaultOutput(deviceId, reading) ?? VolumeReadout.FromDefaultOutput(deviceId, reading);
				}
			}
			catch (Exception exception)
			{
				ReleaseDefaultDevice();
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
				return (_playingDevice?.Device ?? _defaultDevice)?.AudioMeterInformation.MasterPeakValue ?? 0f;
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
				OutputEndpoint? playing = _playingDevice;
				MMDevice? targetDevice = playing?.Device ?? _defaultDevice;
				if (targetDevice != null)
				{
					targetDevice.AudioEndpointVolume.NotificationGuid = _notificationGuid;
					targetDevice.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(change.Level, 0f, 1f);
					if (change.Unmute && targetDevice.AudioEndpointVolume.Mute)
					{
						targetDevice.AudioEndpointVolume.Mute = false;
					}
					if (playing != null)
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
				OutputEndpoint? playing = _playingDevice;
				MMDevice? targetDevice = playing?.Device ?? _defaultDevice;
				if (targetDevice != null)
				{
					targetDevice.AudioEndpointVolume.NotificationGuid = _notificationGuid;
					targetDevice.AudioEndpointVolume.Mute = !targetDevice.AudioEndpointVolume.Mute;
					if (playing != null)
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
		if (Interlocked.Exchange(ref _deviceScanInProgress, 1) != 0)
		{
			return;
		}
		_nextScanAt = nowSeconds + Volatile.Read(ref _scanIntervalMilliseconds) / 1000.0;
		QueueDeviceScan(nowSeconds, keepShowingDefault);
	}

	private void QueueDeviceScan(double nowSeconds, bool keepShowingDefault)
	{
		SoundDispatcher.Instance.Enqueue("a look at the outputs", () =>
		{
			try
			{
				RefreshDevices(nowSeconds, keepShowingDefault);
			}
			finally
			{
				Volatile.Write(ref _deviceScanInProgress, 0);
			}
		});
	}

	private void RefreshDevices(double nowSeconds, bool keepShowingDefault)
	{
		if (_disposed)
		{
			return;
		}
		OutputEndpoint[] endpoints;
		string defaultDeviceId;
		lock (_deviceLock)
		{
			if (_deviceEnumerator == null || _defaultDevice == null)
			{
				return;
			}
			try
			{
				if (_needsDeviceRefresh || nowSeconds >= _nextDeviceRefreshAt)
				{
					ReloadDeviceList(nowSeconds, nowSeconds >= _nextDeviceRefreshAt);
				}
				endpoints = _devices.ToArray();
				defaultDeviceId = _defaultDeviceId;
			}
			catch (Exception scanError)
			{
				AppLogger.Log("Volume: the outputs could not be listed: " + scanError.Message);
				_playingDevice = null;
				RestoreDefaultReadout();
				return;
			}
		}
		// Reading every endpoint's meter may talk to audio drivers; keep it outside the lock
		// that volume writes and default-device rebinding need.
		Dictionary<string, float> peakLevels = new Dictionary<string, float>(endpoints.Length);
		bool anyAudible = false;
		foreach (OutputEndpoint endpoint in endpoints)
		{
			string endpointId = endpoint.Id;
			try
			{
				float peak = endpoint.Device.AudioMeterInformation.MasterPeakValue;
				peakLevels[endpointId] = peak;
				if (peak > _audiblePeakThreshold)
					anyAudible = true;
			}
			catch (Exception)
			{
				lock (_deviceLock)
				{
					_knownDeviceIds.Add(endpointId);
					_needsDeviceRefresh = true;
				}
			}
		}
		lock (_deviceLock)
		{
			if (_disposed || _deviceEnumerator == null || _defaultDevice == null)
				return;
			try
			{
				foreach (KeyValuePair<string, float> level in peakLevels)
				{
					if (level.Value > _audiblePeakThreshold)
						_lastAudibleAt[level.Key] = nowSeconds;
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
				OutputEndpoint? selected = FindDeviceById(selectedId);
				if (selected == _playingDevice)
				{
					if (_playingDevice is { } playing)
					{
						VolumeReading reading = ReadVolume(playing.Device);
						ApplyReadoutChange(readout => readout.ApplyTargetReading(reading, keepShowingDefault), "the playing output looked at", loggedReadout =>
						{
							string name = playing.FriendlyName;
							return (Kind: "read-" + name, Line: $"\"{name}\" (the output that plays) was changed by a program or Windows: {FormatVolume(loggedReadout.Target)} -> {FormatVolume(reading)}");
						});
					}
				}
				else
				{
					_playingDevice = selected;
					AppLogger.Log(selected is null ? "Volume: the slider moves the default output again" : $"Volume: the default output is quiet and \"{selected.FriendlyName}\" plays; the slider moves that one");
					string? playingId = selected?.Id;
					VolumeReading reading = ReadVolume(selected?.Device ?? _defaultDevice);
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
			candidateId = MicrophoneDetector.ChooseDevice(defaultId, _lastAudibleAt, levels, _playingDevice?.Id, nowSeconds, _rejectedDeviceIds);
			if (candidateId == null || !_reportedDeviceIds.Add(candidateId))
			{
				return candidateId;
			}
			OutputEndpoint? candidate = FindDeviceById(candidateId);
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
		Dictionary<string, OutputEndpoint> reusableDevices = (force ? new Dictionary<string, OutputEndpoint>() : _devices.Where((OutputEndpoint device) => !_knownDeviceIds.Contains(device.Id)).ToDictionary((OutputEndpoint device) => device.Id));
		List<OutputEndpoint> activeDevices = new List<OutputEndpoint>();
		foreach (MMDevice endpoint in _deviceEnumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
		{
			OutputEndpoint fresh = new OutputEndpoint(endpoint);
			if (!reusableDevices.Remove(fresh.Id, out var existingDevice))
			{
				activeDevices.Add(fresh);
				continue;
			}
			DisposeDevice(endpoint);
			activeDevices.Add(existingDevice);
		}
		string? playingDeviceId = _playingDevice?.Id;
		foreach (OutputEndpoint removedDevice in _devices.Except(activeDevices))
		{
			DisposeDevice(removedDevice.Device);
		}
		_devices = activeDevices;
		_playingDevice = FindDeviceById(playingDeviceId);
		_knownDeviceIds.Clear();
		_nextDeviceRefreshAt = nowSeconds + 300.0;
	}

	private OutputEndpoint? FindDeviceById(string? deviceId)
	{
		if (deviceId is null)
		{
			return null;
		}
		foreach (OutputEndpoint device in _devices)
		{
			if (device.Id == deviceId)
			{
				return device;
			}
		}
		return null;
	}

	private bool IsMicrophoneOutput(OutputEndpoint device)
	{
		string text = device.FriendlyName;
		string? deviceName = device.DeviceFriendlyName;
		if (!MicrophoneDetector.IsMicrophone(text, deviceName))
		{
			return false;
		}
		if (_reportedMicrophoneIds.Add(device.Id))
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
			if (_routing != null) QueueEndpointChange(topology: false);
			DefaultDeviceChanged?.Invoke();
		}
	}

	public void OnDeviceStateChanged(string deviceId, DeviceState newState) => QueueEndpointChange();
	public void OnDeviceAdded(string deviceId) => QueueEndpointChange();
	public void OnDeviceRemoved(string deviceId) => QueueEndpointChange();

	public void OnPropertyValueChanged(string deviceId, PropertyKey propertyKey)
	{
	}

	public void Dispose()
	{
		if (!_disposed)
		{
			SetAutoSwitchHeadphones(false);
			_disposed = true;
			SoundDispatcher.Instance.Enqueue("the outputs' end", DisposeDevices);
		}
	}

	private void ReleaseDefaultDevice()
	{
		if (_defaultDevice is not { } device) return;
		_defaultDevice = null;
		_defaultDeviceId = "";
		_playingDevice = null;
		try
		{
			device.AudioEndpointVolume.OnVolumeNotification -= OnVolumeNotification;
		}
		catch (Exception error)
		{
			AppLogger.Log($"Audio output unsubscribe incomplete (0x{error.HResult:X8}).");
		}
		finally { DisposeDevice(device); }
	}

	private void DisposeDevices()
	{
		lock (_deviceLock)
		{
			ReleaseDefaultDevice();
			foreach (OutputEndpoint item in _devices) DisposeDevice(item.Device);
			_devices.Clear();
			_playingDevice = null;
			try
			{
				_deviceEnumerator?.UnregisterEndpointNotificationCallback(this);
			}
			catch (Exception error)
			{
				AppLogger.Log($"Audio output callback release incomplete (0x{error.HResult:X8}).");
			}
			try
			{
				_deviceEnumerator?.Dispose();
			}
			catch (Exception error)
			{
				AppLogger.Log($"Audio output enumerator release incomplete (0x{error.HResult:X8}).");
			}
			_deviceEnumerator = null;
		}
	}
}
