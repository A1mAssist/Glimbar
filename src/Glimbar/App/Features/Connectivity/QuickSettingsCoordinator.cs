using System;
using Glimbar.App.Features.Taskbar;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Windows.Input;
using Glimbar.App.Features.Demo;
using Glimbar.App.Runtime;
using Glimbar.Core.Agents.Activity;
using Glimbar.Core.Common;
using Glimbar.Core.Formatting;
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
	private const double LoadedLayoutsRefreshSeconds = 30.0;
	private const double InputModeCachePollSeconds = 0.05;
	private static readonly int QuickSettingsWindowsBuild = Environment.GetEnvironmentVariable("GLIMBAR_TEST_WINDOWS10_QUICK") == "1"
		? 19045 : Environment.OSVersion.Version.Build;

	private readonly RuntimeSettingsStore _settingsStore;
	private readonly DeviceConnectivityCoordinator _connectivity;
	private readonly PowerCoordinator _power;
	private readonly AudioCoordinator _audio;
	private readonly Action _invalidateIsland;
	private readonly Action<HudKind, float, string> _showHud;
	private readonly Action<NotificationItem, Action?> _enqueueNotice;
	private readonly Action<NotificationItem, Action?> _enqueueHudNotice;
	private readonly Action<Action> _post;
	private readonly Func<bool> _isOverlayStripVisible;
	private readonly Func<TaskbarOverlayController?> _activeTaskbarOverlay;
	private readonly Func<TaskbarShellHost?> _taskbarShellHost;
	private readonly Func<TaskbarOverlayController?, TaskbarScene?> _getTaskbarScene;
	private readonly Action<TaskbarOverlayController?, SKRectI> _beginQuickSettingsPlacement;
	private readonly Action<TaskbarOverlayController?, SKRectI> _beginNotificationCenterPlacement;
	private readonly Action<List<TrayMenuItem>, Action<int>, PixelPoint> _showTaskbarPopupMenu;
	private readonly Func<nint> _getOverlayForegroundWindow;
	private readonly Action<nint?> _ensureTaskbarShellHost;
	private readonly Func<nint> _getLoopForeignForegroundWindow;
	private readonly Func<nint> _getPrimaryOverlayWindow;
	private readonly Func<string> _foregroundProcessName;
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
	private ((long Keyboard, string Language) Key, string Text)? _keyboardLayoutCache;
	private int _quickVolumeWheelRemainder;
	private bool _focusAssistEnabled;
	private double _focusAssistCheckedAt = double.NegativeInfinity;
	private long _keyboardLayoutId;
	private bool _keyboardShowInputRegion = true;
	private bool? _keyboardInputChineseMode;
	private double _keyboardLayoutCheckedAt = double.NegativeInfinity;
	private long[] _keyboardLoadedLayouts = Array.Empty<long>();
	private double _nextKeyboardLayoutsRefreshAt = double.NegativeInfinity;
	private double _nextKeyboardModeCheckAt = double.NegativeInfinity;
	private bool _keyboardIsMicrosoftPinyin;

	internal QuickSettingsCoordinator(
		RuntimeSettingsStore settingsStore,
		DeviceConnectivityCoordinator connectivity,
		PowerCoordinator power,
		AudioCoordinator audio,
		Action invalidateIsland,
		Action<HudKind, float, string> showHud,
		Action<NotificationItem, Action?> enqueueNotice,
		Action<NotificationItem, Action?> enqueueHudNotice,
		Action<Action> post,
		Func<bool> isOverlayStripVisible,
		Func<TaskbarOverlayController?> activeTaskbarOverlay,
		Func<TaskbarShellHost?> taskbarShellHost,
		Func<TaskbarOverlayController?, TaskbarScene?> getTaskbarScene,
		Action<TaskbarOverlayController?, SKRectI> beginQuickSettingsPlacement,
		Action<TaskbarOverlayController?, SKRectI> beginNotificationCenterPlacement,
		Action<List<TrayMenuItem>, Action<int>, PixelPoint> showTaskbarPopupMenu,
		Func<nint> getOverlayForegroundWindow,
		Action<nint?> ensureTaskbarShellHost,
		Func<nint> getLoopForeignForegroundWindow,
		Func<nint> getPrimaryOverlayWindow,
		Func<string> foregroundProcessName,
		float hudSeconds)
	{
		_settingsStore = settingsStore;
		_connectivity = connectivity;
		_power = power;
		_audio = audio;
		_invalidateIsland = invalidateIsland;
		_showHud = showHud;
		_enqueueNotice = enqueueNotice;
		_enqueueHudNotice = enqueueHudNotice;
		_post = post;
		_isOverlayStripVisible = isOverlayStripVisible;
		_activeTaskbarOverlay = activeTaskbarOverlay;
		_taskbarShellHost = taskbarShellHost;
		_getTaskbarScene = getTaskbarScene;
		_beginQuickSettingsPlacement = beginQuickSettingsPlacement;
		_beginNotificationCenterPlacement = beginNotificationCenterPlacement;
		_showTaskbarPopupMenu = showTaskbarPopupMenu;
		_getOverlayForegroundWindow = getOverlayForegroundWindow;
		_ensureTaskbarShellHost = ensureTaskbarShellHost;
		_getLoopForeignForegroundWindow = getLoopForeignForegroundWindow;
		_getPrimaryOverlayWindow = getPrimaryOverlayWindow;
		_foregroundProcessName = foregroundProcessName;
		_hudSeconds = hudSeconds;
	}

	internal bool NightLightEnabled => _nightLightEnabled;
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
			_invalidateIsland();
		}
	}

	internal void ToggleFocusAssist()
	{
		if (FocusAssistController.ToggleFocusAssist() is bool focusAssist)
		{
			_controlsFocusAssist = focusAssist;
			_invalidateIsland();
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
			_invalidateIsland();
		}
	}

	internal bool IsFocusAssistEnabled(double nowSeconds)
	{
		if (nowSeconds - _focusAssistCheckedAt < 1.0) return _focusAssistEnabled;
		_focusAssistCheckedAt = nowSeconds;
		return _focusAssistEnabled = FocusAssistController.IsFocusAssistEnabled();
	}

	internal (long Layout, bool? ChineseMode, bool IsMicrosoftPinyin, bool ShowInputRegion) GetKeyboardSnapshot(double nowSeconds)
	{
		if (!_settingsStore.Current.TaskbarInputLanguage)
		{
			if (_keyboardLayoutCheckedAt != double.NegativeInfinity || _keyboardLayoutId != 0 ||
				_keyboardShowInputRegion != true || _keyboardInputChineseMode != null ||
				_nextKeyboardLayoutsRefreshAt != double.NegativeInfinity || _keyboardIsMicrosoftPinyin)
			{
				_keyboardLayoutCheckedAt = double.NegativeInfinity;
				_nextKeyboardLayoutsRefreshAt = double.NegativeInfinity;
				_nextKeyboardModeCheckAt = double.NegativeInfinity;
				_keyboardLayoutId = 0;
				_keyboardShowInputRegion = true;
				_keyboardInputChineseMode = null;
				_keyboardIsMicrosoftPinyin = false;
			}
			return (0L, null, false, true);
		}
		if (nowSeconds - _keyboardLayoutCheckedAt >= 0.25)
		{
			_keyboardLayoutCheckedAt = nowSeconds;
			if (nowSeconds >= _nextKeyboardLayoutsRefreshAt)
			{
				_nextKeyboardLayoutsRefreshAt = nowSeconds + LoadedLayoutsRefreshSeconds;
				_keyboardLoadedLayouts = KeyboardLayoutService.GetLoadedLayouts();
			}
			nint foreground = _getLoopForeignForegroundWindow();
			if (foreground == 0) foreground = _getPrimaryOverlayWindow();
			_keyboardLayoutId = KeyboardLayoutService.PollWindowLayout(
				_keyboardLoadedLayouts.Length, foreground, _keyboardLayoutId);
			_keyboardShowInputRegion = LanguageTag.HasRegionDistinction(_keyboardLayoutId, _keyboardLoadedLayouts);
			_nextKeyboardModeCheckAt = nowSeconds;
		}

		// Only the Windows poll is throttled. Pick up a completed IME read shortly after it starts.
		if (nowSeconds >= _nextKeyboardModeCheckAt)
		{
			_nextKeyboardModeCheckAt = nowSeconds + InputModeCachePollSeconds;
			(_keyboardInputChineseMode, _keyboardIsMicrosoftPinyin) = KeyboardLayoutService.GetCachedInputMode(_keyboardLayoutId);
		}
		return (_keyboardLayoutId, _keyboardInputChineseMode, _keyboardIsMicrosoftPinyin, _keyboardShowInputRegion);
	}

	internal string? KeyboardLayoutName
	{
		get
		{
			if (_keyboardLayoutId == 0L) return null;
			var cacheKey = (_keyboardLayoutId, GlimbarLocalization.CurrentLanguage.Code);
			if (_keyboardLayoutCache is { } cachedLayout && cachedLayout.Key == cacheKey)
				return cachedLayout.Text;
			string languageName;
			try
			{
				languageName = GetCultureDisplayName(CultureInfo.GetCultureInfo((int)(_keyboardLayoutId & 0xFFFF)));
			}
			catch (CultureNotFoundException)
			{
				languageName = GlimbarLocalization.Translate("Input language");
			}
			_keyboardLayoutCache = (cacheKey, languageName);
			return languageName;
		}
	}

	internal void CycleKeyboardLayout(bool modeClicked)
	{
		nint foregroundWindow = TaskbarActivator.GetForeignForegroundWindow();
		if (foregroundWindow == 0) foregroundWindow = _getOverlayForegroundWindow();
		_ensureTaskbarShellHost(foregroundWindow);
		long[] array = KeyboardLayoutService.GetLoadedLayouts();
		if (foregroundWindow != 0 && (modeClicked || array.Length == 1)
			&& LanguageTag.IsSimplifiedChineseLayout(KeyboardLayoutService.GetWindowLayout(foregroundWindow)))
		{
			if (KeyboardLayoutService.TryToggleChineseInputMode(foregroundWindow))
			{
				_keyboardLayoutCheckedAt = double.NegativeInfinity;
				_nextKeyboardLayoutsRefreshAt = double.NegativeInfinity;
			}
			return;
		}
		if (foregroundWindow != 0 && array.Length >= 2)
		{
			long currentLayoutId = KeyboardLayoutService.GetWindowLayout(foregroundWindow);
			long nextLayoutId = LanguageTag.NextId(array, currentLayoutId);
			bool requestSent = KeyboardLayoutService.TryRequestLayoutChange(foregroundWindow, nextLayoutId);
			_keyboardLayoutCheckedAt = double.NegativeInfinity;
			_nextKeyboardLayoutsRefreshAt = double.NegativeInfinity;
			AppLogger.Log($"Taskbar: input language 0x{currentLayoutId:X8} -> 0x{nextLayoutId:X8} for {TaskbarActivator.GetProcessName(foregroundWindow)}{(requestSent ? "" : " (not sent)")}");
		}
	}

	internal void HandleQuickSettingsClick(TaskbarScene scene, TaskbarPress press)
	{
		bool rightButton = press.Button == TaskbarButton.Right;
		TaskbarOverlayController? activeOverlay = _activeTaskbarOverlay();
		if (!ShouldSendQuickIconClick(QuickPartLayout.UsesLegacyFlyouts(QuickSettingsWindowsBuild), press.Button))
		{
			_beginQuickSettingsPlacement(activeOverlay, press.SlotOnScreen);
			ShellPanelLauncher.OpenQuickSettings();
			return;
		}
		SKRectI slotBounds = press.SlotOnScreen;
		var (part, scale) = HitTestQuickPart(scene, press, activeOverlay?.IsVertical() ?? false);
		QuickSlotGeometry geometry = TaskbarOverlayRenderer.GetQuickSlotGeometry();
		float glyphLeft = (float)slotBounds.Left + geometry.GetGlyphOffset((int)part) * scale;
		SKRectI glyphBounds = SKRectI.Round(new SKRect(glyphLeft, slotBounds.Top,
			glyphLeft + geometry.GetGlyphWidth((int)part) * scale, slotBounds.Bottom));
		if (rightButton)
		{
			_showTaskbarPopupMenu(BuildQuickSettingsContextMenuItems(part),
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
		_beginNotificationCenterPlacement(placementBar, placementSlot);
		AppLogger.Log($"Taskbar: legacy quick action {part} starts notification-centre placement");
		TaskbarActivator.AllowForegroundActivation();
		TaskbarShellHost? shellHost = _taskbarShellHost();
		Action openFallback = () =>
		{
			AppLogger.Log($"Taskbar: legacy quick action {part} fell back to {settingsUri} / Action Center");
			// The tray-click probe waits two seconds, so re-arm the placement before the fallback opens Action Center.
			_post(() => _beginNotificationCenterPlacement(placementBar, placementSlot));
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
		TaskbarScene? scene = _getTaskbarScene(bar);
		if (scene is null) return;
		if (HitTestQuickPart(scene, press, bar.IsVertical()).Part != QuickPart.Volume)
		{
			_quickVolumeWheelRemainder = 0;
			return;
		}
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
		string text = _foregroundProcessName();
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
				_invalidateIsland();
			}
		};
		_enqueueNotice(notification, action);
		_enqueueHudNotice(notification, action);
		_showHud(HudKind.Notification, 10f, "");
	}

	internal void TickLockKeyState(double nowSeconds)
	{
		if (nowSeconds < _nextLockKeyCheckAt) return;
		_nextLockKeyCheckAt = nowSeconds + 0.1;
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
			if (_settingsStore.Current.ShowLockKeysHud && !_isOverlayStripVisible())
			{
				_lastLockChange = valueOrDefault;
				_showHud(HudKind.LockKey, _hudSeconds, "");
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
		if (changed) _invalidateIsland();
	}

	private static string GetCultureDisplayName(CultureInfo culture)
	{
		CultureInfo currentUICulture = CultureInfo.CurrentUICulture;
		try
		{
			CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(GlimbarLocalization.CurrentLanguage.Code);
			return culture.DisplayName;
		}
		catch (CultureNotFoundException)
		{
			return culture.DisplayName;
		}
		finally
		{
			CultureInfo.CurrentUICulture = currentUICulture;
		}
	}
}
