using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Windowing;
using Glimbar.Shell.Taskbar;
using Glimbar.Services.Integrations;
using Glimbar.Platform.Interop;

namespace Glimbar.App;

internal sealed partial class IslandController
{
	private readonly List<nint> _windowScreenHandles = new();
	private readonly StringBuilder _windowScreenSignatureBuilder = new();
	private string _windowScreenSignature = "";

	private string BuildWindowHandleSignature(ShellState? shell, double nowSeconds)
	{
		if (shell is null || _secondaryTaskbarOverlays.Count == 0 || _taskbarProgressMode == 0)
		{
			return "";
		}
		int count = shell.Windows.Count;
		if (ReferenceEquals(_windowScreenSignatureSource, shell.Windows) && _windowScreenHandles.Count == count
			&& nowSeconds < _nextWindowScreenCheckAt)
		{
			return _windowScreenSignature;
		}
		_windowScreenSignatureSource = shell.Windows;
		_nextWindowScreenCheckAt = nowSeconds + 0.5;
		bool unchanged = _windowScreenHandles.Count == count;
		if (!unchanged)
		{
			_windowScreenHandles.Clear();
			for (int i = 0; i < count; i++) _windowScreenHandles.Add(0);
		}
		for (int i = 0; i < count; i++)
		{
			nint monitor = Win32NativeApi.MonitorFromWindow(shell.Windows[i].Handle, 2u);
			if (_windowScreenHandles[i] != monitor)
			{
				_windowScreenHandles[i] = monitor;
				unchanged = false;
			}
		}
		if (unchanged) return _windowScreenSignature;
		_windowScreenSignatureBuilder.Clear();
		foreach (nint monitor in _windowScreenHandles) _windowScreenSignatureBuilder.Append(monitor).Append(',');
		return _windowScreenSignature = _windowScreenSignatureBuilder.ToString();
	}

	private BarInputs UpdateBarInputs(double nowSeconds, out bool changed) =>
		CaptureBarInputs(nowSeconds, GetKeyboardSnapshot(nowSeconds), out changed);

	internal BarInputs CaptureBarInputs(double nowSeconds,
		(long Layout, bool? ChineseMode, bool IsMicrosoftPinyin, bool ShowInputRegion) keyboard, out bool changed)
	{
		var media = _mediaSession.Snapshot;
		var pins = GetBarPins();
		_taskbarShellHost?.SetPinnedApps(pins.Pins);
		var shell = _taskbarShellHost?.ShellState;
		if (shell is not null)
			ResolvePinCommands(pins, shell);

		string windowScreens = BuildWindowHandleSignature(shell, nowSeconds);
		shell ??= ShellState.Empty;
		long clockBucket = DateTime.Now.Ticks / (_settings.TaskbarClockSeconds
			? TimeSpan.TicksPerSecond : TimeSpan.TicksPerMinute);
		string? timer = _focusTimer.IsActive() ? _focusTimer.GetRemainingText(nowSeconds) : null;
		var volume = _audioOutputService.VolumeSnapshot;
		var power = _powerStatusMonitor.Snapshot;
		var network = _networkStatusMonitor?.Snapshot ?? default;
		bool allTray = _settings.TaskbarAllTrayIcons;
		bool quiet = GetFocusAssistEnabled(nowSeconds);
		if (_barInputs is { } previous && previous.WindowScreens == windowScreens && previous.Shell == shell &&
			ReferenceEquals(previous.AppOrder, _settings.TaskbarAppOrder) &&
			ReferenceEquals(previous.TrayOrder, _settings.TaskbarTrayOrder) &&
			ReferenceEquals(previous.TrayVisibility, _settings.TaskbarTrayVisibility) &&
			previous.Pins == pins && previous.Minute == clockBucket && previous.Music == media.HasSession &&
			previous.Playing == media.IsPlaying && previous.Artwork == _mediaArtworkVersion &&
			previous.Timer == timer && previous.Volume == volume && previous.Power == power &&
			previous.Network == network && previous.AllTray == allTray &&
			previous.Keyboard == keyboard &&
			previous.ShowMediaControls == _settings.TaskbarMediaControls &&
			previous.ShowClockSeconds == _settings.TaskbarClockSeconds && previous.Quiet == quiet)
		{
			changed = false;
			return previous;
		}

		// Keep the published snapshot untouched until RefreshTaskbarScenes commits it.
		changed = true;
		return new BarInputs(windowScreens, shell, pins, clockBucket, media.HasSession, media.IsPlaying,
			_mediaArtworkVersion, timer, volume, power, network, allTray, keyboard.Layout, quiet,
			keyboard.ChineseMode, _settings.TaskbarMediaControls, _settings.TaskbarClockSeconds,
			isMicrosoftPinyin: keyboard.IsMicrosoftPinyin, showInputRegion: keyboard.ShowInputRegion)
		{ AppOrder = _settings.TaskbarAppOrder, TrayOrder = _settings.TaskbarTrayOrder, TrayVisibility = _settings.TaskbarTrayVisibility };
	}

