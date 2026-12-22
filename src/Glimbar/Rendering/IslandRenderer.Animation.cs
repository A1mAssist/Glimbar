using System;
using System.Runtime.CompilerServices;
using Glimbar.Scene;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private void ResetHitAnimationsOnPanelChange(CardPanel panel)
	{
		if (panel != _animatedPanel)
		{
			_animatedPanel = panel;
			_hoverAmounts.Clear();
			_pressAmounts.Clear();
		}
	}

	private void AdvanceFrameClock(double nowSeconds)
	{
		_frameDeltaSeconds = (double.IsNaN(_lastFrameTime) ? 0f : ((float)Math.Clamp(nowSeconds - _lastFrameTime, 0.0, 0.1)));
		_lastFrameTime = nowSeconds;
		_animationClock = nowSeconds;
		NeedsRedraw = false;
		NeedsAnimationFrame = false;
	}

	private void RequestAnimationFrameIfMotionEnabled([CallerMemberName] string asker = "")
	{
		if (!ReduceMotion)
		{
			NeedsAnimationFrame = true;
			AnimationRequester = asker;
		}
	}

	private void RequestAnimationFrame([CallerMemberName] string asker = "")
	{
		NeedsAnimationFrame = true;
		AnimationRequester = asker;
	}

	private float EaseValueTowardsTarget(float current, float target, float rate, float deltaSeconds)
	{
		if (!ReduceMotion)
		{
			return current + (target - current) * (1f - MathF.Exp((0f - deltaSeconds) * rate));
		}
		return target;
	}

	private static bool IsAnimationPending(float current, float target)
	{
		return MathF.Abs(current - target) > 0.004f;
	}

	private float AnimateScrollOffset(ref float currentValue, float targetValue)
	{
		if (float.IsNaN(currentValue) || ReduceMotion)
		{
			currentValue = targetValue;
		}
		currentValue = EaseValueTowardsTarget(currentValue, targetValue, 14f, _frameDeltaSeconds);
		if (IsAnimationPending(currentValue, targetValue))
		{
			NeedsRedraw = true;
		}
		else
		{
			currentValue = targetValue;
		}
		return currentValue;
	}
}
