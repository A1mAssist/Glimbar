using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Focus;
using Glimbar.App.Features.Media;
using Glimbar.App.Runtime;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;
using BarInputs = Glimbar.App.BarInputs;
using BarPins = Glimbar.App.BarPins;

namespace Glimbar.App.Features.Taskbar;

internal sealed class TaskbarSceneCoordinator
{
	private const double WindowScreenRefreshSeconds = 2.0;
	private static readonly BarPins NoPins = new([], [], new Dictionary<string, string>());

	private readonly RuntimeSettingsStore _settingsStore;
  private readonly TaskbarOverlayCoordinator _taskbarOverlays;
	private readonly Func<nint> _loopForegroundWindow;
  private readonly FocusTimerCoordinator _focus;
  private readonly QuickSettingsCoordinator _quickSettings;
  private readonly AudioCoordinator _audio;
  private readonly PowerCoordinator _power;
	// Built later in composition, and they read this coordinator back while being constructed.
	private TaskbarLayoutCoordinator _taskbarLayout = null!;
	private MediaCoordinator _media = null!;

	private readonly List<nint> _windowScreenHandles = new();
	private readonly StringBuilder _windowScreenSignatureBuilder = new();
	private string _windowScreenSignature = "";
	private nint _windowScreenForegroundWindow;
	private IReadOnlyList<TaskWindow>? _windowScreenSignatureSource;
	private double _nextWindowScreenCheckAt;

	internal TaskbarSceneCoordinator(
		RuntimeSettingsStore settingsStore,
    TaskbarOverlayCoordinator taskbarOverlays,
		Func<nint> loopForegroundWindow,
    FocusTimerCoordinator focus,
    QuickSettingsCoordinator quickSettings,
    AudioCoordinator audio,
    PowerCoordinator power)
	{
		_settingsStore = settingsStore;
    _taskbarOverlays = taskbarOverlays;
		_loopForegroundWindow = loopForegroundWindow;
    _focus = focus;
    _quickSettings = quickSettings;
    _audio = audio;
    _power = power;
	}

	internal void AttachCollaborators(TaskbarLayoutCoordinator taskbarLayout, MediaCoordinator media)
	{
		_taskbarLayout = taskbarLayout;
		_media = media;
	}

	internal TaskbarScene? PrimaryScene { get; set; }

	internal BarInputs? Inputs { get; set; }

	internal Dictionary<TaskbarOverlayController, TaskbarScene> ScenesByOverlay { get; } = new();

	internal TaskbarScene? GetScene(TaskbarOverlayController? bar)
	{
		if (bar == null || !ScenesByOverlay.TryGetValue(bar, out TaskbarScene? value))
		{
			return PrimaryScene;
		}
		return value;
	}

	internal void ClearArtwork()
	{
		if (PrimaryScene is { } scene) scene.Extras.Artwork = null;
		foreach (var secondary in ScenesByOverlay.Values) secondary.Extras.Artwork = null;
	}

