using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using System.Windows.Interop;
using Glimbar.App.Runtime;
using Glimbar.App.Features.Tray;
using Glimbar.Configuration;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App.Features.Taskbar;

internal sealed class TaskbarFlyoutCoordinator
{
	private readonly RuntimeSettingsStore _settingsStore;
	private readonly PopupService _popups;
  private readonly TaskbarOverlayCoordinator _taskbarOverlays;
  private readonly TaskbarSceneCoordinator _taskbarScenes;
  private readonly TaskbarInputCoordinator _taskbarInput;
  private readonly TaskbarMenuCoordinator _taskbarMenu;
  private readonly TaskbarPreviewCoordinator _taskbarPreviews;
  private readonly TaskbarLayoutCoordinator _taskbarLayout;
  private readonly TrayCoordinator _tray;
	private readonly Action<Action> _postToMainThread;
	private readonly TaskbarWorkAreaBroker _workAreaBroker;

	private readonly TaskbarWindowPlacer _quickSettingsWindowPlacer = new TaskbarWindowPlacer("Quick settings", "quick slot", (nint windowHandle) => IsWindowTitleMatch(windowHandle, "ControlCenterWindow"), true);
	private readonly TaskbarWindowPlacer _notificationCenterWindowPlacer = new TaskbarWindowPlacer("Notification centre", "clock or bell", (nint windowHandle) => IsWindowTitleMatch(windowHandle, "Windows.UI.Core.CoreWindow") && TaskbarActivator.GetProcessName(windowHandle).Equals("ShellExperienceHost", StringComparison.OrdinalIgnoreCase), false, true);
	private static readonly char[] WindowTitleBuffer = new char[64];
	private static readonly char[] WindowClassBuffer = new char[32];

	private readonly List<(NativeRect Screen, int Height)> _taskbarExclusionRects = new List<(NativeRect, int)>();
	private readonly List<(NativeRect Screen, int Height)> _appliedTaskbarExclusionRects = new List<(NativeRect, int)>();
	private bool _taskbarExclusionStateReady;
	private bool _taskbarExclusionForce;
	private double _nextTaskbarExclusionCheckAt;
	private nint _lastTaskbarForegroundWindow;
	private bool _taskbarFlyoutVisible;
	private (int X, int Y)? _taskbarFlyoutAnchor;
	private long _taskbarFlyoutAnchorAt;
	private (int X, int Y)? _taskbarFlyoutPoint;
	private int _openIconFlyoutCount;
	private OpenFlyout? _openIconFlyout;

	internal sealed record OpenFlyout
	{
		public TaskbarOverlayController Bar { get; set; }
		public IconFlyoutKind Kind { get; set; }
		public IReadOnlyList<FlyoutSource> Shown { get; set; }
		public (SKRectI Strip, SKRectI Slot)? MenuBarAnchor { get; set; }

		public OpenFlyout(TaskbarOverlayController bar, IconFlyoutKind kind, IReadOnlyList<FlyoutSource> shown)
		{
			Bar = bar;
			Kind = kind;
			Shown = shown;
		}

		public void Deconstruct(out TaskbarOverlayController bar, out IconFlyoutKind kind,
			out IReadOnlyList<FlyoutSource> shown)
		{
			bar = Bar;
			kind = Kind;
			shown = Shown;
		}
	}

	internal record struct FlyoutSource(string Key, string Name, SKImage? Image, bool Running);

	internal TaskbarFlyoutCoordinator(
		RuntimeSettingsStore settingsStore,
		PopupService popups,
    TaskbarOverlayCoordinator taskbarOverlays,
    TaskbarSceneCoordinator taskbarScenes,
    TaskbarInputCoordinator taskbarInput,
    TaskbarMenuCoordinator taskbarMenu,
    TaskbarPreviewCoordinator taskbarPreviews,
    TaskbarLayoutCoordinator taskbarLayout,
    TrayCoordinator tray,
		Action<Action> postToMainThread,
		TaskbarWorkAreaBroker workAreaBroker)
	{
		_settingsStore = settingsStore;
		_popups = popups;
    _taskbarOverlays = taskbarOverlays;
    _taskbarScenes = taskbarScenes;
    _taskbarInput = taskbarInput;
    _taskbarMenu = taskbarMenu;
    _taskbarPreviews = taskbarPreviews;
    _taskbarLayout = taskbarLayout;
    _tray = tray;
		_postToMainThread = postToMainThread;
		_workAreaBroker = workAreaBroker;
	}

