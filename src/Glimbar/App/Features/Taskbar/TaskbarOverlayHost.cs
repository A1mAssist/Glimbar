using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Glimbar.App.Features.Capture;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Tray;
using Glimbar.App.Runtime;
using Glimbar.Core.Motion;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Core.UiSupport;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Shell.Taskbar;
using Glimbar.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App.Features.Taskbar;

// Owns taskbar overlay instances and the Windows shell, tray and work-area resources tied to their lifetime.
internal sealed class TaskbarOverlayHost : IDisposable
{
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly Stopwatch _uptimeStopwatch;
	private readonly Action<Action> _postToMainThread;
	private readonly IReadOnlyList<IslandWindow> _islandWindows;
	private readonly TaskbarInputCoordinator _taskbarInput;
	private readonly Action _invalidateIsland;
	private readonly Action _resetBarPlacements;
	// These collaborators are built later in composition and read the host back lazily, so they attach after construction.
	private QuickSettingsCoordinator _quickSettings = null!;
	private TaskbarLayoutCoordinator _taskbarLayout = null!;
	private TaskbarSceneCoordinator _taskbarScenes = null!;
	private TaskbarPreviewCoordinator _taskbarPreviews = null!;
	private TrayCoordinator _tray = null!;
	private TaskbarFlyoutCoordinator _taskbarFlyouts = null!;
	private CardRecorderCoordinator _cardRecorder = null!;

	private TaskbarOverlayController? _primaryTaskbarOverlay;
	private TaskbarOverlayController? _standaloneMenu;
	private readonly List<TaskbarOverlayController> _secondaryTaskbarOverlays = new List<TaskbarOverlayController>();
	private bool _taskbarAllMonitorsEnabled;
	private bool _taskbarTopmost;
	private IslandSide _taskbarSide = IslandSide.Bottom;
	private IslandPosition _taskbarPosition;
	private TaskbarOverlayController? _lastTaskbarOverlay;
	private TaskbarShellHost? _taskbarShellHost;
	private NetworkStatusMonitor? _networkStatusMonitor;
	private volatile bool _taskbarNeedsRebuild;
	private readonly TaskbarWorkAreaBroker _taskbarWorkAreaBroker = new TaskbarWorkAreaBroker();
	private readonly TaskbarShellServices _taskbarShellServices = new TaskbarShellServices();
	private double _nextTaskbarRebuildAt;
	private readonly ScreenLayoutCache _taskbarScreenFacts = new ScreenLayoutCache();
	private double _lastTaskbarGuardTick = double.NegativeInfinity;
	private int _taskbarGuardChangeCount;
	private nint _lastTaskbarGuardHandle;
	private TaskbarShellHost? _retiredTaskbarShellHost;
	private MacMenuBarWindow? _macMenuBar;

	internal TaskbarOverlayHost(
		RuntimeSettingsStore settingsStore,
		Stopwatch uptimeStopwatch,
		Action<Action> postToMainThread,
		IReadOnlyList<IslandWindow> islandWindows,
		TaskbarInputCoordinator taskbarInput,
		Action invalidateIsland,
		Action resetBarPlacements)
	{
		_settingsStore = settingsStore;
		_uptimeStopwatch = uptimeStopwatch;
		_postToMainThread = postToMainThread;
		_islandWindows = islandWindows;
		_taskbarInput = taskbarInput;
		_invalidateIsland = invalidateIsland;
		_resetBarPlacements = resetBarPlacements;
	}

	internal void AttachCollaborators(
		QuickSettingsCoordinator quickSettings,
		TaskbarLayoutCoordinator taskbarLayout,
		TaskbarSceneCoordinator taskbarScenes,
		TaskbarPreviewCoordinator taskbarPreviews,
		TrayCoordinator tray,
		TaskbarFlyoutCoordinator taskbarFlyouts,
		CardRecorderCoordinator cardRecorder)
	{
		_quickSettings = quickSettings;
		_taskbarLayout = taskbarLayout;
		_taskbarScenes = taskbarScenes;
		_taskbarPreviews = taskbarPreviews;
		_tray = tray;
		_taskbarFlyouts = taskbarFlyouts;
		_cardRecorder = cardRecorder;
	}

