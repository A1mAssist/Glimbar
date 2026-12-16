using System;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

public sealed partial class TaskbarOverlayRenderer
{
	private const float AttentionPulseRate = 1.5f;
	private const float AttentionStartPhase = 0.25f;
	private const float AttentionReducedMotionPulse = 0.82f;
	private const float AttentionIconGrowth = 0.07f;
	private float _attentionPhase = AttentionStartPhase;
	private bool _attentionActive;

	public bool ReduceMotion { get; set; }

	internal bool AdvanceAttentionAnimation(float deltaSeconds, bool active)
	{
		if (!active || ReduceMotion)
		{
			bool changed = _attentionActive;
			ResetAttentionAnimation();
			return changed;
		}
		if (!_attentionActive)
		{
			_attentionActive = true;
			_attentionPhase = AttentionStartPhase;
			return true;
		}
		if (deltaSeconds > 0f)
		{
			_attentionPhase = (_attentionPhase + deltaSeconds * AttentionPulseRate) % 1f;
		}
		return true;
	}

	private void ResetAttentionAnimation()
	{
		_attentionActive = false;
		_attentionPhase = AttentionStartPhase;
	}

	private static bool HasFlashingApp(TaskbarScene scene)
	{
		for (int index = 0; index < scene.Apps.Count; index++)
		{
			if (scene.Apps[index].IsFlashing)
			{
				return true;
			}
		}
		return false;
	}

	private float GetAttentionPulse()
	{
		if (ReduceMotion)
		{
			return AttentionReducedMotionPulse;
		}
		float wave = 0.5f + 0.5f * MathF.Sin(_attentionPhase * MathF.Tau);
		return wave * wave * (3f - 2f * wave);
	}

	private void DrawAttentionHighlight(SKCanvas canvas, SKRect iconBounds, float pulse)
	{
		float tileSize = AppIconSize + 10f + 4f * pulse;
		var tile = SKRect.Create(iconBounds.MidX - tileSize / 2f, iconBounds.MidY - tileSize / 2f, tileSize, tileSize);
		float radius = tileSize * 0.27f;
		byte fillAlpha = (byte)MathF.Round(24f + 96f * pulse);
		canvas.DrawRoundRect(tile, radius, radius, Fill(AttentionColor.WithAlpha(fillAlpha)));

		byte ringAlpha = (byte)MathF.Round(78f + 150f * pulse);
		PrepareStatusStroke(AttentionColor.WithAlpha(ringAlpha));
		_strokePaint.StrokeWidth = 1.25f + 0.45f * pulse;
		float inset = _strokePaint.StrokeWidth / 2f;
		canvas.DrawRoundRect(SKRect.Inflate(tile, -inset, -inset), MathF.Max(0f, radius - inset),
			MathF.Max(0f, radius - inset), _strokePaint);
	}
}
