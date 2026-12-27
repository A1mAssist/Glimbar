using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Windows.Input;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Demo;
using Glimbar.App.Features.Diagnostics;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Loop;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.Taskbar;
using Glimbar.App.Runtime;
using Glimbar.Core.Agents.Activity;
using Glimbar.Core.Common;
using Glimbar.Core.Formatting;
using Glimbar.Core.Input;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Core.UiSupport;
using Glimbar.Core.Widgets;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using Glimbar.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App.Features.Connectivity;

internal sealed class QuickSettingsCoordinator
{
	internal Glimbar.App.Features.Taskbar.TrayCardCoordinator? Cards { get; set; }
	private const int QuickMenuPrimary = 1, QuickMenuSecondary = 2;
	private static readonly int QuickSettingsWindowsBuild = Environment.GetEnvironmentVariable("GLIMBAR_TEST_WINDOWS10_QUICK") == "1"
		? 19045 : Environment.OSVersion.Version.Build;

	private readonly RuntimeSettingsStore _settingsStore;
	private readonly DeviceConnectivityCoordinator _connectivity;
	private readonly PowerCoordinator _power;
	private readonly AudioCoordinator _audio;
  private readonly HudCoordinator _hud;
  private readonly NotificationCoordinator _notifications;
  private readonly TaskbarOverlayCoordinator _taskbarOverlays;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	// These collaborators are built after this coordinator and read it back during construction, so they attach later.
	private SystemStatsCoordinator _systemStats = null!;
	private TaskbarSceneCoordinator _taskbarScenes = null!;
	private TaskbarFlyoutCoordinator _taskbarFlyouts = null!;
	private TaskbarMenuCoordinator _taskbarMenu = null!;
	private readonly KeyboardLayoutTracker _keyboard;
	private readonly InputLanguageWatcher _inputWatcher;
	private LockKeyHook? _lockKeyHook;
	private InputSwitchState? _lastInputSwitch;
	private nint _lastInputSwitchWindow;
	private nint _lastInputSwitchForegroundWindow;
	private const double InputModeReadWaitSeconds = 0.35;
	private long _inputModePendingLayout;
	private double _inputModePendingSince;
	private readonly Action<Action> _post;
	private DisplayCoordinator _display = null!;
	private FrameLoopCoordinator _frameLoop = null!;
	private readonly float _hudSeconds;
	private int? _nightLightStrength;
	private bool _nightLightEnabled;
	private bool _nightLightAvailable;
	private bool _controlsFocusAssist;
	private bool _focusAssistAvailable;
	private double _nextControlRefreshAt;
	private (bool Wifi, bool Bluetooth, bool NightLight, bool Focus, bool Battery) _tileAvailability;
	private IReadOnlyList<ControlTile>? _controlTiles;
	private LockState? _lastLockState;
	private double _nextLockKeyCheckAt;
	private readonly byte[] _keyboardStateBuffer = new byte[256];
	private LockChange _lastLockChange;
	private string _lastNightLightWarningApp = "";
	private double _nextNightLightWarningAt;
	private int _quickVolumeWheelRemainder;
	private bool _focusAssistEnabled;
	private double _focusAssistCheckedAt = double.NegativeInfinity;

	internal QuickSettingsCoordinator(
		RuntimeSettingsStore settingsStore,
		DeviceConnectivityCoordinator connectivity,
		PowerCoordinator power,
		AudioCoordinator audio,
    HudCoordinator hud,
    NotificationCoordinator notifications,
		TaskbarOverlayCoordinator taskbarOverlays,
		IReadOnlyList<IslandWindow> islandWindows,
		Action<Action> post,
		float hudSeconds)
	{
		_settingsStore = settingsStore;
		_connectivity = connectivity;
		_power = power;
		_audio = audio;
    _hud = hud;
    _notifications = notifications;
		_taskbarOverlays = taskbarOverlays;
		_islandWindows = islandWindows;
		_post = post;
		_hudSeconds = hudSeconds;
		_keyboard = new KeyboardLayoutTracker(GetKeyboardForegroundWindow);
		_inputWatcher = new InputLanguageWatcher();
		_inputWatcher.Changed += () => _post(() => _keyboard.InvalidateFromEvent());
	}

