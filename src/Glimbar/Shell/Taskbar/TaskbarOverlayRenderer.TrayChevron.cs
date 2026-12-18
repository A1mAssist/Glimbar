using System;

namespace Glimbar.Shell.Taskbar;

public sealed partial class TaskbarOverlayRenderer
{
	private const float TrayChevronTurnSeconds = 0.2f;
	private float _trayChevronProgress;
	private bool _trayChevronOpen;

	internal bool TrayChevronAnimating => _trayChevronProgress != (_trayChevronOpen ? 1f : 0f);

	private float TrayChevronAngleDegrees
	{
		get
		{
			float eased = _trayChevronProgress * _trayChevronProgress * (3f - 2f * _trayChevronProgress);
			return 180f * eased;
		}
	}

	internal bool AdvanceTrayChevronAnimation(float deltaSeconds, bool open)
	{
		bool changed = _trayChevronOpen != open;
		_trayChevronOpen = open;
		float target = open ? 1f : 0f;
		if (ReduceMotion)
		{
			if (_trayChevronProgress != target)
			{
				_trayChevronProgress = target;
				return true;
			}
			return changed;
		}
		if (_trayChevronProgress == target)
		{
			return changed;
		}
		float step = MathF.Min(MathF.Max(deltaSeconds, 0f), MaxAnimationStepSeconds) / TrayChevronTurnSeconds;
		if (step <= 0f)
		{
			return changed;
		}
		_trayChevronProgress = target > _trayChevronProgress
			? MathF.Min(target, _trayChevronProgress + step)
			: MathF.Max(target, _trayChevronProgress - step);
		return true;
	}

	internal void SnapTrayChevron(bool open)
	{
		_trayChevronOpen = open;
		_trayChevronProgress = open ? 1f : 0f;
	}
}
