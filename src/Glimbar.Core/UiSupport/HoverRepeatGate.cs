namespace Glimbar.Core.UiSupport;

public sealed class HoverRepeatGate
{
	public const double RepeatWindowSeconds = 20.0;

	private double _repeatWindowEnd = double.NegativeInfinity;

	private bool _hasQueuedRepeat;

	public void ArmRepeat(double now)
	{
		_repeatWindowEnd = now + 20.0;
	}

	public bool TryConsumeRepeat(double now, bool suppressRepeat)
	{
		if (now > _repeatWindowEnd)
		{
			return false;
		}
		_hasQueuedRepeat = true;
		return !suppressRepeat;
	}

	public bool CompleteRepeat(bool suppressRepeat)
	{
		if (!_hasQueuedRepeat)
		{
			return false;
		}
		_hasQueuedRepeat = false;
		return !suppressRepeat;
	}

	public bool HasQueuedRepeat => _hasQueuedRepeat;
}
