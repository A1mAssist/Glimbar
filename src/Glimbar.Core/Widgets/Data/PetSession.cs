using System;

namespace Glimbar.Core.Widgets.Data;

public sealed class PetSession
{
	public const double IdleSleepSeconds = 120.0;

	private readonly Random _random;
	private float _x = 0.5f;
	private float _targetX;
	private float? _pointerTarget;
	private double _walkStartedAt;
	private float _walkSpeed;
	private bool _facingRight = true;
	private PetClip _clip = PetClip.Sit;
	private double _clipStartedAt;
	private double _nextDecisionAt;
	private PetClip? _queuedClip;
	private double _queuedAt;
	private double _lastActivityAt;
	private double _lastUpdateAt = double.NaN;
	private bool _hovered;
	private int _pointerSide;
	private PetEffect _effect;
	private double _effectStartedAt;
	private double _effectDuration;
	private bool _initialized;

	public PetSession(PetKind kind, int seed = 1)
	{
		Definition = PetCatalog.Get(kind);
		_random = new Random(seed);
	}

	public PetDefinition Definition { get; }

	public PetPose Update(double now, bool animate = true)
	{
		if (!_initialized)
		{
			_initialized = true;
			_lastActivityAt = now;
			StartAction(PetClip.Sit, now, 1.6, 3.4);
		}
		if (!double.IsNaN(_lastUpdateAt) && now < _lastUpdateAt)
		{
			ResetClock(now);
		}
		if (animate)
		{
			Advance(now);
		}
		_lastUpdateAt = now;
		return BuildPose(now, animate);
	}

	public void SetHover(double now, bool hovered, int pointerSide)
	{
		int direction = Math.Sign(pointerSide);
		bool changed = hovered != _hovered;
		_hovered = hovered;
		if (direction != 0)
			_pointerSide = direction;
		if (!changed)
		{
			if (hovered && _clip == PetClip.Look && direction != 0)
				_facingRight = direction > 0;
			return;
		}
		if (hovered)
		{
			if (IsReactionClip(_clip) || _queuedClip.HasValue)
				return;
			SettleWalk(now);
			_clip = PetClip.Look;
			_clipStartedAt = now;
			_nextDecisionAt = double.PositiveInfinity;
			if (direction != 0)
				_facingRight = direction > 0;
			return;
		}
		if (_clip == PetClip.Look && double.IsPositiveInfinity(_nextDecisionAt))
			StartAction(PetClip.Sit, now, 1.2, 2.4);
	}

	public void Interact(double now)
	{
		_lastActivityAt = now;
		SettleWalk(now);
		PetAnimationClip poke = Definition.GetClip(PetClip.Poke);
		PetAnimationClip happy = Definition.GetClip(PetClip.Happy);
		StartClip(PetClip.Poke, now);
		_queuedClip = PetClip.Happy;
		_queuedAt = now + poke.DurationSeconds;
		_nextDecisionAt = _queuedAt + happy.DurationSeconds;
		StartEffect(PetEffect.Heart, now, 1.25);
	}

	public void FollowPointer(double now, float? position)
	{
		float? target = position is float x ? Math.Clamp(x, 0f, 1f) : null;
		if (_pointerTarget == target) return;
		_pointerTarget = target;
		if (target is not float destination || _hovered || IsReactionClip(_clip) || _queuedClip.HasValue) return;
		if (!_initialized) Update(now);
		_lastActivityAt = now;
		SettleWalk(now);
		StartWalk(now, destination, 0.88f);
	}

	public void Notify(double now, PetEffect effect = PetEffect.AlertMark)
	{
		// A HUD may have covered the pet for the rest of its previous reaction.
		Update(now);
		if (_clip is PetClip.Poke or PetClip.Happy or PetClip.Alert || _queuedClip.HasValue)
			return;
		SettleWalk(now);
		var clip = effect == PetEffect.Completed ? PetClip.Happy : PetClip.Alert;
		StartClip(clip, now);
		_nextDecisionAt = now + Definition.GetClip(clip).DurationSeconds + 0.15;
		StartEffect(effect, now, 0.9);
	}

	public uint FrameIntervalMs(double now, bool animate)
	{
		if (!animate)
			return uint.MaxValue;
		if (_clip is PetClip.Walk or PetClip.Poke or PetClip.Happy or PetClip.Stretch or PetClip.Alert)
			return 125u;
		if (_effect != PetEffect.None && now >= _effectStartedAt && now < _effectStartedAt + _effectDuration)
			return 125u;
		return 250u;
	}

	private void ResetClock(double now)
	{
		_lastUpdateAt = double.NaN;
		_lastActivityAt = now;
		_clip = PetClip.Sit;
		_clipStartedAt = now;
		_queuedClip = null;
		_pointerTarget = null;
		_effect = PetEffect.None;
		_nextDecisionAt = now + 0.5;
	}

