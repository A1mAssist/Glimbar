using System;
using System.Collections.Generic;
using Glimbar.Core.Formatting;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private void DrawGamesWidget(SKCanvas canvas, SKRect bounds, float opacity, WidgetExtras extras)
	{
		AppTimeLog? usage = extras.Screen;
		float left = bounds.Left + 12f;
		float right = bounds.Right - 12f;
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Gamepad, right - 7f, bounds.Top + 15f, 14f, GetMutedTextColor(153, opacity));
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		DrawText(canvas, global::Glimbar.Core.Formatting.AppTimeLog.FormatDuration(usage?.GameTotal ?? TimeSpan.Zero), left, bounds.Top + 31f, SKTextAlign.Left, _largeTitleFont, _textPaint);
		IReadOnlyList<AppTimeEntry> topGames = usage?.GetTopGamesByTime(2) ?? Array.Empty<AppTimeEntry>();
		if (topGames.Count == 0)
		{
			_textPaint.Color = GetMutedTextColor(153, opacity);
			DrawText(canvas, EllipsizeText(GlimbarLocalization.Translate("No games yet today"), _captionFont, right - left), left, bounds.Bottom - 12f, SKTextAlign.Left, _captionFont, _textPaint);
			return;
		}
		for (int rank = 0; rank < topGames.Count; rank++)
		{
			DrawAppTimeEntry(canvas, left, right, bounds.Bottom - 26f + (float)rank * 15f, topGames[rank], rank, opacity, false);
		}
	}

	private void DrawAppTimeWidget(SKCanvas canvas, SKRect bounds, float opacity, WidgetExtras extras)
	{
		AppTimeLog? usage = extras.Screen;
		float left = bounds.Left + 12f;
		float right = bounds.Right - 12f;
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Monitor, right - 7f, bounds.Top + 15f, 14f, GetMutedTextColor(153, opacity));
		TimeSpan totalTime = usage?.Total ?? TimeSpan.Zero;
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		DrawText(canvas, global::Glimbar.Core.Formatting.AppTimeLog.FormatDuration(totalTime), left, bounds.Top + 31f, SKTextAlign.Left, _largeTitleFont, _textPaint);
		IReadOnlyList<AppTimeEntry> topApps = usage?.GetTopAppsByTime(AppTimeBarAlphas.Length) ?? Array.Empty<AppTimeEntry>();
		if (topApps.Count == 0 || totalTime <= TimeSpan.Zero)
		{
			_textPaint.Color = GetMutedTextColor(153, opacity);
			DrawText(canvas, EllipsizeText(GlimbarLocalization.Translate("Counting from now"), _captionFont, right - left), left, bounds.Bottom - 12f, SKTextAlign.Left, _captionFont, _textPaint);
			return;
		}
		SKRect track = new SKRect(left, bounds.Top + 39f, right, bounds.Top + 43f);
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)(38f * opacity));
		canvas.DrawRoundRect(new SKRoundRect(track, 2f), _fillPaint);
		float segmentLeft = track.Left;
		canvas.Save();
		canvas.ClipRoundRect(new SKRoundRect(track, 2f), SKClipOperation.Intersect, antialias: true);
		for (int rank = 0; rank < topApps.Count; rank++)
		{
			float segmentWidth = track.Width * (float)(topApps[rank].Time / totalTime);
			_fillPaint.Color = GetForegroundColor().WithAlpha((byte)((float)(int)AppTimeBarAlphas[rank] * opacity));
			canvas.DrawRect(segmentLeft, track.Top, segmentWidth, track.Height, _fillPaint);
			segmentLeft += segmentWidth;
		}
		canvas.Restore();
		DrawAppTimeEntry(canvas, left, right, bounds.Bottom - 10f, topApps[0], 0, opacity, true);
	}

	private void DrawAppTimeEntry(SKCanvas canvas, float left, float right, float baseline, AppTimeEntry entry, int index, float opacity, bool showMarker)
	{
		string duration = global::Glimbar.Core.Formatting.AppTimeLog.FormatDuration(entry.Time);
		float labelLeft = left;
		if (showMarker)
		{
			_fillPaint.Color = GetForegroundColor().WithAlpha((byte)((float)(int)AppTimeBarAlphas[index % AppTimeBarAlphas.Length] * opacity));
			canvas.DrawCircle(left + 3f, baseline - 4f, 3f, _fillPaint);
			labelLeft += 10f;
		}
		_textPaint.Color = GetMutedTextColor(176, opacity);
		DrawText(canvas, duration, right, baseline, SKTextAlign.Right, _captionFont, _textPaint);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
		DrawText(canvas, EllipsizeText(entry.App, _captionFont, right - MeasureTextWidth(_captionFont, duration) - 8f - labelLeft), labelLeft, baseline, SKTextAlign.Left, _captionFont, _textPaint);
	}
}
