using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using Glimbar.App;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Platform.Graphics;

namespace Glimbar.Platform.Windows;

public sealed partial class AudioSessionMonitor
{
	private static readonly PropertyKey DeviceNodePathKey = new(new Guid("b3f8fa53-0004-438e-9003-51a46e139bfc"), 2);
	private readonly List<(MMDevice Device, AudioSessionManager Sessions)> _watchedDevices = [];
	private MMDeviceEnumerator? _deviceEnumerator;
	private MMDevice? _captureDevice;
	private bool _deviceErrorLogged;

	private void StartMonitoring(MicMuteMemory memory)
	{
		_dispatch("the microphones' start", () =>
		{
			_muteMemory = memory;
			try
			{
				_deviceEnumerator = new MMDeviceEnumerator();
				_deviceEnumerator.RegisterEndpointNotificationCallback(this);
				BindCaptureDevices();
			}
			catch (Exception exception)
			{
				AppLogger.Log($"MicrophoneService unavailable: {exception.Message}");
			}
		});
	}

	private void BindCaptureDevices()
	{
		lock (_gate)
		{
			if (_disposed)
				return;

			ReleaseCaptureDevices();
			_deviceErrorLogged = false;
			try
			{
				_captureDevice = _deviceEnumerator?.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
				if (_captureDevice is null || _deviceEnumerator is null)
				{
					PublishSnapshot(MicSnapshot.Unavailable);
					return;
				}

				// The switch follows one endpoint. Privacy activity covers every active capture endpoint.
				SelectSwitchDevice(_deviceEnumerator, _captureDevice);
				_captureDevice.AudioEndpointVolume.OnVolumeNotification += OnCaptureVolumeChanged;
				WatchCaptureDevices(_deviceEnumerator);
				RebuildSessionSubscriptions();
				ReconcileMuteMemory();
			}
			catch (Exception exception)
			{
				AppLogger.Log($"Microphone bind failed: {exception.Message}");
				PublishSnapshot(MicSnapshot.Unavailable);
				return;
			}
		}
		PollSessions();
	}

	private void SelectSwitchDevice(MMDeviceEnumerator enumerator, MMDevice defaultDevice)
	{
		string defaultId = defaultDevice.ID;
		string selectedId = AudioDeviceFilter.SelectDevice(defaultId, ReadCaptureDeviceStates(), _muteMemory.Ids);
		if (string.Equals(selectedId, defaultId, StringComparison.OrdinalIgnoreCase))
			return;

		var selectedDevice = enumerator.GetDevice(selectedId);
		AppLogger.Log($"Microphone: Windows' default, {defaultDevice.FriendlyName}, is a software mixer's; the switch goes by {selectedDevice.FriendlyName}");
		defaultDevice.Dispose();
		_captureDevice = selectedDevice;
	}

	private void WatchCaptureDevices(MMDeviceEnumerator enumerator)
	{
		foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
		{
			try
			{
				var sessions = device.AudioSessionManager;
				sessions.OnSessionCreated += OnSessionCreated;
				_watchedDevices.Add((device, sessions));
			}
			catch (Exception exception)
			{
				AppLogger.Log($"Mic {device.FriendlyName} not watched: {exception.Message}");
				device.Dispose();
			}
		}
	}

	private List<MicState> ReadCaptureDeviceStates()
	{
		var states = new List<MicState>();
		if (_deviceEnumerator is null)
			return states;

		foreach (var device in _deviceEnumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
		{
			using (device)
			{
				try
				{
					string path = ReadDeviceNodePath(device);
					string nodeId = AudioDeviceFilter.StripEnumPrefix(path);
					string id = device.ID;
					bool muted = device.AudioEndpointVolume.Mute;
					bool software = path.Length > 0 && AudioDeviceFilter.IsUsbAudioDevice(DeviceNodePathResolver.GetDeviceIdChain(nodeId));
					states.Add(new MicState(id, muted, software, nodeId));
				}
				catch (Exception exception)
				{
					LogDeviceErrorOnce(exception);
				}
			}
		}
		return states;
	}

	private static string ReadDeviceNodePath(MMDevice device)
	{
		try
		{
			var properties = device.Properties;
			return properties.Contains(DeviceNodePathKey) && properties[DeviceNodePathKey].Value is string path ? path : "";
		}
		catch (Exception)
		{
			return "";
		}
	}

	private float ReadPeakLevel()
	{
		lock (_gate)
		{
			if (_disposed || _captureDevice is null)
				return 0f;

			try
			{
				return _captureDevice.AudioMeterInformation.MasterPeakValue;
			}
			catch (Exception)
			{
				return 0f;
			}
		}
	}

	private void LogDeviceErrorOnce(Exception exception)
	{
		if (_deviceErrorLogged)
			return;

		_deviceErrorLogged = true;
		AppLogger.Log($"A microphone is going away: {exception.Message}");
	}

	private void OnCaptureVolumeChanged(AudioVolumeNotificationData notification)
	{
		if (notification.Muted != MicSnapshot.Muted)
			RequestRefresh();
	}

	public void OnDefaultDeviceChanged(DataFlow flow, Role role, string deviceId)
	{
		if (flow == DataFlow.Capture && role == Role.Communications)
			NotifyDevicesChanged();
	}

	public void OnDeviceStateChanged(string deviceId, DeviceState state) => NotifyDevicesChanged();
	public void OnDeviceAdded(string deviceId) => NotifyDevicesChanged();
	public void OnDeviceRemoved(string deviceId) => NotifyDevicesChanged();
	public void OnPropertyValueChanged(string deviceId, PropertyKey propertyKey) { }

	private void NotifyDevicesChanged()
	{
		if (!_disposed)
			DevicesChanged?.Invoke();
	}

	private static void ReleaseEndpoint(IDisposable endpoint, Action unsubscribe)
	{
		try
		{
			unsubscribe();
		}
		catch (Exception error)
		{
			ReportCleanupFailure("unsubscribe", error);
		}
		finally
		{
			try
			{
				endpoint.Dispose();
			}
			catch (Exception error)
			{
				ReportCleanupFailure("release", error);
			}
		}
	}

	private static void ReportCleanupFailure(string operation, Exception error)
	{
		// AUDCLNT_E_DEVICE_INVALIDATED and RPC_E_DISCONNECTED are normal during hot removal.
		if (error is ObjectDisposedException || error is COMException { HResult: unchecked((int)0x88890004) or unchecked((int)0x80010108) })
			return;
		AppLogger.Log($"Microphone {operation} failed (0x{error.HResult:X8}): {error.Message}");
	}

	private void ReleaseCaptureDevices()
	{
		ReleaseSessionSubscriptions();
		foreach (var (device, sessions) in _watchedDevices)
			ReleaseEndpoint(device, () => sessions.OnSessionCreated -= OnSessionCreated);
		_watchedDevices.Clear();

		if (_captureDevice is { } selected)
		{
			ReleaseEndpoint(selected, () => selected.AudioEndpointVolume.OnVolumeNotification -= OnCaptureVolumeChanged);
			_captureDevice = null;
		}
	}

	private void StopMonitoring()
	{
		lock (_gate)
		{
			try
			{
				ReleaseCaptureDevices();
			}
			finally
			{
				if (_deviceEnumerator is { } enumerator)
				{
					ReleaseEndpoint(enumerator, () => enumerator.UnregisterEndpointNotificationCallback(this));
					_deviceEnumerator = null;
				}
			}
		}
	}
}
