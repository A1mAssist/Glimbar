using System;
using Glimbar.Core.Media.Lyrics;

namespace Glimbar.App.Features.Taskbar;

// All coordinates are in the same unscaled DIP space as the content. Retargeting
// a moving card preserves its momentum, including when a close is interrupted.
internal sealed class MenuBarCardMotion
{
	private static readonly SpringSpec Spec = SpringSpec.FromResponse(.24f, .88f);
	private readonly SpringState _left = new(Spec), _drop = new(Spec), _width = new(Spec), _height = new(Spec), _reveal = new(Spec);
	private readonly SpringState _page = new(SpringSpec.FromResponse(.22f, 1f), 100);
	private float _anchor, _distance;
	internal double Left => _left.Position;
	internal double Drop => Math.Max(0, _drop.Position);
	internal double Width => Math.Max(0, _width.Position);
	internal double Height => Math.Max(0, _height.Position);
	// Same compact/expanded handoff as the island: never overlay two lines of type.
	private double Expansion => Math.Clamp((_reveal.Position - 30) / 50, 0, 1);
	private double Progress => Math.Clamp(_page.Position / 100, 0, 1);
	internal double Reveal => Expansion * Math.Clamp((Progress - .3) / .5, 0, 1);
	internal double Shift => _distance * (1 - Progress);
	internal double OutgoingReveal => Expansion * Math.Max(0, 1 - Progress / .3);
	internal double OutgoingShift => -_distance * Progress;
	internal bool IsSettled => _left.IsSettled && _drop.IsSettled && _width.IsSettled && _height.IsSettled && _reveal.IsSettled && _page.IsSettled;

	internal void SwitchContent(bool forward)
	{
		_distance = forward ? 22 : -22;
		_page.Restart(0, 0, 100);
	}

	internal void Open(double left, double width, double height, double anchorX, bool reduceMotion = false, double drop = 0)
	{
		_anchor = (float)anchorX;
		if (IsSettled && _reveal.Position == 0) _left.SnapTo(_anchor);
		Target((float)left, (float)drop, (float)width, (float)height, 100, reduceMotion);
	}

	internal void Close(bool reduceMotion = false) => Target(_anchor, 0, 0, 0, 0, reduceMotion);

	private void Target(float left, float drop, float width, float height, float reveal, bool snap)
	{
		void Set(SpringState state, float value)
		{
			if (snap) state.SnapTo(value); else state.SetTarget(value);
		}
		Set(_left, left);
		Set(_drop, drop);
		Set(_width, width);
		Set(_height, height);
		Set(_reveal, reveal);
		if (snap) _page.SnapTo(100);
	}

	internal void Step(float seconds)
	{
		_left.Step(seconds);
		_drop.Step(seconds);
		_width.Step(seconds);
		_height.Step(seconds);
		_reveal.Step(seconds);
		_page.Step(seconds);
	}
}
