using System;
using Glimbar.Core.Activities;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Widgets;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.App;

internal sealed partial class IslandWindow
{
	private const long LongPressMs = 450;
	private const float ListDragThreshold = 6f;
	private bool _pressActive;
	private bool _pointerCaptured;
	private Hit _pressedHit = Hit.None;
	private long _pressedAtMs;
	private float? _lastControlListDragY;

	public SKPoint PressOrigin { get; private set; }
	internal NotificationItem? HudNotification { get; private set; }
	public Func<Hit, bool>? CanLongPress { get; set; }
	public Func<int, bool>? CanSwipeNotice { get; set; }
	public event Action<IslandWindow, Hit, float, float>? HitClicked;
	public event Action<IslandWindow, Hit, float, float>? HitDragged;
	public event Action<IslandWindow, Hit>? HitLongPressed;
	public event Action<IslandWindow>? RightClicked;
	public event Action<IslandWindow, IslandActivity>? CompactActivityDismissed;
	public event Action<IslandWindow, int>? MouseWheel;
	public event Action<IslandWindow, int>? HorizontalMouseWheel;
	public event Action<IslandWindow, int>? NoticeSwiped;
	public event Action<IslandWindow, float>? ControlListDragged;
	public event Action<IslandWindow, int>? ShelfItemDragStarted;
	public event Action<IslandWindow, int>? CaptureCardDragStarted;
	public event Action<IslandWindow, WidgetTiles>? WidgetDragStarted;

	private void BindPointerEvents()
	{
		Overlay.HitTest = HitTestClient;
		Overlay.KeepForegroundOnClick = () => HudNotification != null;
		Overlay.ShouldShowHandCursor = ShouldShowHandCursor;
		Overlay.LeftButtonChanged += OnLeftButtonChanged;
		Overlay.MouseCaptureLost += () =>
		{
			_pointerCaptured = false;
			CancelPress();
		};
		Overlay.MouseLeft += () =>
		{
			if (!RequiresPointerCapture(_pressedHit.Kind))
				CancelPress();
		};
		Overlay.RightClicked += () =>
		{
			if (!IsOpen && PanelController.Mode == IslandMode.Compact)
			{
				Hit hit = GetPointerHit();
				if (hit.Kind == IslandHit.Companion && PanelController.CompanionActivity != IslandActivity.None)
				{
					CompactActivityDismissed?.Invoke(this, PanelController.CompanionActivity);
					return;
				}
			}
			RightClicked?.Invoke(this);
		};
		Overlay.UseMouseWheelHook = true;
		Overlay.MouseWheel += delta => MouseWheel?.Invoke(this, delta);
		Overlay.HorizontalMouseWheel += delta => HorizontalMouseWheel?.Invoke(this, delta);
		Overlay.MouseMoved += OnMouseMoved;
	}

	internal void UpdateHud(bool visible, HudKind kind, NotificationItem? notification)
	{
		var mode = PanelController.Mode;
		PanelController.UpdateHud(visible, kind);
		if (PanelController.Mode != mode) NeedsRedraw = true;
		var next = visible && kind == HudKind.Notification ? notification : null;
		if (ReferenceEquals(HudNotification, next)) return;

		// A retracted or scrolled notice must not transfer a held click to its replacement.
		if (_pressedHit.Kind == IslandHit.Notification) CancelPress();
		HudNotification = next;
		// Scrolling an already engaged stack keeps the pointer over the banner.
		if (next == null) IsPointerOverNotification = false;
		SyncPointerInteractivity();
		NeedsRedraw = true;
	}

	private bool ShouldShowHandCursor(int x, int y)
	{
		IslandHit hit = GetClientHit(x, y).Kind;
		if (HudNotification != null) return hit == IslandHit.Notification;
		if (IsOpen && PanelController.Mode == IslandMode.Expanded)
			return hit is not (IslandHit.None or IslandHit.Body);
		return !IsOpen && ((PanelController.Mode == IslandMode.Idle && hit == IslandHit.Pet)
			|| (PanelController.Mode == IslandMode.Compact && hit == IslandHit.Companion));
	}

	public bool HitTestClient(int x, int y) => GetClientHit(x, y) != Hit.None;

	private Hit GetClientHit(int x, int y)
	{
		Hit hit = Renderer.HitTest(x / Scale, y / Scale);
		if (HudNotification != null || hit.Kind == IslandHit.Notification)
			return IsPointerOverNotification && hit.Kind == IslandHit.Notification ? hit : Hit.None;
		if (!IsOpen && PanelController.Mode == IslandMode.Idle)
			return hit.Kind == IslandHit.Pet ? hit : Hit.None;
		// The resting pill stays click-through; only its companion is a click target.
		if (!IsOpen && PanelController.Mode == IslandMode.Compact
			&& PanelController.CompanionActivity != IslandActivity.None && hit.Kind != IslandHit.Companion)
			return Hit.None;
		// Keep the empty part of the expanded media card click-through.
		return hit.Kind == IslandHit.Body && PanelController.Mode == IslandMode.Expanded && PanelController.CurrentPanel == CardPanel.Media
			? Hit.None : hit;
	}

