using System;
using Glimbar.Core.Activities;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Platform.Interop;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App;

internal sealed partial class IslandWindow
{
	private const float ProximityDip = 120f;
	private readonly IslandHoverState _hover = new();
	private readonly CursorConfinementHistory _cursorConfinement = new();
	private readonly CardLogWindow _cardLog = new();
	private bool _pointerOnSurface;
	private (int X, int Y)? _lastPointerPosition;
	private bool _screenshotSessionActive;

	public bool IsHeldOpen => _hover.IsHeldOpen;
	public bool IsOpen => _hover.IsOpen;
	internal bool IsPointerOverNotification { get; private set; }
	public HoverDelays HoverDelay
	{
		get => _hover.Delays;
		set => _hover.Delays = _hover.Delays with { Normal = value.Normal };
	}

	public void SetHoverDelays(HoverDelays delays) => _hover.Delays = delays;

	public void ApplyHoverSettings(int normalMilliseconds, int slimMilliseconds, int overlayMilliseconds)
	{
		HoverDelays next = HoverDelays.FromMilliseconds(normalMilliseconds, slimMilliseconds, overlayMilliseconds);
		if (_hover.Delays == next)
			return;
		_hover.Delays = next;
		NeedsRedraw = true;
	}

	public double? GetHoverRemainingSeconds(double now) =>
		_hover.NextDeadline is double deadline ? Math.Max(0, deadline - now) : null;

	public void SetOpen(bool open) => _hover.SetOpen(open, open ? "opened by the app" : "closed by the app");
	public void CloseUntilPointerLeaves() => _hover.CloseUntilPointerLeaves();
	public void SetHeldOpen(bool hold) => _hover.SetHeldOpen(hold);
	public void ReleaseOpenHold() => _hover.ReleaseOpenHold();
	public void SetOpenWithGracePeriod(bool open, double now, string reason = "the app")
	{
		if (open && _screenshotSessionActive)
		{
			return;
		}
		_hover.SetOpenWithGracePeriod(open, now, reason);
	}

	public void SetScreenshotSessionActive(bool active)
	{
		if (_screenshotSessionActive == active)
		{
			return;
		}
		_screenshotSessionActive = active;
		_hover.CloseUntilPointerLeaves();
		// The capture overlay owns the screen for this session; stay under it instead of resurfacing on top.
		if (active)
			HideOverlay();
		else
			TryPresentOverlay();
	}

	private void ApplyOpenState(bool open, bool changed, string reason)
	{
		if (changed)
			LogCardChange(open, reason);
		PanelController.SetOpenRequested(open);
		SyncPointerInteractivity();
		NeedsRedraw = true;
	}

	private void SyncPointerInteractivity()
	{
		bool interactivePet = !IsOpen && PanelController.Mode == IslandMode.Idle && IsPointerOverPet;
		bool interactiveCompanion = !IsOpen && PanelController.Mode == IslandMode.Compact
			&& PanelController.CompanionActivity != IslandActivity.None && Renderer.CompanionPointer != null;
		bool interactive = HudNotification != null ? IsPointerOverNotification : IsOpen || interactivePet || interactiveCompanion;
		Overlay.SetClickThrough(IsHidden || IsSnapSuppressed || !interactive);
	}

	private void ResetPointerTracking()
	{
		_pointerOnSurface = false;
		_lastPointerPosition = null;
		IsPointerOverNotification = false;
		if (_pressedHit.Kind == IslandHit.Notification) CancelPress();
	}

	private void UpdatePetHover(double now, bool hovered, float pointX, float pointY)
	{
		if (!hovered)
		{
			if (IsPointerOverPet)
			{
				IsPointerOverPet = false;
				PetPointerSide = 0;
				PetSession?.SetHover(now, false, 0);
			}
			return;
		}
		int side = Renderer.GetPetPointerDirection(pointX, pointY);
		IsPointerOverPet = true;
		PetPointerSide = side;
		PetSession?.SetHover(now, true, side);
	}

	// Transform side-docked islands into the coordinate system used by the top-edge hover zone.
	private (float Across, float Down) ToEdgeCoordinates(float x, float y) => Renderer.Side switch
	{
		IslandSide.Left => (y, x - _metrics.StagePadding),
		IslandSide.Right => (y, StageWidth - _metrics.StagePadding - x),
		IslandSide.Bottom => (x, Renderer.StageHeight - y),
		_ => (x, y)
	};

	private StageRect ToHoverBounds(SKRect bounds)
	{
		var (startAcross, startDown) = ToEdgeCoordinates(bounds.Left, bounds.Top);
		var (endAcross, endDown) = ToEdgeCoordinates(bounds.Right, bounds.Bottom);
		return new StageRect(MathF.Min(startAcross, endAcross), MathF.Min(startDown, endDown), MathF.Max(startAcross, endAcross), MathF.Max(startDown, endDown));
	}

	private static StageRect UnionHoverBounds(StageRect first, StageRect second) => new(
		MathF.Min(first.Left, second.Left), MathF.Min(first.Top, second.Top),
		MathF.Max(first.Right, second.Right), MathF.Max(first.Bottom, second.Bottom));

	private void UpdateCompanionPointer(SKPoint? point)
	{
		SKPoint? next = !IsOpen && PanelController.Mode == IslandMode.Compact && point is { } candidate
			&& Renderer.HitTest(candidate.X, candidate.Y).Kind == IslandHit.Companion
			? candidate : null;
		if (Renderer.CompanionPointer == next)
			return;
		Renderer.CompanionPointer = next;
		NeedsRedraw = true;
	}

