namespace Glimbar.Core.Widgets.Data;

public sealed class NightLightStateTracker
{
	private NightLightRecord? _lastRecord;

	private bool? _lastExternal;

	private bool _state;

	private long _lastTimestamp;

	private bool _refreshPending;

	public bool Update(NightLightRecord? latestRecord, bool? external, long nowMs, long observedTimestamp)
	{
		if (observedTimestamp < _lastTimestamp)
		{
			return _state;
		}
		if (_refreshPending)
		{
			_refreshPending = false;
			_lastRecord = latestRecord ?? _lastRecord;
			_lastExternal = external ?? _lastExternal;
			return _state;
		}
		bool firstRecord = latestRecord.HasValue && !_lastRecord.HasValue;
		bool firstExternal = external.HasValue && !_lastExternal.HasValue;
		if (firstRecord || firstExternal)
			_state = Resolve(latestRecord, external, nowMs);
		else
		{
			if (latestRecord is { } record && record != _lastRecord) _state = record.On;
			if (external is bool observed && observed != _lastExternal) _state = observed;
		}
		_lastRecord = latestRecord ?? _lastRecord;
		_lastExternal = external ?? _lastExternal;
		return _state;
	}

	public void Apply(bool value, long timestamp)
	{
		_state = value;
		_lastTimestamp = timestamp;
		_refreshPending = true;
	}

	public static bool HasRecordChanged(bool on, NightLightRecord? previous, NightLightRecord? current) =>
		current is { } record && record.On == on && record != previous;

	public static bool Resolve(NightLightRecord? latestRecord, bool? external, long nowMs)
	{
		if (latestRecord is not { } record) return external ?? false;
		return external is bool observed && record.WrittenAt < nowMs ? observed : record.On;
	}
}
