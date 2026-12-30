using System;
using System.Collections.Generic;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

public sealed partial class TaskbarOverlayRenderer
{
	private const float BarHeight = 46f;
	private const float IslandInset = 8f;
	private const float DockLift = 24f;
	private const float AppSlotWidth = 42f;
	private const float TraySlotWidth = 28f;
	private const float TrayOverflowWidth = 24f;
	private const float VerticalClockWidth = 44f;
	private const float VerticalTimerWidth = 46f;
	// Give both IME glyphs the same pitch as adjacent tray icons, including the slot gap.
	private const float CompactInputGlyphSpacing = TraySlotWidth + TaskbarLayoutBuilder.SlotSpacing;
	private const float CompactInputWidth = TraySlotWidth + CompactInputGlyphSpacing;
	private const float TextInset = 12f;
	private const float TimerIconSize = 16f;
	private const float TimerTextGap = 6f;
	private static readonly QuickSlotGeometry QuickGeometry = new(6f, 16f, 8f, 20f, 4f, 29f);

	private bool IsVertical => Edge is IslandSide.Left or IslandSide.Right;
	private SKMatrix InverseEdgeTransform => GetEdgeTransform(Edge).TryInvert(out var inverse) ? inverse : SKMatrix.Identity;

	public bool IsVerticalBar() => IsVertical;

	public static QuickSlotGeometry GetQuickSlotGeometry() => QuickGeometry;
	public float IconScale { get; set; } = 1f;
	public bool MacMenuBarMode { get; set; }
	public bool CompactDock { get; set; }
	private float ScaledAppSlotWidth => AppSlotWidth * IconScale;

	public static SKMatrix GetEdgeTransform(IslandSide side) => side switch
	{
		IslandSide.Left => new SKMatrix(0f, -1f, 0f, 1f, 0f, 0f, 0f, 0f, 1f),
		IslandSide.Right => new SKMatrix(0f, 1f, 0f, 1f, 0f, 0f, 0f, 0f, 1f),
		_ => SKMatrix.Identity
	};

	public static SKRect GetBarBounds(float layoutWidth, float layoutHeight, float barWidth, float dpiScale, float bottomInset = 0f)
	{
		float left = SnapToPixel(TaskbarLayoutBuilder.GetCenteredOffset(layoutWidth, barWidth), dpiScale);
		float bottom = layoutHeight - bottomInset;
		return new SKRect(left, bottom - BarHeight, SnapToPixel(left + barWidth, dpiScale), bottom);
	}

	public static float GetDockLift(DockSwell? swell, float pointerX) =>
		swell is null ? 0f : TaskbarLayoutMetrics.GetDockLift(swell, pointerX, DockLift);

	public static float GetSlotOriginX(float layoutWidth, TaskbarArrangement layout, float dpiScale) =>
		SnapToPixel(TaskbarLayoutBuilder.GetCenteredOffset(layoutWidth, layout.Width), dpiScale);

	private static float SnapToPixel(float position, float dpiScale) => MathF.Round(position * dpiScale) / dpiScale;

	private SKRect SnapIconBounds(SKRect bounds)
	{
		// Snap the size separately so moving an icon never changes its pixel width.
		return SKRect.Create(SnapToPixel(bounds.Left, _renderScale), SnapToPixel(bounds.Top, _renderScale),
			SnapToPixel(bounds.Width, _renderScale), SnapToPixel(bounds.Height, _renderScale));
	}

	public TaskbarArrangement BuildArrangement(TaskbarScene scene) =>
		TaskbarLayoutBuilder.ArrangeSlots(BuildSlots(scene));

	private IReadOnlyList<TaskbarSlot> BuildSlots(TaskbarScene scene)
	{
		var slots = new List<TaskbarSlot>(scene.Apps.Count + (MacMenuBarMode || CompactDock ? 3 : scene.Tray.Count + 10));
		if (!MacMenuBarMode)
		{
			if (CompactDock && scene.ShowLaunchpad) slots.Add(new TaskbarSlot(TaskbarSlotKind.Launchpad, ScaledAppSlotWidth));
			slots.Add(new TaskbarSlot(TaskbarSlotKind.Start, ScaledAppSlotWidth));
			if (!CompactDock && scene.ShowLaunchpad) slots.Add(new TaskbarSlot(TaskbarSlotKind.Launchpad, ScaledAppSlotWidth));
		}
		for (int index = 0; index < scene.Apps.Count; index++)
		{
			slots.Add(new TaskbarSlot(TaskbarSlotKind.App, ScaledAppSlotWidth, index, scene.Apps[index].AppKey));
		}
		if (!MacMenuBarMode)
		{
			if (!CompactDock) AddStatusSlots(slots, scene);
			else if (scene.Tray.Count > 0) slots.Add(new TaskbarSlot(TaskbarSlotKind.TrayMore, 34f));
		}

		const float reservedWidth = 26f;
		return BarLength > 0f
			? TaskbarLayoutBuilder.FitSlotsToWidth(slots, BarLength - reservedWidth, TrayOverflowWidth, ScaledAppSlotWidth,
				index => index >= 0 && index < scene.Apps.Count && scene.Apps[index].IsActive)
			: slots;
	}

	private void AddStatusSlots(List<TaskbarSlot> slots, TaskbarScene scene)
	{
		slots.Add(new TaskbarSlot(TaskbarSlotKind.Divider, 11f));
		if (scene.Extras.HasMusic)
		{
			slots.Add(new TaskbarSlot(TaskbarSlotKind.Extra, 58f, 0));
		}
		if (scene.Extras.Timer is string timer)
		{
			float width = IsVertical ? VerticalTimerWidth : MathF.Ceiling(TimerIconSize + TimerTextGap + MeasureText(timer, _timerFont) + 2f * TextInset);
			slots.Add(new TaskbarSlot(TaskbarSlotKind.Extra, width, 1));
		}

		int firstTraySlot = slots.Count;
		bool hasHiddenIcons = false;
		for (int index = 0; index < scene.Tray.Count; index++)
		{
			TrayIconState icon = scene.Tray[index];
			if (icon.Shown)
			{
				slots.Add(new TaskbarSlot(TaskbarSlotKind.Tray, TraySlotWidth, index, icon.Id));
			}
			else
			{
				hasHiddenIcons = true;
			}
		}
		if (hasHiddenIcons)
		{
			slots.Insert(firstTraySlot, new TaskbarSlot(TaskbarSlotKind.TrayMore, TrayOverflowWidth));
		}
		if (scene.Input is { } input)
		{
			float width = IsVertical || input.IsCompact
				? CompactInputWidth : MeasureTwoLineWidth(input.Language, input.Region);
			slots.Add(new TaskbarSlot(TaskbarSlotKind.Input, width));
		}

		float statusWidth = QuickGeometry.GetStatusWidth(scene.Quick.HasBattery);
		slots.Add(new TaskbarSlot(TaskbarSlotKind.Quick, statusWidth));
		float clockWidth = MeasureClockWidth(scene.Now, scene.ShowClockSeconds);
		slots.Add(new TaskbarSlot(TaskbarSlotKind.Clock, clockWidth));
		// Reserve room for the quiet-hours bell and 99+ without shifting the clock as the count changes.
		slots.Add(new TaskbarSlot(TaskbarSlotKind.Bell, 42f));
		slots.Add(new TaskbarSlot(TaskbarSlotKind.Desktop, 12f));
	}
}
