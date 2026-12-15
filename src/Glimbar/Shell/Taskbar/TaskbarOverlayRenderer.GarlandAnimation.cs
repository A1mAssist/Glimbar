using System;
using Glimbar.Rendering;
using Glimbar.Scene;

namespace Glimbar.Shell.Taskbar;

public sealed partial class TaskbarOverlayRenderer
{
	private const float ParticleSpacing = 5f;
	private const float RotationStiffness = 110f;
	private const float RotationDamping = 3.2f;
	private const float MaxRotation = 38f;
	private const float ScaleRadius = 26f;
	private const float ImpactDuration = 1.4f;

	private readonly ParticleField _particles = new();
	private float[] _bulbPositions = Array.Empty<float>();
	private float[] spectrumRotations = Array.Empty<float>();
	private float[] _angularVelocities = Array.Empty<float>();
	private float[] _bulbScales = Array.Empty<float>();
	private float _particleBaseline;
	private float? _previousPointerX;
	private float _distanceSinceEmission;
	private int _particleSeed;
	private float _impactTimer;
	private float _pulseStrength;
	private float _animationTime;
	private bool _reduceMotion;

	public bool UpdateGarlandAnimation(float deltaSeconds, float? pointerX, bool reduceMotion)
	{
		_reduceMotion = reduceMotion;
		if (!LightGarlandPainter.IsChristmasTheme(Theme))
		{
			_particles.Clear();
			_previousPointerX = null;
			if (waveformSnapshot != null || spectrumSnapshot != null)
			{
				DisposeGarlandSnapshots();
			}
			return false;
		}

		_animationTime += deltaSeconds;
		float? displacement = pointerX - _previousPointerX;
		float distance = MathF.Abs(displacement.GetValueOrDefault());
		float velocity = displacement.HasValue && deltaSeconds > 0.0001f ? displacement.Value / deltaSeconds : 0f;
		_impactTimer = distance > 0.05f ? ImpactDuration : MathF.Max(0f, _impactTimer - deltaSeconds);

		if (reduceMotion)
		{
			_particles.Clear();
			for (int index = 0; index < _bulbPositions.Length; index++)
			{
				spectrumRotations[index] = 0f;
				_angularVelocities[index] = 0f;
				_bulbScales[index] = GetBulbScale(index, pointerX);
			}
			_pulseStrength = 0f;
			bool changed = pointerX != _previousPointerX;
			_previousPointerX = pointerX;
			return changed;
		}

		if (pointerX is float x && displacement.HasValue)
		{
			EmitGarlandParticles(x, distance, velocity);
		}
		_previousPointerX = pointerX;
		_particles.Update(deltaSeconds, _particleBaseline);
		bool needsRedraw = _particles.HasParticles();
		float targetStrength = _impactTimer > 0f ? 1f : 0f;
		_pulseStrength += (targetStrength - _pulseStrength) * (1f - MathF.Exp(-deltaSeconds * 5f));
		if (MathF.Abs(targetStrength - _pulseStrength) < 0.004f)
		{
			_pulseStrength = targetStrength;
		}
		else
		{
			needsRedraw = true;
		}
		needsRedraw |= _pulseStrength > 0f;
		needsRedraw |= AdvanceBulbs(deltaSeconds, pointerX, velocity);
		return needsRedraw;
	}

	private bool AdvanceBulbs(float deltaSeconds, float? pointerX, float velocity)
	{
		bool moving = false;
		float scaleBlend = 1f - MathF.Exp(-deltaSeconds * 9f);
		for (int index = 0; index < _bulbPositions.Length; index++)
		{
			ref float rotation = ref spectrumRotations[index];
			ref float angularVelocity = ref _angularVelocities[index];
			if (pointerX is float x && MathF.Abs(velocity) > 1f)
			{
				float influence = MathF.Exp(-MathF.Pow((_bulbPositions[index] - x) / 12f, 2f));
				angularVelocity -= velocity * influence * 0.55f * MathF.Min(deltaSeconds * 60f, 3f) * 0.25f;
			}
			angularVelocity += (-RotationStiffness * rotation - RotationDamping * angularVelocity) * deltaSeconds;
			rotation = Math.Clamp(rotation + angularVelocity * deltaSeconds, -MaxRotation, MaxRotation);
			if (MathF.Abs(rotation) < 0.05f && MathF.Abs(angularVelocity) < 0.5f)
			{
				rotation = angularVelocity = 0f;
			}
			else
			{
				moving = true;
			}

			float targetScale = GetBulbScale(index, pointerX);
			ref float scale = ref _bulbScales[index];
			scale += (targetScale - scale) * scaleBlend;
			if (MathF.Abs(targetScale - scale) < 0.004f)
			{
				scale = targetScale;
			}
			else
			{
				moving = true;
			}
		}
		return moving;
	}

	private float GetBulbScale(int index, float? pointerX) => pointerX is float x
		? 1f + 0.65f * MathF.Exp(-MathF.Pow((_bulbPositions[index] - x) / ScaleRadius, 2f)) : 1f;

	private void PositionBulbs(int count, float startX, float spacing)
	{
		if (_bulbPositions.Length != count)
		{
			_bulbPositions = new float[count];
			spectrumRotations = new float[count];
			_angularVelocities = new float[count];
			_bulbScales = new float[count];
			Array.Fill(_bulbScales, 1f);
		}
		for (int index = 0; index < count; index++)
		{
			_bulbPositions[index] = startX + spacing * index;
		}
	}

	private bool IsGarlandStill()
	{
		if (_particles.HasParticles() || _pulseStrength != 0f)
		{
			return false;
		}
		for (int index = 0; index < spectrumRotations.Length; index++)
		{
			if (spectrumRotations[index] != 0f || _bulbScales[index] != 1f)
			{
				return false;
			}
		}
		return true;
	}

	private void EmitGarlandParticles(float pointerX, float distance, float velocity)
	{
		if (!IsVertical)
		{
			if (_garlandCurve != null && (_distanceSinceEmission += distance) >= ParticleSpacing)
			{
				int count = Math.Min(4, 1 + (int)(MathF.Abs(velocity) / 260f));
				_particles.Emit(pointerX, _garlandCurve(pointerX) + 1f, velocity, count);
				_distanceSinceEmission = 0f;
			}
			return;
		}

		if (_verticalSnowCurve == null || pointerX > _verticalSnowStartX + 34f)
		{
			return;
		}
		_distanceSinceEmission += distance;
		if (_distanceSinceEmission < ParticleSpacing)
		{
			return;
		}
		_distanceSinceEmission = 0f;
		float x = _verticalSnowBounds.Left + _verticalSnowBounds.Width * (0.2f + 0.6f * LightGarlandPainter.HashToUnitFloat(++_particleSeed * 29 + 3));
		float direction = Edge == IslandSide.Left ? 1f : -1f;
		_particles.Emit(x, _verticalSnowCurve(x) + 1f, direction * MathF.Min(MathF.Abs(velocity), 400f), 2);
	}
}
