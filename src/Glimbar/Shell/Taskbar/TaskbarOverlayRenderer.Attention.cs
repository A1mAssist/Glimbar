using System;
using System.Collections.Generic;
using Glimbar.Core.Taskbar.Model;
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
	private const float AttentionReleaseSeconds = 0.26f;
	private const float AttentionHoldSeconds = 1.1f;
	private const float MaxAnimationStepSeconds = 0.05f;
	private float _attentionPhase = AttentionStartPhase;
	private float _attentionEnvelope;
	private float _attentionHold;
	private bool _attentionActive;
	private readonly HashSet<string> _attentionAppKeys = new(StringComparer.Ordinal);

	public bool ReduceMotion { get; set; }

	internal bool AttentionAnimating => _attentionActive || _attentionEnvelope > 0f;

	internal bool AdvanceAttentionAnimation(float deltaSeconds, bool active)
	{
		if (ReduceMotion)
		{
			bool changed = AttentionAnimating;
			ResetAttentionAnimation();
			return changed;
		}
		float dt = Math.Min(MathF.Max(deltaSeconds, 0f), MaxAnimationStepSeconds);
		if (active)
		{
			if (!_attentionActive && _attentionEnvelope <= 0f)
			{
				_attentionPhase = AttentionStartPhase;
			}
			_attentionActive = true;
			_attentionHold = AttentionHoldSeconds;
			_attentionEnvelope = Math.Min(1f, _attentionEnvelope + dt / AttentionAttackSeconds);
		}
		else if (_attentionActive || _attentionEnvelope > 0f)
		{
			// Windows sends FLASH/REDRAW in pairs for every blink. Keep the same
			// attention episode alive through the brief gaps so the breathing
			// continues instead of restarting from the wave peak each blink.
			_attentionActive = false;
			if (_attentionHold > 0f)
			{
				_attentionHold = Math.Max(0f, _attentionHold - dt);
			}
			else
			{
				_attentionEnvelope = Math.Max(0f, _attentionEnvelope - dt / AttentionReleaseSeconds);
			}
			if (_attentionEnvelope <= 0f)
			{
				ResetAttentionAnimation();
				return true;
			}
		}
		else
		{
			return false;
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
		_attentionEnvelope = 0f;
		_attentionHold = 0f;
		_attentionAppKeys.Clear();
	}

	internal void RememberFlashingApps(TaskbarScene scene)
	{
		_attentionAppKeys.Clear();
		for (int index = 0; index < scene.Apps.Count; index++)
		{
			if (scene.Apps[index].IsFlashing)
			{
				_attentionAppKeys.Add(scene.Apps[index].AppKey);
			}
		}
	}

	internal bool IsAttentionApp(TaskbarApp app) => _attentionEnvelope > 0f && _attentionAppKeys.Contains(app.AppKey);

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
