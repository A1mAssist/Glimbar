using System;
using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.Core.Media.Lyrics;

namespace Glimbar.Windowing;

internal sealed partial class LaunchpadWindow
{
	// Match the taskbar's spring follow instead of a fixed-duration page slide.
	private static readonly SpringSpec PanSpringSpec = SpringSpec.FromResponse(0.24f, 0.88f);
	private static readonly SpringSpec PanEdgeSpec = SpringSpec.FromResponse(0.24f, 1f);
	private readonly SpringState _panSpring = new(PanSpringSpec);
	private readonly DispatcherTimer _panIdle = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(32) };
	private long _panInputClock;
	private long _panFrameClock;
	private double _panInputX;
	private double _panInputVelocity;
	private bool _panDirect;
	private bool _panRendering;

	internal bool IsPanMoving => _panDirect || _panRendering;

	private void ResetPan(double x)
	{
		WindowBackdrop.SetInteractionPaused(this, false);
		_panIdle.Stop();
		StopPanFrames();
		_panDirect = false;
		_panSpring.SnapTo((float)x);
		_pan.X = x;
		_panInputClock = 0;
		_panInputVelocity = 0;
	}

	private void CancelPanMotion()
	{
		_readyIcons.Clear();
		WindowBackdrop.SetInteractionPaused(this, false);
		_panIdle.Stop();
		StopPanFrames();
		_panDirect = false;
		_panSpring.SnapTo((float)_pan.X);
	}

	private void FollowPanInput(double x)
	{
		WindowBackdrop.SetInteractionPaused(this, true);
		long now = Stopwatch.GetTimestamp();
		if (!_panDirect)
		{
			_panDirect = true;
			StopPanFrames();
			_panInputVelocity = 0;
		}
		else if (_panInputClock != 0)
		{
			double seconds = Stopwatch.GetElapsedTime(_panInputClock, now).TotalSeconds;
			if (seconds is > 0 and <= 0.1)
			{
				double instant = Math.Clamp((x - _panInputX) / seconds, -6 * _stride, 6 * _stride);
				_panInputVelocity = _panInputVelocity * 0.4 + instant * 0.6;
			}
			else if (seconds > 0.1)
				_panInputVelocity = 0;
		}
		_panInputClock = now;
		_panInputX = x;
		_pan.X = x;
		_panIdle.Stop();
		_panIdle.Start();
	}

	internal void ReleasePanInput()
	{
		_panIdle.Stop();
		if (!_panDirect || _closed || Dismissing) return;
		_panDirect = false;
		long now = Stopwatch.GetTimestamp();
		double elapsed = _panInputClock == 0 ? double.PositiveInfinity : Stopwatch.GetElapsedTime(_panInputClock, now).TotalSeconds;
		double velocity = elapsed < 0.12 ? _panInputVelocity * Math.Exp(-elapsed / 0.055) : 0;
		velocity = Math.Clamp(velocity, -6 * _stride, 6 * _stride);
		double position = -_pan.X / _stride;
		double projected = position - velocity / _stride * 0.18;
		int target = (int)Math.Round(Math.Clamp(projected, 0, Math.Max(0, (_results.Count - 1) / PageSize)), MidpointRounding.AwayFromZero);
		ShowPage(target, carryVelocity: velocity);
	}

	private void StartPanSpring(double target, double carryVelocity)
	{
		WindowBackdrop.SetInteractionPaused(this, true);
		_panIdle.Stop();
		_panDirect = false;
		double gap = target - _pan.X;
		if (!_animate || Math.Abs(gap) < 0.5)
		{
			ResetPan(target);
			FinishPaging();
			return;
		}
		// Braking away from the snap point would first carry the strip farther out.
		if (gap * carryVelocity <= 0) carryVelocity = 0;
		int lastPage = Math.Max(0, (_results.Count - 1) / PageSize);
		_panSpring.Spec = Math.Abs(target) < 0.5 || Math.Abs(target + lastPage * _stride) < 0.5 ? PanEdgeSpec : PanSpringSpec;
		_panSpring.Restart((float)_pan.X, (float)Math.Clamp(carryVelocity, -6 * _stride, 6 * _stride), (float)target);
		if (!_panRendering)
		{
			_panRendering = true;
			_panFrameClock = 0;
			CompositionTarget.Rendering += OnPanRendering;
		}
	}

	private void OnPanRendering(object? sender, EventArgs e)
	{
		if (!_panRendering || _panDirect) return;
		long now = Stopwatch.GetTimestamp();
		if (_panFrameClock == 0)
		{
			_panFrameClock = now;
			return;
		}
		double seconds = Stopwatch.GetElapsedTime(_panFrameClock, now).TotalSeconds;
		if (seconds < 0.0005) return;
		_panFrameClock = now;
		AdvancePan(Math.Min(seconds, 0.1));
	}

	internal void AdvancePan(double seconds)
	{
		if (_panDirect || !_panRendering) return;
		_panSpring.Step((float)seconds);
		_pan.X = _panSpring.Position;
		// A fast spring may cross a partially prepared or evicted page on the way to its target.
		double position = -_pan.X / _stride;
		for (int page = Math.Max(0, (int)Math.Floor(position)); page <= Math.Ceiling(position) && page * PageSize < _results.Count; page++)
			if (page != _page) PrepareEdge(page, position);
		if (!_panSpring.IsSettled) return;
		WindowBackdrop.SetInteractionPaused(this, false);
		StopPanFrames();
		_pan.X = -_page * _stride;
		FinishPaging();
	}

	private void StopPanFrames()
	{
		if (_panRendering) CompositionTarget.Rendering -= OnPanRendering;
		_panRendering = false;
		_panFrameClock = 0;
	}
}
