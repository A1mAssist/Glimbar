using System.Collections.Generic;
using System.Linq;
using Glimbar.Scene;

namespace Glimbar.App;

internal sealed class HudLogWindow
{
	private const long WindowMs = 10 * 60 * 1000;
	private const long RepeatMs = 2000;
	private const int IndividualLimit = 24;

	private readonly Dictionary<HudKind, int> _suppressed = [];
	private long? _startedAt;
	private long _lastEventAt;
	private HudKind? _lastKind;
	private int _written;

	public bool Record(HudKind kind, long nowMs, out string? summary)
	{
		summary = null;
		if (_startedAt is not long start || nowMs - start >= WindowMs)
		{
			if (_suppressed.Count != 0)
			{
				summary = string.Join(", ", _suppressed.Select(pair => $"{pair.Key} {pair.Value}"));
				_suppressed.Clear();
			}
			_startedAt = nowMs;
			_written = 0;
		}

		bool repeated = kind == _lastKind && nowMs - _lastEventAt < RepeatMs;
		_lastKind = kind;
		_lastEventAt = nowMs;
		if (repeated)
			return false;

		if (_written < IndividualLimit)
		{
			_written++;
			return true;
		}
		_suppressed[kind] = _suppressed.GetValueOrDefault(kind) + 1;
		return false;
	}
}