	private void UpdateExpandedPointer(SKPoint? point)
	{
		SKPoint? next = IsOpen && PanelController.Mode == IslandMode.Expanded ? point : null;
		if (Renderer.Pointer == next) return;
		Renderer.Pointer = next;
		NeedsRedraw = true;
	}

	public Hit GetPointerHit()
	{
		var cursor = Overlay.MousePosition;
		return GetClientHit(cursor.X, cursor.Y);
	}

	private void OnLeftButtonChanged(bool down)
	{
		var cursor = Overlay.MousePosition;
		float x = cursor.X / Scale;
		float y = cursor.Y / Scale;
		if (down)
		{
			_pressedHit = GetClientHit(cursor.X, cursor.Y);
			_pressActive = _pressedHit != Hit.None;
			Renderer.PressedHit = _pressedHit;
			PressOrigin = new SKPoint(x, y);
			_pressedAtMs = Environment.TickCount64;
			_lastControlListDragY = null;
			if (RequiresPointerCapture(_pressedHit.Kind))
			{
				Overlay.CaptureMouse();
				_pointerCaptured = true;
			}
			NeedsRedraw = true;
			return;
		}

		Hit pressed = _pressedHit;
		bool captured = RequiresPointerCapture(pressed.Kind);
		bool click = _pressActive && _lastControlListDragY is null && (captured || pressed == GetPointerHit());
		// ReleaseCapture can synchronously deliver WM_CAPTURECHANGED.
		CancelPress();
		if (click)
			HitClicked?.Invoke(this, pressed, x, y);
	}

	internal static bool RequiresPointerCapture(IslandHit kind) => kind is
		IslandHit.Progress or IslandHit.BrightnessSlider or IslandHit.VolumeSlider or IslandHit.AppVolumeSlider or
		IslandHit.NightLightStrength or IslandHit.MusicVolume or IslandHit.NoticeScrollbar or
		IslandHit.ProxyScroll or IslandHit.Companion;

	private void CancelPress()
	{
		bool hadCapture = _pointerCaptured;
		_pointerCaptured = false;
		if (_pressActive)
		{
			_pressActive = false;
			_pressedHit = Hit.None;
			_lastControlListDragY = null;
			Renderer.PressedHit = Hit.None;
			NeedsRedraw = true;
		}
		if (hadCapture)
			OverlayWindow.ReleaseMouseCapture();
	}

	private void CheckLongPress()
	{
		if (!_pressActive || Environment.TickCount64 - _pressedAtMs < LongPressMs)
			return;
		Hit hit = _pressedHit;
		if (CanLongPress?.Invoke(hit) == true && GetPointerHit() == hit)
		{
			CancelPress();
			HitLongPressed?.Invoke(this, hit);
		}
	}

	private void OnMouseMoved()
	{
		if (!_pressActive)
			return;
		if (!Overlay.IsLeftButtonDown)
		{
			CancelPress();
			return;
		}

		float x = Overlay.MousePosition.X / Scale;
		float y = Overlay.MousePosition.Y / Scale;
		float deltaY = y - PressOrigin.Y;
		float distance = MathF.Max(MathF.Abs(x - PressOrigin.X), MathF.Abs(deltaY));
		Hit hit = _pressedHit;
		switch (hit.Kind)
		{
			case IslandHit.Progress:
				NeedsRedraw = true;
				break;
			case IslandHit.Notification:
				int direction = WheelStepAccumulator.GetSwipeDirection(deltaY);
				if (direction != 0 && CanSwipeNotice?.Invoke(direction) == true)
				{
					CancelPress();
					NoticeSwiped?.Invoke(this, direction);
				}
				break;
			case IslandHit.ControlListRow:
				if (_lastControlListDragY.HasValue || MathF.Abs(deltaY) >= ListDragThreshold)
				{
					float previous = _lastControlListDragY ?? PressOrigin.Y;
					_lastControlListDragY = y;
					ControlListDragged?.Invoke(this, Renderer.ToPanelDistance(y - previous));
				}
				break;
			case IslandHit.WidgetSettings or IslandHit.PhotoOpen or IslandHit.StatsOpen when hit.Index > 0 && distance >= 8f:
				CancelPress();
				WidgetDragStarted?.Invoke(this, (WidgetTiles)hit.Index);
				break;
			case IslandHit.ShelfItem when distance >= 4f:
				CancelPress();
				ShelfItemDragStarted?.Invoke(this, hit.Index);
				break;
			case IslandHit.CaptureCard when distance >= 4f:
				CancelPress();
				CaptureCardDragStarted?.Invoke(this, hit.Index);
				break;
			case IslandHit.Companion when distance >= 18f:
				CancelPress();
				CompactActivityDismissed?.Invoke(this, PanelController.CompanionActivity);
				break;
			default:
				if (RequiresPointerCapture(hit.Kind))
				{
					HitDragged?.Invoke(this, hit, x, y);
					NeedsRedraw = true;
				}
				break;
		}
	}
}
