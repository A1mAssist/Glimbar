using System;
using System.Collections.Generic;
using Glimbar.App;
using Glimbar.Core.Common;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Scene;
using Glimbar.Widgets;
using Glimbar.Windowing;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class TaskbarOverlayController : IDisposable
{
	private readonly D3D12CompositionRenderer _renderer;
	private readonly OverlayWindow _overlayWindow;
	private readonly TaskbarOverlayRenderer _taskbarRenderer;
	private nint _monitorHandle;

	public bool ReduceMotion { get; set; }
	public float DpiScale { get; private set; }
	public int TaskbarScalePercent { get; private set; } = AppSettings.DefaultTaskbarScale;
	public float RenderScale => DpiScale * TaskbarScalePercent / 100f;
	public int TaskbarIconScalePercent { get; private set; } = AppSettings.DefaultTaskbarIconScale;
	// Tray and preview artwork share this cache even when the app buttons are smaller.
	internal int IconSizePixels => (int)MathF.Round(24f * RenderScale * MathF.Max(1f, TaskbarIconScalePercent / 100f));
	internal MonitorInfo Monitor => _monitorInfo;
	internal string MonitorDevice { get; init; } = "";
	internal bool AutoHideEnabled => _autoHide;
	public bool NeedsRedraw { get; set; }
	public bool IsPreviewOpen { get; set; }
	public bool IsMenuOrFlyoutOpen { get; set; }
	public bool IsTrayFlyoutOpen { get; set; }
	public Func<TaskbarSlot, bool>? IsPinnedSlot { get; set; }
	public nint LastOverlappingWindow { get; set; }
	public nint LastPolledForegroundWindow { get; private set; }
	public nint ForegroundBeforePress { get; private set; }

	public event Action<TaskbarPress>? SlotClicked;
	public event Action<TaskbarPress, int>? SlotMouseWheel;
	public event Action<TaskbarSlot>? DragHoverActivationRequested;
	public event Action<int, int>? PinReorderRequested;
	public event Action<string, string?>? AppReorderRequested;
	public event Action<string>? TrayDragStarted;
	public event Action<string, PixelPoint>? TrayDragMoved;
	public event Action<string, PixelPoint, bool>? TrayDragEnded;
	public event Action<TaskbarSlot>? UnpinRequested;
	public event Action<IReadOnlyList<string>, int>? FilesDropped;

	public string FrameTimings => _renderer.DescribeFrameTimings();
	public OverlayWindow Window => _overlayWindow;
	public TaskbarOverlayRenderer TaskbarRenderer => _taskbarRenderer;
	internal ThemePalette PanelTheme { get; private set; }

	internal void ApplyTheme(AppSettings settings, ThemePalette appearance, bool recording)
	{
		// The menu bar, flyouts and thumbnail cards keep the app theme even on a clear Dock.
		PanelTheme = appearance;
		_taskbarRenderer.Theme = settings.CustomTaskbar ? settings.ResolveTaskbarTheme(appearance, recording) : appearance;
		NeedsRedraw = true;
	}

	public bool WasLastFrameSkipped() => _lastRenderSkippedForReveal || _renderer.LastFrameSkipped;

	public bool IsVisibleOrRevealing() => !_hidden || !_reveal.Gone;

	public TaskbarOverlayController()
	{
		_renderer = new D3D12CompositionRenderer { FramePacingEnabled = true, SkipBusyFrames = true };
		_widthSpring = new SpringState(SpringSpec.Overlay);
		_layout = TaskbarLayoutBuilder.ArrangeSlots(Array.Empty<TaskbarSlot>());
		_hoveredSlotIndex = -1;
		_pressedSlotIndex = -1;
		_hoverStartedAt = double.MaxValue;
		_reveal = BarReveal.RevealStart;
		_lastKeepVisibleAt = double.MinValue;
		_lastMaximizedAt = double.MinValue;
		_overlayWindow = new OverlayWindow { QuitOnDestroy = false };
		_taskbarRenderer = new TaskbarOverlayRenderer();
		PanelTheme = _taskbarRenderer.Theme;
		DpiScale = 1f;
		NeedsRedraw = true;
		_dockScalePercent = 140;
		_previewSlotIndex = -1;
		_dragHoverGate = new RepeatPressGate();
		_workAreaOverride = new WorkAreaOverride();
		_workAreaRestoreMonitor = new WorkAreaRestoreMonitor();
		_side = IslandSide.Bottom;
		_lastVisibilityLogAt = double.MinValue;
		_lastWindowScanAt = double.MinValue;
	}

	// The standalone menu shares display metrics and icon caches, never a Dock HWND or swap chain.
	internal void ConfigureMenuContext(MonitorInfo monitor, float dpiScale, AppSettings settings)
	{
		var layout = settings.TaskbarLayoutFor(MonitorDevice);
		ConfigureGeometry(monitor, dpiScale, false, IslandSide.Bottom, 0, layout.Scale, layout.IconScale);
		_taskbarRenderer.MacMenuBarMode = true;
	}

	internal void UpdateMenuContext(bool fullscreen, nint foreground)
	{
		_fullscreen = fullscreen;
		if (foreground != 0) LastPolledForegroundWindow = foreground;
	}

	public void InitializeOverlay(MonitorInfo monitor, bool autoHide = false, bool islandStyle = false,
		IslandSide side = IslandSide.Bottom, int verticalTopInsetPixels = 0,
		int taskbarScalePercent = AppSettings.DefaultTaskbarScale,
		int taskbarIconScalePercent = AppSettings.DefaultTaskbarIconScale)
	{
		_monitorHandle = Win32NativeApi.MonitorFromInfo(in monitor);
		_autoHide = autoHide;
		ConfigureGeometry(monitor, Win32NativeApi.GetMonitorDpi(in monitor, 96u) / 96f, islandStyle, side,
			verticalTopInsetPixels, taskbarScalePercent, taskbarIconScalePercent);

		_overlayWindow.Create(_windowLeft, _windowTop, GetWindowWidthPixels(), GetWindowHeightPixels());
		_overlayWindow.EnableActivation();
		_overlayWindow.KeepForegroundOnClick = IsPointerOverInputIndicator;
		_overlayWindow.HitTest = HitTestOverlay;
		_overlayWindow.MouseMoved += HandlePointerMove;
		_overlayWindow.MouseLeft += HandlePointerLeave;
		_overlayWindow.MouseCaptureLost += HandleCaptureLost;
		_overlayWindow.LeftButtonChanged += HandleLeftButton;
		_overlayWindow.MouseActivating += RecordForegroundBeforeActivation;
		_overlayWindow.RightClicked += HandleRightClick;
		_overlayWindow.MouseWheel += HandleMouseWheel;
		_overlayWindow.UseMouseWheelHook = true;

		_appBar = new TaskbarAppBar(_overlayWindow.Handle);
		_overlayWindow.SetAppBarMessageId(_appBar.CallbackMessageId);
		_overlayWindow.AppBarMessage += HandleAppBarMessage;
		RefreshAppBar();
		_renderer.Initialize(_overlayWindow.Handle, GetWindowWidthPixels(), GetWindowHeightPixels());
		_compositionReveal = true;
		_appliedRevealGeneration = -1;
		_appliedRevealTransform = System.Numerics.Matrix3x2.Identity;
		_fileDropTarget = new TaskbarFileDropTarget(_overlayWindow.Handle);
		_fileDropTarget.FilesDropped += HandleFilesDropped;
		_reveal = ReduceMotion ? BarReveal.CreateFullyShown() : BarReveal.RevealStart;
	}

	internal void ConfigureGeometry(MonitorInfo monitor, float dpiScale, bool islandStyle, IslandSide side,
		int verticalTopInsetPixels, int taskbarScalePercent, int taskbarIconScalePercent)
	{
		_monitorInfo = monitor;
		_side = side is IslandSide.Left or IslandSide.Right ? side : IslandSide.Bottom;
		_taskbarRenderer.Edge = _side;
		_islandPadding = islandStyle ? 8f : 0f;
		_taskbarRenderer.IsIslandStyle = islandStyle;
		DpiScale = dpiScale;
		TaskbarScalePercent = AppSettings.NormalizeTaskbarScale(taskbarScalePercent);
		SetIconScale(taskbarIconScalePercent);
		_stripThicknessPixels = (int)MathF.Round((46f + _islandPadding) * RenderScale);
		_verticalTopInset = IsVertical() ? Math.Clamp(verticalTopInsetPixels, 0, Math.Max(0, monitor.Bounds.Height - (int)(MinimumVerticalLengthDip * RenderScale))) : 0;
		_barLengthPixels = IsVertical() ? monitor.Bounds.Height - _verticalTopInset : monitor.Bounds.Width;
		_taskbarRenderer.BarLength = _barLengthPixels / RenderScale;
		_overlayDepthPixels = (int)MathF.Round((TaskbarOverlayRenderer.BarHeightDip + _islandPadding
			+ (IsVertical() ? TaskbarOverlayRenderer.VerticalOverlayExtraDepthDip : TaskbarOverlayRenderer.HorizontalOverlayExtraDepthDip)) * RenderScale);
		SetWindowOrigin(GetEdgeCoordinate(monitor.Bounds));
	}

	private void SetIconScale(int percent)
	{
		TaskbarIconScalePercent = AppSettings.NormalizeTaskbarIconScale(percent);
		_taskbarRenderer.IconScale = TaskbarIconScalePercent / 100f;
	}

	internal void ApplyScale(int barScale, int iconScale, int topInset, TaskbarScene? scene)
	{
		if (TaskbarScalePercent != AppSettings.NormalizeTaskbarScale(barScale))
		{
			ConfigureGeometry(_monitorInfo, DpiScale, _taskbarRenderer.IsIslandStyle, _side, topInset, barScale, iconScale);
			_renderer.Resize(GetWindowWidthPixels(), GetWindowHeightPixels());
			RefreshAppBar();
		}
		else SetIconScale(iconScale);
		// The old slot positions are in a different coordinate system, not an app reorder.
		_lastRenderedScene = null;
		if (scene != null) ApplyArrangement(_taskbarRenderer.BuildArrangement(scene));
		NeedsRedraw = true;
	}

	public void Dispose()
	{
		_appBarReleased = true;
		_appBar?.Dispose();
		_workAreaOverride.RestoreWorkArea();
		_fileDropTarget?.Dispose();
		_backdropCapture?.Dispose();
		_overlayWindow.SetUnderlayWindow(0);
		_glassUnderlay?.Dispose();
		_glassUnderlay = null;
		_glassOutlinePath.Dispose();
		CaptureExclusionState.UnregisterWindow(_overlayWindow.Handle);
		_taskbarRenderer.Dispose();
		_renderer.Dispose();
		_overlayWindow.Dispose();
	}
}