	internal OpenFlyout? OpenIconFlyout => _openIconFlyout;

	internal bool HasOpenIconFlyout() => _openIconFlyoutCount > 0;

  internal TaskbarOverlayController? TrayFlyoutBar => _openIconFlyout is { Kind: IconFlyoutKind.TrayIcons } flyout ? flyout.Bar : null;

	private bool IsLiveOverlay(TaskbarOverlayController bar) =>
    ReferenceEquals(bar, _taskbarOverlays.PrimaryOverlay) || _taskbarOverlays.SecondaryOverlays.Contains(bar);

	private void RequestOverlayRedraw()
	{
    if (_taskbarOverlays.PrimaryOverlay is { } primary)
		{
			primary.NeedsRedraw = true;
		}
    foreach (TaskbarOverlayController overlay in _taskbarOverlays.SecondaryOverlays)
		{
			overlay.NeedsRedraw = true;
		}
	}

	private static IEnumerable<int> GetOverflowIndices(TaskbarOverlayController bar, TaskbarSlotKind kind, int count)
	{
		var occupied = new HashSet<int>();
		for (int index = 0; index < bar.GetSlotCount(); index++)
		{
			var slot = bar.GetSlot(index);
			if (slot.Kind == kind) occupied.Add(slot.Index);
		}
		for (int index = 0; index < count; index++)
			if (!occupied.Contains(index)) yield return index;
	}

	internal void ShowTrayIconFlyout(TaskbarScene scene, TaskbarPress press)
	{
		var bar = _taskbarOverlays.MacMenuBar == null ? _taskbarOverlays.ActiveOverlay : _taskbarOverlays.PrimaryOverlay;
		if (bar == null) return;
		var sources = BuildTrayFlyoutSources(bar, scene);
		ShowIconFlyout(bar, press, IconFlyoutKind.TrayIcons, sources, 16f * bar.TaskbarScalePercent / 100f, click =>
		{
			var button = click.RightButton ? MouseButton.Right : MouseButton.Left;
			var cell = click.Cell;
			if (click.Down)
			{
				if (click.RightButton)
          _popups.ArmTrayIconMenuGuard(FindTrayIconProcessId(_taskbarScenes.GetScene(bar), scene, click.Key));
				else
					_popups.DisarmTrayIconMenuGuard();
			}
      _taskbarOverlays.ShellHost?.DispatchTrayMouseButton(click.Key, button, click.Down, new SKRectI(cell.Left, cell.Top, cell.Right, cell.Bottom));
		});
	}

	internal static int FindTrayIconProcessId(TaskbarScene? current, TaskbarScene? opened, string iconId)
	{
		foreach (TaskbarScene? scene in new[] { current, opened })
		{
			if (scene == null) continue;
			foreach (var icon in scene.Tray)
				if (string.Equals(icon.Id, iconId, StringComparison.Ordinal))
					return icon.ProcessId;
		}
		return 0;
	}

	internal void ShowAppIconFlyout(TaskbarScene scene, TaskbarPress press)
	{
    if (_taskbarOverlays.ActiveOverlay is not { } bar) return;
    var owner = _taskbarInput.GetTaskbarWindowHandle();
		float iconScale = 24f * bar.TaskbarScalePercent / 100f * bar.TaskbarIconScalePercent / 100f;
		ShowIconFlyout(bar, press, IconFlyoutKind.Apps, BuildAppFlyoutSources(bar, scene), iconScale, click =>
		{
      if (click.Down || _taskbarScenes.GetScene(bar) is not { } current) return;
      int index = TaskbarPreviewCoordinator.IndexOfTaskbarApp(current, click.Key);
			if (index < 0) return;

			var app = current.Apps[index];
			if (click.RightButton)
			{
				UiDispatcher.Post(_popups.CloseIconFlyout);
        _taskbarMenu.ShowTaskbarAppMenu(app);
			}
      else if (!_taskbarMenu.TryActivateHiddenTaskbarApp(app))
			{
        _taskbarInput.ExecuteTaskbarAppAction(app, click.Front, owner, "click in the apps pop-up");
			}
		});
	}

