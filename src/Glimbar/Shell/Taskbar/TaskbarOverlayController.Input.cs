using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.App;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Taskbar;
using Glimbar.Widgets;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class TaskbarOverlayController
{
	private const double HoverDelaySeconds = 0.45;
	private int _hoveredSlotIndex;
	private int _pressedSlotIndex;
	private double _hoverStartedAt;
	private bool _tooltipReady;
	private TaskbarFileDropTarget? _fileDropTarget;
	private readonly RepeatPressGate _dragHoverGate;
	private SKPoint _pressPoint;
	private bool _lastFrameHadFileDrag;
	private NativePoint _lastFileDragPoint;
	private PinnedSlotDrag? _pinDrag;
	private double _nowSeconds;
	private nint _foregroundBeforeActivation;
	private long _activationTick;
	private const long ActivationExpiryMilliseconds = 2000L;

	public bool HasPointerInteraction()
	{
		if (_trayDrag != null) return true;
		if (_dragSettleKey != null) return true;
		if (_hoveredSlotIndex < 0 && _pressedSlotIndex < 0)
		{
			return IsPreviewOpen;
		}
		return true;
	}

	public bool IsDraggingPin()
	{
		return _pinDrag != null;
	}

	public bool IsPullingPinOffBar()
	{
		return _pinDrag?.PullsOff == true;
	}

	public bool IsDraggingFiles() => ActiveFileDrag is not null;

	private TaskbarFileDropTarget? ActiveFileDrag => _fileDropTarget is { IsDragOver: true, DraggedPaths.Count: > 0 } target ? target : null;

	public TaskbarSlot? GetTooltipSlot()
	{
		if (!_tooltipReady || _hoveredSlotIndex < 0 || _hoveredSlotIndex >= _layout.Slots.Count)
		{
			return null;
		}
		return _layout.Slots[_hoveredSlotIndex].Slot;
	}

	private bool HitTestOverlay(int clientX, int clientY)
	{
		var (layoutX, layoutY) = ScreenToLayout(clientX + _windowLeft, clientY + _windowTop);
		return HitTestBar(layoutX, layoutY);
	}

	private bool IsPointerOverInputIndicator()
	{
		RefreshHoverFromCursor();
		return _hoveredSlotIndex >= 0 && _layout.Slots[_hoveredSlotIndex].Slot.Kind == TaskbarSlotKind.Input;
	}

	private void RecordForegroundBeforeActivation(nint foregroundWindow)
	{
		if (!TaskbarActivator.IsForeignProcessWindow(foregroundWindow))
		{
			foregroundWindow = LastPolledForegroundWindow;
		}

		_foregroundBeforeActivation = foregroundWindow;
		_activationTick = Environment.TickCount64;
		if (TaskbarActivator.LoopDebugEnabled)
		{
			AppLogger.Log($"Taskbar: the focus comes to the bar from {TaskbarActivator.GetProcessName(foregroundWindow)} 0x{foregroundWindow:X}");
		}
	}

	public bool UpdatePointerInteraction(double nowSeconds, bool checkZOrder, bool cursorValid, PixelPoint cursor, nint foreignForegroundWindow, nint polledForegroundWindow)
	{
		_nowSeconds = nowSeconds;
		if ((_trayDrag != null || _pinDrag != null) && Win32NativeApi.GetAsyncKeyState(27) < 0)
		{
			CancelPointerGesture();
		}
		if (_fullscreen)
		{
			return false;
		}
		if (!cursorValid)
		{
			return false;
		}
		if (_autoHide)
		{
			UpdateAutoHide(cursor, nowSeconds, polledForegroundWindow);
			if (_hidden)
			{
				var (along, across) = ScreenToBarPixels(cursor.X, cursor.Y);
				return across >= -_overlayDepthPixels && along >= 0f && along < _barLengthPixels;
			}
		}
		if (_hidden)
		{
			return false;
		}
		if (checkZOrder && _overlayWindow.ShouldBringToTop(0))
		{
			_overlayWindow.BringToTop();
		}
		nint foregroundWindow = foreignForegroundWindow;
		if (foregroundWindow != 0)
		{
			LastPolledForegroundWindow = foregroundWindow;
		}
		var (x, y) = ScreenToLayout(cursor.X, cursor.Y);
		bool overBar = HitTestBar(x, y);
		_overlayWindow.SetClickThrough(!overBar && _pressedSlotIndex < 0 && _trayDrag == null);
		if (overBar && _pressedSlotIndex < 0 && _trayDrag == null)
		{
			UpdateHover(x, y);
		}
		if (!overBar && _pressedSlotIndex < 0 && _hoveredSlotIndex >= 0 && !_overlayWindow.IsMouseOver)
		{
			ClearPointerState();
		}
		if (_hoveredSlotIndex >= 0 && !_tooltipReady && nowSeconds - _hoverStartedAt >= HoverDelaySeconds)
		{
			_tooltipReady = true;
			NeedsRedraw = true;
		}
		var drag = ActiveFileDrag;
		if ((drag is not null) != _lastFrameHadFileDrag || (drag is not null && !drag.DragPoint.Equals(_lastFileDragPoint)))
		{
			NeedsRedraw = true;
		}
		int activationIndex = _dragHoverGate.TryRepeat(((_fileDropTarget?.IsDragOver ?? false) & overBar) ? _hoveredSlotIndex : (-1), nowSeconds);
		if (activationIndex >= 0 && activationIndex < _layout.Slots.Count)
		{
			DragHoverActivationRequested?.Invoke(_layout.Slots[activationIndex].Slot);
		}
		var point = ScreenToBarPixels(cursor.X, cursor.Y);
		return point.Y >= -40f && point.X >= 0f && point.X < _barLengthPixels;
	}

	private void RefreshHoverFromCursor()
	{
		Win32NativeApi.GetCursorPos(out PixelPoint cursor);
		var (x, y) = ScreenToLayout(cursor.X, cursor.Y);
		UpdateHover(x, y);
	}

	private bool HitTestBar(float x, float y)
	{
		if (!_hidden)
		{
			int revealOffset = _reveal.GetFadedHeight(GetRevealTravelPixels());
			var (dx, dy) = TaskbarRevealGeometry.GetLayoutHitOffsetDip(revealOffset, RenderScale, Edge);
			return ContainsBarPoint(x - dx, y - dy, GetBarBounds(), GetDockSwell());
		}
		return false;
	}

	private bool ContainsBarPoint(float x, float y, SKRect bounds, DockSwell? swell)
	{
		if (y <= bounds.Bottom && x >= bounds.Left && x <= bounds.Right)
		{
			return y >= bounds.Top - TaskbarOverlayRenderer.GetDockLift(swell, x - GetSlotOriginX());
		}
		return false;
	}

	private int SlotAt(float x)
	{
		float localX = x - GetSlotOriginX();
		return GetDockSwell() is { } swell
			? TaskbarLayoutMetrics.HitTestDockIndex(_layout, swell, localX)
			: TaskbarLayoutBuilder.HitTestSlot(_layout, localX);
	}

	private void UpdateHover(float x, float y)
	{
		int hoveredIndex = HitTestBar(x, y) ? SlotAt(x) : -1;
		if (hoveredIndex != _hoveredSlotIndex)
		{
			_hoveredSlotIndex = hoveredIndex;
			_hoverStartedAt = _nowSeconds;
			_tooltipReady = false;
			NeedsRedraw = true;
		}
	}

	private void ClearPointerState()
	{
		if (_hoveredSlotIndex >= 0 || _pressedSlotIndex >= 0 || _pinDrag != null || _trayPreview != null)
		{
			var drag = _pinDrag;
			string? pinKey = GetDraggedSlotKey();
			_hoveredSlotIndex = _pressedSlotIndex = -1;
			_pinDrag = null;
			_trayPreview = null;
			_tooltipReady = false;
			_swellMoving = false;
			if (drag != null)
			{
				_dragReorderAnimation.ReturnToLayout(_layout, ReduceMotion);
				EndPinDragScale(pinKey);
			}
			NeedsRedraw = true;
		}
	}

	private string? GetDraggedSlotKey()
	{
		if (_pinDrag == null || _pressedSlotIndex < 0 || _pressedSlotIndex >= _layout.Slots.Count)
		{
			return null;
		}
		return _layout.Slots[_pressedSlotIndex].Slot.Key;
	}

	private void HandlePointerLeave()
	{
		// Mouse-leave can arrive after capture starts. Keep the gesture until release/cancel.
		if (_pressedSlotIndex < 0) ClearPointerState();
	}

	private void HandlePointerMove()
	{
		if (_trayDrag != null)
		{
			Win32NativeApi.GetCursorPos(out PixelPoint dragCursor);
			TrayDragMoved?.Invoke(_trayDrag.Id, dragCursor);
			return;
		}
		var (x, y) = ScreenToLayout(_overlayWindow.MousePosition.X + _windowLeft, _overlayWindow.MousePosition.Y + _windowTop);
		if (_pressedSlotIndex < 0 || !TryUpdatePinDrag(x, y))
		{
			UpdateHover(x, y);
		}
	}

	private bool TryUpdatePinDrag(float x, float y)
	{
		float layoutX = x - GetSlotOriginX();
		if (_pinDrag == null)
		{
			if (_pressedSlotIndex < 0 || _pressedSlotIndex >= _layout.Slots.Count) return false;
			var slot = _layout.Slots[_pressedSlotIndex].Slot;
			if (slot.Kind == TaskbarSlotKind.Tray &&
				TaskbarItemLayout.IsSignificantMovement(x - _pressPoint.X, MathF.Abs(_pressPoint.Y - y)))
			{
				_trayDrag = new BarTrayDrag(slot.Key, _pressedSlotIndex);
				_hoveredSlotIndex = -1;
				_tooltipReady = false;
				_hoverStartedAt = double.MaxValue;
				_pinDrag = null;
				NeedsRedraw = true;
				TrayDragStarted?.Invoke(slot.Key);
				Win32NativeApi.GetCursorPos(out PixelPoint cursor);
				TrayDragMoved?.Invoke(slot.Key, cursor);
				return _trayDrag != null;
			}
			_pinDrag = PinnedSlotDrag.TryBegin(_layout, _pressedSlotIndex, x - _pressPoint.X,
				MathF.Abs(_pressPoint.Y - y), candidate => candidate.Kind == TaskbarSlotKind.App);
			if (_pinDrag == null)
			{
				return false;
			}
			_hoveredSlotIndex = -1;
			_tooltipReady = false;
			_hoverStartedAt = double.MaxValue;
			_dragReorderAnimation.Begin(_layout, _pinDrag.GetOffsets(_layout), _pressedSlotIndex);
			BeginPinDragScale();
		}
		_pinDrag.Move(_layout, layoutX, IsPinnedSlot?.Invoke(_layout.Slots[_pressedSlotIndex].Slot) == true
			? GetBarBounds().Top - y : 0f);
		_dragReorderAnimation.SetTargets(_layout, _pinDrag.GetOffsets(_layout), _pressedSlotIndex, ReduceMotion);
		NeedsRedraw = true;
		return true;
	}

	private static int[] GetPinnedSlotIndices(TaskbarArrangement layout, Func<TaskbarSlot, bool>? isPinned)
	{
		return isPinned == null ? [] : Enumerable.Range(0, layout.Slots.Count)
			.Where(index => isPinned(layout.Slots[index].Slot)).ToArray();
	}

	private void HandleFilesDropped(IReadOnlyList<string> paths)
	{
		float x = ScreenToLayout(_fileDropTarget?.DragPoint.X ?? 0, _fileDropTarget?.DragPoint.Y ?? 0).X;
		int[] pinned = GetPinnedSlotIndices(_layout, IsPinnedSlot);
		FilesDropped?.Invoke(paths, TaskbarItemLayout.CountSlotsBefore(_layout, pinned, x - GetSlotOriginX()));
		NeedsRedraw = true;
	}

	internal sealed class PinnedSlotDrag
	{
		private int[] _pinnedSlots = [];
		private float _layoutX;

		// Reorder requests use ranks among pinned apps, while rendering uses full slot indices.
		internal int SourceRank { get; private set; }
		internal int TargetRank { get; private set; }
		internal bool PullsOff { get; private set; }

		private PinnedSlotDrag() { }

		internal static PinnedSlotDrag? TryBegin(TaskbarArrangement layout, int pressedIndex, float dx, float rise,
			Func<TaskbarSlot, bool>? isPinned)
		{
			if (!TaskbarItemLayout.IsSignificantMovement(dx, rise) || isPinned == null
				|| pressedIndex < 0 || pressedIndex >= layout.Slots.Count || !isPinned(layout.Slots[pressedIndex].Slot))
			{
				return null;
			}
			var drag = new PinnedSlotDrag();
			if (!drag.TryRemap(layout, pressedIndex, isPinned)) return null;
			drag.TargetRank = drag.SourceRank;
			return drag;
		}

		internal bool TryRemap(TaskbarArrangement layout, int pressedIndex, Func<TaskbarSlot, bool>? isPinned)
		{
			int[] pinned = GetPinnedSlotIndices(layout, isPinned);
			int rank = Array.IndexOf(pinned, pressedIndex);
			if (rank < 0)
			{
				return false;
			}
			_pinnedSlots = pinned;
			SourceRank = rank;
			TargetRank = Math.Clamp(TargetRank, 0, pinned.Length - 1);
			return true;
		}

		internal void Move(TaskbarArrangement layout, float layoutX, float distanceAboveBar)
		{
			_layoutX = layoutX;
			PullsOff = TaskbarItemLayout.IsLargeTaskbar(distanceAboveBar);
			TargetRank = PullsOff ? SourceRank : TaskbarSlotSorter.FindNearestSlotRank(layout, _pinnedSlots, layoutX);
		}

		internal Dictionary<int, float> GetOffsets(TaskbarArrangement layout)
		{
			int pressedIndex = _pinnedSlots[SourceRank];
			var order = TaskbarSlotSorter.MoveItem(_pinnedSlots, SourceRank, TargetRank);
			var offsets = new Dictionary<int, float>(order.Count);
			for (int rank = 0; rank < order.Count; rank++)
			{
				if (order[rank] != pressedIndex)
				{
					offsets[order[rank]] = layout.Slots[_pinnedSlots[rank]].X;
				}
			}
			float left = _layoutX - layout.Slots[pressedIndex].Slot.Width / 2f;
			offsets[pressedIndex] = Math.Clamp(left, layout.Slots[_pinnedSlots[0]].X, layout.Slots[_pinnedSlots[^1]].X);
			return offsets;
		}

		internal string? GetBeforeKey(TaskbarArrangement layout)
		{
			var order = TaskbarSlotSorter.MoveItem(_pinnedSlots, SourceRank, TargetRank);
			return TargetRank + 1 < order.Count ? layout.Slots[order[TargetRank + 1]].Slot.Key : null;
		}
	}

	internal static PixelPoint ButtonScreenPoint(PixelPoint client, int left, int top) =>
		new() { X = left + client.X, Y = top + client.Y };

	private void HandleLeftButton(bool pressed)
	{
		// MousePosition is the signed client point from this button message. The live
		// cursor may already be off the bar when the UI thread catches up.
		PixelPoint point = ButtonScreenPoint(_overlayWindow.MousePosition, _windowLeft, _windowTop);
		if (!pressed && _trayDrag != null)
		{
			var trayDrag = _trayDrag;
			_trayDrag = null;
			_trayPreview = null;
			_pressedSlotIndex = -1;
			if (_pinDrag != null)
			{
				_dragReorderAnimation.ReturnToLayout(_layout, ReduceMotion);
				_pinDrag = null;
				EndPinDragScale(null);
			}
			OverlayWindow.ReleaseMouseCapture();
			Win32NativeApi.GetCursorPos(out PixelPoint dragCursor);
			TrayDragEnded?.Invoke(trayDrag.Id, dragCursor, false);
			RefreshHoverFromCursor();
			NeedsRedraw = true;
			return;
		}
		if (pressed)
		{
			var (x, y) = ScreenToLayout(point.X, point.Y);
			UpdateHover(x, y);
			if (_hoveredSlotIndex < 0)
			{
				return;
			}
			bool recentActivation = _activationTick != 0L && Environment.TickCount64 - _activationTick <= ActivationExpiryMilliseconds;
			ForegroundBeforePress = (recentActivation && TaskbarActivator.IsForeignProcessWindow(_foregroundBeforeActivation)) ? _foregroundBeforeActivation : 0;
			if (TaskbarActivator.LoopDebugEnabled)
			{
				nint foreground = Win32NativeApi.GetForegroundWindow();
				string focusAge = _activationTick != 0L ? $"{Environment.TickCount64 - _activationTick} ms old" : "none";
				AppLogger.Log($"Taskbar: button down on slot {_hoveredSlotIndex}, focus news {focusAge}, "
					+ $"front now={TaskbarActivator.GetProcessName(foreground)} 0x{foreground:X}, "
					+ $"last polled front={TaskbarActivator.GetProcessName(LastPolledForegroundWindow)} 0x{LastPolledForegroundWindow:X}");
			}
			_activationTick = 0L;
			_pressedSlotIndex = _hoveredSlotIndex;
			if (_pinDrag != null)
			{
				_dragReorderAnimation.ReturnToLayout(_layout, ReduceMotion);
				_pinDrag = null;
				EndPinDragScale(null);
			}
			_pressPoint = new SKPoint(x, y);
			_overlayWindow.CaptureMouse();
			// Defer tray callbacks until release so a drag cannot activate the tray application.
			if (_layout.Slots[_pressedSlotIndex].Slot.Kind != TaskbarSlotKind.Tray)
				RaiseSlotClick(_pressedSlotIndex, TaskbarButton.Left, true, point);
		}
		else
		{
			int pressedIndex = _pressedSlotIndex;
			var drag = _pinDrag;
			string? pinKey = GetDraggedSlotKey();
			_pressedSlotIndex = -1;
			_pinDrag = null;
			if (drag != null)
			{
				bool reorders = !drag.PullsOff && drag.SourceRank != drag.TargetRank;
				if (reorders) _dragReorderAnimation.WaitForLayout();
				else _dragReorderAnimation.ReturnToLayout(_layout, ReduceMotion);
				EndPinDragScale(pinKey);
			}
			OverlayWindow.ReleaseMouseCapture();
			if (drag != null)
			{
				if (drag.PullsOff)
				{
					if (pressedIndex >= 0 && pressedIndex < _layout.Slots.Count)
					{
						UnpinRequested?.Invoke(_layout.Slots[pressedIndex].Slot);
					}
				}
				else if (drag.SourceRank != drag.TargetRank)
				{
					if (AppReorderRequested is { } reorder && pressedIndex >= 0 && pressedIndex < _layout.Slots.Count)
						reorder(_layout.Slots[pressedIndex].Slot.Key, drag.GetBeforeKey(_layout));
					else
						PinReorderRequested?.Invoke(drag.SourceRank, drag.TargetRank);
				}
				RefreshHoverFromCursor();
			}
			else if (IsClickRelease(pressedIndex, point))
			{
				if (_layout.Slots[pressedIndex].Slot.Kind == TaskbarSlotKind.Tray)
					RaiseSlotClick(pressedIndex, TaskbarButton.Left, true, point);
				RaiseSlotClick(pressedIndex, TaskbarButton.Left, false, point);
				RefreshHoverFromCursor();
			}
		}
		_tooltipReady = false;
		_hoverStartedAt = double.MaxValue;
		NeedsRedraw = true;
	}

	private bool IsClickRelease(int pressedIndex, PixelPoint cursor)
	{
		if (pressedIndex < 0)
		{
			return false;
		}
		var (x, y) = ScreenToLayout(cursor.X, cursor.Y);
		bool overBar = HitTestBar(x, y);
		int underPointer = overBar ? SlotAt(x) : -1;
		bool clicked = TaskbarHitTester.IsNearActiveSlot(underPointer, pressedIndex, x - _pressPoint.X, _pressPoint.Y - y, overBar);
		if ((TaskbarActivator.LoopDebugEnabled & clicked) && pressedIndex != _hoveredSlotIndex)
		{
			AppLogger.Log($"Taskbar: let go on slot {_hoveredSlotIndex} after pressing slot {pressedIndex}, "
				+ $"{x - _pressPoint.X:0.0} DIP along: the click on slot {pressedIndex}");
		}
		return clicked;
	}

	private void HandleRightClick()
	{
		RefreshHoverFromCursor();
		if (_hoveredSlotIndex >= 0)
		{
			RaiseSlotClick(_hoveredSlotIndex, TaskbarButton.Right, true);
			RaiseSlotClick(_hoveredSlotIndex, TaskbarButton.Right, false);
		}
	}

	private void HandleMouseWheel(int delta)
	{
		if (!_hidden && _pinDrag == null && _pressedSlotIndex < 0)
		{
			RefreshHoverFromCursor();
			if (_hoveredSlotIndex >= 0 && _hoveredSlotIndex < _layout.Slots.Count)
			{
				Win32NativeApi.GetCursorPos(out PixelPoint cursor);
				SlotMouseWheel?.Invoke(new TaskbarPress(_layout.Slots[_hoveredSlotIndex].Slot, TaskbarButton.Left, false, GetSlotBounds(_hoveredSlotIndex), new SKPointI(cursor.X, cursor.Y)), delta);
			}
		}
	}

	private void RaiseSlotClick(int slotIndex, TaskbarButton button, bool pressed, PixelPoint? messagePoint = null)
	{
		if (slotIndex >= 0 && slotIndex < _layout.Slots.Count)
		{
			if (messagePoint is not PixelPoint cursor)
				Win32NativeApi.GetCursorPos(out cursor);
			SlotClicked?.Invoke(new TaskbarPress(_layout.Slots[slotIndex].Slot, button, pressed, GetSlotBounds(slotIndex), new SKPointI(cursor.X, cursor.Y)));
		}
	}
}
