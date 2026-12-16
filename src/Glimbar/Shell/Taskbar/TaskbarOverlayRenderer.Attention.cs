using System;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

public sealed partial class TaskbarOverlayRenderer
{
	private const float AttentionPulseRate = 0.4f;
	private const float AttentionStartPhase = 0.25f;
	private const float AttentionReducedMotionPulse = 0.82f;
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

	private void DrawAttentionHighlight(SKCanvas canvas, SKRect slotBounds, float pulse)
	{
		// Windows 11 flashes the button's rounded background itself; the icon stays still.
		var highlight = new SKRect(slotBounds.Left + 1f, slotBounds.Top + 6f, slotBounds.Right - 1f, slotBounds.Bottom - 6f);
		byte alpha = (byte)MathF.Round(8f + 40f * pulse);
		canvas.DrawRoundRect(highlight, 10f, 10f, Fill(AttentionColor.WithAlpha(alpha)));
	}
}
