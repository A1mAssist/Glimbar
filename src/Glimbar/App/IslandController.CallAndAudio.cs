using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.Windowing;
using Glimbar.Core.Formatting;
using Glimbar.Core.Widgets;
using Glimbar.Scene;
using Glimbar.Platform.Windows;
using Glimbar.Platform.Graphics;
using Glimbar.Services.Integrations;
using Glimbar.Core.Widgets.Data;
using Glimbar.App.Features.Demo;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private CallState BuildCallState(double nowSeconds)
	{
		bool micMuted = ((DemoEnvironment.CallState.Length > 0) ? (DemoEnvironment.CallState == "muted") : _audioSessionMonitor.MicSnapshot.Muted);
		CallState callState = new CallState(_activeDurationTracker.IsSessionActive, _activeDurationTracker.GetActiveDuration(nowSeconds), micMuted, _currentEventRemaining, (DemoEnvironment.CallState.Length > 0) ? "" : _audioSessionMonitor.MicSnapshot.App, 0f, 0f, _microphoneTest.IsRunning(), _privacyConsentMonitor.Snapshot.Camera && !_callPreview, _privacyConsentMonitor.Snapshot.Screen);
		CallState result;
		if (_demo.Mode == "devices")
		{
			result = callState;
			result.MicLevel = 0.18f + 0.16f * MathF.Sin((float)nowSeconds * 3.1f);
			result.SpeakerLevel = 0.25f + 0.2f * MathF.Sin((float)nowSeconds * 2.3f);
			return result;
		}
		if (!IsCardPanelExpanded(CardPanel.Call))
		{
			return callState;
		}
		result = callState;
		result.MicLevel = _audioSessionMonitor.GetLatestPeakLevel();
		result.SpeakerLevel = _audioOutputService.PollPeakLevel();
		return result;
	}

	private static IReadOnlyList<CalendarEvent> CreateDemoCalendarEvents()
	{
		DateTimeOffset dateTimeOffset = DateTimeOffset.Now.AddMinutes(12.0);
		return [new CalendarEvent("Design review", dateTimeOffset, dateTimeOffset.AddMinutes(30.0), false, "https://us02web.zoom.us/j/81234567890")];
	}

	private bool IsCardPanelExpanded(CardPanel panel)
	{
		foreach (var window in _islandWindows)
			if (!window.IsHidden && window.PanelController.Mode == IslandMode.Expanded && window.PanelController.CurrentPanel == panel)
				return true;
		return false;
	}

	private bool IsCardPanelVisible(CardPanel panel)
	{
		foreach (var window in _islandWindows)
			if (!window.IsHidden && (window.PanelController.Mode == IslandMode.Expanded || window.PanelController.IsFadingOutPanel) && window.PanelController.CurrentPanel == panel)
				return true;
		return false;
	}

	private (bool Wifi, bool Bluetooth, bool NightLight, bool Focus, bool Battery) _tileAvailability;
	private IReadOnlyList<ControlTile>? _controlTiles;

	private IReadOnlyList<ControlTile> BuildControlTiles()
	{
		var available = (Wifi: _wifiRadioController.IsAvailable && !DemoEnvironment.Desktop, Bluetooth: _bluetoothRadioController.IsAvailable && !DemoEnvironment.Desktop,
			NightLight: _nightLightAvailable, Focus: _focusAssistAvailable, Battery: _powerStatusMonitor.Snapshot.HasBattery && !DemoEnvironment.Desktop);
		if (_controlTiles is not null && _tileAvailability == available) return _controlTiles;
		_controlTiles = ControlTileLayout.BuildTiles(available.Wifi, available.Bluetooth, available.NightLight, available.Focus, available.Battery);
		_tileAvailability = available;
		return _controlTiles;
	}

	private void RefreshAudioOutputs()
	{
		if (Interlocked.CompareExchange(ref _audioOutputRefreshPending, 1, 0) != 0)
		{
			return;
		}
		Task.Run(() =>
		{
			try
			{
				IReadOnlyList<AudioOutput> outputs = AudioOutputCatalog.ListOutputs();
				IReadOnlyList<AudioOutput> inputs = AudioOutputCatalog.ListInputs();
				PostToMainThread(() =>
				{
					ApplyAudioOutputs(outputs, inputs);
				});
			}
			catch (Exception exception)
			{
				AppLogger.Log("Audio device scan failed: " + exception.Message);
			}
			finally
			{
				Volatile.Write(ref _audioOutputRefreshPending, 0);
			}
		});
	}

	private void ApplyAudioOutputs(IReadOnlyList<AudioOutput> outputs, IReadOnlyList<AudioOutput> inputs)
	{
		_currentAudioOutputs = outputs;
		_availableAudioOutputs = inputs;
		_audioOutputName = outputs.FirstOrDefault((AudioOutput output) => output.IsDefault)?.Name ?? "";
		_audioInputName = inputs.FirstOrDefault((AudioOutput input) => input.IsDefault)?.Name ?? "";
		if (_devicePickerState.Kind != DevicePickerKind.None)
		{
			DevicePickerState obj = _devicePickerState;
			obj.Devices = (_devicePickerState.Kind == DevicePickerKind.Output) ? outputs : inputs;
			_devicePickerState = obj;
		}
		_redraw.Request();
	}

	private void ToggleDevicePicker(DevicePickerKind kind)
	{
		if (_devicePickerState.Kind == kind)
		{
			_devicePickerState = DevicePickerState.Empty;
			InvalidateIsland();
			return;
		}
		if (_controlListKind != ControlListKind.None)
		{
			CloseControlList();
		}
		_devicePickerState = new DevicePickerState(kind, (kind == DevicePickerKind.Output) ? _currentAudioOutputs : _availableAudioOutputs);
		RefreshAudioOutputs();
		InvalidateIsland();
	}

	private void SelectAudioDevice(int index)
	{
		DevicePickerState picker = _devicePickerState;
		_devicePickerState = DevicePickerState.Empty;
		if (index < 0 || index >= picker.Devices.Count)
		{
			InvalidateIsland();
			return;
		}
		AudioOutput selectedDevice = picker.Devices[index];
		if (picker.Kind == DevicePickerKind.Output)
		{
			_audioOutputName = selectedDevice.Name;
		}
		else
		{
			_audioInputName = selectedDevice.Name;
		}
		InvalidateIsland();
		Task.Run(() =>
		{
			bool switched = AudioOutputCatalog.SetDefaultOutput(selectedDevice.Id);
			PostToMainThread(() =>
			{
				if (!switched)
				{
					ShowNotification(GlimbarLocalization.Translate("Audio"), GlimbarLocalization.TranslateFormat("Windows would not switch to {0}.", selectedDevice.Name), null, 0f, NoticeGlyph.Warning);
				}
				else if (picker.Kind == DevicePickerKind.Input)
				{
					_audioDevicesChanged = true;
				}
				_nextAudioRefreshAt = 0.0;
			});
		});
	}

	private void SwitchDefaultAudioOutput()
	{
		string? text = AudioOutputCatalog.SwitchToNextOutput();
		if (text != null)
		{
			_audioOutputName = text;
			InvalidateIsland();
			return;
		}
		NotificationItem notification = new NotificationItem(0u, GlimbarLocalization.Translate("Audio"), "", GlimbarLocalization.Translate("No other output"), GlimbarLocalization.Translate("Only one playback device is active."), null, NoticeGlyph.Audio, null, "", "");
		_noticeQueue.Enqueue(notification);
		EnqueueHudNotice(notification, null);
		ShowHud(HudKind.Notification, _islandMetrics.HudSeconds, "");
	}
}