	internal void CloseTrayFlyout()
	{
		if (TrayFlyoutBar != null) UiDispatcher.Post(_popups.CloseIconFlyout);
	}

	private List<FlyoutSource> BuildTrayFlyoutSources(TaskbarOverlayController bar, TaskbarScene scene)
	{
		var icons = _taskbarOverlays.MacMenuBar is { } menu
			? MenuBarOverflow(scene.Tray, menu.TrayIconPlacements)
			: GetOverflowIndices(bar, TaskbarSlotKind.Tray, scene.Tray.Count).Select(index => scene.Tray[index]);
		return icons.Select(icon => new FlyoutSource(icon.Id, icon.Title, icon.Icon, false)).ToList();
	}

	// The Dock has no tray slots. Narrow displays can also fold icons that are enabled in settings.
	internal static IEnumerable<TrayIconState> MenuBarOverflow(IReadOnlyList<TrayIconState> tray,
		IReadOnlyList<(string Id, SKRectI Bounds)> placements)
	{
		var visible = placements.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
		return tray.Where(icon => !visible.Contains(icon.Id));
	}

	private List<FlyoutSource> BuildAppFlyoutSources(TaskbarOverlayController bar, TaskbarScene scene) =>
		GetOverflowIndices(bar, TaskbarSlotKind.App, scene.Apps.Count)
			.Select(index => scene.Apps[index])
      .Select(app => new FlyoutSource(app.AppKey, TaskbarTooltipCoordinator.GetTaskbarAppDisplayName(app), scene.AppIcons.GetValueOrDefault(app.AppKey), app.IsRunning))
			.ToList();

	private static List<FlyoutIcon> BuildFlyoutIcons(TaskbarOverlayController bar, IconFlyoutKind kind, IReadOnlyList<FlyoutSource> sources)
	{
		int traySize = (int)MathF.Round(16f * bar.RenderScale);
		return sources.Select(source => CreateFlyoutIcon(source, kind, traySize, bar.TaskbarRenderer.IconSizes)).ToList();
	}

	internal static FlyoutIcon CreateFlyoutIcon(FlyoutSource source, IconFlyoutKind kind, int traySize, TaskbarIconSizes sizes)
	{
		if (source.Image is not { } image)
			return new FlyoutIcon(source.Key, source.Name, null, 0, false, source.Running);

		bool tray = kind == IconFlyoutKind.TrayIcons;
		var pixels = EncodeImageToBgraBytes(tray ? sizes.Fit(image, traySize) : image);
		int size = tray ? traySize : Math.Max(image.Width, image.Height);
		bool pale = tray && TaskbarOverlayRenderer.ShouldTintOnLightSurface(image);
		return new FlyoutIcon(source.Key, source.Name, pixels, size, pale, source.Running);
	}

	internal void RefreshOpenIconFlyout()
	{
		if (!HasOpenIconFlyout() || _openIconFlyout is not { } flyout || !IsLiveOverlay(flyout.Bar))
			return;
		if (_taskbarScenes.GetScene(flyout.Bar) is not { } scene) return;

		// A change in the island's footprint can shift the arrow even if every hidden icon is unchanged.
		if (flyout.MenuBarAnchor is { } previous)
		{
			if (_taskbarOverlays.MacMenuBar is not { IsVisible: true, TrayMoreBounds: { } slot, TrayHostBounds: var strip })
			{
				CloseTrayFlyout();
				return;
			}
			if (previous != (strip, slot))
			{
				flyout.MenuBarAnchor = (strip, slot);
				UiDispatcher.Post(() => _popups.ReanchorTrayFlyout((strip.Left, strip.Top, strip.Right, strip.Bottom),
					(slot.Left, slot.Top, slot.Right, slot.Bottom)));
			}
		}

		var sources = flyout.Kind == IconFlyoutKind.TrayIcons
			? BuildTrayFlyoutSources(flyout.Bar, scene)
			: BuildAppFlyoutSources(flyout.Bar, scene);
		if (sources.SequenceEqual(flyout.Shown)) return;

		var icons = BuildFlyoutIcons(flyout.Bar, flyout.Kind, sources);
		_openIconFlyout = flyout with { Shown = sources };
		UiDispatcher.Post(() => _popups.UpdateIconFlyout(flyout.Kind, icons));
	}

