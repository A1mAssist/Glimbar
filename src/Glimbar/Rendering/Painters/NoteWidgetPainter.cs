using System;
using System.Collections.Generic;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed class NoteWidgetPainter(IIslandPaintContext context) : WidgetPainterBase(context)
{
	private (string? Note, float Width, List<string>? Lines) _noteLayout;

	internal void Draw(SKCanvas canvas, SKRect bounds, float opacity, WidgetExtras extras)
	{
		RegisterHit(IslandHit.NoteOpen, bounds);
		float left = bounds.Left + 12f;
		float width = bounds.Right - 12f - left;
		if (_noteLayout.Note != extras.Note || _noteLayout.Width != width)
		{
			var text = extras.Note.AsSpan().Trim();
			_noteLayout = (extras.Note, width, text.IsEmpty ? null : WrapNoteLines(text.ToString(), width));
		}
		if (_noteLayout.Lines is not { } lines)
		{
			DrawWidgetEmptyState(canvas, bounds, GlimbarIcon.Pencil, GlimbarLocalization.Translate("Click to write a note"), opacity);
			return;
		}
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Pencil, left + 5f, bounds.Top + 15f, 11f, GetMutedTextColor(176, opacity));
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
		for (int index = 0; index < lines.Count; index++)
		{
			DrawText(canvas, lines[index], (index == 0) ? (left + 16f) : left, bounds.Top + 19f + (float)index * 16f,
				SKTextAlign.Left, _captionFont, _textPaint);
		}
	}

	private List<string> WrapNoteLines(string note, float maxWidth)
	{
		List<string> lines = new();
		Queue<string> queue = new(note.Replace("\r", "").Replace('\n', ' ').Split(' ', System.StringSplitOptions.RemoveEmptyEntries));
		while (queue.Count > 0 && lines.Count < 3)
		{
			float lineWidth = ((lines.Count == 0) ? (maxWidth - 16f) : maxWidth);
			string word = queue.Dequeue();
			while (queue.Count > 0 && MeasureTextWidth(_captionFont, word + " " + queue.Peek()) <= lineWidth)
			{
				word = word + " " + queue.Dequeue();
			}
			if (lines.Count == 2 && queue.Count > 0)
			{
				word = word + " " + string.Join(' ', queue);
			}
			lines.Add(EllipsizeText(word, _captionFont, lineWidth));
		}
		return lines;
	}

	internal override void ResetCaches(bool releaseSurfaces)
	{
		_noteLayout = default;
	}
}
