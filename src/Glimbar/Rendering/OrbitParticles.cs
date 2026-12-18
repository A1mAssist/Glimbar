using System;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed class OrbitParticles
{
	private struct OrbitParticle
	{
		public float X;

		public float Y;

		public float VelocityX;

		public float VelocityY;

		public float SizeFactor;

		public float RotationDegrees;

		public float SpinBoost;

		public int Seed;

		public float DriftFrequency;

		public float DriftPhase;
	}

	private const int ParticleCount = 34;

	private const float PointerRadius = 54f;

	private const float PointerVelocityFactor = 0.55f;

	private const float DriftRecoveryRate = 1.3f;

	private const float MaxSpeed = 320f;

	private readonly OrbitParticle[] _particles = new OrbitParticle[34];

	private bool _initialized;

	private SKPoint? _lastPointer;

	private float _elapsed;

	public void Update(float deltaSeconds, float width, float height, SKPoint? pointer)
	{
		if (!_initialized)
		{
			InitializeParticles(width, height);
		}
		_elapsed += deltaSeconds;
		SKPoint pointerVelocity = SKPoint.Empty;
		if (pointer is SKPoint currentPointer && _lastPointer is SKPoint previousPointer && deltaSeconds > 0.0001f)
		{
			pointerVelocity = new SKPoint((currentPointer.X - previousPointer.X) / deltaSeconds, (currentPointer.Y - previousPointer.Y) / deltaSeconds);
		}
		_lastPointer = pointer;
		bool pointerMoving = MathF.Abs(pointerVelocity.X) + MathF.Abs(pointerVelocity.Y) > 8f;
		float driftRecovery = 1f - MathF.Exp((0f - deltaSeconds) * 1.3f);
		float spinDecay = MathF.Exp((0f - deltaSeconds) * 1.5f);
		float pointerInfluenceBase = LightGarlandPainter.Clamp01(deltaSeconds * 9f);
		for (int index = 0; index < 34; index++)
		{
			ref OrbitParticle particle = ref _particles[index];
			float driftVelocityY = 9f + 15f * particle.SizeFactor;
			float driftVelocityX = MathF.Cos(_elapsed * particle.DriftFrequency + particle.DriftPhase) * 7f;
			particle.VelocityX += (driftVelocityX - particle.VelocityX) * driftRecovery;
			particle.VelocityY += (driftVelocityY - particle.VelocityY) * driftRecovery;
			if (pointerMoving && pointer is SKPoint pointerPosition)
			{
				float offsetX = particle.X - pointerPosition.X;
				float offsetY = particle.Y - pointerPosition.Y;
				float distanceSquared = offsetX * offsetX + offsetY * offsetY;
				if (distanceSquared < 54f * 54f)
				{
					float distance = MathF.Sqrt(distanceSquared);
					float falloff = 1f - distance / 54f;
					falloff *= falloff;
					float pointerInfluence = pointerInfluenceBase * falloff;
					particle.VelocityX += (pointerVelocity.X * 0.55f - particle.VelocityX) * pointerInfluence;
					particle.VelocityY += (pointerVelocity.Y * 0.55f - particle.VelocityY) * pointerInfluence;
					if (distance > 0.5f)
					{
						particle.VelocityX += offsetX / distance * 60f * falloff * deltaSeconds * 10f;
						particle.VelocityY += offsetY / distance * 60f * falloff * deltaSeconds * 10f;
					}
					particle.SpinBoost += falloff * 4f;
				}
			}
			float speedSquared = particle.VelocityX * particle.VelocityX + particle.VelocityY * particle.VelocityY;
			if (speedSquared > 320f * 320f)
			{
				float speed = MathF.Sqrt(speedSquared);
				particle.VelocityX *= 320f / speed;
				particle.VelocityY *= 320f / speed;
			}
			particle.X += particle.VelocityX * deltaSeconds;
			particle.Y += particle.VelocityY * deltaSeconds;
			particle.SpinBoost *= spinDecay;
			particle.RotationDegrees += (12f + 18f * particle.SizeFactor + particle.SpinBoost * 40f) * deltaSeconds;
			if (particle.Y > height + 12f)
			{
				particle.Y = -10f;
				particle.X = LightGarlandPainter.HashToUnitFloat(particle.Seed * 13 + (int)(_elapsed * 10f)) * width;
			}
			else if (particle.Y < -24f)
			{
				particle.Y = height + 10f;
			}
			if (particle.X < -12f)
			{
				particle.X += width + 24f;
			}
			else if (particle.X > width + 12f)
			{
				particle.X -= width + 24f;
			}
		}
	}

	private void InitializeParticles(float width, float height)
	{
		for (int index = 0; index < 34; index++)
		{
			_particles[index] = new OrbitParticle
			{
				Seed = index,
				DriftFrequency = 0.5f + 0.45f * LightGarlandPainter.HashToUnitFloat(index * 7 + 2),
				DriftPhase = index,
				SizeFactor = LightGarlandPainter.HashToUnitFloat(index * 13 + 5),
				X = LightGarlandPainter.HashToUnitFloat(index * 37 + 3) * width,
				Y = LightGarlandPainter.HashToUnitFloat(index * 3 + 11) * height,
				RotationDegrees = LightGarlandPainter.HashToUnitFloat(index * 23 + 7) * 360f
			};
			_particles[index].VelocityY = 9f + 15f * _particles[index].SizeFactor;
		}
		_initialized = true;
	}

	public void Draw(SKCanvas canvas, SKPoint origin, float bottom, float opacity, SKPaint dotPaint, SKPaint flakePaint)
	{
		if (!_initialized)
		{
			return;
		}
		dotPaint.Shader = null;
		flakePaint.Style = SKPaintStyle.Stroke;
		flakePaint.StrokeCap = SKStrokeCap.Round;
		for (int index = 0; index < 34; index++)
		{
			ref OrbitParticle particle = ref _particles[index];
			float x = origin.X + particle.X;
			float y = origin.Y + particle.Y;
			if (!(y > bottom + 10f) && !(y < origin.Y - 14f))
			{
				byte alpha = (byte)((102f + 120f * particle.SizeFactor) * opacity);
				SKColor flakeColor = new SKColor(244, 248, byte.MaxValue, alpha);
				if (particle.SizeFactor > 0.55f)
				{
					LightGarlandPainter.DrawSnowflake(canvas, flakePaint, x, y, 3.2f + 3.4f * particle.SizeFactor, particle.RotationDegrees, flakeColor);
					continue;
				}
				dotPaint.Color = flakeColor;
				canvas.DrawCircle(x, y, 1.1f + 1.4f * particle.SizeFactor, dotPaint);
			}
		}
	}
}
