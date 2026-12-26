using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Glimbar.App.Features.Activity;
using Glimbar.App.Features.Demo;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Runtime;
using Glimbar.Core.Agents.Activity;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;

namespace Glimbar.App.Features.Connectivity;

internal sealed class AudioCoordinator : IDisposable
{
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly Stopwatch _uptimeStopwatch;
	private readonly Action<Action> _post;
	private readonly Action _invalidateIsland;
  private readonly HudCoordinator _hud;
  private readonly NotificationCoordinator _notifications;
	private readonly IslandPanelState _panelState;
  private readonly PrivacyConsentMonitor _privacyConsent;
	private readonly float _hudSeconds;
	// Built later in composition; audio starts no monitoring until the lifecycle runs.
	private DemoCoordinator _demo = null!;
	private ControlListCoordinator _controlList = null!;
	private LiveActivityCoordinator _activity = null!;
	private RedrawRequest _redraw = null!;
	private readonly AudioOutputService _audioOutputService = new();
	private readonly AppVolumeMixer _appMixer;
	private readonly VolumeFlyoutHider _volumeFlyoutHider = new();
	private readonly AudioSessionMonitor _audioSessionMonitor = new();
	private readonly MicrophoneTest _microphoneTest = new();
	private readonly ActiveDurationTracker _activeDurationTracker = new();
	private VolumeKeyHook? _volumeKeyHook;
	private bool _callPreview;
	private string _audioOutputName = "";
	private string _audioInputName = "";
	private double _nextAudioRefreshAt;
	private double _micTestUntil;
	private DevicePickerState _devicePickerState = DevicePickerState.Empty;
	private CardPanel _devicePickerCardPanel = CardPanel.Call;
	private IReadOnlyList<AudioOutput> _currentAudioOutputs = Array.Empty<AudioOutput>();
	private IReadOnlyList<AudioOutput> _availableAudioOutputs = Array.Empty<AudioOutput>();
	private int _audioOutputRefreshPending;
	private volatile bool _defaultAudioDeviceChanged;
	private volatile bool _audioDevicesChanged;
	private volatile bool _audioRefreshRequested;
	private bool _outputStarted;
	private bool _sessionStarted;
	private bool _disposed;

	internal AudioCoordinator(
		RuntimeSettingsStore settingsStore,
		Stopwatch uptimeStopwatch,
		Action<Action> post,
		Action invalidateIsland,
    HudCoordinator hud,
    NotificationCoordinator notifications,
		IslandPanelState panelState,
    PrivacyConsentMonitor privacyConsent,
		float hudSeconds)
	{
		_settingsStore = settingsStore;
		_uptimeStopwatch = uptimeStopwatch;
		_post = post;
		_invalidateIsland = invalidateIsland;
    _hud = hud;
    _notifications = notifications;
		_panelState = panelState;
    _privacyConsent = privacyConsent;
		_hudSeconds = hudSeconds;
		_appMixer = new AppVolumeMixer(apps => _post(() =>
		{
			if (!_disposed && _settingsStore.Current.AppVolumeEnabled) UpdateAppVolumes(apps);
		}));
	}

	internal void AttachCollaborators(
		DemoCoordinator demo,
		ControlListCoordinator controlList,
		LiveActivityCoordinator activity,
		RedrawRequest redraw)
	{
		_demo = demo;
		_controlList = controlList;
		_activity = activity;
		_redraw = redraw;
	}

	internal VolumeSnapshot VolumeSnapshot => _audioOutputService.VolumeSnapshot;
	internal IReadOnlyList<AudioOutput> Outputs => _currentAudioOutputs;
	internal event Action<IReadOnlyList<AudioOutput>>? OutputsChanged;
	internal void RequestOutputList() => _nextAudioRefreshAt = 0;
	internal IReadOnlyList<AppVolume> AppVolumes { get; private set; } = [];
	internal IReadOnlyList<AppVolume> AppBadgeSources { get; private set; } = [];
	internal bool AppVolumeEnabled => _settingsStore.Current.AppVolumeEnabled;
	internal bool CallPreview => _callPreview;
	internal DevicePickerState Picker => _devicePickerState;
	internal string OutputName => _audioOutputName;
	internal string InputName => _audioInputName;
	internal MicSnapshot MicSnapshot => _audioSessionMonitor.MicSnapshot;
	internal bool IsCallSessionActive => _activeDurationTracker.IsSessionActive;
	internal bool HasVolumeFlyout => _volumeFlyoutHider.HasFlyout();