	private AppSettings _settings => _settingsStore.Current;

	internal TaskbarOverlayController? PrimaryOverlay => _primaryTaskbarOverlay;
	internal TaskbarOverlayController? PrimaryContext => _primaryTaskbarOverlay ?? _standaloneMenu;
	internal List<TaskbarOverlayController> SecondaryOverlays => _secondaryTaskbarOverlays;
	internal TaskbarShellHost? ShellHost => _taskbarShellHost;
	internal NetworkStatusMonitor? NetworkStatusMonitor => _networkStatusMonitor;
	internal TaskbarWorkAreaBroker WorkAreaBroker => _taskbarWorkAreaBroker;
	internal TaskbarOverlayController? ActiveOverlay => _lastTaskbarOverlay ?? PrimaryContext;
	internal TrayCardCoordinator? Cards { get; set; }
	internal MacMenuBarWindow? MacMenuBar => _macMenuBar;

	internal void UpdateMacMenuBar(TaskbarScene? scene, TaskbarOverlayController primary, float dt, bool reduceMotion)
	{
		bool enabled = _settings.MacMenuBar;
		bool compact = _settings.CompactTaskbar;
		bool layoutChanged = enabled != primary.TaskbarRenderer.MacMenuBarMode || compact != primary.TaskbarRenderer.CompactDock;
		if (layoutChanged)
		{
			_taskbarFlyouts.CloseTrayFlyout();
			foreach (var bar in GetTaskbarOverlays())
			{
				bar.TaskbarRenderer.MacMenuBarMode = enabled;
				bar.TaskbarRenderer.CompactDock = compact;
				TaskbarScene? barScene = bar == primary ? scene : _taskbarScenes.ScenesByOverlay.GetValueOrDefault(bar);
				if (barScene is not null) bar.ApplyArrangement(bar.TaskbarRenderer.BuildArrangement(barScene));
			}
		}
		if (!enabled)
		{
			if (_macMenuBar != null)
			{
				if (Cards?.MenuBarCardOpen == true) Cards.Close();
				_macMenuBar.Close();
				_macMenuBar = null;
				_taskbarShellHost?.SetTrayPlacement(primary.StripScreenBounds, primary.IslandSide);
			}
			else if (!layoutChanged) return;
			if (scene != null) _taskbarShellHost?.SetTrayIconPlacements(primary.GetTrayIconPlacements(scene));
			return;
		}
		if (primary.IsFullscreen())
		{
			if (_macMenuBar?.IsVisible == true)
			{
				_taskbarFlyouts.CloseTrayFlyout();
				if (Cards?.MenuBarCardOpen == true) Cards.Close();
				_macMenuBar.Hide();
			}
			return;
		}
		if (scene == null) return;
		if (_macMenuBar == null)
		{
			_macMenuBar = new MacMenuBarWindow(InvokeMenuBarItem, _quickSettings.AdjustVolumeWheel, _invalidateIsland);
			_tray.BindMenuBarTray(_macMenuBar, _taskbarFlyouts, _taskbarLayout);
		}
		bool opening = !_macMenuBar.IsVisible;
		if (opening) _macMenuBar.Show();
		NativeRect? exclusion = null;
		float height = MenuBarLayout.Height;
		foreach (var island in _islandWindows)
		{
			if ((island.Monitor.Flags & 1) == 0) continue;
			var watcher = island.ForegroundWatcher;
			if (!watcher.OwnOverlayForeground)
				primary.TaskbarRenderer.MenuMaximized = watcher.ForegroundIsMaximized && !watcher.IsForegroundDesktopOrOnAnotherMonitor();
			primary.TaskbarRenderer.MenuHighContrast = island.Renderer.HighContrast;
			height = MenuBarLayout.HeightForIsland(island.PanelController, island.Scale / primary.RenderScale);
			if (island.IsHidden) continue;
			if (opening) island.Overlay.BringToTop();
			if (island.Renderer.Side == IslandSide.Top) exclusion = island.GetVisibleIslandScreenBounds();
		}
		primary.TaskbarRenderer.MenuNotificationsEnabled = _settings.NotificationsPanel;
		primary.TaskbarRenderer.ToastCount = Cards?.ToastCount ?? 0;
		primary.TaskbarRenderer.FreshToast = Cards?.FreshToast ?? false;
		var anchor = Cards?.MenuBarAnchor;
		bool trayChanged = _macMenuBar.Update(scene, primary, _settings, height, exclusion, dt, reduceMotion, _taskbarFlyouts.TrayFlyoutBar != null, ref anchor);
		if (opening && _standaloneMenu != null) _tray.ApplyTaskbarAutoHide();
		Cards?.UpdateMenuBarAnchor(anchor, exclusion);
		if (trayChanged)
		{
			ShellHost?.SetTrayPlacement(_macMenuBar.TrayHostBounds, IslandSide.Top);
			ShellHost?.SetTrayIconPlacements(_tray.MenuBarTrayPlacements(_macMenuBar, scene));
			_taskbarFlyouts.RefreshOpenIconFlyout();
		}
	}