	private bool GetFocusAssistEnabled(double nowSeconds)
	{
		if (nowSeconds - _focusAssistCheckedAt < 1.0)
		{
			return _focusAssistEnabled;
		}
		_focusAssistCheckedAt = nowSeconds;
		return _focusAssistEnabled = FocusAssistController.IsFocusAssistEnabled();
	}

	private (long Layout, bool? ChineseMode, bool IsMicrosoftPinyin, bool ShowInputRegion) GetKeyboardSnapshot(double nowSeconds)
	{
		if (!_settings.TaskbarInputLanguage)
		{
			_keyboardLayoutCheckedAt = double.NegativeInfinity;
			_keyboardLayoutId = 0;
			_keyboardShowInputRegion = true;
			_keyboardInputChineseMode = null;
			return (0L, null, false, true);
		}
		if (nowSeconds - _keyboardLayoutCheckedAt >= 0.25)
		{
			_keyboardLayoutCheckedAt = nowSeconds;
			if (nowSeconds >= _nextKeyboardLayoutsRefreshAt)
			{
				_nextKeyboardLayoutsRefreshAt = nowSeconds + 2.0;
				_keyboardLoadedLayouts = KeyboardLayoutService.GetLoadedLayouts();
			}
			nint foreground = _loopForeignForegroundWindow;
			if (foreground == 0)
				foreground = _primaryTaskbarOverlay?.LastPolledForegroundWindow ?? 0;
			long[] loadedLayouts = _keyboardLoadedLayouts;
			_keyboardLayoutId = KeyboardLayoutService.PollWindowLayout(
				loadedLayouts.Length, foreground, _keyboardLayoutId);
			_keyboardShowInputRegion = LanguageTag.HasRegionDistinction(_keyboardLayoutId, loadedLayouts);
		}

		// Only the Windows poll is throttled. Pick up a completed IME read on the next frame.
		(_keyboardInputChineseMode, bool isMicrosoftPinyin) = KeyboardLayoutService.GetCachedInputMode(_keyboardLayoutId);
		return (_keyboardLayoutId, _keyboardInputChineseMode, isMicrosoftPinyin, _keyboardShowInputRegion);
	}

	internal static bool CanReuseTaskbarApps(BarInputs? previous, BarInputs next) =>
		previous is not null && ReferenceEquals(previous.Pins, next.Pins) &&
		ReferenceEquals(previous.AppOrder, next.AppOrder) &&
		ReferenceEquals(previous.Shell.Windows, next.Shell.Windows) &&
		ReferenceEquals(previous.Shell.Running, next.Shell.Running) && previous.WindowScreens == next.WindowScreens;

	internal static bool CanReuseTaskbarLayout(TaskbarScene? previous, TaskbarScene next) =>
		previous is not null && ReferenceEquals(previous.Apps, next.Apps) && SameTrayLayout(previous.Tray, next.Tray) &&
		previous.Quick == next.Quick && previous.Extras.HasMusic == next.Extras.HasMusic &&
		previous.Extras.Timer == next.Extras.Timer && previous.Input == next.Input &&
		previous.ShowClockSeconds == next.ShowClockSeconds;

	private static bool SameTrayLayout(IReadOnlyList<TrayIconState> left, IReadOnlyList<TrayIconState> right)
	{
		if (ReferenceEquals(left, right))
			return true;
		if (left.Count != right.Count)
			return false;
		for (int index = 0; index < left.Count; index++)
		{
			if (left[index].Shown != right[index].Shown || left[index].Id != right[index].Id)
				return false;
		}
		return true;
	}