	internal static IReadOnlyList<CalendarEvent> CreateDemoCalendarEvents()
	{
		DateTimeOffset dateTimeOffset = DateTimeOffset.Now.AddMinutes(12.0);
		return [new CalendarEvent("Design review", dateTimeOffset, dateTimeOffset.AddMinutes(30.0), false, "https://us02web.zoom.us/j/81234567890")];
	}

	internal void StartOutputMonitoring()
	{
		if (_outputStarted) return;
		_outputStarted = true;
		_audioOutputService.VolumePopupRequested += OnVolumePopupRequested;
		_audioOutputService.ReadoutChanged += OnReadoutChanged;
		_audioOutputService.DefaultDeviceChanged += OnDefaultDeviceChanged;
		_audioOutputService.EndpointsChanged += OnEndpointsChanged;
		_audioOutputService.SetAutoSwitchHeadphones(_settingsStore.Current.AutoSwitchHeadphones);
		_audioOutputService.StartMonitoring();
		_appMixer.SetEnabled(AppVolumeEnabled);
	}

	internal void ResumeMonitoring()
	{
		if (_disposed) return;
		if (_outputStarted) _audioOutputService.ResumeMonitoring();
		_appMixer.Rebind();
		if (_sessionStarted) _audioSessionMonitor.RequestDeviceRebind();
		_nextAudioRefreshAt = 0;
	}

	internal void StartSessionMonitoring()
	{
		if (_sessionStarted) return;
		_sessionStarted = true;
		_audioSessionMonitor.SnapshotChanged += OnSessionSnapshotChanged;
		_audioSessionMonitor.DevicesChanged += OnSessionDevicesChanged;
		_audioSessionMonitor.RefreshRequested += OnSessionRefreshRequested;
		_audioSessionMonitor.MuteMemoryChanged += OnMuteMemoryChanged;
		AppSettings settings = _settingsStore.Current;
		_audioSessionMonitor.Start(new MicMuteMemory(settings.MicSwitchMuted, settings.MicSwitchIds));
	}

	internal void QueueVolumeChange(float level, bool unmute = false) => _audioOutputService.QueueVolumeChange(level, unmute);

	internal void SetAppVolume(int id, float level) => _appMixer.SetLevel(id, level);

	internal void StepAppVolume(int id, int steps, string appKey) =>
		_appMixer.Step(id, steps, app => ShowAppVolume(appKey, app));

	internal void ToggleAppMute(int id, string? appKey = null) =>
		_appMixer.ToggleMute(id, appKey == null ? null : app => ShowAppVolume(appKey, app));

	private void UpdateAppVolumes(IReadOnlyList<AppVolume> apps)
	{
		AppVolumes = apps;
		_controlList.RefreshAppMixer();
		// Level-only changes affect the mixer and HUD, not the taskbar's static frame.
		if (AppVolume.SameBadges(AppBadgeSources, apps)) return;
		AppBadgeSources = apps;
		_invalidateIsland();
	}

	private void ShowAppVolume(string appKey, AppVolume app) => _post(() =>
	{
		if (!_disposed && AppVolumeEnabled && _settingsStore.Current.ShowVolumeHud)
			_hud.ShowAppVolume(_hudSeconds, appKey, app);
	});

	internal void QueueDefaultDeviceRefresh() => _audioOutputService.QueueDefaultDeviceRefresh();
	internal void QueueMuteToggle() => _audioOutputService.QueueMuteToggle();

	internal void RequestMuteToggle(string source) => _audioSessionMonitor.RequestMuteToggle(source);

	internal IReadOnlyList<string> GetMicrophoneAppIds() => _audioSessionMonitor.GetMicrophoneAppIds();

	internal float PollPeakLevel() => _audioOutputService.PollPeakLevel();

	internal float GetLatestMicPeakLevel() => _audioSessionMonitor.GetLatestPeakLevel();

	internal bool ObserveCallActivity(bool byApp, double nowSeconds)
	{
		bool previous = IsCallSessionActive;
		_activeDurationTracker.Observe(byApp || DemoEnvironment.CallState.Length > 0, nowSeconds);
		return previous != IsCallSessionActive;
	}

