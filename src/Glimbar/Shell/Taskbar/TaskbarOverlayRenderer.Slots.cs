using System;
using System.Collections.Generic;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Rendering;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

public sealed partial class TaskbarOverlayRenderer
{
	internal TaskbarSlotAnimation? SlotAnimation { get; set; }
	private readonly SKPaint _slotFade = new();

	private void DrawSlots(SKCanvas canvas, TaskbarScene scene, TaskbarArrangement layout, TaskbarPointer pointer,
		SKRect bar, float slotsLeft, DockSwell? swell, bool skipClock = false)
	{
		// Paint retired icons behind their neighbours. They have no live hit targets.
		if (SlotAnimation is { } transition)
		{
			for (int index = layout.Slots.Count; index < transition.Count; index++)
			{
				var exit = transition[index];
				if (exit.Scene is not { } oldScene || exit.Opacity <= 0f) continue;
				var oldBounds = SKRect.Create(slotsLeft + exit.X, bar.Top, exit.Width, bar.Height);
				DrawTransitionSlot(canvas, exit, oldBounds, oldScene, 1f);
			}
		}
		for (int index = 0; index < layout.Slots.Count; index++)
		{
			if (index == pointer.Dragged)
			{
				continue;
			}

			PlacedSlot placed = layout.Slots[index];
			if (skipClock && placed.Slot.Kind == TaskbarSlotKind.Clock)
			{
				continue;
			}
			float offset = pointer.Moved != null && pointer.Moved.TryGetValue(index, out float movedX)
				? movedX : swell?.Offsets[index] ?? placed.X;
			float left = slotsLeft + offset;
			float width = swell?.Widths[index] ?? placed.Slot.Width;
			var bounds = new SKRect(left, bar.Top, left + width, bar.Bottom);
			if (index == pointer.Hover && pointer.Dragged < 0 && swell is null)
			{
				DrawSlotHighlight(canvas, bounds, index == pointer.Pressed);
			}
			float scale = swell?.Scales[index] ?? 1f;
			if (SlotAnimation?[index] is { Opacity: < 1f } visual)
				DrawTransitionSlot(canvas, visual, bounds, scene, scale);
			else
				DrawSlot(canvas, placed.Slot, bounds, scene, scale);
		}

		// The dragged slot paints over its neighbours only once the drag supplies a position.
		int dragged = pointer.Dragged;
		if (dragged < 0 || dragged >= layout.Slots.Count || pointer.Moved is null || !pointer.Moved.TryGetValue(dragged, out float dragX))
		{
			return;
		}
		TaskbarSlot slot = layout.Slots[dragged].Slot;
		float dragLeft = slotsLeft + dragX;
		var dragBounds = new SKRect(dragLeft, bar.Top, dragLeft + slot.Width, bar.Bottom);
		if (pointer.PullsOff)
		{
			using var fade = new SKPaint { Color = SKColors.Black.WithAlpha(80) };
			canvas.SaveLayer(dragBounds, fade);
			DrawSlot(canvas, slot, dragBounds, scene, 1f);
			canvas.Restore();
			return;
		}
		DrawSlotHighlight(canvas, dragBounds, pressed: false);
		DrawSlot(canvas, slot, dragBounds, scene, 1f);
	}

	private void DrawTransitionSlot(SKCanvas canvas, TaskbarSlotVisual visual, SKRect bounds, TaskbarScene scene, float scale)
	{
		if (visual.Opacity <= 0f) return;
		using var restore = new CanvasState(canvas);
		_slotFade.Color = SKColors.White.WithAlpha((byte)MathF.Round(255f * visual.Opacity));
		var layer = bounds;
		layer.Top -= DockLift * (scale - 1f);
		canvas.SaveLayer(layer, _slotFade);
		canvas.Scale(visual.Scale, visual.Scale, bounds.MidX, bounds.MidY);
		DrawSlot(canvas, visual.Slot, bounds, scene, scale);
	}

	private void DrawSlot(SKCanvas canvas, TaskbarSlot slot, SKRect bounds, TaskbarScene scene, float scale)
	{
		// Dividers follow the bar edge. Other content stays upright on a vertical bar.
		if (slot.Kind is TaskbarSlotKind.Divider or TaskbarSlotKind.Desktop)
		{
			DrawDivider(canvas, bounds);
			return;
		}
		if (!IsVertical)
		{
			DrawSlotContent(canvas, slot, bounds, scene, scale);
			return;
		}

		using var restore = new CanvasState(canvas);
		float halfLift = scale > 1f ? DockLift * (scale - 1f) / 2f : 0f;
		canvas.Translate(bounds.MidX, bounds.MidY - halfLift);
		canvas.Concat(InverseEdgeTransform);
		var uprightBounds = SKRect.Create(-bounds.Height / 2f, -bounds.Width / 2f + halfLift, bounds.Height, bounds.Width);
		DrawSlotContent(canvas, slot, uprightBounds, scene, scale);
	}

