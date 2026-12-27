using System;
using System.Globalization;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Motion;
using Glimbar.Core.Rules;
using Glimbar.Core.UiSupport;
using Glimbar.Scene;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App;

internal sealed partial class IslandWindow
{
	private const double OverlayGraceSeconds = 5;
	private const int ResizeTimeoutMs = 400;
	private int _leftPx, _topPx, _widthPx, _heightPx;
	private bool _forceTopPlacement;
	private double _lastOverlayAt = double.NegativeInfinity;
	private (int X, int Y, int Width, int Height)? _pendingBounds;
	private long _resizeRequestedAtMs;
	private readonly IslandPixelShiftClock _pixelShiftClock = new();
	private int _baseLeftPx, _baseTopPx;
	private int _horizontalMinPx, _horizontalMaxPx;
	private bool _controlAvoidanceActive;
	private const float PointerWakeMarginDip = 160f;

	public float Scale { get; private set; } = 1f;
	public float StageWidth { get; private set; }
	public float AvailableStageWidth => StageWidth - 2 * _metrics.StagePadding;
	public float TopGap { get; private set; } = AppSettings.DefaultTopGap;
	public bool IsSideDocked => Renderer.Side is IslandSide.Left or IslandSide.Right;
	public bool IsBottomDocked => Renderer.Side == IslandSide.Bottom;
	public bool HasSideAnchor { get; private set; }
	internal bool AtMenuBar => !HasSideAnchor && (Monitor.Flags & 1) != 0;

	internal float AvailableInputSwitchWidth
	{
		get
		{
			if (IsSideDocked) return MathF.Min(AvailableStageWidth, Monitor.WorkArea.Width / Scale) - TopGap;
			// The expanded card can make the stage wider than a narrow monitor. Keep both ends on screen.
			var screen = IsBottomDocked ? Monitor.WorkArea : Monitor.Bounds;
			float center = _leftPx + StageWidth * Scale / 2f;
			float room = MathF.Min(center - screen.Left, screen.Right - center);
			return Math.Clamp(2f * room / Scale, 0f, AvailableStageWidth);
		}
	}

	private void CalculatePlacement(AppSettings settings)
	{
		float dpiScale = Win32NativeApi.GetMonitorDpi(Monitor) / 96f;
		Scale = dpiScale * Math.Clamp(settings.Size, AppSettings.MinSize, AppSettings.MaxSize) / 100f;
		if (float.TryParse(Environment.GetEnvironmentVariable("GLIMBAR_SCALE"), NumberStyles.Float,
			CultureInfo.InvariantCulture, out float scaleOverride) && scaleOverride is > 0.5f and < 6f)
			Scale = scaleOverride;

		float openScale = Math.Max(1f, settings.OpenScale);
		float expandedWidth = _metrics.ExpandedWidth * openScale;
		float available = Monitor.Bounds.Width / Scale - 2 * _metrics.StagePadding;
		float contentWidth = Math.Max(expandedWidth, Math.Min(MeasureOverlayWidth(settings), available));
		TopGap = settings.TopGapDip;
		IslandEdge anchor = ResolveMonitorEdge(settings.Position);
		HasSideAnchor = anchor != IslandEdge.Top;
		IslandEdge edge = _forceTopPlacement ? IslandEdge.Top : anchor;
		Renderer.Side = GetIslandSide(edge);
		PanelController.SetSidePlacement(IsSideDocked);
		PanelController.SetTopGap(TopGap);
		if (settings.CustomTaskbar && settings.MacMenuBar && AtMenuBar)
		{
			var layout = settings.TaskbarLayoutFor(Win32NativeApi.GetMonitorDeviceName(Monitor));
			float barScale = dpiScale * AppSettings.NormalizeTaskbarScale(layout.Scale) / 100f;
			PanelController.SetCompactMetrics(MenuBarLayout.MetricsForIsland(settings.Shape == IslandShape.Notch, TopGap, Scale / barScale));
		}
		else PanelController.SetCompactMetrics(null);
		if (IsSideDocked)
			PlaceOnSide(settings, edge, contentWidth + TopGap, openScale);
		else if (edge == IslandEdge.Bottom)
			PlaceOnBottom(settings, contentWidth, expandedWidth, openScale);
		else
			PlaceOnTop(settings, contentWidth, expandedWidth, openScale);
	}