	internal void AttachCollaborators(
		SystemStatsCoordinator systemStats,
		TaskbarSceneCoordinator taskbarScenes,
		TaskbarFlyoutCoordinator taskbarFlyouts,
		TaskbarMenuCoordinator taskbarMenu)
	{
		_systemStats = systemStats;
		_taskbarScenes = taskbarScenes;
		_taskbarFlyouts = taskbarFlyouts;
		_taskbarMenu = taskbarMenu;
	}

	internal void AttachRuntime(DisplayCoordinator display, FrameLoopCoordinator frameLoop)
	{
		_display = display;
		_frameLoop = frameLoop;
	}

	internal bool NightLightEnabled => _nightLightEnabled;
	internal bool? BluetoothOn => _connectivity.BluetoothAvailable ? _connectivity.BluetoothOn : null;
	internal bool NightLightAvailable => _nightLightAvailable;
	internal bool FocusAssist => _controlsFocusAssist;
	internal bool FocusAssistAvailable => _focusAssistAvailable;
	internal int? NightLightStrength => _nightLightStrength;
	internal LockChange LastLockChange => _lastLockChange;

	internal IReadOnlyList<ControlTile> BuildControlTiles()
	{
		var available = (Wifi: _connectivity.WifiAvailable && !DemoEnvironment.Desktop,
			Bluetooth: _connectivity.BluetoothAvailable && !DemoEnvironment.Desktop,
			NightLight: _nightLightAvailable,
			Focus: _focusAssistAvailable,
			Battery: _power.HasBattery && !DemoEnvironment.Desktop);
		if (_controlTiles is not null && _tileAvailability == available) return _controlTiles;
		_controlTiles = ControlTileLayout.BuildTiles(available.Wifi, available.Bluetooth, available.NightLight,
			available.Focus, available.Battery);
		_tileAvailability = available;
		return _controlTiles;
	}

	internal void Tick(double nowSeconds, bool controlsOpen)
	{
		if (nowSeconds >= _nextControlRefreshAt && (controlsOpen || _nextControlRefreshAt == 0.0))
		{
			_nextControlRefreshAt = nowSeconds + 1;
			RefreshState();
		}
	}

	internal void ToggleNightLight()
	{
		if (NightLightService.Toggle() is bool nightLight)
		{
			_nightLightEnabled = nightLight;
			_display.InvalidateIsland();
		}
	}

	internal void ToggleFocusAssist()
	{
		if (FocusAssistController.ToggleFocusAssist() is bool focusAssist)
		{
			_controlsFocusAssist = focusAssist;
			_display.InvalidateIsland();
		}
	}

	internal void SetNightLightStrength(float strength)
	{
		int strengthPercent = (int)MathF.Round(Math.Clamp(strength, 0f, 1f) * 100f);
		if (strengthPercent != _nightLightStrength || !_nightLightEnabled)
		{
			NightLightService.SetStrength(strengthPercent);
			_nightLightStrength = strengthPercent;
			_nightLightEnabled = true;
			_display.InvalidateIsland();
		}
	}

	internal bool IsFocusAssistEnabled(double nowSeconds)
	{
		if (nowSeconds - _focusAssistCheckedAt < 1.0) return _focusAssistEnabled;
		_focusAssistCheckedAt = nowSeconds;
		return _focusAssistEnabled = FocusAssistController.IsFocusAssistEnabled();
	}

	internal (long Layout, bool? ChineseMode, bool IsMicrosoftPinyin, bool ShowInputRegion) GetKeyboardSnapshot(double nowSeconds)
		=> _keyboard.Poll(nowSeconds, _settingsStore.Current.TaskbarInputLanguage);

	internal string? KeyboardLayoutName => _keyboard.LayoutName;

