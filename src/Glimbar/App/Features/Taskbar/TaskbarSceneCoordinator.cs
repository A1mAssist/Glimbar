using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;
using BarInputs = Glimbar.App.IslandController.BarInputs;
using BarPins = Glimbar.App.IslandController.BarPins;

namespace Glimbar.App.Features.Taskbar;

internal sealed class TaskbarSceneCoordinator
{
	private const double WindowScreenRefreshSeconds = 2.0;

	private readonly Func<AppSettings> _settings;
	private readonly Func<TaskbarShellHost?> _taskbarShellHost;
	private readonly Func<TaskbarOverlayController?> _primaryTaskbarOverlay;
	private readonly IReadOnlyList<TaskbarOverlayController> _secondaryTaskbarOverlays;
	private readonly Func<int> _taskbarProgressMode;
	private readonly Action<BarPins, ShellState> _resolvePinCommands;
	private readonly Func<nint> _loopForegroundWindow;
	private readonly Func<MediaSnapshot> _mediaSnapshot;
	private readonly Func<int> _artworkVersion;
	private readonly Func<SKImage?> _artwork;
	private readonly Func<double, string?> _getBarTimerText;
	private readonly Func<double, bool> _isFocusAssistEnabled;
	private readonly Func<double, (long Layout, bool? ChineseMode, bool IsMicrosoftPinyin, bool ShowInputRegion)> _getKeyboardSnapshot;
	private readonly Func<VolumeSnapshot> _audioVolume;
	private readonly Func<PowerSnapshot> _powerSnapshot;
	private readonly Func<NetworkSnapshot> _networkSnapshot;
	private readonly Action<Func<AppSettings, AppSettings>> _enqueueSettingsUpdate;
	private readonly Func<BarPins, ShellState, IReadOnlyDictionary<string, string>> _getStartMenuLaunchMap;
	private readonly Func<IReadOnlyList<TrayIconState>, bool, IReadOnlyList<string>, IReadOnlyDictionary<string, bool>, IReadOnlyList<TrayIconState>> _arrangeTrayIcons;

	private readonly List<nint> _windowScreenHandles = new();
	private readonly StringBuilder _windowScreenSignatureBuilder = new();
	private string _windowScreenSignature = "";
	private nint _windowScreenForegroundWindow;
	private IReadOnlyList<TaskWindow>? _windowScreenSignatureSource;
	private double _nextWindowScreenCheckAt;
	private BarPins? _pins;

	internal TaskbarSceneCoordinator(
		Func<AppSettings> settings,
		Func<TaskbarShellHost?> taskbarShellHost,
		Func<TaskbarOverlayController?> primaryTaskbarOverlay,
		IReadOnlyList<TaskbarOverlayController> secondaryTaskbarOverlays,
		Func<int> taskbarProgressMode,
		Action<BarPins, ShellState> resolvePinCommands,
		Func<nint> loopForegroundWindow,
		Func<MediaSnapshot> mediaSnapshot,
		Func<int> artworkVersion,
		Func<SKImage?> artwork,
		Func<double, string?> getBarTimerText,
		Func<double, bool> isFocusAssistEnabled,
		Func<double, (long Layout, bool? ChineseMode, bool IsMicrosoftPinyin, bool ShowInputRegion)> getKeyboardSnapshot,
		Func<VolumeSnapshot> audioVolume,
		Func<PowerSnapshot> powerSnapshot,
		Func<NetworkSnapshot> networkSnapshot,
		Action<Func<AppSettings, AppSettings>> enqueueSettingsUpdate,
		Func<BarPins, ShellState, IReadOnlyDictionary<string, string>> getStartMenuLaunchMap,
		Func<IReadOnlyList<TrayIconState>, bool, IReadOnlyList<string>, IReadOnlyDictionary<string, bool>, IReadOnlyList<TrayIconState>> arrangeTrayIcons)
	{
		_settings = settings;
		_taskbarShellHost = taskbarShellHost;
		_primaryTaskbarOverlay = primaryTaskbarOverlay;
		_secondaryTaskbarOverlays = secondaryTaskbarOverlays;
		_taskbarProgressMode = taskbarProgressMode;
		_resolvePinCommands = resolvePinCommands;
		_loopForegroundWindow = loopForegroundWindow;
		_mediaSnapshot = mediaSnapshot;
		_artworkVersion = artworkVersion;
		_artwork = artwork;
		_getBarTimerText = getBarTimerText;
		_isFocusAssistEnabled = isFocusAssistEnabled;
		_getKeyboardSnapshot = getKeyboardSnapshot;
		_audioVolume = audioVolume;
		_powerSnapshot = powerSnapshot;
		_networkSnapshot = networkSnapshot;
		_enqueueSettingsUpdate = enqueueSettingsUpdate;
		_getStartMenuLaunchMap = getStartMenuLaunchMap;
		_arrangeTrayIcons = arrangeTrayIcons;
	}

