using System;
using Glimbar.Core.Common;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Rendering;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class TaskbarOverlayController
{
	private readonly SpringState _widthSpring;
	private readonly SpringState _dragScaleSpring = new(SpringSpec.FromResponse(0.26f, 0.8f), 1f);
	private readonly TaskbarReorderAnimation _dragReorderAnimation = new();
	private static readonly SpringSpec DragExpandSpec = SpringSpec.FromResponse(0.26f, 0.8f);
	private static readonly SpringSpec DragSettleSpec = SpringSpec.Quick;
	private DockSwell? _dragSwell;
	private string? _dragSettleKey;
	private const float FirstFrameTimeoutSeconds = 0.5f;
	private bool _dockSwellEnabled;
	private int _dockScalePercent;
	private bool _dockTrayEnabled = true;
	private float _swellAmount;
	private float _swellCenter;
	private bool _swellMoving;
	private (float Amount, float X) _lastDrawnSwell;
	private DockSwell? _cachedSwell;
	private (float Amount, float X, int Scale, bool Tray) _swellKey;
	private const float SwellRate = 14f;
	private const float SwellFollowRate = 28f;
	private const float SwellThreshold = 0.002f;
	private bool _garlandMoving;
	private bool _passCursorValid;
	private PixelPoint _passCursor;

	public bool NeedsAnimationFrame()
	{
		return NeedsRenderAnimationFrame() || _reveal.Moving || _waitingForFirstFrame;
	}

	private bool NeedsRenderAnimationFrame()
	{
		bool attention = !_hidden && !ReduceMotion && (HasFlashingScene() || _taskbarRenderer.AttentionAnimating);
		bool dragScaleMoving = !_dragScaleSpring.IsSettled || _dragSettleKey != null;
		return _slotAnimation.IsMoving || _swellMoving || _garlandMoving || attention || dragScaleMoving ||
			_dragReorderAnimation.IsMoving || _taskbarRenderer.TrayChevronAnimating || _taskbarRenderer.VolumeGlyphAnimating;
	}

	private bool HasFlashingScene()
	{
		if (_lastRenderedScene is not { } scene)
		{
			return false;
		}
		for (int index = 0; index < scene.Apps.Count; index++)
		{
			if (scene.Apps[index].IsFlashing)
			{
				return true;
			}
		}
		return false;
	}

	public void ConfigureDockSwell(bool enabled, int scalePercent, bool trayEnabled = true)
	{
		if (enabled != _dockSwellEnabled || scalePercent != _dockScalePercent || trayEnabled != _dockTrayEnabled)
		{
			_dockSwellEnabled = enabled;
			_dockScalePercent = scalePercent;
			_dockTrayEnabled = trayEnabled;
			if (!enabled)
			{
				ResetDockSwell();
			}
			_cachedSwell = null;
			_swellKey = default;
			if (_pinDrag != null)
			{
				_dragScaleSpring.Spec = DragExpandSpec;
				if (ReduceMotion) _dragScaleSpring.SnapTo(GetDragScaleTarget());
				else _dragScaleSpring.SetTarget(GetDragScaleTarget());
			}
			NeedsRedraw = true;
		}
	}

	private float GetDragScaleTarget() => Math.Clamp(_dockScalePercent, 110, 170) / 100f;

	private void BeginPinDragScale()
	{
		_dragSettleKey = null;
		_dragScaleSpring.Spec = DragExpandSpec;
		if (ReduceMotion)
			_dragScaleSpring.SnapTo(GetDragScaleTarget());
		else
			_dragScaleSpring.SetTarget(GetDragScaleTarget());
		NeedsRedraw = true;
	}

	private void EndPinDragScale(string? settleKey)
	{
		bool settle = _pinDrag == null && settleKey is { Length: > 0 } && _dragScaleSpring.Position > 1.001f;
		_dragSettleKey = settle ? settleKey : null;
		_dragScaleSpring.Spec = DragSettleSpec;
		if (ReduceMotion || !settle)
		{
			_dragScaleSpring.SnapTo(1f);
			_dragSettleKey = null;
		}
		else
		{
			_dragScaleSpring.SetTarget(1f);
		}
		NeedsRedraw = true;
	}

	private void UpdatePinDragScale(float deltaSeconds)
	{
		if (_dragScaleSpring.IsSettled)
		{
			return;
		}
		float before = _dragScaleSpring.Position;
		_dragScaleSpring.Step(deltaSeconds);
		if (MathF.Abs(_dragScaleSpring.Position - before) > 0.0001f || _dragScaleSpring.IsSettled)
		{
			NeedsRedraw = true;
		}
		if (_dragScaleSpring.IsSettled && _pinDrag == null && _dragSettleKey != null)
		{
			_dragSettleKey = null;
			NeedsRedraw = true;
		}
	}

	private DockSwell? GetDockSwell()
	{
		if (!_dockSwellEnabled || _hidden || _reveal.Moving || _pinDrag != null || _trayDrag != null || _trayPreview != null
			|| _dragSettleKey != null || !(_swellAmount > SwellThreshold) || _layout.Slots.Count <= 0)
		{
			return null;
		}
		// Bounds, hit testing, tooltips and painting all use the same geometry between steps.
		var key = (_swellAmount, _swellCenter, _dockScalePercent, _dockTrayEnabled);
		if (_cachedSwell == null || _swellKey != key)
		{
			_cachedSwell = TaskbarLayoutMetrics.UpdateDockSwell(_layout, _swellCenter, _swellAmount, _dockScalePercent,
				_cachedSwell, _dockTrayEnabled);
			_swellKey = key;
		}
		return _cachedSwell;
	}

	private DockSwell? GetDragSwell(float draggedX, float slotWidth, float scale)
	{
		float peak = MathF.Max(0f, scale - 1f);
		if (peak <= 0.001f)
		{
			return null;
		}
		float extra = peak * slotWidth * TaskbarLayoutMetrics.SwellWidthFactor;
		float middle = draggedX + slotWidth / 2f;
		if (_dragSwell is null)
		{
			_dragSwell = new DockSwell([], [], [], extra, peak, middle);
		}
		else
		{
			_dragSwell.Extra = extra;
			_dragSwell.Peak = peak;
			_dragSwell.Middle = middle;
		}
		return _dragSwell;
	}

	private void UpdateDockSwell(float deltaSeconds)
	{
		_swellMoving = false;
		if (!_dockSwellEnabled)
		{
			return;
		}
		if (TaskbarSwellPolicy.ShouldSnapToNeutral(_dockSwellEnabled, _hidden, _reveal.Moving))
		{
			ResetDockSwell();
			return;
		}
		float targetAmount = 0f;
		if (TaskbarSwellPolicy.CanFollowPointer(_dockSwellEnabled, _hidden, _reveal.Moving, _pinDrag != null,
			_trayDrag != null, _trayPreview != null, _dragSettleKey != null, _passCursorValid))
		{
			PixelPoint cursor = _passCursor;
			var (x, y) = ScreenToLayout(cursor.X, cursor.Y);
			if (ContainsBarPoint(x, y, GetBarBounds(), GetDockSwell()))
			{
				targetAmount = 1f;
				float targetCenter = x - GetSlotOriginX();
				_swellCenter = ((_swellAmount <= SwellThreshold) ? targetCenter : (_swellCenter + (targetCenter - _swellCenter) * AnimationFactor(deltaSeconds, SwellFollowRate)));
				if (MathF.Abs(targetCenter - _swellCenter) > 0.05f)
				{
					_swellMoving = true;
				}
			}
		}
		_swellAmount += (targetAmount - _swellAmount) * AnimationFactor(deltaSeconds, SwellRate);
		if (MathF.Abs(targetAmount - _swellAmount) < SwellThreshold)
		{
			_swellAmount = targetAmount;
		}
		else
		{
			_swellMoving = true;
		}
		if (MathF.Abs(_swellAmount - _lastDrawnSwell.Amount) > 0.0005f || MathF.Abs(_swellCenter - _lastDrawnSwell.X) > 0.02f)
		{
			_lastDrawnSwell = (Amount: _swellAmount, X: _swellCenter);
			NeedsRedraw = true;
		}
	}

	private void ResetDockSwell()
	{
		bool changed = _swellAmount != 0f || _swellCenter != 0f || _swellMoving || _lastDrawnSwell != (0f, 0f);
		_swellAmount = 0f;
		_swellCenter = 0f;
		_swellMoving = false;
		_lastDrawnSwell = (0f, 0f);
		_cachedSwell = null;
		_swellKey = default;
		if (changed)
		{
			NeedsRedraw = true;
		}
	}

	private static float AnimationFactor(float deltaSeconds, float rate)
	{
		return 1f - MathF.Exp((0f - deltaSeconds) * rate);
	}

	private void UpdateGarland(float deltaSeconds)
	{
		_garlandMoving = false;
		if (!LightGarlandPainter.IsChristmasTheme(_taskbarRenderer.Theme) || _hidden)
		{
			_taskbarRenderer.UpdateGarlandAnimation(deltaSeconds, null, ReduceMotion);
			return;
		}
		float? pointerX = null;
		if (_pinDrag == null && _passCursorValid)
		{
			PixelPoint cursor = _passCursor;
			var (x, y) = ScreenToLayout(cursor.X, cursor.Y);
			SKRect bounds = GetBarBounds();
			if (ContainsBarPoint(x, y, bounds, GetDockSwell()) || (x >= bounds.Left && x <= bounds.Right && y >= bounds.Top - 16f && y <= bounds.Bottom))
			{
				pointerX = x;
			}
		}
		_garlandMoving = _taskbarRenderer.UpdateGarlandAnimation(deltaSeconds, pointerX, ReduceMotion);
		if (_garlandMoving)
		{
			NeedsRedraw = true;
		}
	}

	private void UpdateAttention(float deltaSeconds)
	{
		_taskbarRenderer.ReduceMotion = ReduceMotion;
		if (_taskbarRenderer.AdvanceAttentionAnimation(deltaSeconds, !_hidden && HasFlashingScene()))
		{
			NeedsRedraw = true;
		}
	}

  private void UpdateTrayChevron(float deltaSeconds)
  {
    _taskbarRenderer.ReduceMotion = ReduceMotion;
    if (_taskbarRenderer.AdvanceTrayChevronAnimation(deltaSeconds, IsTrayFlyoutOpen))
    {
      NeedsRedraw = true;
    }
  }

	private void UpdateVolumeGlyph(float deltaSeconds)
	{
		_taskbarRenderer.ReduceMotion = ReduceMotion;
		if (_taskbarRenderer.AdvanceVolumeGlyphAnimation(deltaSeconds))
			NeedsRedraw = true;
	}

	public void AdvanceAnimations(float deltaSeconds, bool cursorValid, PixelPoint cursor)
	{
		_passCursorValid = cursorValid;
		_passCursor = cursor;
		if (_slotAnimation.IsMoving)
		{
			_widthSpring.Step(deltaSeconds);
			_slotAnimation.Advance(_widthSpring.Position, _widthSpring.IsSettled, ReduceMotion);
			_layout = _slotAnimation.GetLayout();
			_cachedSwell = null;
			NeedsRedraw = true;
		}
		UpdatePinDragScale(deltaSeconds);
		if (_dragReorderAnimation.Advance(deltaSeconds, ReduceMotion)) NeedsRedraw = true;
		if (_dragReorderAnimation.ClearIfSettled(_pinDrag != null)) NeedsRedraw = true;
		UpdateDockSwell(deltaSeconds);
		UpdateGarland(deltaSeconds);
		UpdateAttention(deltaSeconds);
    UpdateTrayChevron(deltaSeconds);
		UpdateVolumeGlyph(deltaSeconds);
		if (_waitingForFirstFrame && (_firstFrameWaitSeconds += deltaSeconds) >= FirstFrameTimeoutSeconds)
		{
			ShowWindow();
		}
		if (_reveal.Moving && !_waitingForFirstFrame)
		{
			_reveal = _reveal.Advance(deltaSeconds);
			ApplyRevealTransform();
			if (_hidden && _reveal.Gone)
			{
				HideWindow();
			}
			if (!_compositionReveal)
			{
				NeedsRedraw = true;
			}
		}
	}
}