	private void InvokeMenuBarItem(MenuBarItem item, SKRectI rect, bool hover, bool right)
	{
		if (PrimaryContext is not { } primary || hover && Cards?.MenuBarCardOpen != true) return;
		_lastTaskbarOverlay = primary;
		var point = !hover && Win32NativeApi.GetCursorPos(out var p) && rect.Contains(p.X, p.Y) ? new SKPointI(p.X, p.Y) : new SKPointI(rect.MidX, rect.MidY);
		TrayCardKind? kind = item.Slot.Kind switch
		{
			TaskbarSlotKind.Input when !hover && _taskbarScenes.PrimaryScene?.Input is { InputMethod: "拼" } input &&
				TaskbarInputCoordinator.InputClickTogglesMode(input, point.X, rect.MidX) => null,
			TaskbarSlotKind.Input => TrayCardKind.Input,
			TaskbarSlotKind.Clock => TrayCardKind.Calendar,
			TaskbarSlotKind.Bell => TrayCardKind.Notifications,
			TaskbarSlotKind.Quick when item.Action == MenuAction.Bluetooth => TrayCardKind.Bluetooth,
			TaskbarSlotKind.Quick when item.Slot.Index == (int)QuickPart.Network => TrayCardKind.Network,
			TaskbarSlotKind.Quick when item.Slot.Index == (int)QuickPart.Battery => TrayCardKind.Battery,
			TaskbarSlotKind.Quick when item.Slot.Index == (int)QuickPart.Volume => TrayCardKind.Sound,
			TaskbarSlotKind.Quick => TrayCardKind.ControlCenter,
			_ => null
		};
		if (!right && kind.HasValue)
		{
			_taskbarFlyouts.CloseTrayFlyout();
			Cards?.ShowMenuBarCard(rect, kind.Value, hover,
				global::Glimbar.Core.Media.Lyrics.AnimationSpeed.GetMultiplier(_settings.AnimationSpeed));
			return;
		}
		if (hover) return;
		if (item.Slot.Kind == TaskbarSlotKind.Start && !right)
		{
			_taskbarFlyouts.CloseTrayFlyout();
			_tray.ShowDesktopMenu(rect, _taskbarInput.ToggleTaskView);
			return;
		}
		Cards?.CloseMenuBarCard();
		if (item.Action == MenuAction.Bluetooth) { TaskbarShellHost.StartApp("ms-settings:bluetooth"); return; }
		if (item.Slot.Kind == TaskbarSlotKind.Start)
		{
			_tray.ShowTrayMenu();
			return;
		}
		if (item.Slot.Kind is TaskbarSlotKind.Tray or TaskbarSlotKind.TrayMore)
		{
			_tray.InvokeMenuBarTray(item.Slot, rect, right, _taskbarFlyouts);
			return;
		}
		var button = right || item.Slot.Kind == TaskbarSlotKind.App ? TaskbarButton.Right : TaskbarButton.Left;
		_taskbarInput.HandleTaskbarClick(new(item.Slot, button, false, rect, point));
	}

