using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using Glimbar.App;
using Glimbar.Core.Devices;
using Glimbar.Platform.Windows;
using NAudio.CoreAudioApi;

namespace Glimbar.Services.Integrations;

public sealed partial class AudioOutputService
{
	private volatile HeadphoneRouting? _routing;
	private int _endpointChangeQueued;
	private int _topologyChanged;
	internal event Action? EndpointsChanged;

	internal void SetAutoSwitchHeadphones(bool enabled)
	{
		if (_disposed || enabled == (_routing != null)) return;
		_routing = enabled ? new HeadphoneRouting() : null;
		if (enabled)
		{
			AudioOutputCatalog.OutputSelected += OnOutputSelected;
			OnOutputSelected();
		}
		else AudioOutputCatalog.OutputSelected -= OnOutputSelected;
	}

	private void OnOutputSelected() => QueueEndpointChange(topology: false);

	private void QueueEndpointChange(bool topology = true)
	{
		if (topology) Volatile.Write(ref _topologyChanged, 1);
		if (_disposed || Interlocked.Exchange(ref _endpointChangeQueued, 1) != 0) return;
		SoundDispatcher.Instance.Enqueue("audio endpoints changed", () =>
		{
			Volatile.Write(ref _endpointChangeQueued, 0);
			if (_disposed) return;
			bool changed = Interlocked.Exchange(ref _topologyChanged, 0) == 1;
			if (changed) _needsDeviceRefresh = true;
			ObservePlaybackDevices(resuming: false);
			if (changed) EndpointsChanged?.Invoke();
		});
	}

	private void ObservePlaybackDevices(bool resuming)
	{
		if (_routing is not { } routing || _deviceEnumerator is not { } enumerator) return;
		int selection = AudioOutputCatalog.ManualSelection;
		try
		{
			var outputs = new List<PlaybackEndpoint>();
			foreach (var endpoint in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
			{
				using (endpoint)
				{
					var key = PropertyKeys.PKEY_AudioEndpoint_FormFactor;
					int form = endpoint.Properties.Contains(key) ? Convert.ToInt32(endpoint.Properties[key].Value) : -1;
					Guid container = form is PlaybackEndpoint.Headphones or PlaybackEndpoint.Headset
						? AudioOutputCatalog.GetContainer(endpoint) : Guid.Empty;
					outputs.Add(new PlaybackEndpoint(endpoint.ID, form, container));
				}
			}
			using var playback = outputs.Count == 0 ? null : enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
			string? current = playback?.ID;
			routing.Observe(outputs, current, selection, target => !_disposed && _routing == routing &&
				AudioOutputCatalog.SwitchPlayback(enumerator, current, target, selection), resuming);
		}
		catch (Exception error) when (error is COMException or InvalidCastException or InvalidOperationException)
		{
			AppLogger.Log($"Audio: playback devices unavailable (0x{error.HResult:X8}).");
		}
	}
}
