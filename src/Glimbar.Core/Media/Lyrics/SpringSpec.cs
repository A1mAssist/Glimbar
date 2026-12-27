using System;

namespace Glimbar.Core.Media.Lyrics;

public record struct SpringSpec(float Stiffness, float Damping, float Mass = 1f)
{
	public static readonly SpringSpec Expanded = FromResponse(0.42f, 0.8f);
	public static readonly SpringSpec Default = FromResponse(0.45f, 1f);
	public static readonly SpringSpec Snappy = FromResponse(0.38f, 0.8f);
	public static readonly SpringSpec MenuBar = FromResponse(0.30f, 0.86f);
	public static readonly SpringSpec Bouncy = FromResponse(0.4f, 0.7f);
	public static readonly SpringSpec Overlay = FromResponse(0.4f, 0.85f);
	public static readonly SpringSpec Quick = FromResponse(0.4f, 1f);
	public static readonly SpringSpec Relaxed = FromResponse(0.55f, 0.825f);
	public static readonly SpringSpec Fade = FromResponse(0.3f, 1f);

	public float DampingRatio => Damping / (2f * MathF.Sqrt(Stiffness * Mass));
	public float Response => MathF.Tau / MathF.Sqrt(Stiffness / Mass);

	public static SpringSpec FromResponse(float response, float dampingFraction, float mass = 1f)
	{
		ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(response, 0f);
		ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(dampingFraction, 0f);
		ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(mass, 0f);

		float angularFrequency = MathF.Tau / response;
		float stiffness = mass * angularFrequency * angularFrequency;
		float damping = 2f * mass * angularFrequency * dampingFraction;
		return new SpringSpec(stiffness, damping, mass);
	}
}