	internal enum OverlayUpdate { None, Rescale, Rebuild }

	internal OverlayUpdate PendingUpdate(double nowSeconds)
	{
		if (nowSeconds < _nextTaskbarRebuildAt) return OverlayUpdate.None;
		var settings = _settings;
		var update = SelectUpdate(NeedsTaskbarRebuild(), PrimaryContext, settings);
		if (update != OverlayUpdate.None) return update;
		foreach (var bar in _secondaryTaskbarOverlays)
			if (SelectUpdate(false, bar, settings) != OverlayUpdate.None) return OverlayUpdate.Rescale;
		return OverlayUpdate.None;
	}

	internal static OverlayUpdate SelectUpdate(bool rebuild, TaskbarOverlayController? bar, AppSettings settings)
	{
		if (rebuild) return OverlayUpdate.Rebuild;
		if (bar == null) return OverlayUpdate.None;
		var layout = settings.TaskbarLayoutFor(bar.MonitorDevice);
		return bar.TaskbarScalePercent != AppSettings.NormalizeTaskbarScale(layout.Scale) ||
			bar.TaskbarIconScalePercent != AppSettings.NormalizeTaskbarIconScale(layout.IconScale)
			? OverlayUpdate.Rescale : OverlayUpdate.None;
	}

	// All screens consume the same shell snapshot. Extract once at the largest physical size.
	internal static int SharedIconSize(TaskbarOverlayList overlays)
	{
		int size = 0;
		foreach (var bar in overlays) size = Math.Max(size, bar.IconSizePixels);
		return size;
	}

	internal void SetMinimizeTargets(IReadOnlyList<BarPlacementCalculator.BarPlaces> targets) =>
		_taskbarShellServices.MinimizePlacement.SetMinimizeTargets(targets);

	internal void CheckForAdapterChange()
	{
		foreach (var overlay in GetTaskbarOverlays())
			overlay.CheckForAdapterChange();
	}

	internal void EnsureShellHost(nint? targetWindow = null)
	{
		nint? foregroundWindow = targetWindow ?? ActiveOverlay?.LastPolledForegroundWindow;
		if (!foregroundWindow.HasValue) return;
		nint window = foregroundWindow.GetValueOrDefault();
		if (window != 0 && !TaskbarActivator.IsMinimized(window))
			TaskbarActivator.ActivateWindow(window);
	}

	internal void ReleaseTaskbarWorkArea()
	{
		_macMenuBar?.ReleaseAppBar();
		foreach (var overlay in GetTaskbarOverlays())
			overlay.ReleaseAppBar();
		_taskbarWorkAreaBroker.Release();
	}

	public void Dispose()
	{
		TeardownTaskbarOverlays(false);
		DisposeRetiredShellHost();
	}

	internal void BackOffAndTeardown(double nowSeconds)
	{
		_nextTaskbarRebuildAt = nowSeconds + 60.0;
		try
		{
			TeardownTaskbarOverlays(false);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Taskbar: taking it down: " + exception.Message);
			_primaryTaskbarOverlay = null;
			_standaloneMenu = null;
			_taskbarShellHost = null;
		}
		_tray.ApplyTaskbarAutoHide();
	}