	private void PlaceOnTop(AppSettings settings, float contentWidth, float expandedWidth, float openScale)
	{
		StageWidth = contentWidth + 2 * _metrics.StagePadding;
		float height = TopGap + _metrics.MaxExpandedHeight * openScale + _metrics.StagePadding;
		_widthPx = (int)MathF.Ceiling(StageWidth * Scale);
		_heightPx = (int)MathF.Ceiling(height * Scale);
		Renderer.StageHeight = height;
		int extra = (int)MathF.Round((contentWidth - expandedWidth) * Scale / 2f);
		int margin = (int)((settings.EdgeMargin - _metrics.StagePadding) * Scale);
		int padding = (int)(_metrics.StagePadding * Scale);
		var bounds = Monitor.Bounds;
		int left = settings.Position switch
		{
			IslandPosition.Left => bounds.Left + margin - extra,
			IslandPosition.Right => bounds.Right - _widthPx - margin + extra,
			_ => (int)Math.Round(bounds.Left + bounds.Width * settings.HorizontalPositionPercent / 100.0 - _widthPx / 2.0)
		};
		_leftPx = Math.Clamp(left, bounds.Left - padding, Math.Max(bounds.Left, bounds.Right - _widthPx + padding));
		_topPx = bounds.Top;
		_baseLeftPx = _leftPx;
		_baseTopPx = _topPx;
		_horizontalMinPx = bounds.Left - padding;
		_horizontalMaxPx = Math.Max(bounds.Left, bounds.Right - _widthPx + padding);
		ApplyPlacementOffsets(settings);
	}

	private void PlaceOnBottom(AppSettings settings, float contentWidth, float expandedWidth, float openScale)
	{
		StageWidth = contentWidth + 2 * _metrics.StagePadding;
		float height = TopGap + _metrics.MaxExpandedHeight * openScale + _metrics.StagePadding;
		_widthPx = (int)MathF.Ceiling(StageWidth * Scale);
		_heightPx = (int)MathF.Ceiling(height * Scale);
		Renderer.StageHeight = height;
		var work = Monitor.WorkArea;
		int padding = (int)(_metrics.StagePadding * Scale);
		int left = (int)Math.Round(work.Left + work.Width * settings.HorizontalPositionPercent / 100.0 - _widthPx / 2.0);
		_baseLeftPx = Math.Clamp(left, work.Left - padding, Math.Max(work.Left, work.Right - _widthPx + padding));
		_baseTopPx = work.Bottom - _heightPx;
		_leftPx = _baseLeftPx;
		_topPx = _baseTopPx;
		_horizontalMinPx = work.Left - padding;
		_horizontalMaxPx = Math.Max(work.Left, work.Right - _widthPx + padding);
		ApplyPlacementOffsets(settings);
	}

	private void PlaceOnSide(AppSettings settings, IslandEdge edge, float width, float openScale)
	{
		StageWidth = width + 2 * _metrics.StagePadding;
		float height = _metrics.MaxExpandedHeight * openScale + 2 * _metrics.StagePadding;
		_widthPx = (int)MathF.Ceiling(StageWidth * Scale);
		_heightPx = (int)MathF.Ceiling(height * Scale);
		var anchor = IslandEdgeGeometry.GetAnchor(edge, ToPixelRect(Monitor.WorkArea), _widthPx, _heightPx,
			(int)(_metrics.StagePadding * Scale), GetSidePositionPercent(settings, edge));
		_leftPx = anchor.X;
		_topPx = anchor.Y;
		_baseLeftPx = _leftPx;
		_baseTopPx = _topPx;
		Renderer.SideCenterY = anchor.CentreY / Scale;
		Renderer.StageHeight = height;
		ApplyPlacementOffsets(settings);
	}