	private string BuildWindowHandleSignature(ShellState? shell, double nowSeconds, nint foregroundWindow)
	{
    if (shell is null || _taskbarOverlays.SecondaryOverlays.Count == 0 || _taskbarOverlays.ProgressMode == 0)
		{
			return "";
		}
		int count = shell.Windows.Count;
		bool sameWindows = ReferenceEquals(_windowScreenSignatureSource, shell.Windows) && _windowScreenHandles.Count == count;
		bool foregroundChanged = foregroundWindow != _windowScreenForegroundWindow;
		if (sameWindows && !foregroundChanged && nowSeconds < _nextWindowScreenCheckAt)
		{
			return _windowScreenSignature;
		}
		_windowScreenSignatureSource = shell.Windows;
		_windowScreenForegroundWindow = foregroundWindow;
		_nextWindowScreenCheckAt = nowSeconds + WindowScreenRefreshSeconds;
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

	internal BarInputs UpdateBarInputs(double nowSeconds, out bool changed) =>
    CaptureBarInputs(nowSeconds, _quickSettings.GetKeyboardSnapshot(nowSeconds), out changed);

	private BarInputs CaptureBarInputs(double nowSeconds,
		(long Layout, bool? ChineseMode, bool IsMicrosoftPinyin, bool ShowInputRegion) keyboard, out bool changed)
	{
		AppSettings settings = _settingsStore.Current;
		var media = _media.Session.Snapshot;
		TaskbarShellHost? shellHost = _taskbarOverlays.ShellHost;
		var pins = settings.CustomTaskbar ? _taskbarLayout.GetBarPins() : NoPins;
		if (shellHost is { NativeTaskbar: true })
			shellHost.SetForegroundWindow(settings.MenuBarShowAppName ? _loopForegroundWindow() : 0,
				showTray: !settings.CompactMenuBar && settings.MenuBarShowTray);
		else shellHost?.SetPinnedApps(pins.Pins);
		var shell = shellHost?.ShellState;
		if (shell is not null && settings.CustomTaskbar)
			_taskbarLayout.ResolvePinCommands(pins, shell);

		string windowScreens = BuildWindowHandleSignature(shell, nowSeconds, _loopForegroundWindow());
		shell ??= ShellState.Empty;
		bool compact = settings.MacMenuBar && settings.CompactMenuBar;
		bool clock = !settings.MacMenuBar || !compact && settings.MenuBarShowClock;
		long clockBucket = !clock ? 0 : DateTime.Now.Ticks / (settings.TaskbarClockSeconds
			? TimeSpan.TicksPerSecond : TimeSpan.TicksPerMinute);
		string? timer = !compact && settings.TaskbarFocusTimer ? _focus.GetBarTimerText(nowSeconds) : null;
		bool timerPaused = timer is not null && _focus.IsPaused;
    var volume = _audio.VolumeSnapshot;
    var power = _power.Snapshot;
    var network = _taskbarOverlays.NetworkStatusMonitor?.Snapshot ?? default;
		bool? bluetooth = settings.MacMenuBar ? _quickSettings.BluetoothOn : null;
		bool allTray = settings.TaskbarAllTrayIcons;
		bool showLaunchpad = settings.LaunchpadEnabled && settings.LaunchpadOnTaskbar;
    bool quiet = _quickSettings.IsFocusAssistEnabled(nowSeconds) || _taskbarOverlays.Cards?.Notifications.TemporarilyMuted == true;
		if (Inputs is { } previous && previous.WindowScreens == windowScreens && previous.Shell == shell &&
			ReferenceEquals(previous.AppOrder, settings.TaskbarAppOrder) &&
			ReferenceEquals(previous.TrayOrder, settings.TaskbarTrayOrder) &&
			ReferenceEquals(previous.TrayVisibility, settings.TaskbarTrayVisibility) &&
			previous.Pins == pins && previous.Minute == clockBucket && previous.Music == media.HasSession &&
			previous.Playing == media.IsPlaying && previous.Artwork == _media.ArtworkVersion &&
			previous.Timer == timer && previous.TimerPaused == timerPaused && previous.Volume == volume && previous.Power == power &&
			ReferenceEquals(previous.AppVolumes, _audio.AppBadgeSources) &&
			previous.Network == network && previous.BluetoothOn == bluetooth && previous.AllTray == allTray &&
			previous.Keyboard == keyboard &&
			previous.ShowLaunchpad == showLaunchpad &&
			previous.ShowMediaControls == settings.TaskbarMediaControls &&
			previous.ShowClockSeconds == settings.TaskbarClockSeconds && previous.Quiet == quiet)
		{
			changed = false;
			return previous;
		}

		// Keep the published snapshot untouched until RefreshTaskbarScenes commits it.
		changed = true;
		return new BarInputs(windowScreens, shell, pins, clockBucket, media.HasSession, media.IsPlaying,
			_media.ArtworkVersion, timer, volume, power, network, allTray, keyboard.Layout, quiet,
			keyboard.ChineseMode, settings.TaskbarMediaControls, settings.TaskbarClockSeconds,
			isMicrosoftPinyin: keyboard.IsMicrosoftPinyin, showInputRegion: keyboard.ShowInputRegion, timerPaused: timerPaused)
		{
			AppOrder = settings.TaskbarAppOrder,
			BluetoothOn = bluetooth,
			AppVolumes = _audio.AppBadgeSources,
			TrayOrder = settings.TaskbarTrayOrder,
			TrayVisibility = settings.TaskbarTrayVisibility,
			ShowLaunchpad = showLaunchpad
		};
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
		previous.ShowClockSeconds == next.ShowClockSeconds && previous.ShowLaunchpad == next.ShowLaunchpad;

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
		var appAudio = inputs.AppVolumes.Count == 0 ? null :
			Inputs is { } last && PrimaryScene != null && ReferenceEquals(last.AppVolumes, inputs.AppVolumes) &&
			ReferenceEquals(last.Shell.Running, shell.Running) && ReferenceEquals(last.Pins, inputs.Pins)
				? PrimaryScene.AppAudio : TaskbarAppAudio.Match(inputs.AppVolumes, shell.Running,
					_taskbarLayout.GetStartMenuLaunchMap(inputs.Pins, shell));
		var apps = PrimaryScene is { } previous && CanReuseTaskbarApps(Inputs, inputs)
			? previous.Apps : BuildAppsForMonitor(inputs, null);
		var quick = new QuickStatus(inputs.Network, inputs.Volume.Level, inputs.Volume.Muted,
			inputs.Power.HasBattery, inputs.Power.Percent, inputs.Power.IsCharging, inputs.Power.OnAc) { BluetoothOn = inputs.BluetoothOn };
		var extras = new TaskbarExtras(inputs.ShowMediaControls && inputs.Music,
			inputs.Playing, _media.Artwork, inputs.Timer, inputs.TimerPaused);
		var tray = Inputs is { } old && PrimaryScene != null && ReferenceEquals(shell.Tray, old.Shell.Tray) &&
			ReferenceEquals(inputs.TrayOrder, old.TrayOrder) && ReferenceEquals(inputs.TrayVisibility, old.TrayVisibility) &&
			inputs.AllTray == old.AllTray ? PrimaryScene.Tray :
			TaskbarLayoutCoordinator.ArrangeTrayIcons(shell.Tray, inputs.AllTray, inputs.TrayOrder, inputs.TrayVisibility);
		if (PrimaryScene is { } scene && Inputs is { } prior && ReferenceEquals(shell, prior.Shell) && inputs.Keyboard == prior.Keyboard)
			return scene with { Apps = apps, AppAudio = appAudio, Tray = tray, Quick = quick, Extras = extras, Now = DateTime.Now,
				ShowClockSeconds = inputs.ShowClockSeconds, ShowLaunchpad = inputs.ShowLaunchpad, Quiet = inputs.Quiet };
		LanguageTag.LanguageTagValue? language = inputs.InputKeyboard == 0 ? null
			: LanguageTag.FromLanguageId(inputs.InputKeyboard, inputs.ChineseInputMode, inputs.IsMicrosoftPinyin);
		// Without another loaded region for the same language, the subtitle distinguishes nothing.
		// The renderer already draws a region-less tag on one centred line and sizes its slot for it.
		if (language is { } tag && !inputs.ShowInputRegion)
			language = tag with { Region = "" };
		return new TaskbarScene(apps, shell.AppIcons, tray, quick, extras, DateTime.Now, shell.IsIconLoading,
			shell.GetWindowBadge, shell.LargeIcons, shell.GetAppBadge, language, inputs.Quiet)
		{ AppAudio = appAudio, ShowClockSeconds = inputs.ShowClockSeconds, ShowLaunchpad = inputs.ShowLaunchpad };
	}

	internal List<TaskbarApp> BuildAppsForMonitor(BarInputs inputs, TaskbarOverlayController? bar)
	{
    bool primary = bar == null || bar == _taskbarOverlays.PrimaryOverlay;
    bool filter = _taskbarOverlays.SecondaryOverlays.Count > 0 && _taskbarOverlays.ProgressMode != TaskProgressVisibility.AllScreens;
    nint monitor = filter ? (bar ?? _taskbarOverlays.PrimaryOverlay)?.GetMonitorHandle() ?? 0 : 0;
		var aliases = _taskbarLayout.GetStartMenuLaunchMap(inputs.Pins, inputs.Shell);
		var windows = new List<TaskWindow>(inputs.Shell.Windows.Count);
		for (int i = 0; i < inputs.Shell.Windows.Count; i++)
		{
			var window = inputs.Shell.Windows[i];
			// BuildWindowHandleSignature sampled this same window list for every monitor.
      if (filter && !TaskProgressVisibility.ShouldShowOnScreen(_taskbarOverlays.ProgressMode, primary, _windowScreenHandles[i] == monitor))
				continue;

			windows.Add(aliases.TryGetValue(window.AppKey, out var key) ? window with { AppKey = key } : window);
		}

		var apps = TrayAppResolver.GroupWindowsWithPins(inputs.Pins.Pins, windows)
			.Select(app => !app.IsPinned && inputs.Shell.Running.TryGetValue(app.AppKey, out var running)
				? app with { Name = running.Name } : app)
			.ToList();
		return inputs.AppOrder.Count == 0 ? apps : TaskbarSlotSorter.OrderByKeySequence(apps, static app => app.AppKey, inputs.AppOrder).ToList();
	}

}