	internal CallState BuildCallState(double nowSeconds, string currentEventRemaining)
	{
		MicSnapshot mic = _audioSessionMonitor.MicSnapshot;
    PrivacySnapshot privacy = _privacyConsent.Snapshot;
		bool micMuted = DemoEnvironment.CallState.Length > 0 ? DemoEnvironment.CallState == "muted" : mic.Muted;
		CallState callState = new CallState(_activeDurationTracker.IsSessionActive,
			_activeDurationTracker.GetActiveDuration(nowSeconds), micMuted, currentEventRemaining,
			DemoEnvironment.CallState.Length > 0 ? "" : mic.App, 0f, 0f, _microphoneTest.IsRunning(),
			privacy.Camera && !_callPreview, privacy.Screen);
		if (_demo.Mode == "devices")
		{
			callState.MicLevel = 0.18f + 0.16f * MathF.Sin((float)nowSeconds * 3.1f);
			callState.SpeakerLevel = 0.25f + 0.2f * MathF.Sin((float)nowSeconds * 2.3f);
			return callState;
		}
		if (!_panelState.IsExpanded(CardPanel.Call)) return callState;
		callState.MicLevel = _audioSessionMonitor.GetLatestPeakLevel();
		callState.SpeakerLevel = _audioOutputService.PollPeakLevel();
		return callState;
	}

	internal void Tick(double nowSeconds, bool callOpen, bool controlsOpen, bool controlsHasAudioSelector)
	{
		if (_microphoneTest.IsRunning() && (!callOpen || nowSeconds >= _micTestUntil))
			_microphoneTest.Stop();
		if (callOpen && (_audioSessionMonitor.GetLatestPeakLevel() > 0.003f || _audioOutputService.PollPeakLevel() > 0.003f))
			_redraw.Request();
		if (_devicePickerState.Kind != DevicePickerKind.None && !_panelState.IsVisible(_devicePickerCardPanel))
			_devicePickerState = DevicePickerState.Empty;
		if ((callOpen || (controlsOpen && controlsHasAudioSelector) || OutputsChanged != null) && nowSeconds >= _nextAudioRefreshAt)
		{
			_nextAudioRefreshAt = nowSeconds + 5;
			RefreshAudioOutputs();
		}
	}

	internal void TickBackground(double nowSeconds, bool volumeHudActive)
	{
		SyncVolumeKeyHook();
		_audioOutputService.QueueDeviceScanIfDue(nowSeconds, volumeHudActive);
	}

	internal void ProcessPendingAudioChanges()
	{
		if (_defaultAudioDeviceChanged)
		{
			_defaultAudioDeviceChanged = false;
			_audioOutputService.QueueDefaultDeviceRefresh();
		}
		if (_audioDevicesChanged)
		{
			_audioDevicesChanged = false;
			_audioSessionMonitor.RequestDeviceRebind();
		}
		if (_audioRefreshRequested)
		{
			_audioRefreshRequested = false;
			_audioSessionMonitor.DispatchPendingRefresh();
		}
	}

	internal void EnableVolumeFlyoutHidingIfConfigured()
	{
		if (_settingsStore.Current.ReplaceVolumeFlyout)
			_volumeFlyoutHider.TryEnableHiding();
	}

	internal void ApplySettings(AppSettings settings, AppSettings? previous)
	{
		if (_outputStarted && previous?.AutoSwitchHeadphones != settings.AutoSwitchHeadphones)
			_audioOutputService.SetAutoSwitchHeadphones(settings.AutoSwitchHeadphones);
		if (_outputStarted && settings.AppVolumeEnabled != previous?.AppVolumeEnabled)
		{
			_appMixer.SetEnabled(settings.AppVolumeEnabled);
			if (!settings.AppVolumeEnabled) UpdateAppVolumes([]);
		}
		if (previous is null || settings.ReplaceVolumeFlyout == previous.ReplaceVolumeFlyout) return;
		if (settings.ReplaceVolumeFlyout) _volumeFlyoutHider.TryEnableHiding();
		else _volumeFlyoutHider.DisableAndRestoreFlyouts();
	}

	internal void ApplyIgnoredApps(IReadOnlyCollection<string> ignoredApps) =>
		_audioSessionMonitor.SetIgnoredApps(ignoredApps);

	internal void SetCallPreview(bool visible) => _callPreview = visible;

	internal void CloseDevicePicker()
	{
		_devicePickerState = DevicePickerState.Empty;
		_invalidateIsland();
	}