	private void ApplyPlacementOffsets(AppSettings settings)
	{
		int pixelShift = settings.OledPixelShift && !PanelController.IsNotchShape ? _pixelShiftClock.Offset : 0;
		if (!IsSideDocked)
		{
			int left = _baseLeftPx;
			if (settings.AvoidWindowControls && !PanelController.IsNotchShape && Renderer.Side == IslandSide.Top)
			{
				SKRect compact = GetCompactBounds();
				if (PanelController.Mode is IslandMode.Idle or IslandMode.Compact or IslandMode.Slim)
				{
					SKRect current = Renderer.GetIslandBounds(PanelController, StageWidth);
					if (current.Width > 1f && current.Height > 1f && current.Width <= StageWidth - 2f * _metrics.StagePadding + 1f)
						compact = current;
					SKRect companion = Renderer.GetCompanionBounds(PanelController, StageWidth);
					if (!companion.IsEmpty)
					{
						float unionLeft = MathF.Min(compact.Left, companion.Left);
						float unionTop = MathF.Min(compact.Top, companion.Top);
						float unionRight = MathF.Max(compact.Right, companion.Right);
						float unionBottom = MathF.Max(compact.Bottom, companion.Bottom);
						if (unionRight - unionLeft <= StageWidth + 1f)
							compact = new SKRect(unionLeft, unionTop, unionRight, unionBottom);
					}
				}
				int islandLeftInWindow = (int)MathF.Round(compact.Left * Scale);
				int islandWidth = Math.Max(1, (int)MathF.Round(compact.Width * Scale));
				int islandHeight = Math.Max(1, (int)MathF.Round(compact.Height * Scale));
				int islandTop = _baseTopPx + (int)MathF.Round(compact.Top * Scale);
				int gap = Math.Max(1, (int)MathF.Round(IslandControlAvoidance.DefaultGapPixels * Scale));
				left = IslandControlAvoidance.FindLeft(_baseLeftPx, islandLeftInWindow, islandTop,
					islandWidth, islandHeight, _windowControls.Rects,
					_horizontalMinPx, _horizontalMaxPx, gap);
			}
			_leftPx = Math.Clamp(left + pixelShift, _horizontalMinPx, _horizontalMaxPx);
			_topPx = _baseTopPx;
			return;
		}
		_leftPx = _baseLeftPx;
		int minTop = Monitor.WorkArea.Top;
		int maxTop = Math.Max(minTop, Monitor.WorkArea.Bottom - _heightPx);
		_topPx = Math.Clamp(_baseTopPx + pixelShift, minTop, maxTop);
	}

	public void SetControlAvoidanceActive(bool active)
	{
		if (_controlAvoidanceActive == active)
			return;
		_controlAvoidanceActive = active;
		_windowControls.SetActive(active);
	}

	private bool RefreshPlacementOffsets(AppSettings settings)
	{
		int left = _leftPx;
		int top = _topPx;
		ApplyPlacementOffsets(settings);
		return left != _leftPx || top != _topPx;
	}

	// Window-control scans arrive from a background thread and may land while the card is opening,
	// expanding or being dragged. Keep the current offset then (so Reposition cannot snap a running
	// spring) and apply the newest layout once the island has come fully to rest.
	public bool SyncRestingPlacement(AppSettings settings, bool windowDragged, double now)
	{
		bool resting = IsRestingForPlacement(windowDragged);
		if (!settings.OledPixelShift || PanelController.IsNotchShape)
			_pixelShiftClock.Reset();
		else
			_pixelShiftClock.Advance(now, resting);
		return resting && RefreshPlacementOffsets(settings);
	}

	private bool IsRestingForPlacement(bool windowDragged) =>
		!IsHidden && !IsSnapSuppressed && !windowDragged && !_pressActive && !_hover.IsPointerEngaged
		&& !PanelController.IsAnimating && PanelController.Presence > 0.999f
		&& PanelController.Mode is IslandMode.Idle or IslandMode.Compact or IslandMode.Slim;

