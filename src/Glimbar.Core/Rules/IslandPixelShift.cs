using System;

namespace Glimbar.Core.Rules;

public static class IslandPixelShift
{
	public const int MaxOffsetPixels = 3;
	public const int StepIntervalMilliseconds = 45_000;

	private static readonly int[] _offsets = [0, 1, 2, 3, 2, 1, 0, -1, -2, -3, -2, -1];

	public static int OffsetAt(long elapsedMilliseconds)
	{
		if (elapsedMilliseconds <= 0)
			return 0;
		long step = elapsedMilliseconds / StepIntervalMilliseconds;
		return _offsets[(int)(step % _offsets.Length)];
	}
}

public sealed class IslandPixelShiftClock
{
	private double? _lastUpdateSeconds;
	private double _elapsedSeconds;

	public int Offset { get; private set; }

	public bool Advance(double nowSeconds, bool eligible)
	{
		if (!eligible)
		{
			_lastUpdateSeconds = null;
			return false;
		}
		if (_lastUpdateSeconds is not double last)
		{
			_lastUpdateSeconds = nowSeconds;
			return false;
		}
		double delta = Math.Max(0, nowSeconds - last);
		_lastUpdateSeconds = nowSeconds;
		_elapsedSeconds += delta;
		int next = IslandPixelShift.OffsetAt((long)Math.Floor(_elapsedSeconds * 1000.0));
		if (next == Offset)
			return false;
		Offset = next;
		return true;
	}

	public bool Reset()
	{
		_lastUpdateSeconds = null;
		_elapsedSeconds = 0;
		if (Offset == 0)
			return false;
		Offset = 0;
		return true;
	}
}
