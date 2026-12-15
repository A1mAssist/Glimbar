namespace Glimbar.App;

internal sealed class CardLogWindow
{
	private const long WindowMs = 10 * 60 * 1000;
	private const int Limit = 24;
	private long? _startedAt;
	private int _events;

	public bool TryRecord(long nowMs, out int skipped)
	{
		skipped = 0;
		if (_startedAt is not long start || nowMs - start >= WindowMs)
		{
			if (_events > Limit)
				skipped = _events - Limit;
			_startedAt = nowMs;
			_events = 0;
		}
		return ++_events <= Limit;
	}
}