	internal TaskbarScene? PrimaryScene { get; set; }

	internal BarInputs? Inputs { get; set; }

	internal Dictionary<TaskbarOverlayController, TaskbarScene> ScenesByOverlay { get; } = new();

	internal BarPins? Pins => _pins;

	private string BuildWindowHandleSignature(ShellState? shell, double nowSeconds, nint foregroundWindow)
	{
		if (shell is null || _secondaryTaskbarOverlays.Count == 0 || _taskbarProgressMode() == 0)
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
		CaptureBarInputs(nowSeconds, _getKeyboardSnapshot(nowSeconds), out changed);

	private BarInputs CaptureBarInputs(double nowSeconds,
		(long Layout, bool? ChineseMode, bool IsMicrosoftPinyin, bool ShowInputRegion) keyboard, out bool changed)
	{
		AppSettings settings = _settings();
		var media = _mediaSnapshot();
		var pins = GetBarPins();
		TaskbarShellHost? shellHost = _taskbarShellHost();
		shellHost?.SetPinnedApps(pins.Pins);
		var shell = shellHost?.ShellState;
		if (shell is not null)
			_resolvePinCommands(pins, shell);

		string windowScreens = BuildWindowHandleSignature(shell, nowSeconds, _loopForegroundWindow());
		shell ??= ShellState.Empty;
		long clockBucket = DateTime.Now.Ticks / (settings.TaskbarClockSeconds
			? TimeSpan.TicksPerSecond : TimeSpan.TicksPerMinute);
		string? timer = _getBarTimerText(nowSeconds);
		var volume = _audioVolume();
		var power = _powerSnapshot();
		var network = _networkSnapshot();
		bool allTray = settings.TaskbarAllTrayIcons;
		bool quiet = _isFocusAssistEnabled(nowSeconds);
		if (Inputs is { } previous && previous.WindowScreens == windowScreens && previous.Shell == shell &&
			ReferenceEquals(previous.AppOrder, settings.TaskbarAppOrder) &&
			ReferenceEquals(previous.TrayOrder, settings.TaskbarTrayOrder) &&
			ReferenceEquals(previous.TrayVisibility, settings.TaskbarTrayVisibility) &&
			previous.Pins == pins && previous.Minute == clockBucket && previous.Music == media.HasSession &&
			previous.Playing == media.IsPlaying && previous.Artwork == _artworkVersion() &&
			previous.Timer == timer && previous.Volume == volume && previous.Power == power &&
			previous.Network == network && previous.AllTray == allTray &&
			previous.Keyboard == keyboard &&
			previous.ShowMediaControls == settings.TaskbarMediaControls &&
			previous.ShowClockSeconds == settings.TaskbarClockSeconds && previous.Quiet == quiet)
		{
			changed = false;
			return previous;
		}

		// Keep the published snapshot untouched until RefreshTaskbarScenes commits it.
		changed = true;
		return new BarInputs(windowScreens, shell, pins, clockBucket, media.HasSession, media.IsPlaying,
			_artworkVersion(), timer, volume, power, network, allTray, keyboard.Layout, quiet,
			keyboard.ChineseMode, settings.TaskbarMediaControls, settings.TaskbarClockSeconds,
			isMicrosoftPinyin: keyboard.IsMicrosoftPinyin, showInputRegion: keyboard.ShowInputRegion)
		{ AppOrder = settings.TaskbarAppOrder, TrayOrder = settings.TaskbarTrayOrder, TrayVisibility = settings.TaskbarTrayVisibility };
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
		var apps = PrimaryScene is { } previous && CanReuseTaskbarApps(Inputs, inputs)
			? previous.Apps : BuildAppsForMonitor(inputs, null);
		var quick = new QuickStatus(inputs.Network, inputs.Volume.Level, inputs.Volume.Muted,
			inputs.Power.HasBattery, inputs.Power.Percent, inputs.Power.IsCharging, inputs.Power.OnAc);
		var extras = new TaskbarExtras(inputs.ShowMediaControls && inputs.Music,
			inputs.Playing, _artwork(), inputs.Timer);
		if (Inputs is { } old && PrimaryScene is { } scene && ReferenceEquals(shell, old.Shell) &&
			ReferenceEquals(inputs.TrayOrder, old.TrayOrder) && ReferenceEquals(inputs.TrayVisibility, old.TrayVisibility) &&
			inputs.AllTray == old.AllTray && inputs.Keyboard == old.Keyboard &&
			inputs.ShowMediaControls == old.ShowMediaControls &&
			inputs.ShowClockSeconds == old.ShowClockSeconds)
			return scene with { Apps = apps, Quick = quick, Extras = extras, Now = DateTime.Now,
				ShowClockSeconds = inputs.ShowClockSeconds, Quiet = inputs.Quiet };
		var tray = _arrangeTrayIcons(shell.Tray, inputs.AllTray, inputs.TrayOrder, inputs.TrayVisibility);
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

	internal List<TaskbarApp> BuildAppsForMonitor(BarInputs inputs, TaskbarOverlayController? bar)
	{
		bool primary = bar == null || bar == _primaryTaskbarOverlay();
		bool filter = _secondaryTaskbarOverlays.Count > 0 && _taskbarProgressMode() != TaskProgressVisibility.AllScreens;
		nint monitor = filter ? (bar ?? _primaryTaskbarOverlay())?.GetMonitorHandle() ?? 0 : 0;
		var aliases = _getStartMenuLaunchMap(inputs.Pins, inputs.Shell);
		var windows = new List<TaskWindow>(inputs.Shell.Windows.Count);
		for (int i = 0; i < inputs.Shell.Windows.Count; i++)
		{
			var window = inputs.Shell.Windows[i];
			// BuildWindowHandleSignature sampled this same window list for every monitor.
			if (filter && !TaskProgressVisibility.ShouldShowOnScreen(_taskbarProgressMode(), primary, _windowScreenHandles[i] == monitor))
				continue;

			windows.Add(aliases.TryGetValue(window.AppKey, out var key) ? window with { AppKey = key } : window);
		}

		var apps = TrayAppResolver.GroupWindowsWithPins(inputs.Pins.Pins, windows)
			.Select(app => !app.IsPinned && inputs.Shell.Running.TryGetValue(app.AppKey, out var running)
				? app with { Name = running.Name } : app)
			.ToList();
		return TaskbarSlotSorter.OrderByKeySequence(apps, app => app.AppKey, inputs.AppOrder).ToList();
	}

	internal BarPins GetBarPins()
	{
		var source = _settings().TaskbarPins ?? LoadBarPins();
		if (_pins is { } cached && cached.From == source)
			return cached;

		var (apps, aliases) = TaskbarPinStore.BuildPinnedApps(source);
		return _pins = new BarPins(source, apps, aliases);
	}

	private IReadOnlyList<TaskbarPin> LoadBarPins()
	{
		var source = TaskbarPinStore.ReadPins();
		_enqueueSettingsUpdate(settings => settings.TaskbarPins != null ? settings : settings with
		{
			TaskbarPins = source,
			TaskbarWindowsPins = source.Select(pin => pin.Path).ToList().AsReadOnly()
		});
		return source;
	}
}
