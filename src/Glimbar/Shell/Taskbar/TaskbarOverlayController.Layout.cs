using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.App;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Scene;
using Glimbar.Taskbar;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class TaskbarOverlayController
{
	private MonitorInfo _monitorInfo;
	private int _windowLeft;
	private int _windowTop;
	private int _barLengthPixels;
	private int _overlayDepthPixels;
	private int _stripThicknessPixels;
	private TaskbarArrangement _layout;
	private TaskbarScene? _lastRenderedScene;
	private readonly TaskbarSlotAnimation _slotAnimation = new();
	private int _previewSlotIndex;
	private IslandSide _side;
	private int _verticalTopInset;
	private const float MinimumVerticalLengthDip = 200f;
	private string? _lastSlotSummary;
	private float _islandPadding;

	private float GetLayoutWidth()
	{
		return (float)_barLengthPixels / RenderScale;
	}

	private float GetLayoutHeight()
	{
		return (float)_overlayDepthPixels / RenderScale;
	}

	public NativeRect MonitorBounds => _monitorInfo.Bounds;

	public nint GetMonitorHandle()
	{
		return Win32NativeApi.MonitorFromInfo(in _monitorInfo);
	}

	public int GetStripThicknessPixels()
	{
		return _stripThicknessPixels;
	}

	public int GetExpandedThicknessPixels()
	{
		return _stripThicknessPixels + (_dockSwellEnabled ? ((int)MathF.Ceiling(24f * Math.Max(0f, (float)_dockScalePercent / 100f - 1f) * RenderScale)) : 0);
	}

	public bool UsesHorizontalAutoHide() => _autoHide && !IsVertical();

	public bool IsVertical() => _side is IslandSide.Left or IslandSide.Right;

	public TaskbarEdgeGeometry.Edge Edge => _side switch
	{
		IslandSide.Left => TaskbarEdgeGeometry.Edge.Left,
		IslandSide.Right => TaskbarEdgeGeometry.Edge.Right,
		_ => TaskbarEdgeGeometry.Edge.Bottom,
	};

	public IslandSide IslandSide => _side;

	private int GetWindowWidthPixels() => IsVertical() ? _overlayDepthPixels : _barLengthPixels;

	private int GetWindowHeightPixels() => IsVertical() ? _barLengthPixels : _overlayDepthPixels;

	private int GetEdgeCoordinate(NativeRect bounds)
	{
		return _side switch
		{
			IslandSide.Left => bounds.Left,
			IslandSide.Right => bounds.Right,
			_ => bounds.Bottom,
		};
	}

	private void SetWindowOrigin(int edgeCoordinate)
	{
		(_windowLeft, _windowTop) = _side switch
		{
			IslandSide.Left => (edgeCoordinate, _monitorInfo.Bounds.Top + _verticalTopInset),
			IslandSide.Right => (edgeCoordinate - _overlayDepthPixels, _monitorInfo.Bounds.Top + _verticalTopInset),
			_ => (_monitorInfo.Bounds.Left, edgeCoordinate - _overlayDepthPixels),
		};
	}

	private (float X, float Y) ScreenToBarPixels(int screenX, int screenY)
	{
		int x = screenX - _windowLeft;
		int y = screenY - _windowTop;
		return _side switch
		{
			IslandSide.Left => (y, _overlayDepthPixels - x),
			IslandSide.Right => (y, x),
			_ => (x, y),
		};
	}

	private (float X, float Y) ScreenToLayout(int screenX, int screenY)
	{
		var (x, y) = ScreenToBarPixels(screenX, screenY);
		return (X: x / RenderScale, Y: y / RenderScale);
	}

	private SKRectI ToScreenBounds(SKRect bounds)
	{
		SKPoint first = ToScreenPoint(bounds.Left, bounds.Top);
		SKPoint last = ToScreenPoint(bounds.Right, bounds.Bottom);
		return SKRectI.Round(new SKRect(MathF.Min(first.X, last.X), MathF.Min(first.Y, last.Y), MathF.Max(first.X, last.X), MathF.Max(first.Y, last.Y)));
	}

	private SKPoint ToScreenPoint(float x, float y) => _side switch
	{
		IslandSide.Left => new SKPoint(_windowLeft + (_overlayDepthPixels - y), _windowTop + x),
		IslandSide.Right => new SKPoint(_windowLeft + y, _windowTop + x),
		_ => new SKPoint(_windowLeft + x, _windowTop + y),
	};

	private SKRect GetBarBounds()
	{
		return TaskbarOverlayRenderer.GetBarBounds(GetLayoutWidth(), GetLayoutHeight(), _slotAnimation.Width + (GetDockSwell()?.Extra ?? 0f), RenderScale, _islandPadding);
	}

	private float GetSlotOriginX()
	{
		return TaskbarOverlayRenderer.GetSlotOriginX(GetLayoutWidth(), _layout, RenderScale);
	}

	public void ApplyArrangement(TaskbarArrangement layout)
	{
		TaskbarSlot? pressed = _pressedSlotIndex >= 0 && _pressedSlotIndex < _layout.Slots.Count
			? _layout.Slots[_pressedSlotIndex].Slot : null;
		int hoveredIndex = _hoveredSlotIndex >= 0 && _hoveredSlotIndex < _layout.Slots.Count
			? TaskbarHitTester.IndexOfMatchingSlot(_layout.Slots[_hoveredSlotIndex].Slot, layout.Slots) : -1;
		int previewIndex = _previewSlotIndex >= 0 && _previewSlotIndex < _layout.Slots.Count
			? TaskbarHitTester.IndexOfMatchingSlot(_layout.Slots[_previewSlotIndex].Slot, layout.Slots) : -1;
		_cachedSwell = null;
		if (pressed is TaskbarSlot slot)
		{
			_pressedSlotIndex = TaskbarHitTester.IndexOfMatchingSlot(slot, layout.Slots);
			if (_pinDrag != null && !_pinDrag.TryRemap(layout, _pressedSlotIndex, candidate => candidate.Kind == TaskbarSlotKind.App))
			{
				_pressedSlotIndex = -1;
				_pinDrag = null;
				_dragReorderAnimation.ReturnToLayout(layout, ReduceMotion);
				EndPinDragScale(null);
			}
		}
		else
		{
			_pressedSlotIndex = -1;
		}
		if (_pinDrag != null && (pressed is null || _pressedSlotIndex < 0))
		{
			_pinDrag = null;
			_dragReorderAnimation.ReturnToLayout(layout, ReduceMotion);
			EndPinDragScale(null);
		}
		if (_hoveredSlotIndex >= 0 && hoveredIndex < 0)
		{
			_hoveredSlotIndex = -1;
			_tooltipReady = false;
			_hoverStartedAt = double.MaxValue;
			NeedsRedraw = true;
		}
		else if (hoveredIndex >= 0)
		{
			_hoveredSlotIndex = hoveredIndex;
		}
		_previewSlotIndex = previewIndex;

		if (_lastRenderedScene is null || ReduceMotion || _pinDrag != null || _dragSettleKey != null || _dragReorderAnimation.WaitingForLayout)
		{
			_slotAnimation.SnapTo(layout);
			_widthSpring.SnapTo(1f);
			_layout = layout;
		}
		else
		{
			if (_slotAnimation.Start(layout, _lastRenderedScene))
			{
				_widthSpring.SnapTo(0f);
				_widthSpring.SetTarget(1f);
			}
			_layout = _slotAnimation.GetLayout();
		}
		if (_pinDrag != null) _dragReorderAnimation.SetTargets(layout, _pinDrag.GetOffsets(layout), _pressedSlotIndex, ReduceMotion);
		else _dragReorderAnimation.RetargetIfWaiting(layout, ReduceMotion);
		NeedsRedraw = true;
		if (TaskbarActivator.LoopDebugEnabled && layout.Slots.Count > 0)
		{
			string summary = string.Join(", ", Enumerable.Range(0, layout.Slots.Count).Select(index =>
			{
				TaskbarSlot slot = layout.Slots[index].Slot;
				return $"{slot.Kind}{slot.Index}={GetSlotBounds(index)}";
			}));
			if (summary != _lastSlotSummary)
			{
				_lastSlotSummary = summary;
				AppLogger.Log("Taskbar: slots on screen: " + summary);
			}
		}
	}

	public int GetPreviewSlotIndex()
	{
		return _previewSlotIndex;
	}

	public void SetPreviewSlotIndex(int slotIndex)
	{
		if (slotIndex != _previewSlotIndex)
		{
			_previewSlotIndex = slotIndex;
			NeedsRedraw = true;
		}
	}

	public int GetHoveredSlotIndex()
	{
		if (!_hidden && _pinDrag == null && _dragSettleKey == null && _hoveredSlotIndex < _layout.Slots.Count)
		{
			return _hoveredSlotIndex;
		}
		return -1;
	}

	public TaskbarSlot GetSlot(int slotIndex)
	{
		return _layout.Slots[slotIndex].Slot;
	}

	public int GetSlotCount()
	{
		return _layout.Slots.Count;
	}

	public int FindSlotForApp(int appIndex)
	{
		for (int index = 0; index < _layout.Slots.Count; index++)
		{
			TaskbarSlot slot = _layout.Slots[index].Slot;
			if (slot.Kind == TaskbarSlotKind.App && slot.Index == appIndex)
			{
				return index;
			}
		}
		return -1;
	}

	public PreviewAnchor GetPreviewAnchor(int slotIndex)
	{
		SKRectI slotBounds = GetSlotBounds(slotIndex);
		int centerPixels = IsVertical()
			? (slotBounds.Top + slotBounds.Bottom) / 2 - _windowTop
			: (slotBounds.Left + slotBounds.Right) / 2 - _windowLeft;
		return _side switch
		{
			IslandSide.Left => new PreviewAnchor(PreviewSide.RightOf, _windowTop + centerPixels, _windowLeft + _stripThicknessPixels, _windowLeft + GetExpandedThicknessPixels()),
			IslandSide.Right => new PreviewAnchor(PreviewSide.LeftOf, _windowTop + centerPixels, _windowLeft + _overlayDepthPixels - _stripThicknessPixels, _windowLeft + _overlayDepthPixels - GetExpandedThicknessPixels()),
			_ => new PreviewAnchor(PreviewSide.Above, _windowLeft + centerPixels, _windowTop + _overlayDepthPixels - _stripThicknessPixels, _windowTop + _overlayDepthPixels - GetExpandedThicknessPixels()),
		};
	}

	public SKRectI StripScreenBounds => ToScreenBounds(new SKRect(0f, _overlayDepthPixels - _stripThicknessPixels, _barLengthPixels, _overlayDepthPixels));

	public SKRectI? GetVisibleBarBounds()
	{
		if (_hidden)
		{
			return null;
		}
		SKRect bounds = TaskbarOverlayRenderer.GetBarBounds(GetLayoutWidth(), GetLayoutHeight(), _slotAnimation.Width, RenderScale, _islandPadding);
		return ToScreenBounds(new SKRect(bounds.Left * RenderScale, bounds.Top * RenderScale, bounds.Right * RenderScale, bounds.Bottom * RenderScale));
	}

	public SKRectI? FindSlotBounds(TaskbarSlotKind kind)
	{
		for (int index = 0; index < _layout.Slots.Count; index++)
		{
			if (_layout.Slots[index].Slot.Kind == kind)
			{
				return GetSlotBounds(index);
			}
		}
		return null;
	}

	public SKRectI GetSlotBounds(int slotIndex)
	{
		return GetSlotScreenBounds(_layout, _slotAnimation.Width, slotIndex, GetDockSwell());
	}

	public IReadOnlyList<(string Id, SKRectI Bounds)> GetTrayIconPlacements(TaskbarScene scene)
	{
		TaskbarArrangement target = _slotAnimation.TargetLayout;
		float targetWidth = _slotAnimation.TargetWidth;
		if (scene.Tray.Count == 0 || target.Slots.Count == 0)
		{
			return Array.Empty<(string Id, SKRectI Bounds)>();
		}
		SKRectI? overflowBounds = null;
		var visibleBounds = new Dictionary<string, SKRectI>(StringComparer.Ordinal);
		for (int index = 0; index < target.Slots.Count; index++)
		{
			TaskbarSlot slot = target.Slots[index].Slot;
			if (slot.Kind == TaskbarSlotKind.Tray)
			{
				visibleBounds[slot.Key] = GetSlotScreenBounds(target, targetWidth, index, null);
			}
			else if (slot.Kind == TaskbarSlotKind.TrayMore)
			{
				overflowBounds = GetSlotScreenBounds(target, targetWidth, index, null);
			}
		}
		var placements = new List<(string Id, SKRectI Bounds)>(scene.Tray.Count);
		foreach (TrayIconState icon in scene.Tray)
		{
			if (visibleBounds.TryGetValue(icon.Id, out SKRectI bounds))
			{
				placements.Add((icon.Id, bounds));
			}
			else if (overflowBounds is { } fallback)
			{
				placements.Add((icon.Id, fallback));
			}
		}
		return placements;
	}

	private SKRectI GetSlotScreenBounds(TaskbarArrangement layout, float barWidth, int slotIndex, DockSwell? dockSwell)
	{
		PlacedSlot placedSlot = layout.Slots[slotIndex];
		SKRect bounds = TaskbarOverlayRenderer.GetBarBounds(GetLayoutWidth(), GetLayoutHeight(), barWidth, RenderScale, _islandPadding);
		float left = TaskbarOverlayRenderer.GetSlotOriginX(GetLayoutWidth(), layout, RenderScale)
			+ (dockSwell?.Offsets[slotIndex] ?? placedSlot.X);
		float width = dockSwell?.Widths[slotIndex] ?? placedSlot.Slot.Width;
		return ToScreenBounds(new SKRect(left * RenderScale, bounds.Top * RenderScale, (left + width) * RenderScale, bounds.Bottom * RenderScale));
	}

}
