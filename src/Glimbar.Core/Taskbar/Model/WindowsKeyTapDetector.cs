namespace Glimbar.Core.Taskbar.Model;

public sealed class WindowsKeyTapDetector
{
	public const uint LeftWindowsKey = 91u;

	public const uint RightWindowsKey = 92u;

	public const long DoubleTapWindowMs = 1500L;

	private uint _pressedKey;

	private bool _tapCandidate;

	private long _lastTapTime;

	public void CancelTap() => _tapCandidate = false;

	public uint ProcessKeyEvent(uint keyCode, bool isKeyDown, bool isKeyUp, long timestampMs = 0L)
	{
		if (keyCode is LeftWindowsKey or RightWindowsKey)
		{
			if (isKeyDown)
			{
				if (_pressedKey == 0 || timestampMs - _lastTapTime > DoubleTapWindowMs)
				{
					_pressedKey = keyCode;
					_tapCandidate = true;
				}
				_lastTapTime = timestampMs;
				return 0u;
			}
			if (!isKeyUp)
			{
				return 0u;
			}
			bool wasTap = _pressedKey != 0 && _tapCandidate;
			_pressedKey = 0u;
			if (!wasTap)
			{
				return 0u;
			}
			return keyCode;
		}
		if (isKeyDown && _pressedKey != 0)
		{
			_tapCandidate = false;
		}
		return 0u;
	}
}
