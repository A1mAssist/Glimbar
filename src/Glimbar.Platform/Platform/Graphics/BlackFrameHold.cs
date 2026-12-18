namespace Glimbar.Platform.Graphics;

internal sealed class BlackFrameHold
{
	private const float BlackFrameLuminanceThreshold = 0.004f;
	private const float PreviousFrameLuminanceThreshold = 0.04f;
	private const long BlackFrameHoldMs = 1500L;

	private long? _deadline;
	private bool _resuming;

	internal bool NeedsRead(long nowMs) => _deadline is long deadline && nowMs >= deadline;

	internal void CancelDeadline() => _deadline = null;

	internal void Resume()
	{
		CancelDeadline();
		_resuming = true;
	}

	internal bool ShouldHold(float previous, float next, long nowMs)
	{
		if (_resuming)
		{
			_resuming = false;
			return false;
		}
		if (next < BlackFrameLuminanceThreshold && previous >= PreviousFrameLuminanceThreshold)
		{
			_deadline ??= nowMs + BlackFrameHoldMs;
			if (!NeedsRead(nowMs)) return true;
		}
		CancelDeadline();
		return false;
	}
}