	private void Advance(double now)
	{
		if (_queuedClip.HasValue && now >= _queuedAt)
		{
			PetClip queued = _queuedClip.Value;
			_queuedClip = null;
			StartClip(queued, _queuedAt);
			_nextDecisionAt = _queuedAt + Definition.GetClip(queued).DurationSeconds;
		}
		if (!double.IsPositiveInfinity(_nextDecisionAt) && now - _nextDecisionAt > 8.0)
		{
			if (_clip == PetClip.Walk)
				_x = _targetX;
			_queuedClip = null;
			StartAction(PetClip.Sit, now, 1.5, 3.2);
		}
		for (int decisions = 0; decisions < 16 && now >= _nextDecisionAt; decisions++)
		{
			AdvanceDecision(_nextDecisionAt);
		}
	}

	private void AdvanceDecision(double at)
	{
		if (_clip == PetClip.Walk)
			_x = _targetX;
		if (_hovered)
		{
			StartClip(PetClip.Look, at);
			_nextDecisionAt = double.PositiveInfinity;
			if (_pointerSide != 0)
				_facingRight = _pointerSide > 0;
			return;
		}
		if (_clip == PetClip.Walk && _x is 0f or 1f)
		{
			_facingRight = _x == 0f;
			StartAction(PetClip.Sleep, at, 6.0, 12.0);
			return;
		}
		if (_clip == PetClip.Walk && _x == _pointerTarget)
		{
			StartAction(PetClip.Sit, at, 1.6, 3.4);
			return;
		}
		if (_clip == PetClip.Sleep)
		{
			StartClip(PetClip.Stretch, at);
			_nextDecisionAt = at + Definition.GetClip(PetClip.Stretch).DurationSeconds + 0.15;
			return;
		}
		if (_clip == PetClip.Stretch)
		{
			StartAction(PetClip.Sit, at, 1.4, 2.8);
			return;
		}
		if (at - _lastActivityAt >= IdleSleepSeconds)
		{
			StartAction(PetClip.Sleep, at, 20.0, 50.0);
			return;
		}

		double choice = _random.NextDouble();
		if (choice < 0.52)
		{
			StartWalk(at);
		}
		else if (choice < 0.68)
		{
			StartAction(PetClip.Look, at, 1.8, 3.6);
		}
		else if (choice < 0.86)
		{
			StartAction(PetClip.Sit, at, 2.6, 5.2);
		}
		else
		{
			StartAction(PetClip.Sleep, at, 18.0, 38.0);
		}
	}

	private void StartAction(PetClip clip, double at, double minSeconds, double maxSeconds)
	{
		StartClip(clip, at);
		_nextDecisionAt = at + minSeconds + _random.NextDouble() * (maxSeconds - minSeconds);
		if (clip == PetClip.Look && _random.NextDouble() < 0.5)
			_facingRight = !_facingRight;
	}

	private void StartClip(PetClip clip, double at)
	{
		_clip = clip;
		_clipStartedAt = at;
	}

	private void StartWalk(double at)
	{
		float destination;
		do
		{
			destination = (float)_random.NextDouble();
		}
		while (Math.Abs(destination - _x) < 0.24f);
		StartWalk(at, destination, Definition.WalkSpeed);
	}

	private void StartWalk(double at, float destination, float speed)
	{
		_targetX = destination;
		_facingRight = destination > _x;
		// Retarget movement without restarting the sprite's step cycle on every move.
		if (_clip != PetClip.Walk) StartClip(PetClip.Walk, at);
		_walkStartedAt = at;
		_walkSpeed = speed;
		_nextDecisionAt = at + Math.Abs(destination - _x) / speed;
	}

	private void SettleWalk(double now)
	{
		if (_clip != PetClip.Walk)
			return;
		_x = ComputeWalkPosition(now);
	}

	private float ComputeWalkPosition(double now)
	{
		float distance = Math.Clamp((float)((now - _walkStartedAt) * _walkSpeed), 0f, MathF.Abs(_targetX - _x));
		return _facingRight ? _x + distance : _x - distance;
	}

	private void StartEffect(PetEffect effect, double now, double seconds)
	{
		_effect = effect;
		_effectStartedAt = now;
		_effectDuration = seconds;
	}

	private PetPose BuildPose(double now, bool animate)
	{
		if (!animate)
			return new PetPose(_x, _facingRight, PetClip.Sit, 0, 0f, PetEffect.None, 0f, false);

		float x = _clip == PetClip.Walk ? ComputeWalkPosition(now) : _x;
		PetAnimationClip clip = Definition.GetClip(_clip);
		clip.FrameAt(now - _clipStartedAt, out int frameIndex, out float frameProgress);
		PetEffect effect = PetEffect.None;
		float effectProgress = 0f;
		if (_effect != PetEffect.None)
		{
			double elapsed = now - _effectStartedAt;
			if (elapsed >= 0.0 && elapsed < _effectDuration)
			{
				effect = _effect;
				effectProgress = (float)Math.Clamp(elapsed / _effectDuration, 0.0, 1.0);
			}
			else
			{
				_effect = PetEffect.None;
			}
		}
		if (_clip == PetClip.Sleep)
			effectProgress = (float)(((now - _clipStartedAt) % 2.4) / 2.4);
		return new PetPose(x, _facingRight, _clip, frameIndex, frameProgress, effect, effectProgress, _hovered);
	}

	private static bool IsReactionClip(PetClip clip) =>
		clip is PetClip.Poke or PetClip.Happy or PetClip.Stretch or PetClip.Alert;
}