	internal void HandleCallClick(IslandWindow window, Hit hit, Func<int, string?> eventLinkAt)
	{
		switch (hit.Kind)
		{
			case IslandHit.MicToggle:
				_audioSessionMonitor.RequestMuteToggle("from the island");
				break;
			case IslandHit.CallOutput:
			case IslandHit.CallInput:
				_devicePickerCardPanel = window.PanelController.CurrentPanel;
				ToggleDevicePicker(hit.Kind == IslandHit.CallOutput ? DevicePickerKind.Output : DevicePickerKind.Input);
				break;
			case IslandHit.DevicePick:
				SelectAudioDevice(hit.Index);
				break;
			case IslandHit.DevicePickerClose:
				_devicePickerState = DevicePickerState.Empty;
				break;
			case IslandHit.CallPreview:
				_callPreview = !_callPreview;
				_invalidateIsland();
				break;
			case IslandHit.CallTestSound:
				MicrophoneTest.PlayTestSound();
				break;
			case IslandHit.CallTestMic:
				ToggleMicrophoneTest();
				break;
			case IslandHit.CallJoin:
				if (eventLinkAt(hit.Index) is { Length: > 0 } link)
					NotificationCoordinator.OpenPath(link);
				break;
		}
	}

	internal void SwitchDefaultAudioOutput()
	{
		string? text = AudioOutputCatalog.SwitchToNextOutput();
		if (text != null)
		{
			_audioOutputName = text;
			_invalidateIsland();
			return;
		}
		NotificationItem notification = new NotificationItem(0u, GlimbarLocalization.Translate("Audio"), "",
			GlimbarLocalization.Translate("No other output"),
			GlimbarLocalization.Translate("Only one playback device is active."),
			null, NoticeGlyph.Audio, null, "", "");
		_notifications.Publish(notification, null);
	}

	private void OnVolumePopupRequested() => _post(ShowVolumeHud);

	private void OnReadoutChanged() => _post(_invalidateIsland);

	private void OnEndpointsChanged() => _post(() =>
	{
		if (_disposed) return;
		_appMixer.Rebind();
		_nextAudioRefreshAt = 0;
		_controlList.RefreshBluetoothAudio();
	});

	private void OnDefaultDeviceChanged() =>
		_post(() =>
		{
			_defaultAudioDeviceChanged = true;
			_nextAudioRefreshAt = 0.0;
			_invalidateIsland();
		});

	private void OnSessionSnapshotChanged() => _post(_activity.HandleMicMuteChanged);

	private void OnSessionDevicesChanged() =>
		_post(() =>
		{
			_audioDevicesChanged = true;
			_invalidateIsland();
		});

	private void OnSessionRefreshRequested() =>
		_post(() =>
		{
			_audioRefreshRequested = true;
			_invalidateIsland();
		});

	private void OnMuteMemoryChanged(MicMuteMemory memory) =>
		_post(() =>
		{
			_settingsStore.QueueEdit(settings => settings with
			{
				MicSwitchMuted = memory.Muted,
				MicSwitchIds = memory.Ids
			});
			_invalidateIsland();
		});

	private void SyncVolumeKeyHook()
	{
		bool shouldHookVolumeKeys = _settingsStore.Current.ShowVolumeHud;
		if (shouldHookVolumeKeys == (_volumeKeyHook != null)) return;
		if (shouldHookVolumeKeys)
		{
			_volumeKeyHook = new VolumeKeyHook(HandleVolumeKey);
			return;
		}
		_volumeKeyHook?.Dispose();
		_volumeKeyHook = null;
	}

	private void HandleVolumeKey(bool increase)
	{
		VolumeSnapshot volume = _audioOutputService.VolumeSnapshot;
		// At the endpoints the audio service may not raise a level change event.
		bool atLimit = increase ? volume.Level >= 0.995f && !volume.Muted : volume.Level <= 0.005f || volume.Muted;
		if (atLimit) _post(ShowVolumeHud);
	}

	private void ShowVolumeHud()
	{
		if (_volumeFlyoutHider.IsProbing()) return;
		AppSettings settings = _settingsStore.Current;
		if (settings.ReplaceVolumeFlyout) _volumeFlyoutHider.KeepFlyoutsHidden();
		if (settings.ShowVolumeHud && !_panelState.HasOpenVolumeControl())
		{
			if (TaskbarActivator.LoopDebugEnabled)
			{
				VolumeSnapshot volume = _audioOutputService.VolumeSnapshot;
				AppLogger.Log($"Volume: the pop-up is shown at {volume.Level:P0}{(volume.Muted ? ", muted" : "")}");
			}
      _hud.Show(HudKind.Volume, _hudSeconds, "");
		}
	}

