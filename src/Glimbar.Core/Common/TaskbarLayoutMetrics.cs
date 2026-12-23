using System;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Core.Taskbar;

namespace Glimbar.Core.Common;

public static class TaskbarLayoutMetrics
{
	public const int MinThickness = 110;

	public const int MaxThickness = 170;

	public const int DefaultThickness = 140;

	public const float BaseInfluenceRadius = 105f;

	public const float SwellWidthFactor = 0.6f;

	public const float ExtraInfluenceRadius = 30f;

	public static bool IsDockableKind(TaskbarSlotKind kind, bool includeSystemTray = true)
	{
		if (kind is TaskbarSlotKind.Start or TaskbarSlotKind.Launchpad or TaskbarSlotKind.App)
			return true;
		return includeSystemTray && kind is TaskbarSlotKind.Tray or TaskbarSlotKind.TrayMore
			or TaskbarSlotKind.Input or TaskbarSlotKind.Quick
			or TaskbarSlotKind.Clock or TaskbarSlotKind.Bell;
	}

	public static DockSwell BuildDockSwell(TaskbarArrangement arrangement, float pointerX, float magnification, int thickness,
		bool includeSystemTray = true)
		=> UpdateDockSwell(arrangement, pointerX, magnification, thickness, null, includeSystemTray);

	// The overlay owns this working set exclusively. Public callers always get a fresh snapshot.
	internal static DockSwell UpdateDockSwell(TaskbarArrangement arrangement, float pointerX, float magnification, int thickness,
		DockSwell? buffer, bool includeSystemTray = true)
	{
		int count = arrangement.Slots.Count;
		if (buffer == null || buffer.Scales.Count != count)
			buffer = new DockSwell(new float[count], new float[count], new float[count], 0f);
		var scales = (float[])buffer.Scales;
		var offsets = (float[])buffer.Offsets;
		var widths = (float[])buffer.Widths;
		float peakScaleIncrease = ((float)Math.Clamp(thickness, MinThickness, MaxThickness) / 100f - 1f) * Math.Clamp(magnification, 0f, 1f);
		float totalExtraWidth = 0f;
		for (int index = 0; index < count; index++)
		{
			PlacedSlot placedSlot = arrangement.Slots[index];
			scales[index] = 1f;
			// This pass stores only the extra width, including zero after the pointer moves away.
			widths[index] = 0f;
			if (!(peakScaleIncrease <= 0f) && IsDockableKind(placedSlot.Slot.Kind, includeSystemTray))
			{
				float distance = MathF.Abs(pointerX - (placedSlot.X + placedSlot.Slot.Width / 2f));
				if (!(distance >= BaseInfluenceRadius))
				{
					float influence = 0.5f * (1f + MathF.Cos(MathF.PI * distance / BaseInfluenceRadius));
					scales[index] = 1f + peakScaleIncrease * influence;
					widths[index] = (scales[index] - 1f) * placedSlot.Slot.Width * SwellWidthFactor;
					totalExtraWidth += widths[index];
				}
			}
		}
		float shift = (0f - totalExtraWidth) / 2f;
		float adjustedCenter = pointerX - totalExtraWidth / 2f;
		for (int index = 0; index < count; index++)
		{
			PlacedSlot slot = arrangement.Slots[index];
			offsets[index] = slot.X + shift;
			float extra = widths[index];
			widths[index] = slot.Slot.Width + extra;
			shift += extra;
			if (extra > 0f)
			{
				adjustedCenter += extra * Math.Clamp((pointerX - slot.X) / slot.Slot.Width, 0f, 1f);
			}
		}
		buffer.Extra = totalExtraWidth;
		buffer.Peak = totalExtraWidth > 0f ? peakScaleIncrease : 0f;
		buffer.Middle = adjustedCenter;
		return buffer;
	}

	public static float GetDockLift(DockSwell dockSwell, float pointerX, float maxLift)
	{
		if (dockSwell.Peak <= 0f)
		{
			return 0f;
		}
		float radius = GetInfluenceRadius(dockSwell);
		float distance = MathF.Abs(pointerX - dockSwell.Middle);
		if (!(distance >= radius))
		{
			return maxLift * dockSwell.Peak * 0.5f * (1f + MathF.Cos(MathF.PI * distance / radius));
		}
		return 0f;
	}

	public static float GetInfluenceRadius(DockSwell dockSwell)
	{
		return BaseInfluenceRadius + dockSwell.Extra / 2f + ExtraInfluenceRadius;
	}

	public static int HitTestDockIndex(TaskbarArrangement arrangement, DockSwell dockSwell, float x)
	{
		int slotCount = Math.Min(arrangement.Slots.Count, dockSwell.Offsets.Count);
		for (int index = 0; index < slotCount; index++)
		{
			float right = dockSwell.Offsets[index] + dockSwell.Widths[index];
			if (index + 1 < slotCount && x >= right && x < dockSwell.Offsets[index + 1])
			{
				return TaskbarLayoutBuilder.ResolveDropIndex(arrangement, index, right, dockSwell.Offsets[index + 1], x);
			}
			if (!(x < dockSwell.Offsets[index]) && !(x >= right))
			{
				if (arrangement.Slots[index].Slot.Kind != TaskbarSlotKind.Divider)
				{
					return index;
				}
				return -1;
			}
		}
		int lastIndex = Math.Min(arrangement.Slots.Count, dockSwell.Offsets.Count) - 1;
		if (lastIndex >= 0)
		{
			return TaskbarLayoutBuilder.FindDesktopSlotAt(arrangement, x, dockSwell.Offsets[lastIndex] + dockSwell.Widths[lastIndex]);
		}
		return -1;
	}
}