	public PixelRect GetPointerWakeBounds()
	{
		NativeRect compact = GetCompactScreenBounds();
		NativeRect visible = GetVisibleIslandScreenBounds();
		int left = Math.Min(compact.Left, visible.Left);
		int top = Math.Min(compact.Top, visible.Top);
		int right = Math.Max(compact.Right, visible.Right);
		int bottom = Math.Max(compact.Bottom, visible.Bottom);
		int margin = (int)MathF.Ceiling(PointerWakeMarginDip * Scale);
		var screen = Monitor.Bounds;
		left = Math.Max(screen.Left, left - margin);
		top = Math.Max(screen.Top, top - margin);
		right = Math.Min(screen.Right, right + margin);
		bottom = Math.Min(screen.Bottom, bottom + margin);
		return new PixelRect(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
	}

	internal static bool SharesTaskbarEdge(AppSettings settings, IslandEdge edge) =>
		settings.CustomTaskbar && (edge, settings.TaskbarPosition) is
			(IslandEdge.Left, "left") or (IslandEdge.Right, "right");

	internal static int GetSidePositionPercent(AppSettings settings, IslandEdge edge) =>
		SharesTaskbarEdge(settings, edge) ? 0 : settings.SidePositionPercent;

	public static float MeasureOverlayWidth(AppSettings settings) =>
		!settings.GamerOverlay && settings.Position is IslandPosition.Left or IslandPosition.Right
			? 0f : OverlayStripMetrics.MeasureWidthWithBadge(settings.OverlayItems, settings.OverlayBars);

	internal static IslandSide GetIslandSide(IslandEdge edge) => edge switch
	{
		IslandEdge.Left => IslandSide.Left,
		IslandEdge.Right => IslandSide.Right,
		IslandEdge.Bottom => IslandSide.Bottom,
		_ => IslandSide.Top
	};

	internal static IslandEdge GetRequestedEdge(IslandPosition position) => position switch
	{
		IslandPosition.LeftEdge => IslandEdge.Left,
		IslandPosition.RightEdge => IslandEdge.Right,
		IslandPosition.Bottom => IslandEdge.Bottom,
		_ => IslandEdge.Top
	};

	private IslandEdge ResolveMonitorEdge(IslandPosition position)
	{
		var edge = GetRequestedEdge(position);
		if (edge is IslandEdge.Top or IslandEdge.Bottom)
			return edge;
		var screens = Win32NativeApi.EnumerateMonitors().ConvertAll(screen => ToPixelRect(screen.Bounds));
		return IslandEdgeGeometry.AdjustEdge(edge, ToPixelRect(Monitor.Bounds), screens);
	}

	internal static PixelRect ToPixelRect(NativeRect bounds) => new(bounds.Left, bounds.Top, bounds.Width, bounds.Height);

	public void UpdateOverlayPlacement(bool active, AppSettings settings, double now, bool fullscreen)
	{
		if (active)
			_lastOverlayAt = now;
		bool forceTop = active || (fullscreen && _forceTopPlacement && now - _lastOverlayAt < OverlayGraceSeconds);
		if (_forceTopPlacement == forceTop)
			return;
		_forceTopPlacement = forceTop;
		if (HasSideAnchor)
			Reposition(Monitor, settings.ForMonitor(Win32NativeApi.GetMonitorDeviceName(Monitor)));
	}

	private SKRect GetCompactBounds()
	{
		if (IsSideDocked) return Renderer.GetCompactBounds(_metrics.SideCompactWidth, _metrics.SideCompactHeight, TopGap, StageWidth);
		var panel = PanelController;
		float width = panel.CompactMetrics.CompactWidth;
		if (panel.CompactOverride != null)
		{
			if (panel.Mode == IslandMode.Idle) width = panel.IdleWidth;
			else if (panel.TitleInPill && panel.HasMediaSession) width = panel.CompactMediaTitleWidth;
		}
		return Renderer.GetCompactBounds(width, panel.CompactMetrics.CompactHeight, panel.CompactTopGap, StageWidth);
	}

	private NativeRect ToScreenRect(SKRect bounds) => new()
	{
		Left = _leftPx + (int)MathF.Round(bounds.Left * Scale),
		Top = _topPx + (int)MathF.Round(bounds.Top * Scale),
		Right = _leftPx + (int)MathF.Round(bounds.Right * Scale),
		Bottom = _topPx + (int)MathF.Round(bounds.Bottom * Scale)
	};

	public NativeRect GetCompactScreenBounds()
	{
		SKRect bounds = GetCompactBounds();
		if (PanelController.Mode == IslandMode.Compact)
		{
			SKRect primary = Renderer.GetIslandBounds(PanelController, StageWidth);
			bounds = new SKRect(MathF.Min(bounds.Left, primary.Left), MathF.Min(bounds.Top, primary.Top),
				MathF.Max(bounds.Right, primary.Right), MathF.Max(bounds.Bottom, primary.Bottom));
		}
		SKRect companion = Renderer.GetCompanionBounds(PanelController, StageWidth);
		if (!companion.IsEmpty)
		{
			bounds = new SKRect(MathF.Min(bounds.Left, companion.Left), MathF.Min(bounds.Top, companion.Top),
				MathF.Max(bounds.Right, companion.Right), MathF.Max(bounds.Bottom, companion.Bottom));
		}
		return ToScreenRect(bounds);
	}
	public NativeRect GetIslandScreenBounds() => ToScreenRect(Renderer.GetIslandBounds(PanelController, StageWidth));

	internal NativeRect GetVisibleIslandScreenBounds()
	{
		NativeRect bounds = GetIslandScreenBounds();
		if (!Renderer.TryGetCompanionWindowShape(out SKRect companion, out _, out _))
			return bounds;
		NativeRect other = ToScreenRect(companion);
		bounds.Left = Math.Min(bounds.Left, other.Left);
		bounds.Top = Math.Min(bounds.Top, other.Top);
		bounds.Right = Math.Max(bounds.Right, other.Right);
		bounds.Bottom = Math.Max(bounds.Bottom, other.Bottom);
		return bounds;
	}

	private const double SnapFlyoutCheckIntervalSeconds = 0.05;
	private double _nextSnapFlyoutCheckAt;
	private bool _snapHostOverhead;

	// The island steps aside when a window drag brings Windows' snap overlay over it, and stays aside until that
	// overlay is gone. An overlay that no drag brought up (hovering a maximize button, for instance) leaves it alone.
	public bool SnapFlyoutOverhead { get; private set; }

	public bool UpdateSnapFlyoutOverhead(bool windowDragged, double now)
	{
		if (!windowDragged && !SnapFlyoutOverhead)
			return false;
		if (now >= _nextSnapFlyoutCheckAt)
		{
			_nextSnapFlyoutCheckAt = now + SnapFlyoutCheckIntervalSeconds;
			_snapHostOverhead = SnapFlyoutDetector.Overlaps(GetVisibleIslandScreenBounds());
		}
		bool previous = SnapFlyoutOverhead;
		SnapFlyoutOverhead = _snapHostOverhead && (previous || windowDragged);
		if (SnapFlyoutOverhead != previous)
		{
			var screen = Monitor.Bounds;
			AppLogger.Log(SnapFlyoutOverhead
				? $"Island on the screen at ({screen.Left},{screen.Top}) steps aside: Windows' snap overlay is over it"
				: $"Island on the screen at ({screen.Left},{screen.Top}) is back: the snap overlay is gone");
		}
		return SnapFlyoutOverhead;
	}

	public void Reposition(MonitorInfo monitor, AppSettings settings)
	{
		Monitor = monitor;
		CalculatePlacement(settings);
		// Move the HWND after presenting the first frame at the new dimensions.
		_pendingBounds = (_leftPx, _topPx, _widthPx, _heightPx);
		_resizeRequestedAtMs = Environment.TickCount64;
		try
		{
			CompositionRenderer.Resize(_widthPx, _heightPx);
		}
		catch (Exception error)
		{
			AppLogger.Log("Island resize: " + error.Message);
			ApplyPendingBounds();
		}
		if (IsHidden)
			ApplyPendingBounds();
		_glassCapture?.SetBounds(_leftPx, _topPx, _widthPx, _heightPx);
		PanelController.SnapToTargets();
		Renderer.SyncCompanionWhileHidden(PanelController);
		UpdateOcclusionWatch();
		if (_controlAvoidanceActive)
			_windowControls.RequestScan();
		NeedsRedraw = true;
	}

	private void ApplyPendingBounds()
	{
		if (_pendingBounds is not { } bounds)
			return;
		_pendingBounds = null;
		Overlay.SetBounds(bounds.X, bounds.Y, bounds.Width, bounds.Height);
		_glassUnderlay?.SetBounds(bounds.X, bounds.Y, bounds.Width, bounds.Height);
		RefreshRate = Win32NativeApi.GetWindowRefreshRate(Overlay.Handle);
	}

	private void UpdateOcclusionWatch() => ForegroundWatcher.WatchBounds(GetCompactScreenBounds(), Overlay.Handle);
}
