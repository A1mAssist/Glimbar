using System;
using System.Linq;
using System.Threading;
using NAudio.CoreAudioApi;
using Glimbar.App;
using Glimbar.Core.Media.Lyrics;

namespace Glimbar.Platform.Windows;

public sealed partial class AudioSessionMonitor
{
	private MicMuteMemory _muteMemory = MicMuteMemory.Empty;

	private void SetMuteMemory(MicMuteMemory memory)
	{
		// The planner returns the same instance when there is nothing to persist.
		if (ReferenceEquals(memory, _muteMemory))
			return;

		_muteMemory = memory;
		MuteMemoryChanged?.Invoke(memory);
	}

	private bool ReadAndReconcileMute(MMDevice device)
	{
		try
		{
			bool muted = device.AudioEndpointVolume.Mute;
			SetMuteMemory(_muteMemory.ReleaseDevice(device.ID, muted));
			return muted;
		}
		catch (Exception exception)
		{
			LogDeviceErrorOnce(exception);
			return _muteMemory.Muted;
		}
	}

	private void ReconcileMuteMemory()
	{
		if (_captureDevice is not null)
		{
			try
			{
				SetMuteMemory(_muteMemory.ReleaseDevice(_captureDevice.ID, _captureDevice.AudioEndpointVolume.Mute));
			}
			catch (Exception exception)
			{
				LogDeviceErrorOnce(exception);
			}
		}

		var plan = _muteMemory.PlanDeviceReconciliation(ReadCaptureDeviceStates());
		foreach (string deviceId in plan.Unmute)
			AppLogger.Log($"Microphone {deviceId} back: unmuted, as the switch last asked");
		foreach (string deviceId in plan.Mute)
			AppLogger.Log($"Microphone {deviceId} arrived: muted, as the switch is on");
		ApplyMutePlan(plan);
	}

	private void ApplyMutePlan(MicMutePlan plan)
	{
		if (_deviceEnumerator is not null && (plan.Mute.Count > 0 || plan.Unmute.Count > 0))
		{
			foreach (var device in _deviceEnumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active))
			{
				using (device)
				{
					try
					{
						if (plan.Mute.Contains(device.ID, StringComparer.OrdinalIgnoreCase))
							device.AudioEndpointVolume.Mute = true;
						else if (plan.Unmute.Contains(device.ID, StringComparer.OrdinalIgnoreCase))
							device.AudioEndpointVolume.Mute = false;
					}
					catch (Exception exception)
					{
						AppLogger.Log($"Mute {device.FriendlyName} failed: {exception.Message}");
					}
				}
			}
		}
		SetMuteMemory(plan.Memory);
	}

	private void QueueMuteToggle(string source)
	{
		_dispatch("a microphone mute", () =>
		{
			if (_disposed)
				return;

			if (TryToggleMute() is bool muted)
				AppLogger.Log($"Microphone {(muted ? "muted" : "unmuted")} {source}");
			else
				AppLogger.Log($"Microphone switch {source}: no microphone to switch");
		});
	}

	private bool? TryToggleMute()
	{
		bool wasMuted;
		lock (_gate)
		{
			if (_captureDevice is null || _deviceEnumerator is null)
				return null;

			try
			{
				wasMuted = _muteMemory.Muted;
				string preferredId = "";
				try
				{
					preferredId = _captureDevice.ID;
					wasMuted = _captureDevice.AudioEndpointVolume.Mute;
				}
				catch (Exception exception)
				{
					LogDeviceErrorOnce(exception);
				}

				ApplyMutePlan(_muteMemory.PlanMute(wasMuted, preferredId, ReadCaptureDeviceStates()));
			}
			catch (Exception exception)
			{
				AppLogger.Log($"Toggle mic mute failed: {exception.Message}");
				return null;
			}
		}

		Interlocked.Exchange(ref _refreshRequested, 1);
		PollSessions();
		return !wasMuted;
	}
}