	// The primary island coalesces WM_DISPLAYCHANGE and supplies one snapshot for every bar.
	internal void TickTaskbarGuard(List<ScreenFacts> facts, bool refreshBounds)
	{
		if (PrimaryContext == null && !_settings.CustomTaskbar && !_settings.MacMenuBar) return;
		if (PrimaryContext == null || _taskbarNeedsRebuild || !_taskbarScreenFacts.IsUnchanged(facts))
		{
			_taskbarNeedsRebuild = true;
			return;
		}
		if (!refreshBounds) return;
		_macMenuBar?.PlaceOnPrimaryDisplay();
		foreach (TaskbarOverlayController item in GetTaskbarOverlays())
		{
			item.UpdateOverlayBounds();
		}
		_taskbarGuardChangeCount++;
		double totalSeconds = _uptimeStopwatch.Elapsed.TotalSeconds;
		if (!(totalSeconds - _lastTaskbarGuardTick < 60.0))
		{
			_lastTaskbarGuardTick = totalSeconds;
			AppLogger.Log($"Taskbar: Windows announced a change of screens, and the screens are as they were ({_taskbarGuardChangeCount} since the last line); the taskbar stays up");
			_taskbarGuardChangeCount = 0;
		}
	}

	internal static List<ScreenFacts> CollectScreenFacts(List<MonitorInfo>? monitors = null)
	{
		return (monitors ?? Win32NativeApi.EnumerateMonitors()).Select(monitor =>
		{
			var entry = monitor;
			return new ScreenFacts(Win32NativeApi.GetMonitorDeviceName(in entry), entry.Bounds.Left, entry.Bounds.Top, entry.Bounds.Right, entry.Bounds.Bottom, (entry.Flags & 1) != 0, Win32NativeApi.GetMonitorDpi(in entry, 96u));
		}).ToList();
	}

	internal bool RescaleTaskbarOverlays()
	{
		try
		{
			if (_standaloneMenu is { } menu)
			{
				menu.ConfigureMenuContext(menu.Monitor, menu.DpiScale, _settings);
				_taskbarShellHost?.SetIconSize(menu.IconSizePixels);
				return true;
			}
			var primary = _primaryTaskbarOverlay!;
			var previousStrip = primary.StripScreenBounds;
			int previousSize = SharedIconSize(GetTaskbarOverlays());
			var settings = _settings;
			foreach (var bar in GetTaskbarOverlays())
			{
				if (SelectUpdate(false, bar, settings) == OverlayUpdate.None) continue;
				var layout = settings.TaskbarLayoutFor(bar.MonitorDevice);
				var scene = bar == primary ? _taskbarScenes.PrimaryScene : _taskbarScenes.ScenesByOverlay.GetValueOrDefault(bar);
				bar.ApplyScale(layout.Scale, layout.IconScale,
					_taskbarLayout.GetSideReservedHeight(bar.Monitor, _taskbarSide), scene);
			}
			if (_macMenuBar == null && previousStrip != primary.StripScreenBounds)
				_taskbarShellHost?.SetTrayPlacement(primary.StripScreenBounds, primary.IslandSide);
			if (_macMenuBar == null && _taskbarScenes.PrimaryScene is { } current)
				_taskbarShellHost?.SetTrayIconPlacements(primary.GetTrayIconPlacements(current));
			int size = SharedIconSize(GetTaskbarOverlays());
			if (previousSize != size) _taskbarShellHost?.SetIconSize(size);
			_taskbarFlyouts.RefreshOpenIconFlyout();
			return true;
		}
		catch (Exception exception)
		{
			// A failed swap-chain resize releases its pipeline. Rebuild all displays in this pass.
			AppLogger.Log("Taskbar: resizing failed; rebuilding the bar: " + exception.Message);
			return false;
		}
	}