	public bool UpdatePointer(double now, out bool nearby, bool cursorValid, PixelPoint cursor, bool leftDown, bool cursorVisible, bool windowDragged)
	{
		nearby = false;
		CheckLongPress();
		if (!cursorValid)
		{
			ResetPointerTracking();
			UpdatePetHover(now, false, 0f, 0f);
			PetSession?.FollowPointer(now, null);
			UpdateExpandedPointer(null);
			UpdateCompanionPointer(null);
			SyncPointerInteractivity();
			return false;
		}

		int clientX = cursor.X - _leftPx;
		int clientY = cursor.Y - _topPx;
		var point = new SKPoint(clientX / Scale, clientY / Scale);
		IslandHit pointerHit = Renderer.HitTest(point.X, point.Y).Kind;
		// A banner can expand under a stationary pointer. Only screen-space movement counts as entry.
		var position = (cursor.X, cursor.Y);
		bool moved = _lastPointerPosition is { } previous && previous != position;
		bool available = cursorVisible && !_screenshotSessionActive
			&& (_pressedHit.Kind == IslandHit.Notification || (!leftDown && !windowDragged));
		_lastPointerPosition = available ? position : null;
		IsPointerOverNotification = HudNotification != null && pointerHit == IslandHit.Notification && available
			&& (IsPointerOverNotification || moved);
		if (_fullscreenHudOnly)
		{
			// A visible cursor can interact with the banner, never the game surface behind it.
			SyncPointerInteractivity();
			return IsPointerOverNotification;
		}
		var (across, down) = ToEdgeCoordinates(point.X, point.Y);
		var island = ToHoverBounds(Renderer.GetIslandBounds(PanelController, StageWidth));
		var compact = ToHoverBounds(GetCompactBounds());
		SKRect companionBounds = Renderer.GetCompanionBounds(PanelController, StageWidth);
		if (!companionBounds.IsEmpty)
		{
			StageRect companion = ToHoverBounds(companionBounds);
			island = UnionHoverBounds(island, companion);
			compact = UnionHoverBounds(compact, companion);
		}
		var mode = PanelController.Mode;
		bool overlay = PanelController.OverlayActive;
		_hover.ReduceMotion = PanelController.ReduceMotion;
		bool maximizedHidden = PanelController.IsCovered && PanelController.MaximizedWindowMode == MaximizedIslandMode.Hidden;
		StageRect? strip = (PanelController.HiddenUntilHover || maximizedHidden) && (mode == IslandMode.Hidden || IsOpen)
			? new StageRect(compact.Left, 0f, compact.Right, _metrics.HiddenHoverHeight) : null;
		var zone = new HoverZone(island, IsOpen, _metrics.HoverSlack,
			mode == IslandMode.Slim ? _metrics.SlimHoverHeight : null, strip);
		nearby = down < island.Bottom + ProximityDip && across > island.Left - ProximityDip && across < island.Right + ProximityDip;
		bool visible = cursorVisible;
		bool allowHover = visible || HasReleasedGameCursor() || (IsOpen && !overlay);
		bool insideCompact = across >= compact.Left && across <= compact.Right && down >= 0 && down <= compact.Bottom;
		// A window dragged past the island is not a file drag, so it must not open the card.
		windowDragged = !_pressActive && windowDragged;
		bool clickOutside = leftDown && IsOpen && mode == IslandMode.Expanded && !HitTestClient(clientX, clientY);
		_pointerOnSurface = pointerHit != IslandHit.None;
		bool petHover = !IsOpen && mode == IslandMode.Idle && pointerHit == IslandHit.Pet;
		UpdatePetHover(now, petHover, point.X, point.Y);
		bool leadPet = nearby && down >= 0 && visible && !leftDown && !windowDragged && !IsOpen
			&& !petHover && mode == IslandMode.Idle && !_screenshotSessionActive;
		PetSession?.FollowPointer(now, leadPet ? Renderer.PetTarget(point) : null);
		bool companionHover = !IsOpen && mode == IslandMode.Compact && pointerHit == IslandHit.Companion;
		UpdateCompanionPointer(companionHover ? point : null);
		bool inside = _hover.Update(now, mode, overlay, allowHover && !windowDragged && zone.Contains(across, down), insideCompact,
			visible, leftDown, clickOutside,
			canDragOpen: !_pressActive && !IsSideDocked && !windowDragged,
			suppressOpen: HudNotification != null || pointerHit == IslandHit.Notification || petHover || companionHover || _screenshotSessionActive);
		UpdateExpandedPointer(point);
		SyncPointerInteractivity();
		return inside;
	}

	private bool HasReleasedGameCursor()
	{
		int pid = IsFullscreenOrGame ? ForegroundWatcher.ForegroundPid : 0;
		if (pid == 0 || !Win32NativeApi.GetClipCursor(out var clip))
			return false;
		return _cursorConfinement.IsReleased(pid, clip, Monitor.Bounds);
	}

	public void LogPanelAction(string reason) => LogCardChange(null, reason);

	private void LogCardChange(bool? open, string reason)
	{
		if (!_cardLog.TryRecord(Environment.TickCount64, out int skipped))
			return;
		if (skipped > 0)
			AppLogger.Log($"Card: {skipped} more card lines (opens, closes, tab changes) on this screen in ten minutes, not each written");

		var screen = Monitor.Bounds;
		string action = open switch { true => "opened ", false => "closed ", null => "" };
		string pointer = Win32NativeApi.GetCursorPos(out var cursor) ? $"({cursor.X},{cursor.Y})" : "(unknown)";
		string hidden = Win32NativeApi.IsCursorVisible() ? "" : ", hidden";
		AppLogger.Log($"Card: {action}on the screen at ({screen.Left},{screen.Top}) {screen.Width}x{screen.Height}, " +
			$"{reason}; pointer at {pointer}{hidden}, island {PanelController.Mode}");
	}
}
