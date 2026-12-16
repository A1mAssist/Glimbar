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
			if (index == pointer.Dragged || index == pointer.DraggedTraySlot)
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
			if (pointer.TrayHideTarget && placed.Slot.Kind == TaskbarSlotKind.TrayMore)
			{
				DrawSlotHighlight(canvas, bounds, pressed: true);
			}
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
		if (pointer.TrayInsertX is float insertX)
		{
			float marker = slotsLeft + insertX;
			var paint = Fill(Theme.Accent);
			canvas.DrawRoundRect(SKRect.Create(marker - 1.25f, bar.Top + 9f, 2.5f, bar.Height - 18f), 1.25f, 1.25f, paint);
		}
	}

	private void DrawDraggedAppSlot(SKCanvas canvas, TaskbarScene scene, TaskbarArrangement layout,
		TaskbarPointer pointer, SKRect bar, float slotsLeft)
	{
		int dragged = pointer.Dragged;
		if (dragged < 0 || dragged >= layout.Slots.Count || pointer.Moved is null || !pointer.Moved.TryGetValue(dragged, out float dragX))
		{
			return;
		}
		TaskbarSlot slot = layout.Slots[dragged].Slot;
		float dragLeft = slotsLeft + dragX;
		var dragBounds = new SKRect(dragLeft, bar.Top, dragLeft + slot.Width, bar.Bottom);
		float scale = Math.Clamp(pointer.DraggedScale, 1f, 1.75f);
		if (pointer.PullsOff)
		{
			using var fade = new SKPaint { Color = SKColors.Black.WithAlpha(80) };
			canvas.SaveLayer(SKRect.Inflate(dragBounds, 24f, 24f), fade);
			DrawSlot(canvas, slot, dragBounds, scene, scale);
			canvas.Restore();
			return;
		}
		DrawDraggedAppHighlight(canvas, dragBounds, scale);
		DrawSlot(canvas, slot, dragBounds, scene, scale);
	}

	private void DrawDraggedAppHighlight(SKCanvas canvas, SKRect bounds, float scale)
	{
		float opacity = Math.Clamp((scale - 1f) * 5f, 0f, 1f);
		if (opacity <= 0.001f)
		{
			return;
		}
		using var restore = new CanvasState(canvas);
		SKRect plateBounds = bounds;
		if (IsVertical)
		{
			float halfLift = scale > 1f ? DockLift * (scale - 1f) / 2f : 0f;
			canvas.Translate(bounds.MidX, bounds.MidY - halfLift);
			canvas.Concat(InverseEdgeTransform);
			plateBounds = SKRect.Create(-bounds.Height / 2f, -bounds.Width / 2f + halfLift, bounds.Height, bounds.Width);
		}
		float grow = 24f * (scale - 1f);
		var plate = SKRect.Create(plateBounds.Left + 1f, plateBounds.Top + 6f - grow,
			plateBounds.Width - 2f, plateBounds.Height - 12f + grow);
		var paint = Fill(ContrastColor.WithAlpha((byte)MathF.Round(30f * opacity)));
		canvas.DrawRoundRect(plate, 10f, 10f, paint);
	}

	private void DrawTrayDragGhost(SKCanvas canvas, TaskbarScene scene, TaskbarPointer pointer)
	{
		if (pointer.DraggedTrayKey is not { Length: > 0 } key) return;
		TrayIconState? tray = null;
		for (int index = 0; index < scene.Tray.Count; index++)
			if (scene.Tray[index].Id == key) { tray = scene.Tray[index]; break; }
		if (tray?.Icon is null) return;
		SKPoint point = pointer.DragPoint;
		var tile = SKRect.Create(point.X - 15f, point.Y - 15f, 30f, 30f);
		SKColor background = Theme.Glass ? Theme.Pill.WithAlpha(225) : Theme.Pill.WithAlpha(238);
		canvas.DrawRoundRect(tile, 7f, 7f, Fill(background.WithAlpha(60)));
		canvas.DrawRoundRect(SKRect.Inflate(tile, -1f, -1f), 6f, 6f, Fill(background));
		PrepareStatusStroke(s_lightSurface ? new SKColor(0, 0, 0, 48) : new SKColor(255, 255, 255, 54));
		_strokePaint.StrokeWidth = 1f;
		canvas.DrawRoundRect(SKRect.Inflate(tile, -1f, -1f), 6f, 6f, _strokePaint);
		DrawTrayIcon(canvas, tile, tray);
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

	// Windows 11's native focus-assist glyph, pre-extracted from Segoe Fluent
	// Icons into SegoeFluentGlyphPaths so no DirectWrite call happens at runtime.
	private void DrawNotificationBell(SKCanvas canvas, SKRect bounds, bool quiet)
	{
		using SKPath? bell = SegoeFluentGlyphPaths.TryGetRinger();
		if (bell is null)
		{
			return;
		}
		SKRect bellBounds = bell.Bounds;
		float scale = 14f / MathF.Max(bellBounds.Width, bellBounds.Height);
		canvas.Save();
		canvas.Translate(bounds.MidX - bellBounds.MidX * scale, bounds.MidY - bellBounds.MidY * scale);
		canvas.Scale(scale);
		var paint = Fill(PrimaryColor);
		canvas.DrawPath(bell, paint);
		if (quiet)
		{
			using SKPath? moon = SegoeFluentGlyphPaths.TryGetMoon();
			if (moon is not null)
			{
				SKRect moonBounds = moon.Bounds;
				float moonScale = 0.62f;
				canvas.Save();
				canvas.Translate((bellBounds.MidX - moonBounds.MidX * moonScale) + 0.4f,
					(bellBounds.Top + bellBounds.Height * 0.48f) - moonBounds.MidY * moonScale);
				canvas.Scale(moonScale);
				canvas.DrawPath(moon, paint);
				canvas.Restore();
			}
		}
		canvas.Restore();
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