	internal void RebuildTaskbarOverlays(double nowSeconds)
	{
		_taskbarNeedsRebuild = false;
		bool dock = _settings.CustomTaskbar;
		bool standalone = !dock && _settings.MacMenuBar;
		bool reuse = (dock || standalone) && _taskbarShellHost?.NativeTaskbar == standalone;
		TeardownTaskbarOverlays(keepShellHost: reuse);
		if (!reuse) DisposeRetiredShellHost();
		if (!dock && !standalone)
		{
			_tray.ApplyTaskbarAutoHide();
			return;
		}
		try
		{
			var monitors = Win32NativeApi.EnumerateMonitors();
			_taskbarScreenFacts.Capture(CollectScreenFacts(monitors));
			MonitorInfo primaryMonitor = monitors.FirstOrDefault(static monitor => (monitor.Flags & 1) != 0);
			if (primaryMonitor.Size == 0)
			{
				_tray.ApplyTaskbarAutoHide();
				_nextTaskbarRebuildAt = nowSeconds + 60.0;
				return;
			}
			StartupProfiler.RecordMilestoneOnce("the bar is being built");
			_lastTaskbarGuardHandle = TaskbarGuard.GetPrimaryTaskbarHandle();
			if (standalone)
			{
				var menu = _standaloneMenu = new TaskbarOverlayController
				{
					MonitorDevice = Win32NativeApi.GetMonitorDeviceName(in primaryMonitor)
				};
				menu.ConfigureMenuContext(primaryMonitor, Win32NativeApi.GetMonitorDpi(in primaryMonitor, 96u) / 96f, _settings);
				menu.ApplyTheme(_settings, ThemePalette.Resolve(_cardRecorder.ResolveEffectiveSurface(_settings), _settings.Accent, _settings.AccentCustom), _cardRecorder.Active);
			}
			else
			{
				_taskbarTopmost = _taskbarLayout.UsesIslandTaskbarStyle();
				_taskbarSide = _taskbarLayout.Side;
				_taskbarPosition = _settings.Position;
				_primaryTaskbarOverlay = CreateOverlay(primaryMonitor, primary: true);
				_taskbarAllMonitorsEnabled = _settings.TaskbarEveryScreen;
				if (_taskbarAllMonitorsEnabled) CreateSecondaryTaskbarBars(monitors);
				_taskbarLayout.BeginWatchingPins();
			}
			_taskbarInput.SyncTaskbarNumberKeys();
			if (dock) _tray.ApplyTaskbarAutoHide();
			_primaryTaskbarOverlay?.RefreshAppBar();
			if (_networkStatusMonitor == null)
			{
				_networkStatusMonitor = new NetworkStatusMonitor();
				_networkStatusMonitor.NetworkChanged += _invalidateIsland;
			}
			_taskbarShellHost = GetOrCreateTaskbarShellHost(_standaloneMenu?.IconSizePixels ?? SharedIconSize(GetTaskbarOverlays()), standalone);
			if (_primaryTaskbarOverlay is { } overlay)
				_taskbarShellHost.SetTrayPlacement(overlay.StripScreenBounds, overlay.IslandSide);
			_taskbarScenes.Inputs = null;
			AppLogger.Log(standalone ? "Menu bar: using Windows' taskbar" : "Taskbar: Glimbar's taskbar is up");
		}
		catch (Exception exception)
		{
			_taskbarScreenFacts.Invalidate();
			AppLogger.Log("Taskbar: Glimbar's taskbar could not start, Windows' stays for now: " + exception);
			TeardownTaskbarOverlays(false);
			_tray.ApplyTaskbarAutoHide();
			_nextTaskbarRebuildAt = nowSeconds + 60.0;
		}
	}

