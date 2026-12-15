namespace Glimbar.Core.Common;

public sealed class RepeatPressGate
{
	public const double RepeatDelaySeconds = 0.7;

	private int _lastSlot = -1;
	private double _lastPressSeconds;
	private bool _repeated;

	public int TryRepeat(int slotIndex, double nowSeconds)
	{
		if (slotIndex != _lastSlot)
		{
			_lastSlot = slotIndex;
			_lastPressSeconds = nowSeconds;
			_repeated = false;
			return -1;
		}

		if (slotIndex < 0 || _repeated || nowSeconds - _lastPressSeconds < RepeatDelaySeconds)
			return -1;

		_repeated = true;
		return slotIndex;
	}
}