	private nint GetKeyboardForegroundWindow()
	{
		nint foreground = _frameLoop.GetLoopForeignForegroundWindow();
		return foreground != 0 ? foreground : _taskbarOverlays.PrimaryContext?.LastPolledForegroundWindow ?? 0;
	}

	internal void CycleKeyboardLayout(bool modeClicked)
	{
		nint foregroundWindow = TaskbarActivator.GetForeignForegroundWindow();
		if (foregroundWindow == 0) foregroundWindow = _taskbarOverlays.ActiveOverlay?.LastPolledForegroundWindow ?? 0;
		_taskbarOverlays.EnsureShellHost(foregroundWindow);
		_keyboard.Cycle(modeClicked, foregroundWindow);
	}

	internal void HandleQuickSettingsClick(TaskbarScene scene, TaskbarPress press)
	{
		bool rightButton = press.Button == TaskbarButton.Right;
		TaskbarOverlayController? activeOverlay = _taskbarOverlays.ActiveOverlay;
		if (!ShouldSendQuickIconClick(QuickPartLayout.UsesLegacyFlyouts(QuickSettingsWindowsBuild), press.Button))
		{
			_taskbarFlyouts.BeginQuickSettingsPlacement(activeOverlay, press.SlotOnScreen);
			ShellPanelLauncher.OpenQuickSettings();
			return;
		}
		SKRectI slotBounds = press.SlotOnScreen;
		var (part, scale) = HitTestQuickPart(scene, press, activeOverlay?.IsVertical() ?? false);
		if (rightButton && _taskbarOverlays.MacMenuBar is { } menu && menu.TrayHostBounds.Contains(press.Point.X, press.Point.Y))
		{
			if (press.Slot.Index < 0)
			{
				TaskbarShellHost.StartApp("ms-settings:");
				return;
			}
			part = (QuickPart)press.Slot.Index;
		}
		QuickSlotGeometry geometry = TaskbarOverlayRenderer.GetQuickSlotGeometry();
		float glyphLeft = (float)slotBounds.Left + geometry.GetGlyphOffset((int)part) * scale;
		SKRectI glyphBounds = SKRectI.Round(new SKRect(glyphLeft, slotBounds.Top,
			glyphLeft + geometry.GetGlyphWidth((int)part) * scale, slotBounds.Bottom));
		if (rightButton)
		{
			_taskbarMenu.ShowTaskbarPopupMenu(BuildQuickSettingsContextMenuItems(part),
				command => HandleQuickSettingsContextMenuCommand(part, command),
				new PixelPoint { X = press.Point.X, Y = press.Point.Y });
			return;
		}
		if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) && activeOverlay?.IsVertical() == false && Cards is { } cards && part is QuickPart.Volume or QuickPart.Network)
		{
			cards.ShowTrayCard(glyphBounds, part == QuickPart.Volume ? TrayCardKind.Sound : TrayCardKind.ControlCenter);
			return;
		}
		string settingsUri = QuickPartLayout.GetSettingsUri(part);
		TaskbarOverlayController? placementBar = activeOverlay;
		SKRectI placementSlot = press.SlotOnScreen;
		_taskbarFlyouts.BeginNotificationCenterPlacement(placementBar, placementSlot);
		AppLogger.Log($"Taskbar: legacy quick action {part} starts notification-centre placement");
		TaskbarActivator.AllowForegroundActivation();
		TaskbarShellHost? shellHost = _taskbarOverlays.ShellHost;
		Action openFallback = () =>
		{
			AppLogger.Log($"Taskbar: legacy quick action {part} fell back to {settingsUri} / Action Center");
			// The tray-click probe waits two seconds, so re-arm the placement before the fallback opens Action Center.
			_post(() => _taskbarFlyouts.BeginNotificationCenterPlacement(placementBar, placementSlot));
			ShellPanelLauncher.OpenPanelOrNotificationCenter(settingsUri);
		};
		if (shellHost != null) shellHost.ClickQuickSettingsIcon(part, glyphBounds, MouseButton.Left, openFallback);
		else openFallback();
	}

	private static bool ShouldSendQuickIconClick(bool usesLegacyFlyouts, TaskbarButton button) =>
		usesLegacyFlyouts || button == TaskbarButton.Right;

	private static List<TrayMenuItem> BuildQuickSettingsContextMenuItems(QuickPart part) =>
		part switch
		{
			QuickPart.Network =>
			[
				new TrayMenuItem(QuickMenuPrimary, GlimbarLocalization.Translate("Network & internet settings")),
				TrayMenuItem.Separator,
				new TrayMenuItem(QuickMenuSecondary, GlimbarLocalization.Translate("Diagnose network problems"))
			],
			QuickPart.Volume =>
			[
				new TrayMenuItem(QuickMenuPrimary, GlimbarLocalization.Translate("Open volume mixer")),
				new TrayMenuItem(QuickMenuSecondary, GlimbarLocalization.Translate("Sound settings"))
			],
			_ =>
			[
				new TrayMenuItem(QuickMenuPrimary, GlimbarLocalization.Translate("Power & battery settings"))
			]
		};

	private static void HandleQuickSettingsContextMenuCommand(QuickPart part, int command)
	{
		if (command == QuickMenuPrimary)
		{
			TaskbarShellHost.StartApp(QuickPartLayout.GetContextMenuUri(part));
			return;
		}
		if (part == QuickPart.Network && command == QuickMenuSecondary) StartNetworkDiagnostics();
		else if (part == QuickPart.Volume && command == QuickMenuSecondary)
			TaskbarShellHost.StartApp(QuickPartLayout.GetSettingsUri(part));
	}

	private static void StartNetworkDiagnostics()
	{
		try
		{
			ShellApplicationLauncher.LaunchWithExplorerFallback(new ProcessStartInfo("msdt.exe", "/id NetworkDiagnosticsNetworkAdapter")
			{
				UseShellExecute = true
			});
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: the network troubleshooter could not start: " + exception.Message);
			ShellPanelLauncher.OpenPanelOrNotificationCenter(QuickPartLayout.GetContextMenuUri(QuickPart.Network));
		}
	}

	private static (QuickPart Part, float Scale) HitTestQuickPart(TaskbarScene scene, TaskbarPress press, bool vertical)
	{
		SKRectI slotBounds = press.SlotOnScreen;
		int slotExtent = vertical ? slotBounds.Height : slotBounds.Width;
		int pointerOffset = vertical ? press.Point.Y - slotBounds.Top : press.Point.X - slotBounds.Left;
		float scale = press.Slot.Width > 0f ? (float)slotExtent / press.Slot.Width : 1f;
		return (TaskbarOverlayRenderer.GetQuickSlotGeometry().HitTestPart((float)pointerOffset / scale, scene.Quick.HasBattery), scale);
	}

	internal void HandleQuickVolumeWheel(TaskbarOverlayController bar, TaskbarPress press, int delta)
	{
		if (press.Slot.Kind != TaskbarSlotKind.Quick) return;
		TaskbarScene? scene = _taskbarScenes.GetScene(bar);
		if (scene is null) return;
		if (HitTestQuickPart(scene, press, bar.IsVertical()).Part != QuickPart.Volume)
		{
			_quickVolumeWheelRemainder = 0;
			return;
		}
		AdjustVolumeWheel(delta);
	}

	internal void AdjustVolumeWheel(int delta)
	{
		_quickVolumeWheelRemainder += delta;
		int wheelSteps = _quickVolumeWheelRemainder / 120;
		if (wheelSteps == 0) return;
		_quickVolumeWheelRemainder -= wheelSteps * 120;
		VolumeSnapshot volume = _audio.VolumeSnapshot;
		float newLevel = QuickPartLayout.ApplyVolumeSteps(volume.Level, wheelSteps);
		if (TaskbarActivator.LoopDebugEnabled)
		{
			AppLogger.Log($"Taskbar: the wheel over the speaker, {wheelSteps} notch(es): {volume.Level:P0} -> {newLevel:P0}{((volume.Muted && wheelSteps > 0) ? ", unmuted" : "")}");
		}
		_audio.QueueVolumeChange(newLevel, wheelSteps > 0 && volume.Muted);
	}

	internal void WarnCreativeAppNightLight(double nowSeconds)
	{
		AppSettings settings = _settingsStore.Current;
		if (!settings.ColorWorkWarning || nowSeconds < _nextNightLightWarningAt) return;
		_nextNightLightWarningAt = nowSeconds + 2.0;
		string text = _islandWindows[0].ForegroundWatcher.ForegroundProcessName;
		if (!CreativeAppCatalog.IsCreativeApp(text))
		{
			_lastNightLightWarningApp = "";
			return;
		}
		if (text == _lastNightLightWarningApp || !NightLightService.IsEnabled()) return;
		_lastNightLightWarningApp = text;
		string appName = CreativeAppCatalog.GetDisplayName(text);
		NotificationItem notification = new NotificationItem(0u, GlimbarLocalization.Translate("Colour"), "",
			GlimbarLocalization.Translate("Night light is on"),
			GlimbarLocalization.TranslateFormat("{0} sees warmer colours than the file. Click to turn it off.", appName),
			null, NoticeGlyph.Colour, null, "", "");
		Action action = () =>
		{
			if (NightLightService.Toggle() is bool nightLightEnabled)
			{
				_nightLightEnabled = nightLightEnabled;
				_display.InvalidateIsland();
			}
		};
		_notifications.Publish(notification, action, 10f);
	}

	internal void TickLockKeyState(double nowSeconds)
	{
		SyncLockKeyHook();
		if (nowSeconds >= _nextLockKeyCheckAt)
		{
			_nextLockKeyCheckAt = nowSeconds + 1.0;
			PollLockKeys();
		}
		CheckInputSwitch(nowSeconds);
	}

	private void SyncLockKeyHook()
	{
		bool shouldHook = _settingsStore.Current.ShowLockKeysHud;
		if (shouldHook == (_lockKeyHook != null)) return;
		if (shouldHook)
		{
			_lockKeyHook = new LockKeyHook(() => _hud.RunAfterDelay(30, PollLockKeys));
			return;
		}
		_lockKeyHook?.Dispose();
		_lockKeyHook = null;
	}

	// The asynchronous IME query needs a prompt second poll, even with a stationary pointer.
	internal bool NeedsInputModePoll => _inputModePendingLayout != 0 ||
		_lastInputSwitch is { } last && LanguageTag.IsSimplifiedChineseLayout(last.LayoutId);

	private void CheckInputSwitch(double nowSeconds)
	{
		AppSettings settings = _settingsStore.Current;
		bool hudEnabled = settings.ShowInputSwitchHud;
		if (!hudEnabled && !settings.TaskbarInputLanguage)
		{
			_lastInputSwitch = null;
			_lastInputSwitchWindow = 0;
			_lastInputSwitchForegroundWindow = 0;
			_inputModePendingLayout = 0;
			return;
		}
		var snapshot = _keyboard.PollForHud(nowSeconds);
		if (snapshot.Layout == 0) return;
		// A mode inherited from the previous window is only display continuity; the HUD
		// baseline treats it as unknown until a read lands for this window.
		var state = new InputSwitchState(snapshot.Layout, snapshot.ModeFresh ? snapshot.ChineseMode : null, snapshot.IsMicrosoftPinyin);
		string layoutName = _keyboard.InputMethodName ?? "";
		bool cultureKnown = layoutName.Length > 0 && layoutName != GlimbarLocalization.Translate("Input language");
		bool sameWindow = snapshot.Window != 0 && snapshot.Window == _lastInputSwitchWindow;
		bool sameForeground = snapshot.ForegroundWindow != 0 && snapshot.ForegroundWindow == _lastInputSwitchForegroundWindow;
		// The taskbar already shows the input language while it is on screen; only announce in the island when it is hidden.
		bool showHud = hudEnabled && !_taskbarOverlays.HasVisibleTaskbarOverlay();
		bool sameContext = sameWindow && sameForeground;
		if (_lastInputSwitch is { } previous && showHud)
		{
			if (InputSwitchNotice.IsAwaitingChineseMode(previous, state, sameContext))
			{
				if (_inputModePendingLayout != state.LayoutId)
				{
					_inputModePendingLayout = state.LayoutId;
					_inputModePendingSince = nowSeconds;
				}
				if (nowSeconds - _inputModePendingSince < InputModeReadWaitSeconds)
					return;
			}
			else
			{
				_inputModePendingLayout = 0;
			}
			if (InputSwitchNotice.TryDescribe(previous, state, layoutName, cultureKnown, sameContext, out InputSwitchDescription notice))
			{
				string logText = notice.Badge.Length > 0 && notice.Text.Length > 0 ? notice.Badge + " · " + notice.Text : notice.Badge + notice.Text;
				AppLogger.Log($"Input switch: {logText}; layout 0x{previous.LayoutId:X8}->0x{state.LayoutId:X8}, mode {previous.ChineseMode?.ToString() ?? "?"}->{state.ChineseMode?.ToString() ?? "?"} (raw {snapshot.ChineseMode?.ToString() ?? "?"}, fresh {snapshot.ModeFresh}), window 0x{snapshot.Window:X}, sameWindow={sameWindow}, sameForeground={sameForeground}");
				_hud.Show(HudKind.InputSwitch, _hudSeconds, notice.Text, notice.Badge);
			}
		}
		else
		{
			_inputModePendingLayout = 0;
		}
		_lastInputSwitch = state;
		_lastInputSwitchWindow = snapshot.Window;
		_lastInputSwitchForegroundWindow = snapshot.ForegroundWindow;
	}

	private void PollLockKeys()
	{
		LockState lockState;
		if (Win32NativeApi.GetKeyboardState(_keyboardStateBuffer))
		{
			lockState = new LockState(
				(_keyboardStateBuffer[20] & 1) != 0,
				(_keyboardStateBuffer[144] & 1) != 0,
				(_keyboardStateBuffer[145] & 1) != 0);
		}
		else
		{
			lockState = new LockState(IsKeyDown(20), IsKeyDown(144), IsKeyDown(145));
		}
		LockChange? lockChange = LockChangeDetector.DetectChange(_lastLockState, lockState);
		_lastLockState = lockState;
		if (lockChange.HasValue)
		{
			LockChange valueOrDefault = lockChange.GetValueOrDefault();
			if (_settingsStore.Current.ShowLockKeysHud && !_systemStats.IsOverlayStripVisible())
			{
				_lastLockChange = valueOrDefault;
				_hud.Show(HudKind.LockKey, _hudSeconds, "");
			}
		}
	}

	private static bool IsKeyDown(int virtualKey) => (Win32NativeApi.GetKeyState(virtualKey) & 1) != 0;

	private void RefreshState()
	{
		bool powerModeChanged = _power.RefreshModeText();
		bool nightLightAvailable = NightLightService.IsAvailable();
		bool nightLightEnabled = nightLightAvailable && NightLightService.IsEnabled();
		int? strength = nightLightAvailable ? NightLightService.GetStrength() : null;
		bool focusAvailable = FocusAssistController.IsFocusAssistAvailable();
		bool focusEnabled = focusAvailable && FocusAssistController.IsFocusAssistEnabled();
		bool changed = powerModeChanged || strength != _nightLightStrength
			|| nightLightAvailable != _nightLightAvailable || nightLightEnabled != _nightLightEnabled
			|| focusAvailable != _focusAssistAvailable || focusEnabled != _controlsFocusAssist;
		_nightLightStrength = strength;
		_nightLightAvailable = nightLightAvailable;
		_nightLightEnabled = nightLightEnabled;
		_focusAssistAvailable = focusAvailable;
		_controlsFocusAssist = focusEnabled;
		if (changed) _display.InvalidateIsland();
	}

}
