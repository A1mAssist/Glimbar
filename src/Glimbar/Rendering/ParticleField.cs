using System;
using System.Collections.Generic;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed class ParticleField
{
	private struct SparkParticle
	{
		public float X;

		public float Y;

		public float VelocityX;

		public float VelocityY;

		public float Age;

		public float Lifetime;

		public float Radius;
	}

	private const int MaxParticles = 60;

	private const float Gravity = 150f;

	private readonly List<SparkParticle> _particles = new List<SparkParticle>();

	private int _nextParticleId;

	public bool HasParticles()
	{
		return _particles.Count > 0;
	}

	public void Emit(float x, float y, float velocityX, int count)
	{
		for (int index = 0; index < count; index++)
		{
			if (_particles.Count >= 60)
			{
				break;
			}
			int particleId = _nextParticleId++;
			_particles.Add(new SparkParticle
			{
				X = x + (LightGarlandPainter.HashToUnitFloat(particleId * 7 + 1) - 0.5f) * 10f,
				Y = y + LightGarlandPainter.HashToUnitFloat(particleId * 11 + 2) * 2f,
				VelocityX = velocityX * 0.12f + (LightGarlandPainter.HashToUnitFloat(particleId * 13 + 3) - 0.5f) * 26f,
				VelocityY = -18f - 26f * LightGarlandPainter.HashToUnitFloat(particleId * 17 + 4),
				Lifetime = 0.7f + 0.5f * LightGarlandPainter.HashToUnitFloat(particleId * 19 + 5),
				Radius = 0.6f + 0.9f * LightGarlandPainter.HashToUnitFloat(particleId * 23 + 6)
			});
		}
	}

	public void Update(float deltaSeconds, float bottom)
	{
		for (int index = _particles.Count - 1; index >= 0; index--)
		{
			SparkParticle particle = _particles[index];
			particle.Age += deltaSeconds;
			particle.VelocityY += 150f * deltaSeconds;
			particle.VelocityX *= MathF.Exp((0f - deltaSeconds) * 2.2f);
			particle.X += particle.VelocityX * deltaSeconds;
			particle.Y += particle.VelocityY * deltaSeconds;
			if (particle.Age >= particle.Lifetime || particle.Y > bottom)
			{
				_particles.RemoveAt(index);
			}
			else
			{
				_particles[index] = particle;
			}
		}
	}

	public void Clear()
	{
		_particles.Clear();
	}

	public void Draw(SKCanvas canvas, SKPaint paint)
	{
		foreach (SparkParticle particle in _particles)
		{
			float remainingLifeFraction = 1f - particle.Age / particle.Lifetime;
			paint.Shader = null;
			paint.Color = new SKColor(250, 252, byte.MaxValue, (byte)(230f * remainingLifeFraction));
			canvas.DrawCircle(particle.X, particle.Y, particle.Radius, paint);
		}
	}
}