	private void ShowIconFlyout(TaskbarOverlayController bar, TaskbarPress press, IconFlyoutKind kind,
		List<FlyoutSource> sources, float iconScale, Action<FlyoutPress> onPress)
	{
		string label = kind == IconFlyoutKind.Apps ? "apps" : "tray icons";
		if (_openIconFlyout is { } open && open.Kind == kind && ReferenceEquals(open.Bar, bar))
		{
			AppLogger.Log($"Taskbar: the {label} pop-up toggled closed");
			UiDispatcher.Post(_popups.CloseIconFlyout);
			return;
		}

		var settings = _settingsStore.Current;
		var icons = BuildFlyoutIcons(bar, kind, sources);
		var menu = kind == IconFlyoutKind.TrayIcons ? _taskbarOverlays.MacMenuBar : null;
		var strip = menu?.TrayHostBounds ?? bar.StripScreenBounds;
		var slot = press.SlotOnScreen;
		var owner = menu == null ? bar.Window.Handle : new WindowInteropHelper(menu).Handle;
		var timing = OpenTiming.CaptureNow();
    _taskbarPreviews.ResetTaskbarHover();
		_openIconFlyoutCount++;
		_openIconFlyout = new OpenFlyout(bar, kind, sources) { MenuBarAnchor = menu == null ? null : (strip, slot) };
		RequestOverlayRedraw();

		AppLogger.Log($"Taskbar: the {label} pop-up asked for with {icons.Count} icon(s)");
		UiDispatcher.Post(() => _popups.ShowIconFlyout(settings, kind, icons, iconScale,
			(strip.Left, strip.Top, strip.Right, strip.Bottom), (slot.Left, slot.Top, slot.Right, slot.Bottom),
			owner, timing, click => _postToMainThread(() => onPress(click)), () => _postToMainThread(OnIconFlyoutClosed),
      kind == IconFlyoutKind.TrayIcons ? drag => _postToMainThread(() => _taskbarLayout.UpdateFlyoutTrayDrag(drag)) : null,
      kind == IconFlyoutKind.TrayIcons ? hover => _postToMainThread(() => _tray.RelayFlyoutTrayHover(hover)) : null));
	}

	private void OnIconFlyoutClosed()
	{
		_openIconFlyoutCount = Math.Max(0, _openIconFlyoutCount - 1);
		if (_openIconFlyoutCount == 0)
		{
			bool fromMenuBar = _openIconFlyout?.MenuBarAnchor != null;
			_openIconFlyout = null;
			_tray.ResetFlyoutTrayHover();
			// Hover and click callbacks publish the real cell while the flyout is open.
			// Once it closes, Shell_NotifyIconGetRect must resolve back to the live overflow arrow.
			if (fromMenuBar && _taskbarOverlays.MacMenuBar is { } menu && _taskbarScenes.PrimaryScene is { } scene)
				_taskbarOverlays.ShellHost?.SetTrayIconPlacements(_tray.MenuBarTrayPlacements(menu, scene));
		}
		RequestOverlayRedraw();
	}

