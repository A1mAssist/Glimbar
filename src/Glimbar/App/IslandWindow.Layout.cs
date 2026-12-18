using System;
using System.Globalization;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Motion;
using Glimbar.Core.UiSupport;
using Glimbar.Scene;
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

	public float Scale { get; private set; } = 1f;
	public float StageWidth { get; private set; }
	public float AvailableStageWidth => StageWidth - 2 * _metrics.StagePadding;
	public float TopGap { get; private set; } = AppSettings.DefaultTopGap;
	public bool IsSideDocked => Renderer.Side != IslandSide.Top;
	public bool HasSideAnchor { get; private set; }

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
		if (IsSideDocked)
			PlaceOnSide(settings, edge, contentWidth + TopGap, openScale);
		else
			PlaceOnTop(settings, contentWidth, expandedWidth, openScale);
	}

	private void PlaceOnTop(AppSettings settings, float contentWidth, float expandedWidth, float openScale)
	{
		StageWidth = contentWidth + 2 * _metrics.StagePadding;
		float height = TopGap + _metrics.MaxExpandedHeight * openScale + _metrics.StagePadding;
		_widthPx = (int)MathF.Ceiling(StageWidth * Scale);
		_heightPx = (int)MathF.Ceiling(height * Scale);
		int extra = (int)MathF.Round((contentWidth - expandedWidth) * Scale / 2f);
		int margin = (int)((settings.EdgeMargin - _metrics.StagePadding) * Scale);
		int padding = (int)(_metrics.StagePadding * Scale);
		var bounds = Monitor.Bounds;
		int left = settings.Position switch
		{
			IslandPosition.Left => bounds.Left + margin - extra,
			IslandPosition.Right => bounds.Right - _widthPx - margin + extra,
			_ => bounds.Left + (bounds.Width - _widthPx) / 2
		};
		_leftPx = Math.Clamp(left, bounds.Left - padding, Math.Max(bounds.Left, bounds.Right - _widthPx + padding));
		_topPx = bounds.Top;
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
		Renderer.SideCenterY = anchor.CentreY / Scale;
		Renderer.StageHeight = height;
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
		_ => IslandSide.Top
	};

	internal static IslandEdge GetRequestedEdge(IslandPosition position) => position switch
	{
		IslandPosition.LeftEdge => IslandEdge.Left,
		IslandPosition.RightEdge => IslandEdge.Right,
		_ => IslandEdge.Top
	};

	private IslandEdge ResolveMonitorEdge(IslandPosition position)
	{
		var edge = GetRequestedEdge(position);
		if (edge == IslandEdge.Top)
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
			Reposition(Monitor, settings);
	}

	private SKRect GetCompactBounds() => IsSideDocked
		? Renderer.GetCompactBounds(_metrics.SideCompactWidth, _metrics.SideCompactHeight, TopGap, StageWidth)
		: Renderer.GetCompactBounds(_metrics.CompactWidth, _metrics.CompactHeight, TopGap, StageWidth);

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

	private NativeRect GetVisibleIslandScreenBounds()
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
		NeedsRedraw = true;
	}

	private void ApplyPendingBounds()
	{
		if (_pendingBounds is not { } bounds)
			return;
		_pendingBounds = null;
		Overlay.SetBounds(bounds.X, bounds.Y, bounds.Width, bounds.Height);
		RefreshRate = Win32NativeApi.GetWindowRefreshRate(Overlay.Handle);
	}

	private void UpdateOcclusionWatch() => ForegroundWatcher.WatchBounds(GetCompactScreenBounds(), Overlay.Handle);
}
