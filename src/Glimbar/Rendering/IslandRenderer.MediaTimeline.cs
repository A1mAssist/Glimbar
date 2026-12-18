using System;
using System.Globalization;
using Glimbar.Scene;
using Glimbar.Core.Media.Lyrics;
using SkiaSharp;
using Glimbar.Services.Integrations;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private struct TimelineLabel
	{
		private long _second;
		private string? _label;
		private CultureInfo? _culture;

		public string Format(TimeSpan value, bool remaining = false)
		{
			long second = Math.Max(0, value.Ticks / TimeSpan.TicksPerSecond);
			var culture = CultureInfo.CurrentCulture;
			if (_label == null || _second != second || !ReferenceEquals(_culture, culture) || !culture.IsReadOnly)
			{
				string text = LyricMediaTimeline.FormatTime(value);
				_label = remaining ? "-" + text : text;
				_second = second;
				_culture = culture;
			}
			return _label;
		}
	}

	private TimelineLabel _elapsedLabel, _remainingLabel, _previewLabel;

	internal void DrawMediaTimeline(SKCanvas canvas, SKRect bounds, MediaSnapshot media, DateTimeOffset now, float opacity, SKPoint? pointer)
	{
		float left = bounds.Left + 22f;
		float width = bounds.Width - 44f;
		float centerY = bounds.Top + 126f;
		SKRect track = new SKRect(left, centerY - 8f, left + width, centerY + 7f);
		RegisterHit(IslandHit.Progress, track);
		LyricMediaTimeline timeline = media.Timeline;
		bool dragging = PressedHit.Kind == IslandHit.Progress && pointer.HasValue;
		bool active = dragging || IsPointInRect(pointer, track);
		float hover = GetHitAlpha(IslandHit.Progress, active);
		float hoverX = active && pointer is { } point ? point.X - left : -1f;
		TimeSpan position = timeline.GetPosition(now);
		float progress = dragging ? Math.Clamp(hoverX / width, 0f, 1f) : (timeline.HasDuration ? (float)Math.Clamp(position / timeline.Duration, 0.0, 1.0) : 0f);
		float head = left + width * progress;
		SKColor color = _albumAccentColor.WithAlpha((byte)(255f * opacity));
		float seconds = (ReduceMotion ? 0f : ((float)_animationClock));
		BarFrame frame = new BarFrame(canvas, left, width, centerY, progress, head, color, seconds, hover, hoverX, opacity);
		switch (LyricStyleCatalog.NormalizeStyle(ProgressBarStyle))
		{
			case "pixels": DrawPixelProgress(frame); break;
			case "comet": DrawCometProgress(frame, media.IsPlaying); break;
			case "shape": DrawShapeProgress(frame, media.Title); break;
			case "simple": DrawSimpleProgress(frame); break;
			case "hearts": DrawHeartProgress(frame); break;
			default: DrawWaveProgress(frame); break;
		}
		_textPaint.Color = GetMutedTextColor(160, opacity);
		TimeSpan elapsed = ((dragging && timeline.HasDuration) ? (timeline.Duration * progress) : position);
		DrawText(canvas, _elapsedLabel.Format(elapsed), left, bounds.Top + 153f, SKTextAlign.Left, _monoCaptionFont, _textPaint);
		if (timeline.HasDuration)
		{
			DrawText(canvas, _remainingLabel.Format(timeline.Duration - elapsed, remaining: true), left + width, bounds.Top + 153f, SKTextAlign.Right, _monoCaptionFont, _textPaint);
		}
		if (hover > 0.01f && hoverX >= 0f && timeline.HasDuration)
		{
			float previewX = left + Math.Clamp(hoverX, 0f, width);
			DrawSeekTooltip(canvas, _previewLabel.Format(timeline.Duration * Math.Clamp(hoverX / width, 0f, 1f)), previewX, centerY - 9f, hover * opacity);
		}
	}

	internal void DrawRoundedBar(SKCanvas canvas, float x, float y, float width, float height, SKColor color)
	{
		_fillPaint.Color = color;
		_fillPaint.Shader = null;
		float radius = MathF.Min(width, height) / 2f;
		canvas.DrawRoundRect(SKRect.Create(x, y, width, height), radius, radius, _fillPaint);
	}

	private SKColor GetProgressTrackColor(byte alpha, float opacity)
	{
		return GetContrastColor().WithAlpha((byte)(alpha * opacity));
	}
}