	private static unsafe byte[]? EncodeImageToBgraBytes(SKImage image)
	{
		if (image.Width != image.Height)
		{
			int size = Math.Max(image.Width, image.Height);
			using SKSurface surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
			if (surface == null)
			{
				return null;
			}
			surface.Canvas.Clear(SKColors.Transparent);
			surface.Canvas.DrawImage(image, (size - image.Width) / 2f, (size - image.Height) / 2f,
				new SKSamplingOptions(SKFilterMode.Nearest));
			using SKImage square = surface.Snapshot();
			return EncodeImageToBgraBytes(square);
		}
		SKImageInfo dstInfo = new SKImageInfo(image.Width, image.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
		byte[] pixels = new byte[dstInfo.BytesSize];
		fixed (byte* dstPixels = pixels)
		{
			if (!image.ReadPixels(dstInfo, (nint)dstPixels, dstInfo.RowBytes, 0, 0))
			{
				return null;
			}
			return pixels;
		}
	}

	internal (int X, int Y)? UpdateFlyout(double nowSeconds, nint foregroundWindow)
	{
		var flyout = _taskbarFlyoutPoint = GetTaskbarFlyoutAnchor(foregroundWindow);
		UpdateTaskbarFlyoutExclusion(nowSeconds, flyout);
		return flyout;
	}

	internal bool IsFlyoutOnMonitor(NativeRect monitorBounds) =>
		_taskbarFlyoutPoint is { } flyout && RectContainsPoint(monitorBounds, flyout);

	private void UpdateTaskbarFlyoutExclusion(double nowSeconds, (int X, int Y)? flyout)
	{
		_taskbarExclusionRects.Clear();
		bool anyFullscreen = false;
    if (_taskbarOverlays.PrimaryOverlay is { } primary)
		{
			if (primary.UsesHorizontalAutoHide())
			{
				_taskbarExclusionRects.Add((primary.MonitorBounds, primary.GetExpandedThicknessPixels()));
			}
			anyFullscreen |= primary.IsFullscreen();
		}
    foreach (TaskbarOverlayController item in _taskbarOverlays.SecondaryOverlays)
		{
			if (item.UsesHorizontalAutoHide())
			{
				_taskbarExclusionRects.Add((item.MonitorBounds, item.GetExpandedThicknessPixels()));
			}
			anyFullscreen |= item.IsFullscreen();
		}
		bool force = !flyout.HasValue && !anyFullscreen;
		if (_taskbarExclusionStateReady && force == _taskbarExclusionForce && nowSeconds < _nextTaskbarExclusionCheckAt
			&& SameTaskbarRooms(_appliedTaskbarExclusionRects, _taskbarExclusionRects))
		{
			return;
		}
		_appliedTaskbarExclusionRects.Clear();
		_appliedTaskbarExclusionRects.AddRange(_taskbarExclusionRects);
		_taskbarExclusionStateReady = true;
		_taskbarExclusionForce = force;
		_nextTaskbarExclusionCheckAt = nowSeconds + 1.0;
		_workAreaBroker.UpdateRooms(_taskbarExclusionRects, force);
	}

	private static bool SameTaskbarRooms(List<(NativeRect Screen, int Height)> left, List<(NativeRect Screen, int Height)> right)
	{
		if (left.Count != right.Count)
			return false;
		for (int index = 0; index < left.Count; index++)
		{
			NativeRect first = left[index].Screen, second = right[index].Screen;
			if (left[index].Height != right[index].Height || first.Left != second.Left || first.Top != second.Top
				|| first.Right != second.Right || first.Bottom != second.Bottom)
				return false;
		}
		return true;
	}

	internal bool IsFlyoutRegionAdjustmentActive()
	{
		if (!_quickSettingsWindowPlacer.ShouldAdjustWindowRegion())
		{
			return _notificationCenterWindowPlacer.ShouldAdjustWindowRegion();
		}
		return true;
	}

	internal void BeginQuickSettingsPlacement(TaskbarOverlayController? bar, SKRectI bounds) =>
		_quickSettingsWindowPlacer.BeginPlacement(bar, bounds);

	internal void BeginNotificationCenterPlacement(TaskbarOverlayController? bar, SKRectI bounds) =>
		_notificationCenterWindowPlacer.BeginPlacement(bar, bounds);

	internal void RestoreNotificationCenterPosition() =>
		_notificationCenterWindowPlacer.RestoreOriginalPosition();

	private static bool IsWindowTitleMatch(nint windowHandle, string title)
	{
		int length = Math.Max(0, Win32NativeApi.GetClassName(windowHandle, WindowTitleBuffer, WindowTitleBuffer.Length));
		return new ReadOnlySpan<char>(WindowTitleBuffer, 0, length).SequenceEqual(title);
	}

	private (int X, int Y)? GetTaskbarFlyoutAnchor(nint foregroundWindow)
	{
		long tickCount = Environment.TickCount64;
		if (foregroundWindow != _lastTaskbarForegroundWindow)
		{
			_lastTaskbarForegroundWindow = foregroundWindow;
			bool notificationCenterTracked = _notificationCenterWindowPlacer.TryTrackWindow(foregroundWindow, tickCount);
			bool quickSettingsTracked = _quickSettingsWindowPlacer.TryTrackWindow(foregroundWindow, tickCount);
			_taskbarFlyoutVisible = notificationCenterTracked || quickSettingsTracked ||
				TaskbarActivator.IsTaskbarProcess(foregroundWindow, includeShellHost: true);
		}
		else if (_notificationCenterWindowPlacer.IsPlacementActive() || _quickSettingsWindowPlacer.IsPlacementActive())
		{
			// A fallback can arm a fresh session after the shell window is already in front.
			bool notificationCenterTracked = _notificationCenterWindowPlacer.TryTrackWindow(foregroundWindow, tickCount);
			bool quickSettingsTracked = _quickSettingsWindowPlacer.TryTrackWindow(foregroundWindow, tickCount);
			if (notificationCenterTracked || quickSettingsTracked)
			{
				_taskbarFlyoutVisible = true;
			}
		}
		_quickSettingsWindowPlacer.ExpireSession(tickCount);
		_notificationCenterWindowPlacer.ExpireSession(tickCount);
		if (_taskbarFlyoutVisible && Win32NativeApi.GetWindowRect(foregroundWindow, out NativeRect flyoutBounds))
		{
			flyoutBounds = _notificationCenterWindowPlacer.AdjustPanelBoundsAndRegion(foregroundWindow, _quickSettingsWindowPlacer.AdjustPanelBoundsAndRegion(foregroundWindow, flyoutBounds));
			_taskbarFlyoutAnchor = ((flyoutBounds.Left + flyoutBounds.Right) / 2, (flyoutBounds.Top + flyoutBounds.Bottom) / 2);
			_taskbarFlyoutAnchorAt = tickCount;
			return _taskbarFlyoutAnchor;
		}
		if (tickCount - _taskbarFlyoutAnchorAt >= 400)
		{
			return null;
		}
		return _taskbarFlyoutAnchor;
	}

	private static bool RectContainsPoint(NativeRect rect, (int X, int Y) point)
	{
		if (point.X >= rect.Left && point.X < rect.Right && point.Y >= rect.Top)
		{
			return point.Y < rect.Bottom;
		}
		return false;
	}

	internal (bool InFront, bool Kept) CheckTaskbarBarForeground(TaskbarOverlayController bar, nint foregroundWindow)
	{
		NativeRect monitorBounds = bar.MonitorBounds;
		if (foregroundWindow != 0 && Win32NativeApi.GetWindowRect(foregroundWindow, out NativeRect foregroundBounds))
		{
			int length = Win32NativeApi.GetClassName(foregroundWindow, WindowClassBuffer, WindowClassBuffer.Length);
			ReadOnlySpan<char> windowClass = WindowClassBuffer.AsSpan(0, Math.Max(0, length));
			bool isDesktop = windowClass is "Progman" or "WorkerW";
			bool isShellWindow = isDesktop || windowClass is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
			if (!isShellWindow && RectsOverlap(foregroundBounds, monitorBounds) && !ForegroundWindowWatcher.HasMaximizedWindowFrame(foregroundWindow))
			{
				bar.LastOverlappingWindow = foregroundWindow;
				return (InFront: true, Kept: false);
			}
			if (isDesktop || foregroundBounds.Left >= monitorBounds.Right || foregroundBounds.Right <= monitorBounds.Left || foregroundBounds.Top >= monitorBounds.Bottom || foregroundBounds.Bottom <= monitorBounds.Top)
			{
				nint lastOverlappingWindow = bar.LastOverlappingWindow;
				if (lastOverlappingWindow != 0 && Win32NativeApi.IsWindowVisible(lastOverlappingWindow) && !Win32NativeApi.IsIconic(lastOverlappingWindow) && Win32NativeApi.GetWindowRect(lastOverlappingWindow, out NativeRect lastBounds) && RectsOverlap(lastBounds, monitorBounds) && !ForegroundWindowWatcher.HasMaximizedWindowFrame(lastOverlappingWindow))
				{
					return (InFront: false, Kept: !TopmostWindowPlacement.IsDesktopAboveWindow(lastOverlappingWindow));
				}
			}
		}
		bar.LastOverlappingWindow = (nint)0;
		return (InFront: false, Kept: false);
	}

	private static bool RectsOverlap(NativeRect first, NativeRect second)
	{
		return global::Glimbar.Core.Common.WindowStyleFlags.AreRectsNearlyEqual(first.Left, first.Top, first.Right, first.Bottom, second.Left, second.Top, second.Right, second.Bottom);
	}
}