	private void WireOverlay(TaskbarOverlayController overlay, bool primary)
	{
		overlay.SlotClicked += (TaskbarPress press) =>
		{
			_lastTaskbarOverlay = overlay;
			_taskbarInput.HandleTaskbarClick(press);
		};
		overlay.SlotMouseWheel += (TaskbarPress wheelPress, int wheelDelta) =>
		{
			if (wheelPress.Slot.Kind == TaskbarSlotKind.App)
				_taskbarInput.HandleAppWheel(overlay, wheelPress.Slot, wheelDelta);
			else
				_quickSettings.HandleQuickVolumeWheel(overlay, wheelPress, wheelDelta);
		};
		overlay.DragHoverActivationRequested += (TaskbarSlot slot) =>
		{
			_taskbarInput.ActivateTaskbarSlot(overlay, slot);
		};
		overlay.IsPinnedSlot = (TaskbarSlot runningSlot) => _taskbarInput.IsTaskbarAppRunning(overlay, runningSlot);
		_taskbarLayout.BindTaskbarOrdering(overlay);
		overlay.PinReorderRequested += (int fromIndex, int toIndex) =>
		{
			_lastTaskbarOverlay = overlay;
			_taskbarInput.ReorderTaskbarPins(fromIndex, toIndex);
		};
		overlay.UnpinRequested += (TaskbarSlot unpinnedSlot) =>
		{
			_lastTaskbarOverlay = overlay;
			_taskbarInput.UnpinTaskbarSlot(unpinnedSlot);
		};
		overlay.FilesDropped += (IReadOnlyList<string> paths, int insertIndex) =>
		{
			_lastTaskbarOverlay = overlay;
			_taskbarInput.PinDroppedTaskbarApps(paths, insertIndex);
		};
		overlay.Window.CloseRequested = () =>
		{
			Win32NativeApi.PostMessage(_islandWindows[0].Overlay.Handle, 16u, 0, 0);
		};
		if (primary)
		{
			overlay.Window.TaskbarCreated += OnTaskbarGuardChanged;
			overlay.Window.WorkAreaChanged += _taskbarWorkAreaBroker.OnWorkAreaChanged;
		}
	}

	private TaskbarOverlayController CreateOverlay(MonitorInfo monitor, bool primary)
	{
		var settings = _settings;
		var overlay = new TaskbarOverlayController
		{
			MonitorDevice = Win32NativeApi.GetMonitorDeviceName(in monitor),
			ReduceMotion = ShouldReduceTaskbarMotion()
		};
		try
		{
			var layout = settings.TaskbarLayoutFor(overlay.MonitorDevice);
			overlay.TaskbarRenderer.MacMenuBarMode = settings.MacMenuBar;
			overlay.TaskbarRenderer.CompactDock = settings.CompactTaskbar;
			if (!primary) overlay.TaskbarRenderer.SharedIconSizes = _primaryTaskbarOverlay!.TaskbarRenderer.IconSizes;
			overlay.InitializeOverlay(monitor, settings.TaskbarAutoHideFor(overlay.MonitorDevice), _taskbarTopmost, _taskbarSide,
				_taskbarLayout.GetSideReservedHeight(monitor, _taskbarSide), layout.Scale, layout.IconScale);
			overlay.ApplyTheme(settings, ThemePalette.Resolve(_cardRecorder.ResolveEffectiveSurface(settings), settings.Accent, settings.AccentCustom), _cardRecorder.Active);
			WireOverlay(overlay, primary);
			if (!primary) overlay.RefreshAppBar();
			return overlay;
		}
		catch
		{
			overlay.Dispose();
			throw;
		}
	}

	private void CreateSecondaryTaskbarBars(List<MonitorInfo> monitors)
	{
		foreach (MonitorInfo monitor in monitors)
		{
			if ((monitor.Flags & 1) != 0) continue;
			try
			{
				_secondaryTaskbarOverlays.Add(CreateOverlay(monitor, primary: false));
			}
			catch (Exception exception)
			{
				_taskbarScreenFacts.Invalidate();
				AppLogger.Log($"Taskbar: no bar on the screen at {monitor.Bounds.Left},{monitor.Bounds.Top}: {exception.Message}");
			}
		}
		if (_secondaryTaskbarOverlays.Count > 0)
		{
			AppLogger.Log($"Taskbar: Glimbar's taskbar on {_secondaryTaskbarOverlays.Count} more screen(s)");
		}
	}

	internal void OnTaskbarGuardChanged()
	{
		nint primaryTaskbar = TaskbarGuard.GetPrimaryTaskbarHandle();
		if (primaryTaskbar != _lastTaskbarGuardHandle)
		{
			_lastTaskbarGuardHandle = primaryTaskbar;
			AppLogger.Log("Taskbar: Explorer restarted; Glimbar's taskbar is built again");
			_taskbarNeedsRebuild = true;
			_nextTaskbarRebuildAt = _uptimeStopwatch.Elapsed.TotalSeconds + 2.0;
		}
	}