	private void RefreshAudioOutputs()
	{
		if (Interlocked.CompareExchange(ref _audioOutputRefreshPending, 1, 0) != 0) return;
		Task.Run(() =>
		{
			try
			{
				IReadOnlyList<AudioOutput> outputs = AudioOutputCatalog.ListOutputs();
				IReadOnlyList<AudioOutput> inputs = AudioOutputCatalog.ListInputs();
				_post(() => ApplyAudioOutputs(outputs, inputs));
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
		_audioOutputName = outputs.FirstOrDefault(output => output.IsDefault)?.Name ?? "";
		_audioInputName = inputs.FirstOrDefault(input => input.IsDefault)?.Name ?? "";
		if (_devicePickerState.Kind != DevicePickerKind.None)
		{
			DevicePickerState picker = _devicePickerState;
			picker.Devices = _devicePickerState.Kind == DevicePickerKind.Output ? outputs : inputs;
			_devicePickerState = picker;
		}
		OutputsChanged?.Invoke(outputs);
		_redraw.Request();
	}

	private void ToggleDevicePicker(DevicePickerKind kind)
	{
		if (_devicePickerState.Kind == kind)
		{
			_devicePickerState = DevicePickerState.Empty;
			_invalidateIsland();
			return;
		}
		_controlList.CloseIfOpen();
		_devicePickerState = new DevicePickerState(kind,
			kind == DevicePickerKind.Output ? _currentAudioOutputs : _availableAudioOutputs);
		RefreshAudioOutputs();
		_invalidateIsland();
	}

	private void SelectAudioDevice(int index)
	{
		DevicePickerState picker = _devicePickerState;
		_devicePickerState = DevicePickerState.Empty;
		if (index < 0 || index >= picker.Devices.Count)
		{
			_invalidateIsland();
			return;
		}
		AudioOutput selectedDevice = picker.Devices[index];
		if (picker.Kind == DevicePickerKind.Output) _audioOutputName = selectedDevice.Name;
		else _audioInputName = selectedDevice.Name;
		_invalidateIsland();
		Task.Run(() =>
		{
			bool switched = picker.Kind == DevicePickerKind.Input
				? AudioOutputCatalog.SetDefaultInput(selectedDevice.Id)
				: AudioOutputCatalog.SetDefaultOutput(selectedDevice.Id);
			_post(() =>
			{
				if (!switched)
				{
          _notifications.Show(GlimbarLocalization.Translate("Audio"),
						GlimbarLocalization.TranslateFormat("Windows would not switch to {0}.", selectedDevice.Name),
						null, 0f, NoticeGlyph.Warning);
				}
				else if (picker.Kind == DevicePickerKind.Input)
				{
					_audioDevicesChanged = true;
				}
				_nextAudioRefreshAt = 0.0;
			});
		});
	}

	private void ToggleMicrophoneTest()
	{
		if (_microphoneTest.IsRunning()) _microphoneTest.Stop();
		else if (_microphoneTest.TryStart()) _micTestUntil = _uptimeStopwatch.Elapsed.TotalSeconds + 12.0;
		else
		{
      _notifications.Show(GlimbarLocalization.Translate("No microphone"),
				GlimbarLocalization.Translate("Windows has no microphone to listen to."),
				null, 0f, NoticeGlyph.Warning);
		}
	}

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;
		if (_outputStarted)
		{
			_audioOutputService.VolumePopupRequested -= OnVolumePopupRequested;
			_audioOutputService.ReadoutChanged -= OnReadoutChanged;
			_audioOutputService.DefaultDeviceChanged -= OnDefaultDeviceChanged;
			_audioOutputService.EndpointsChanged -= OnEndpointsChanged;
		}
		if (_sessionStarted)
		{
			_audioSessionMonitor.SnapshotChanged -= OnSessionSnapshotChanged;
			_audioSessionMonitor.DevicesChanged -= OnSessionDevicesChanged;
			_audioSessionMonitor.RefreshRequested -= OnSessionRefreshRequested;
			_audioSessionMonitor.MuteMemoryChanged -= OnMuteMemoryChanged;
		}
		_volumeKeyHook?.Dispose();
		_volumeKeyHook = null;
		_volumeFlyoutHider.Dispose();
		_audioSessionMonitor.Dispose();
		_appMixer.Dispose();
		_audioOutputService.Dispose();
		_microphoneTest.Dispose();
	}
}
