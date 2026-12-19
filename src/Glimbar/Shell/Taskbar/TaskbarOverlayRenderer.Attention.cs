using System;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

public sealed partial class TaskbarOverlayRenderer
{
	private static readonly Lazy<SKImage?> AttentionGlowImage = new(CreateAttentionGlowImage);
	private SKPaint? _attentionGlowPaint;
	private const float AttentionPulseRate = 0.4f;
	private const float AttentionStartPhase = 0.25f;
	private const float AttentionReducedMotionPulse = 0.82f;
	private const float AttentionAttackSeconds = 0.22f;
	private const float MaxAnimationStepSeconds = 0.05f;
	private float _attentionPhase = AttentionStartPhase;
	private float _attentionEnvelope;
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
			_attentionEnvelope = 0f;
			return true;
		}
		_attentionEnvelope = Math.Clamp(
			_attentionEnvelope + Math.Min(MathF.Max(deltaSeconds, 0f), MaxAnimationStepSeconds) / AttentionAttackSeconds, 0f, 1f);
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
		_attentionEnvelope = 0f;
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
		float pulse = wave * wave * (3f - 2f * wave);
		float attack = _attentionEnvelope * _attentionEnvelope * (3f - 2f * _attentionEnvelope);
		return pulse * attack;
	}

	private void DrawAttentionHighlight(SKCanvas canvas, SKRect slotBounds, float pulse)
	{
		// Windows 11 flashes the button's rounded background itself; the icon stays still.
		var highlight = new SKRect(slotBounds.Left + 1f, slotBounds.Top + 6f, slotBounds.Right - 1f, slotBounds.Bottom - 6f);
		byte alpha = (byte)MathF.Round(8f + 40f * pulse);
		canvas.DrawRoundRect(highlight, 10f, 10f, Fill(AttentionColor.WithAlpha(alpha)));
	}

	private void DrawAttentionGlow(SKCanvas canvas, SKRect iconBounds, float pulse)
	{
		// A soft amber bloom behind the icon makes the pulse feel like light
		// coming from the app rather than a rectangle flashing at it.
		if (AttentionGlowImage.Value is not { } glow)
		{
			return;
		}
		float center = iconBounds.MidX;
		float middle = iconBounds.MidY;
		float radius = iconBounds.Width * (0.9f + 0.35f * pulse);
		_attentionGlowPaint ??= new SKPaint { IsAntialias = true };
		_attentionGlowPaint.Color = SKColors.White.WithAlpha((byte)MathF.Round(46f * pulse));
		var area = SKRect.Create(center - radius, middle - radius, radius * 2f, radius * 2f);
		canvas.DrawImage(glow, area, new SKSamplingOptions(SKFilterMode.Linear), _attentionGlowPaint);
	}

	private static SKImage? CreateAttentionGlowImage()
	{
		const int size = 128;
		using SKSurface? surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Bgra8888, SKAlphaType.Premul));
		if (surface == null)
		{
			return null;
		}
		SKCanvas canvas = surface.Canvas;
		canvas.Clear(SKColors.Transparent);
		using SKShader shader = SKShader.CreateRadialGradient(
			new SKPoint(size / 2f, size / 2f),
			size / 2f,
			[AttentionColor.WithAlpha(255), AttentionColor.WithAlpha(0)],
			[0f, 1f],
			SKShaderTileMode.Clamp);
		using var paint = new SKPaint { IsAntialias = true, Shader = shader };
		canvas.DrawRect(SKRect.Create(0f, 0f, size, size), paint);
		return surface.Snapshot();
	}
}