	private TaskbarShellHost GetOrCreateTaskbarShellHost(int heightPixels, bool nativeTaskbar)
	{
		TaskbarShellHost? retiredHost = _retiredTaskbarShellHost;
		if (retiredHost != null)
		{
			_retiredTaskbarShellHost = null;
			retiredHost.SetIconSize(heightPixels);
			retiredHost.ResumeShellIntegration();
			return retiredHost;
		}
		TaskbarShellHost newHost = new TaskbarShellHost(heightPixels, _taskbarShellServices, nativeTaskbar);
		newHost.ShellStateChanged += _invalidateIsland;
		newHost.TrayAppLaunchRequested += (string text) =>
		{
			_postToMainThread(() =>
			{
				_taskbarInput.LaunchTaskbarAppByName(text);
			});
		};
		return newHost;
	}

	private void DisposeRetiredShellHost()
	{
		_retiredTaskbarShellHost?.Dispose();
		_retiredTaskbarShellHost = null;
	}

	private void TeardownTaskbarOverlays(bool keepShellHost = false)
	{
		_taskbarFlyouts.CloseTrayFlyout();
		_macMenuBar?.Close();
		_macMenuBar = null;
		Cards?.Close();
		_tray.ReleaseAllTrayHover();
		if (!keepShellHost && _networkStatusMonitor is { } monitor)
		{
			monitor.NetworkChanged -= _invalidateIsland;
			monitor.Dispose();
			_networkStatusMonitor = null;
		}
		_taskbarPreviews.DisposeTaskbarPreview();
		_taskbarLayout.StopWatchingPins();
		if (keepShellHost && _taskbarShellHost != null)
		{
			DisposeRetiredShellHost();
			_retiredTaskbarShellHost = _taskbarShellHost;
			_retiredTaskbarShellHost.SuspendShellIntegration();
		}
		else
		{
			_taskbarShellHost?.Dispose();
		}
		_taskbarShellHost = null;
		foreach (TaskbarOverlayController item in _secondaryTaskbarOverlays)
		{
			item.Dispose();
		}
		_secondaryTaskbarOverlays.Clear();
		_taskbarScenes.ScenesByOverlay.Clear();
		_lastTaskbarOverlay = null;
		_taskbarFlyouts.RestoreNotificationCenterPosition();
		_primaryTaskbarOverlay?.Dispose();
		_primaryTaskbarOverlay = null;
		_standaloneMenu?.Dispose();
		_standaloneMenu = null;
		_resetBarPlacements();
		_taskbarShellServices.MinimizePlacement.SetMinimizeTargets(Array.Empty<BarPlacementCalculator.BarPlaces>());
		_taskbarWorkAreaBroker.Release();
		if (!keepShellHost)
		{
			_taskbarInput.DisableTaskbarNumberKeyboardHook();
		}
		_taskbarScenes.PrimaryScene = null;
		_taskbarScenes.Inputs = null;
	}

	internal TaskbarOverlayList GetTaskbarOverlays() => new(_primaryTaskbarOverlay, _secondaryTaskbarOverlays);

	private bool NeedsTaskbarRebuild()
	{
		if (_taskbarNeedsRebuild || _settings.CustomTaskbar != (_primaryTaskbarOverlay != null) ||
			(!_settings.CustomTaskbar && _settings.MacMenuBar) != (_standaloneMenu != null))
			return true;
		return _primaryTaskbarOverlay != null &&
			(_taskbarAllMonitorsEnabled != _settings.TaskbarEveryScreen || _taskbarTopmost != _taskbarLayout.UsesIslandTaskbarStyle() ||
			 _taskbarSide != _taskbarLayout.Side || (_taskbarSide != IslandSide.Bottom && _taskbarPosition != _settings.Position));
	}

	private bool ShouldReduceTaskbarMotion() => _islandWindows.Count > 0 && _islandWindows[0].PanelController.ReduceMotion;
}