	private void DrawSlotContent(SKCanvas canvas, TaskbarSlot slot, SKRect bounds, TaskbarScene scene, float scale)
	{
		switch (slot.Kind)
		{
			case TaskbarSlotKind.Start:
				DrawStartButton(canvas, bounds, scale);
				break;
			case TaskbarSlotKind.App:
				DrawAppSlot(canvas, bounds, scene.Apps[slot.Index], scene, scale);
				break;
			case TaskbarSlotKind.Extra when slot.Index == 0:
				DrawMedia(canvas, bounds, scene.Extras);
				break;
			case TaskbarSlotKind.Extra:
				DrawTimer(canvas, bounds, scene.Extras.Timer ?? string.Empty);
				break;
			case TaskbarSlotKind.Tray:
				DrawTrayIcon(canvas, bounds, scene.Tray[slot.Index]);
				break;
			case TaskbarSlotKind.TrayMore:
				IconPainter.DrawCenteredIcon(canvas, TrayChevron, bounds.MidX, bounds.MidY, 14f, SecondaryColor);
				break;
			case TaskbarSlotKind.AppsMore:
				DrawMoreDots(canvas, bounds);
				break;
			case TaskbarSlotKind.Quick:
				DrawQuickStatus(canvas, bounds, scene.Quick);
				break;
			case TaskbarSlotKind.Clock:
				DrawClock(canvas, bounds, scene.Now, scene.ShowClockSeconds);
				break;
			case TaskbarSlotKind.Input when scene.Input is { } input:
				DrawInputLanguage(canvas, bounds, input);
				break;
			case TaskbarSlotKind.Bell:
				DrawNotificationBell(canvas, bounds, scene.Quiet);
				break;
		}
	}

	// Windows 11's focus-assist glyph: an outline bell, with a moon inside when quiet.
	private void DrawNotificationBell(SKCanvas canvas, SKRect bounds, bool quiet)
	{
		float size = 16f;
		float x = bounds.MidX - size / 2f;
		float y = bounds.MidY - size / 2f - 0.5f;
		PrepareStatusStroke(PrimaryColor);
		_strokePaint.StrokeWidth = 1.4f;

		// Dome + gently flaring sides, closed by a horizontal lip; the clapper hangs below.
		using var builder = new SkiaSharp.SKPathBuilder();
		builder.MoveTo(x + 4.2f, y + 11.8f);
		builder.CubicTo(x + 5.0f, y + 11.0f, x + 5.6f, y + 9.6f, x + 5.6f, y + 8.2f);
		builder.CubicTo(x + 5.6f, y + 5.6f, x + 6.6f, y + 4.0f, x + 8.0f, y + 4.0f);
		builder.CubicTo(x + 9.4f, y + 4.0f, x + 10.4f, y + 5.6f, x + 10.4f, y + 8.2f);
		builder.CubicTo(x + 10.4f, y + 9.6f, x + 11.0f, y + 11.0f, x + 11.8f, y + 11.8f);
		builder.LineTo(x + 4.2f, y + 11.8f);
		builder.MoveTo(x + 6.8f, y + 13.4f);
		builder.CubicTo(x + 7.1f, y + 13.8f, x + 7.5f, y + 14.0f, x + 8.0f, y + 14.0f);
		builder.CubicTo(x + 8.5f, y + 14.0f, x + 8.9f, y + 13.8f, x + 9.2f, y + 13.4f);
		using SkiaSharp.SKPath bell = builder.Detach();
		canvas.DrawPath(bell, _strokePaint);

		if (!quiet)
		{
			return;
		}
		// A slim crescent tucked into the bell body, like Windows' do-not-disturb glyph.
		using var fullMoon = new SkiaSharp.SKPathBuilder();
		fullMoon.AddCircle(x + 8.0f, y + 7.4f, 1.9f);
		using var cutout = new SkiaSharp.SKPathBuilder();
		cutout.AddCircle(x + 8.8f, y + 7.1f, 1.55f);
		using SkiaSharp.SKPath fullMoonPath = fullMoon.Detach();
		using SkiaSharp.SKPath cutoutPath = cutout.Detach();
		using SkiaSharp.SKPath? crescent = fullMoonPath.Op(cutoutPath, SkiaSharp.SKPathOp.Difference);
		if (crescent is not null)
		{
			canvas.DrawPath(crescent, Fill(PrimaryColor));
		}
	}

	private void DrawSlotHighlight(SKCanvas canvas, SKRect bounds, bool pressed)
	{
		var paint = Fill(ContrastColor.WithAlpha((byte)(pressed ? 18 : 30)));
		var highlight = new SKRect(bounds.Left + 1f, bounds.Top + 6f, bounds.Right - 1f, bounds.Bottom - 6f);
		canvas.DrawRoundRect(highlight, 10f, 10f, paint);
	}

	private void DrawStartButton(SKCanvas canvas, SKRect bounds, float scale)
	{
		if (scale > 1f)
		{
			canvas.Save();
			canvas.Scale(scale, scale, bounds.MidX, bounds.MidY + 8.8f);
		}
		const float tile = 8f;
		const float gap = 1.6f;
		float left = bounds.MidX - tile - gap / 2f;
		float top = bounds.MidY - tile - gap / 2f;
		var paint = Fill(PrimaryColor);
		for (int row = 0; row < 2; row++)
		{
			for (int column = 0; column < 2; column++)
			{
				float x = left + column * (tile + gap);
				float y = top + row * (tile + gap);
				canvas.DrawRoundRect(SKRect.Create(x, y, tile, tile), 1.4f, 1.4f, paint);
			}
		}
		if (scale > 1f)
		{
			canvas.Restore();
		}
	}

	private void DrawDivider(SKCanvas canvas, SKRect bounds)
	{
		_strokePaint.Color = ContrastColor.WithAlpha(42);
		_strokePaint.StrokeWidth = 1f;
		canvas.DrawLine(bounds.MidX, bounds.MidY - 11f, bounds.MidX, bounds.MidY + 11f, _strokePaint);
	}

	private void DrawMoreDots(SKCanvas canvas, SKRect bounds)
	{
		var paint = Fill(PrimaryColor);
		for (int dot = -1; dot <= 1; dot++)
		{
			canvas.DrawCircle(bounds.MidX + dot * 7f, bounds.MidY - 2f, 2f, paint);
		}
	}
}
