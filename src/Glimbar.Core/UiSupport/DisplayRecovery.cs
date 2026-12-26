namespace Glimbar.Core.UiSupport;

// Consumed on the window thread. A burst has one immediate pass and a final layout check.
public sealed class DisplayRecovery
{
	private double? _due;
	private double? _settle;
	private double? _dock;
	private bool _resume;

	public bool Schedule(bool resume = false)
	{
		_resume |= resume;
		if (_due == 0) return false;
		_due = 0;
		return true;
	}

	public void RetryAt(double seconds) => _due = seconds;

	public bool TryTake(double now, out bool force)
	{
		force = false;
		if (_due is double due)
		{
			if (now < due) return false;
			// Resume can invalidate GPU resources and HMONITORs even at the same geometry.
			force = _resume || due != 0 || _settle is null || now >= _settle;
			if (_resume) _dock = now + 5; // A dock may reconnect after the normal settling pass.
			_resume = false;
			_due = null;
			_settle = now + 1.5;
		}
		else if (!(now >= _settle || now >= _dock)) return false;

		if (now >= _settle) _settle = null;
		if (now >= _dock) _dock = null;
		return true;
	}
}