	internal TaskbarScene BuildTaskbarScene(BarInputs inputs)
	{
		var shell = inputs.Shell;
		var apps = _taskbarScene is { } previous && CanReuseTaskbarApps(_barInputs, inputs)
			? previous.Apps : BuildAppsForMonitor(inputs, null);
		var quick = new QuickStatus(inputs.Network, inputs.Volume.Level, inputs.Volume.Muted,
			inputs.Power.HasBattery, inputs.Power.Percent, inputs.Power.IsCharging, inputs.Power.OnAc);
		var extras = new TaskbarExtras(inputs.ShowMediaControls && inputs.Music,
			inputs.Playing, _mediaArtwork, inputs.Timer);
		if (_barInputs is { } old && _taskbarScene is { } scene && ReferenceEquals(shell, old.Shell) &&
			ReferenceEquals(inputs.TrayOrder, old.TrayOrder) && ReferenceEquals(inputs.TrayVisibility, old.TrayVisibility) &&
			inputs.AllTray == old.AllTray && inputs.Keyboard == old.Keyboard &&
			inputs.ShowMediaControls == old.ShowMediaControls &&
			inputs.ShowClockSeconds == old.ShowClockSeconds)
			return scene with { Apps = apps, Quick = quick, Extras = extras, Now = DateTime.Now,
				ShowClockSeconds = inputs.ShowClockSeconds, Quiet = inputs.Quiet };
		var tray = ArrangeTrayIcons(shell.Tray, inputs.AllTray, inputs.TrayOrder, inputs.TrayVisibility);
		LanguageTag.LanguageTagValue? language = inputs.InputKeyboard == 0 ? null
			: LanguageTag.FromLanguageId(inputs.InputKeyboard, inputs.ChineseInputMode, inputs.IsMicrosoftPinyin);
		// Without another loaded region for the same language, the subtitle distinguishes nothing.
		// The renderer already draws a region-less tag on one centred line and sizes its slot for it.
		if (language is { } tag && !inputs.ShowInputRegion)
			language = tag with { Region = "" };
		return new TaskbarScene(apps, shell.AppIcons, tray, quick, extras, DateTime.Now, shell.IsIconLoading,
			shell.GetWindowBadge, shell.LargeIcons, shell.GetAppBadge, language, inputs.Quiet)
		{ ShowClockSeconds = inputs.ShowClockSeconds };
	}

	private List<TaskbarApp> BuildAppsForMonitor(BarInputs inputs, TaskbarOverlayController? bar)
	{
		bool primary = bar == null || bar == _primaryTaskbarOverlay;
		bool filter = _secondaryTaskbarOverlays.Count > 0 && _taskbarProgressMode != TaskProgressVisibility.AllScreens;
		nint monitor = filter ? (bar ?? _primaryTaskbarOverlay)?.GetMonitorHandle() ?? 0 : 0;
		var aliases = GetStartMenuLaunchMap(inputs.Pins, inputs.Shell);
		var windows = new List<TaskWindow>(inputs.Shell.Windows.Count);
		for (int i = 0; i < inputs.Shell.Windows.Count; i++)
		{
			var window = inputs.Shell.Windows[i];
			// BuildWindowHandleSignature sampled this same window list for every monitor.
			if (filter && !TaskProgressVisibility.ShouldShowOnScreen(_taskbarProgressMode, primary, _windowScreenHandles[i] == monitor))
				continue;

			windows.Add(aliases.TryGetValue(window.AppKey, out var key) ? window with { AppKey = key } : window);
		}

		var apps = TrayAppResolver.GroupWindowsWithPins(inputs.Pins.Pins, windows)
			.Select(app => !app.IsPinned && inputs.Shell.Running.TryGetValue(app.AppKey, out var running)
				? app with { Name = running.Name } : app)
			.ToList();
		return TaskbarSlotSorter.OrderByKeySequence(apps, app => app.AppKey, inputs.AppOrder).ToList();
	}

	private BarPins GetBarPins()
	{
		var source = _settings.TaskbarPins ?? LoadBarPins();
		if (_barPins is { } cached && cached.From == source)
			return cached;

		var (apps, aliases) = TaskbarPinStore.BuildPinnedApps(source);
		return _barPins = new BarPins(source, apps, aliases);
	}

	private IReadOnlyList<TaskbarPin> LoadBarPins()
	{
		var source = TaskbarPinStore.ReadPins();
		_pendingSettingsUpdates.Enqueue(settings => settings.TaskbarPins != null ? settings : settings with
		{
			TaskbarPins = source,
			TaskbarWindowsPins = source.Select(pin => pin.Path).ToList().AsReadOnly()
		});
		return source;
	}
}
