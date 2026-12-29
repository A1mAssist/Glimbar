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
	internal int ToastCount { get; set; }
	internal bool FreshToast { get; set; }
	private SKPath? _bellGlyphPath;
	private SKPath? _quietGlyphPath;
	private SKPaint? _dragFadePaint;

	private void DrawSlots(SKCanvas canvas, TaskbarScene scene, TaskbarArrangement layout, TaskbarPointer pointer,
		SKRect bar, float slotsLeft, DockSwell? swell, bool cacheStatic = false)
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
			if (cacheStatic && (_attentionClock is null ? placed.Slot.Kind == TaskbarSlotKind.Clock : _liveSlots[index]))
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
			_dragFadePaint ??= new SKPaint();
			_dragFadePaint.Color = SKColors.Black.WithAlpha(80);
			canvas.SaveLayer(SKRect.Inflate(dragBounds, 24f, 24f), _dragFadePaint);
			DrawSlot(canvas, slot, dragBounds, scene, scale);
			canvas.Restore();
			return;
		}
		DrawSlot(canvas, slot, dragBounds, scene, scale);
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
		PrepareStatusStroke(_lightSurface ? new SKColor(0, 0, 0, 48) : new SKColor(255, 255, 255, 54));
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
				DrawGridButton(canvas, bounds, scale, count: 2, tile: Edge == IslandSide.Top ? 6.8f : 8f, gap: 1.6f, radius: 1.4f);
				break;
			case TaskbarSlotKind.Launchpad:
				DrawGridButton(canvas, bounds, scale, count: 3, tile: 4f, gap: 2.5f, radius: 2f);
				break;
			case TaskbarSlotKind.App:
				DrawAppSlot(canvas, bounds, scene.Apps[slot.Index], scene, scale);
				break;
			case TaskbarSlotKind.Extra when slot.Index == 0:
				DrawMedia(canvas, bounds, scene.Extras);
				break;
			case TaskbarSlotKind.Extra:
				DrawTimer(canvas, bounds, scene.Extras.Timer ?? string.Empty, scene.Extras.TimerPaused);
				break;
			case TaskbarSlotKind.Tray:
				DrawTrayIcon(canvas, bounds, scene.Tray[slot.Index], scale);
				break;
			case TaskbarSlotKind.TrayMore when CompactDock && Edge != IslandSide.Top:
			{
				using var restore = new CanvasState(canvas);
				canvas.Scale(1.2f * scale, 1.2f * scale, bounds.MidX, bounds.MidY);
				DrawControlCenter(canvas, bounds.MidX, bounds.MidY);
				break;
			}
			case TaskbarSlotKind.TrayMore:
				bool top = Edge == IslandSide.Top;
				IconPainter.DrawCenteredIconRotated(canvas, TrayChevron, bounds.MidX, bounds.MidY,
					(top ? 16f : 14f) * scale, top ? StatusColor : SecondaryColor, TrayChevronAngleDegrees);
				break;
			case TaskbarSlotKind.AppsMore:
				DrawMoreDots(canvas, bounds);
				break;
			case TaskbarSlotKind.Quick:
				DrawQuickSlot(canvas, bounds, scene.Quick, slot.Width);
				break;
			case TaskbarSlotKind.Clock:
				DrawClock(canvas, bounds, scene.Now, scene.ShowClockSeconds, scale);
				break;
			case TaskbarSlotKind.Input when scene.Input is { } input:
				DrawInputLanguage(canvas, bounds, input, scale);
				break;
			case TaskbarSlotKind.Bell:
				if (Edge == IslandSide.Top || ToastCount <= 0)
				{
					DrawNotificationBell(canvas, bounds, scene.Quiet, scale);
					break;
				}
				string label = ToastCount > 99 ? "99+" : ToastCount.ToString();
				float width = MathF.Max(14f, MeasureText(label, _badgeFont) + 6f);
				// The taskbar's fixed-width slot only fits one digit beside the bell.
				bool stacked = ToastCount > 9;
				float x = stacked ? bounds.MidX : bounds.Right - width / 2;
				float y = bounds.MidY - (10f + 8f * (scale - 1f));
				bounds.Offset(stacked ? 0f : -4f, stacked ? 6f : 2f);
				DrawNotificationBell(canvas, bounds, scene.Quiet, scale);
				var box = SKRect.Create(x - width / 2, y - 7f, width, 14f);
				var ink = PrimaryColor;
				if (FreshToast) canvas.DrawRoundRect(box, 7f, 7f, Fill(ink));
				else
				{
					PrepareStatusStroke(ink);
					_strokePaint.StrokeWidth = 1f;
					canvas.DrawRoundRect(SKRect.Inflate(box, -.5f, -.5f), 6.5f, 6.5f, _strokePaint);
				}
				DrawText(canvas, label, x, y + _badgeFont.Size * .36f, _badgeFont, FreshToast ? BadgeSurface : ink);
				break;
		}
	}

	// Windows 11's native ringer and quiet-hours glyphs, pre-extracted from Segoe Fluent
	// Icons into SegoeFluentGlyphPaths so no DirectWrite call happens at runtime.
	private void DrawNotificationBell(SKCanvas canvas, SKRect bounds, bool quiet, float magnification = 1f)
	{
		float zoom = MathF.Max(1f, magnification);
		if (quiet)
		{
			SKPath? quietHours = _quietGlyphPath ??= SegoeFluentGlyphPaths.TryGetQuietHours();
			if (quietHours is null)
			{
				return;
			}
			DrawBellGlyph(canvas, quietHours, bounds, 16f * zoom);
			return;
		}
		SKPath? bell = _bellGlyphPath ??= SegoeFluentGlyphPaths.TryGetRinger();
		if (bell is not null)
		{
			DrawBellGlyph(canvas, bell, bounds, 14f * zoom, dot: Edge == IslandSide.Top && FreshToast && ToastCount > 0);
		}
	}

	private void DrawBellGlyph(SKCanvas canvas, SKPath glyph, SKRect bounds, float size, bool dot = false)
	{
		SKRect glyphBounds = glyph.Bounds;
		float scale = size / MathF.Max(glyphBounds.Width, glyphBounds.Height);
		canvas.Save();
		if (dot)
		{
			// Leave real glass between the dot and the bell, including over the hover highlight.
			float x = bounds.MidX + 5f, y = bounds.MidY - 5f;
			canvas.DrawCircle(x, y, 2.25f, Fill(StatusColor));
			_statusClip ??= new SKRoundRect();
			_statusClip.SetOval(SKRect.Create(x - 3.5f, y - 3.5f, 7f, 7f));
			canvas.ClipRoundRect(_statusClip, SKClipOperation.Difference, antialias: true);
		}
		canvas.Translate(bounds.MidX - glyphBounds.MidX * scale, bounds.MidY - glyphBounds.MidY * scale);
		canvas.Scale(scale);
		// Both Fluent outlines have 1.5-unit stems before scaling to the menu.
		if (Edge == IslandSide.Top)
		{
			PrepareStatusStroke(StatusColor);
			_strokePaint.Style = SKPaintStyle.StrokeAndFill;
			_strokePaint.StrokeWidth = StatusStroke / scale - 1.5f;
			canvas.DrawPath(glyph, _strokePaint);
			_strokePaint.Style = SKPaintStyle.Stroke;
		}
		else canvas.DrawPath(glyph, Fill(PrimaryColor));
		canvas.Restore();
	}

	private void DrawSlotHighlight(SKCanvas canvas, SKRect bounds, bool pressed)
	{
		DrawSlotHighlight(canvas, SKRect.Inflate(bounds, -1f, -6f), (byte)(pressed ? 18 : 30));
	}

	private void DrawSlotHighlight(SKCanvas canvas, SKRect highlight, byte opacity) =>
		canvas.DrawRoundRect(highlight, 10f, 10f, Fill(ContrastColor.WithAlpha(opacity)));

	private void DrawGridButton(SKCanvas canvas, SKRect bounds, float scale, int count, float tile, float gap, float radius)
	{
		tile *= IconScale;
		gap *= IconScale;
		radius *= IconScale;
		float halfSize = (count * tile + (count - 1) * gap) / 2f;
		if (scale > 1f)
		{
			canvas.Save();
			canvas.Scale(scale, scale, bounds.MidX, bounds.MidY + halfSize);
		}
		float left = bounds.MidX - halfSize;
		float top = bounds.MidY - halfSize;
		var paint = Fill(PrimaryColor);
		for (int row = 0; row < count; row++)
		{
			for (int column = 0; column < count; column++)
			{
				float x = left + column * (tile + gap);
				float y = top + row * (tile + gap);
				canvas.DrawRoundRect(SKRect.Create(x, y, tile, tile), radius, radius, paint);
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
		_strokePaint.StrokeCap = SKStrokeCap.Butt;
		canvas.DrawLine(bounds.MidX, bounds.MidY - 11f, bounds.MidX, bounds.MidY + 11f, _strokePaint);
	}

	private void DrawMoreDots(SKCanvas canvas, SKRect bounds)
	{
		var paint = Fill(PrimaryColor);
		for (int dot = -1; dot <= 1; dot++)
		{
			canvas.DrawCircle(bounds.MidX + dot * 7f * IconScale, bounds.MidY - 2f, 2f * IconScale, paint);
		}
	}
}
