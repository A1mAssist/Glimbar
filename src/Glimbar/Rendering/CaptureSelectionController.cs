using System;
using Glimbar.Core.Integrations;
using Glimbar.Core.Media.Lyrics;

namespace Glimbar.Rendering;

internal sealed class CaptureSelectionController
{
	private readonly SpringState _captureSelectionSpring = new SpringState(SpringSpec.FromResponse(0.42f, 0.86f));

	private readonly SpringState _captureScrollSpring = new SpringState(SpringSpec.FromResponse(0.38f, 1f));

	internal CaptureKind? ActiveKind { get; private set; }

	internal bool GridView { get; private set; }

	internal int SelectedIndex { get; private set; } = -1;

	internal float Position => _captureSelectionSpring.Position;

	internal int TargetIndex => (int)MathF.Round(_captureSelectionSpring.Target);

	internal float ScrollOffset => _captureScrollSpring.Position;

	internal float ScrollTarget => _captureScrollSpring.Target;

	internal bool IsAnimating => !_captureSelectionSpring.IsSettled || !_captureScrollSpring.IsSettled;

	internal bool Open(CaptureKind kind)
	{
		bool wasClosed = !ActiveKind.HasValue;
		ActiveKind = kind;
		SelectedIndex = -1;
		_captureSelectionSpring.SnapTo(0f);
		_captureScrollSpring.SnapTo(0f);
		return wasClosed;
	}

	internal bool Close()
	{
		if (!ActiveKind.HasValue)
		{
			return false;
		}
		ActiveKind = null;
		SelectedIndex = -1;
		return true;
	}

	internal void ToggleGrid()
	{
		GridView = !GridView;
		SelectedIndex = -1;
		_captureScrollSpring.SnapTo(0f);
	}

	internal void SetTarget(int index, int count)
	{
		if (count <= 0)
		{
			return;
		}
		int selectedIndex = Math.Clamp(index, 0, count - 1);
		if (selectedIndex != TargetIndex)
		{
			SelectedIndex = -1;
		}
		_captureSelectionSpring.SetTarget(selectedIndex);
	}

	internal void SetScrollTarget(float offset, float maxOffset)
	{
		SelectedIndex = -1;
		_captureScrollSpring.SetTarget(Math.Clamp(offset, 0f, MathF.Max(0f, maxOffset)));
	}

	internal void ToggleSelection(int index)
	{
		SelectedIndex = (SelectedIndex == index) ? (-1) : index;
	}

	internal void Select(int index)
	{
		SelectedIndex = index;
	}

	internal void ClampSelection(int count, float maxScroll)
	{
		SelectedIndex = -1;
		if (count > 0 && _captureSelectionSpring.Target > (float)(count - 1))
		{
			_captureSelectionSpring.SetTarget(count - 1);
		}
		if (count == 0)
		{
			_captureSelectionSpring.SnapTo(0f);
		}
		if (_captureScrollSpring.Target > MathF.Max(0f, maxScroll))
		{
			_captureScrollSpring.SetTarget(MathF.Max(0f, maxScroll));
		}
	}

	internal void Step(float deltaSeconds)
	{
		_captureSelectionSpring.Step(deltaSeconds);
		_captureScrollSpring.Step(deltaSeconds);
	}

	internal void SnapToTargets()
	{
		_captureSelectionSpring.SnapTo(_captureSelectionSpring.Target);
		_captureScrollSpring.SnapTo(_captureScrollSpring.Target);
	}
}
