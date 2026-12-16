using System;
using Glimbar.Core.Common;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Platform.Interop;
using Glimbar.Rendering;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal sealed partial class TaskbarOverlayController
{
	private readonly SpringState _widthSpring;
	private const float FirstFrameTimeoutSeconds = 0.5f;
	private bool _dockSwellEnabled;
	private int _dockScalePercent;
	private float _swellAmount;
	private float _swellCenter;
	private bool _swellMoving;
	private (float Amount, float X) _lastDrawnSwell;
	private DockSwell? _cachedSwell;
	private (float Amount, float X, int Scale) _swellKey;
	private const float SwellRate = 14f;
	private const float SwellFollowRate = 28f;
	private const float SwellThreshold = 0.002f;
	private bool _garlandMoving;
	private bool _passCursorValid;
	private PixelPoint _passCursor;

	public bool NeedsAnimationFrame()
	{
		bool attention = !_hidden && !ReduceMotion && HasFlashingScene();
		bool still = !_slotAnimation.IsMoving && !_swellMoving && !_garlandMoving && !attention;
		if ((still || _hidden) && !_reveal.Moving)
		{
			return _waitingForFirstFrame;
		}
		return true;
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

	public void ConfigureDockSwell(bool enabled, int scalePercent)
	{
		if (enabled != _dockSwellEnabled || scalePercent != _dockScalePercent)
		{
			_dockSwellEnabled = enabled;
			_dockScalePercent = scalePercent;
			if (!enabled)
			{
				_swellAmount = 0f;
			}
			NeedsRedraw = true;
		}
	}

	private DockSwell? GetDockSwell()
	{
		if (!_dockSwellEnabled || _pinDrag != null || !(_swellAmount > SwellThreshold) || _layout.Slots.Count <= 0)
		{
			return null;
		}
		// Bounds, hit testing, tooltips and painting all use the same geometry between steps.
		var key = (_swellAmount, _swellCenter, _dockScalePercent);
		if (_cachedSwell == null || _swellKey != key)
		{
			_cachedSwell = TaskbarLayoutMetrics.UpdateDockSwell(_layout, _swellCenter, _swellAmount, _dockScalePercent, _cachedSwell);
			_swellKey = key;
		}
		return _cachedSwell;
	}

	private void UpdateDockSwell(float deltaSeconds)
	{
		_swellMoving = false;
		if (!_dockSwellEnabled)
		{
			return;
		}
		float targetAmount = 0f;
		if (!_hidden && _pinDrag == null && _passCursorValid)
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
		UpdateDockSwell(deltaSeconds);
		UpdateGarland(deltaSeconds);
		UpdateAttention(deltaSeconds);
		if (_waitingForFirstFrame && (_firstFrameWaitSeconds += deltaSeconds) >= FirstFrameTimeoutSeconds)
		{
			ShowWindow();
		}
		if (_reveal.Moving && !_waitingForFirstFrame)
		{
			_reveal = _reveal.Advance(deltaSeconds);
			NeedsRedraw = true;
			if (_hidden && _reveal.Gone)
			{
				HideWindow();
			}
		}
	}
}
