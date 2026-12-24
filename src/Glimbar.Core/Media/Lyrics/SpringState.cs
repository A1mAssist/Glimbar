using System;

namespace Glimbar.Core.Media.Lyrics;

public sealed class SpringState
{
	private const float MaxStepSeconds = 0.25f;
	private const float PositionEpsilon = 0.05f;
	private const float VelocityEpsilon = 1f;

	private float _target;

	public SpringState(SpringSpec spec, float initialPosition = 0f)
	{
		Spec = spec;
		Position = initialPosition;
		_target = initialPosition;
		IsSettled = true;
	}

	public SpringSpec Spec { get; set; }
	public float Position { get; private set; }
	public float Velocity { get; private set; }
	public bool IsSettled { get; private set; }
	public float Target => _target;

	public void SetTarget(float target)
	{
		if (_target == target)
			return;

		_target = target;
		IsSettled = false;
	}

	public void SnapTo(float value)
	{
		Position = value;
		_target = value;
		Velocity = 0f;
		IsSettled = true;
	}

	public void Restart(float position, float velocity, float target)
	{
		Position = position;
		Velocity = velocity;
		_target = target;
		IsSettled = position == target && velocity == 0f;
	}

	public float Step(float deltaSeconds)
	{
		if (deltaSeconds <= 0f || IsSettled)
			return Position;
		if (deltaSeconds > MaxStepSeconds)
		{
			SnapTo(_target);
			return Position;
		}

		float frequency = MathF.Sqrt(Spec.Stiffness / Spec.Mass);
		float ratio = Spec.DampingRatio;
		float offset = Position - _target;
		// Near critical damping the two roots nearly coincide. Use their common limit.
		var next = ratio switch
		{
			< 0.999f => Underdamped(offset, Velocity, frequency, ratio, deltaSeconds),
			<= 1.001f => CriticallyDamped(offset, Velocity, frequency, deltaSeconds),
			_ => Overdamped(offset, Velocity, frequency, ratio, deltaSeconds)
		};

		Position = _target + next.Offset;
		Velocity = next.Velocity;
		if (MathF.Abs(next.Offset) < PositionEpsilon && MathF.Abs(next.Velocity) < VelocityEpsilon)
			SnapTo(_target);
		return Position;
	}

	private static (float Offset, float Velocity) Underdamped(
		float offset, float velocity, float frequency, float ratio, float seconds)
	{
		float dampedFrequency = frequency * MathF.Sqrt(1f - ratio * ratio);
		float decayRate = ratio * frequency;
		float envelope = MathF.Exp(-decayRate * seconds);
		float cosine = MathF.Cos(dampedFrequency * seconds);
		float sine = MathF.Sin(dampedFrequency * seconds);
		float sineAmplitude = (velocity + decayRate * offset) / dampedFrequency;
		float nextOffset = envelope * (offset * cosine + sineAmplitude * sine);
		float nextVelocity = envelope * ((-decayRate * offset + dampedFrequency * sineAmplitude) * cosine
			+ (-decayRate * sineAmplitude - dampedFrequency * offset) * sine);
		return (nextOffset, nextVelocity);
	}

	private static (float Offset, float Velocity) CriticallyDamped(
		float offset, float velocity, float frequency, float seconds)
	{
		float envelope = MathF.Exp(-frequency * seconds);
		float slope = velocity + frequency * offset;
		float linear = offset + slope * seconds;
		return (envelope * linear, envelope * (slope - frequency * linear));
	}

	private static (float Offset, float Velocity) Overdamped(
		float offset, float velocity, float frequency, float ratio, float seconds)
	{
		float rootOffset = frequency * MathF.Sqrt(ratio * ratio - 1f);
		float slowRoot = -ratio * frequency + rootOffset;
		float fastRoot = -ratio * frequency - rootOffset;
		float slowAmplitude = (velocity - fastRoot * offset) / (slowRoot - fastRoot);
		float fastAmplitude = offset - slowAmplitude;
		float slowDecay = MathF.Exp(slowRoot * seconds);
		float fastDecay = MathF.Exp(fastRoot * seconds);
		return (slowAmplitude * slowDecay + fastAmplitude * fastDecay,
			slowAmplitude * slowRoot * slowDecay + fastAmplitude * fastRoot * fastDecay);
	}
}
