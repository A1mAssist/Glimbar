using System;

namespace Glimbar.Core.Widgets.Data;

public sealed class PetMotionController
{
	public const float StepsPerSecond = 8f;

	public const float StepDistance = 0.016f;

	private const double IdleSleepSeconds = 120.0;

	private readonly Random _random;

	private PetAction _action;

	private double _actionStartedAt;

	private double _nextDecisionAt;

	private float _x = 0.5f;

	private float _targetX;

	private bool _facingRight = true;

	private double _lastUpdateAt = double.NaN;

	public PetMotionController(int seed = 1)
	{
		_random = new Random(seed);
	}

	public PetPose Update(double now)
	{
		if (double.IsNaN(_lastUpdateAt))
		{
			StartAction(PetAction.Sit, now, 2.0, 4.0);
		}
		else if (now - _lastUpdateAt > IdleSleepSeconds)
		{
			StartAction(PetAction.Sleep, now, 20.0, 50.0);
		}
		_lastUpdateAt = now;
		for (int decisions = 0; decisions < 16 && now >= _nextDecisionAt; decisions++)
		{
			Advance(_nextDecisionAt);
		}
		return BuildPose(now);
	}

	private PetPose BuildPose(double now)
	{
		double elapsed = now - _actionStartedAt;
		int step = (int)(elapsed * StepsPerSecond);
		return _action switch
		{
			PetAction.Walk => new PetPose(ComputePosition(step), _facingRight, _action, step % 4),
			PetAction.Sleep => new PetPose(_x, _facingRight, _action, (int)(elapsed / 0.8) % 3),
			_ => new PetPose(_x, _facingRight, _action, step % 23 == 11 ? 1 : 0)
		};
	}

	private float ComputePosition(int stepCount)
	{
		float distance = Math.Min(stepCount * StepDistance, Math.Abs(_targetX - _x));
		return _facingRight ? _x + distance : _x - distance;
	}

	private void Advance(double now)
	{
		if (_action == PetAction.Walk)
		{
			_x = _targetX;
		}
		// Consume one draw per decision, including the deterministic wake-up transition.
		double choice = _random.NextDouble();
		switch (_action)
		{
			case PetAction.Sleep:
				StartAction(PetAction.Sit, now, 2.0, 4.0);
				return;
			case PetAction.Walk:
				StartAction(choice < 0.5 ? PetAction.Look : PetAction.Sit, now, 2.0, 5.0);
				return;
		}
		if (choice < 0.55)
		{
			StartWalk(now);
		}
		else if (choice < 0.7)
		{
			StartAction(PetAction.Look, now, 2.0, 4.0);
		}
		else if (choice < 0.86)
		{
			StartAction(PetAction.Sit, now, 3.0, 6.0);
		}
		else
		{
			StartAction(PetAction.Sleep, now, 20.0, 50.0);
		}
	}

	private void StartAction(PetAction action, double now, double minSeconds, double maxSeconds)
	{
		_action = action;
		_actionStartedAt = now;
		_nextDecisionAt = now + minSeconds + _random.NextDouble() * (maxSeconds - minSeconds);
		if (action == PetAction.Look && _random.NextDouble() < 0.5)
		{
			_facingRight = !_facingRight;
		}
	}

	private void StartWalk(double now)
	{
		float destination;
		do
		{
			destination = (float)_random.NextDouble();
		}
		while (Math.Abs(destination - _x) < 0.25f);
		_targetX = destination;
		_facingRight = destination > _x;
		_action = PetAction.Walk;
		_actionStartedAt = now;
		double steps = Math.Ceiling(Math.Abs(destination - _x) / StepDistance);
		_nextDecisionAt = now + steps / StepsPerSecond;
	}
}
