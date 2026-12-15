using System;

namespace Glimbar.Core.Taskbar.Model;

public sealed class TaskbarRevealAnimation
{
	public const double CenterSnapThreshold = 0.28;

	public static readonly TimeSpan PendingSlotDelay = TimeSpan.FromMilliseconds(300L);

	private readonly int _slotCount;

	private readonly int _columns;

	private readonly bool _centerSnapEnabled;

	private int _pendingSlot = -1;

	private TimeSpan _pendingSince;

	public int OriginalIndex { get; }

	public int CurrentIndex { get; private set; }

	public int DropOntoIndex { get; private set; } = -1;

	public TaskbarRevealAnimation(int originalIndex, int slotCount, int columns, bool centerSnapEnabled)
	{
		OriginalIndex = originalIndex;
		CurrentIndex = originalIndex;
		_slotCount = slotCount;
		_columns = columns;
		_centerSnapEnabled = centerSnapEnabled;
	}

	public bool HasPendingSlot()
	{
		return _pendingSlot >= 0;
	}

	public int UpdateDragPosition(double x, double y, double cellWidth, double cellHeight, TimeSpan now)
	{
		if (cellWidth <= 0.0 || cellHeight <= 0.0)
		{
			return -1;
		}
		int column = (int)Math.Floor(x / cellWidth);
		int row = (int)Math.Floor(y / cellHeight);
		int hoveredIndex = row * _columns + column;
		double centerOffsetX = x / cellWidth - (double)column - 0.5;
		double centerOffsetY = y / cellHeight - (double)row - 0.5;
		if (_centerSnapEnabled && column >= 0 && column < _columns && row >= 0 && hoveredIndex < _slotCount && hoveredIndex != CurrentIndex
			&& Math.Abs(centerOffsetX) < CenterSnapThreshold && Math.Abs(centerOffsetY) < CenterSnapThreshold)
		{
			DropOntoIndex = hoveredIndex;
			_pendingSlot = -1;
			return -1;
		}
		DropOntoIndex = -1;
		int clampedIndex = TaskbarGridIndex.GetClampedSlotIndex(x, y, _columns, cellWidth, cellHeight, _slotCount);
		if (clampedIndex < 0 || clampedIndex == CurrentIndex)
		{
			_pendingSlot = -1;
			return -1;
		}
		if (clampedIndex != _pendingSlot)
		{
			_pendingSlot = clampedIndex;
			_pendingSince = now;
		}
		return CommitPendingSlotIfDue(now);
	}

	public int CommitPendingSlotIfDue(TimeSpan now)
	{
		if (_pendingSlot < 0 || _pendingSlot == CurrentIndex || now - _pendingSince < PendingSlotDelay)
		{
			return -1;
		}
		CurrentIndex = _pendingSlot;
		_pendingSlot = -1;
		return CurrentIndex;
	}

	public (int Onto, int Place) GetDropTarget()
	{
		if (DropOntoIndex < 0)
		{
			return (Onto: -1, Place: (_pendingSlot >= 0) ? _pendingSlot : CurrentIndex);
		}
		return (Onto: DropOntoIndex, Place: -1);
	}
}
