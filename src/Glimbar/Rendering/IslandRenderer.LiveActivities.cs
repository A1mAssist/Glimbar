using System;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Deck.Protocol;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private void DrawCallStatusRow(SKCanvas canvas, SKRect rect, float opacity, PanelContent content)
	{
		CallState call = content.Call;
		float micX = rect.Left + 20f;
		float midY = rect.MidY;
		DrawMicIcon(canvas, micX, midY, 9f, call.Muted, opacity);
		RegisterHit(IslandHit.MicToggle, SKRect.Create(rect.Left, rect.Top, 40f, rect.Height));
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		string elapsed = ActiveDurationTracker.FormatDuration(call.Elapsed);
		DrawText(canvas, elapsed, micX + 16f, midY + 5f, SKTextAlign.Left, _bodyFont, _textPaint);
		_textPaint.Color = (call.Muted ? _dangerRed : _successGreen).WithAlpha((byte)(204f * opacity));
		string status = (call.Muted ? GlimbarLocalization.Translate("muted") : GlimbarLocalization.Translate("live"));
		DrawText(canvas, status, rect.Right - 14f, midY + 4f, SKTextAlign.Right, _captionFont, _textPaint);
		if (call.Meeting.Length > 0)
		{
			float statusWidth = MeasureTextWidth(_captionFont, status);
			float meetingLeft = micX + 16f + MeasureTextWidth(_bodyFont, elapsed) + 10f;
			float meetingRight = rect.Right - 14f - statusWidth - 10f;
			_textPaint.Color = GetMutedTextColor(153, opacity);
			DrawText(canvas, EllipsizeText(call.Meeting, _captionFont, meetingRight - meetingLeft), meetingLeft, midY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
		}
	}

	private void DrawObsStatusRow(SKCanvas canvas, SKRect rect, float opacity, PanelContent content, double nowSeconds)
	{
		ObsState obsState = content.Obs;
		float dotX = rect.Left + 20f;
		float midY = rect.MidY;
		bool streaming = obsState.Streaming;
		double startedAt = (streaming ? obsState.StreamingSince : obsState.RecordingSince);
		float pulse = (ReduceMotion ? 1f : (0.7f + 0.3f * (float)Math.Abs(Math.Sin(nowSeconds * Math.PI))));
		_fillPaint.Color = _dangerRed.WithAlpha((byte)(255f * opacity * pulse));
		canvas.DrawCircle(dotX, midY, 5f, _fillPaint);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		string label = (streaming ? "LIVE" : "REC");
		DrawText(canvas, label, dotX + 12f, midY + 5f, SKTextAlign.Left, _bodyFont, _textPaint);
		string elapsed = ActiveDurationTracker.FormatDuration(TimeSpan.FromSeconds(Math.Max(0.0, nowSeconds - startedAt)));
		float labelWidth = MeasureTextWidth(_bodyFont, label);
		DrawText(canvas, elapsed, dotX + 12f + labelWidth + 8f, midY + 5f, SKTextAlign.Left, _bodyFont, _textPaint);
		if (obsState.Scene.Length > 0)
		{
			float sceneLeft = dotX + 12f + labelWidth + 8f + MeasureTextWidth(_bodyFont, elapsed) + 10f;
			_textPaint.Color = GetMutedTextColor(153, opacity);
			DrawText(canvas, EllipsizeText(obsState.Scene, _captionFont, rect.Right - 14f - sceneLeft), rect.Right - 14f, midY + 4f, SKTextAlign.Right, _captionFont, _textPaint);
		}
	}

	private void DrawDownloadStatusRow(SKCanvas canvas, SKRect rect, float opacity, PanelContent content, double nowSeconds)
	{
		if (content.Downloads.Count == 0) return;

		DownloadProgress download = content.Downloads[0];
		float iconX = rect.Left + 20f;
		float midY = rect.MidY;
		float textY = midY - 4f;
		DrawDownloadIcon(canvas, iconX, midY, 8f, opacity);
		string status = download.JustStarted ? ""
			: download.IsStalled ? GlimbarLocalization.Translate("stalled") : SystemStatsReader.FormatBytesPerSecond(download.BytesPerSecond);
		if (content.DownloadFraction is float fraction)
		{
			status = (FormatPercent(fraction) + "  " + status).TrimEnd();
		}
		_textPaint.Color = GetMutedTextColor(153, opacity);
		float statusWidth = MeasureTextWidth(_captionFont, status);
		DrawText(canvas, status, rect.Right - 14f, textY + 4f, SKTextAlign.Right, _captionFont, _textPaint);

		string title = content.Downloads.Count > 1 ? GlimbarLocalization.TranslateFormat("{0} files", content.Downloads.Count)
			: download.Name.Length > 0 ? download.Name : GlimbarLocalization.Translate("Downloading…");
		float titleLeft = iconX + 14f;
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		DrawText(canvas, EllipsizeText(title, _bodyFont, rect.Right - 22f - statusWidth - titleLeft), titleLeft, textY + 5f,
			SKTextAlign.Left, _bodyFont, _textPaint);
		SKRect track = new(titleLeft, midY + 7f, rect.Right - 14f, midY + 7f + 3f);
		DrawDownloadProgressBar(canvas, track, opacity, content.DownloadFraction, download.IsStalled, nowSeconds);
	}

	private void DrawDownloadProgressBar(SKCanvas canvas, SKRect bounds, float opacity, float? fraction, bool stalled, double nowSeconds)
	{
		AxisRect track = new() { Bounds = bounds, IsVertical = bounds.Height > bounds.Width };
		float length = MathF.Max(bounds.Width, bounds.Height);
		_fillPaint.Color = GetTrackBackgroundColor().WithAlpha((byte)(51f * opacity));
		canvas.DrawRoundRect(bounds, 1.5f, 1.5f, _fillPaint);
		_fillPaint.Color = GetAccentColor().WithAlpha((byte)(255f * opacity));
		if (fraction is float progress)
		{
			SmoothDownloadProgress(Math.Clamp(progress, 0f, 1f));
			float filled = MathF.Max(3f, length * _downloadProgress);
			canvas.DrawRoundRect(GetActivitySegmentBounds(0f, filled, ref track), 1.5f, 1.5f, _fillPaint);
			return;
		}

		_downloadProgress = 0f;
		if (stalled) return;

		float phase = ReduceMotion ? 0.5f : (float)(nowSeconds / 1.6f % 1.0);
		float segmentLength = length * 0.3f;
		float start = (length + segmentLength) * phase - segmentLength;
		canvas.Save();
		using (SKRoundRect clip = new(bounds, 1.5f))
		{
			canvas.ClipRoundRect(clip, SKClipOperation.Intersect, antialias: true);
		}
		canvas.DrawRoundRect(GetActivitySegmentBounds(start, segmentLength, ref track), 1.5f, 1.5f, _fillPaint);
		canvas.Restore();
		RequestAnimationFrameIfMotionEnabled("DrawDownloadBar");
	}

	private void SmoothDownloadProgress(float target)
	{
		if (ReduceMotion || target < _downloadProgress || target - _downloadProgress < 0.002f)
		{
			_downloadProgress = target;
			return;
		}
		_downloadProgress += (target - _downloadProgress) * (1f - MathF.Exp(-7f * _frameDeltaSeconds));
		RequestAnimationFrameIfMotionEnabled("FollowDownload");
	}

	private static string FormatPercent(float fraction)
	{
		return $"{(int)MathF.Round(Math.Clamp(fraction, 0f, 1f) * 100f)}%";
	}

	private void DrawDownloadIcon(SKCanvas canvas, float x, float y, float radius, float opacity)
	{
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Download, x, y, radius * 2.1f, GetAccentColor().WithAlpha((byte)(240f * opacity)));
	}

	private void DrawMicIcon(SKCanvas canvas, float x, float y, float radius, bool muted, float opacity)
	{
		IconPainter.DrawCenteredIcon(canvas, muted ? GlimbarIcon.MicOff : GlimbarIcon.Mic, x, y, radius * 2.1f, (muted ? _dangerRed : _successGreen).WithAlpha((byte)(240f * opacity)));
	}

	private void DrawExportStatusRow(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content)
	{
		if (content.Exports.Count == 0) return;

		ExportProgress export = content.Exports[0];
		float iconX = bounds.Left + 20f;
		float midY = bounds.MidY;
		DrawVideoStatusIcon(canvas, iconX, midY, 8f, opacity);
		string elapsed = GrowingFileMonitor.FormatDuration(export.Elapsed);
		string status = export.BytesPerSecond > 0.0 ? SystemStatsReader.FormatBytesPerSecond(export.BytesPerSecond) + "  " + elapsed : elapsed;
		_textPaint.Color = GetMutedTextColor(153, opacity);
		float statusWidth = MeasureTextWidth(_captionFont, status);
		DrawText(canvas, status, bounds.Right - 14f, midY + 4f, SKTextAlign.Right, _captionFont, _textPaint);
		string title = content.Exports.Count <= 1 ? export.Name : $"{content.Exports.Count} exports";
		float titleLeft = iconX + 14f;
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		string size = PartialFileMonitor.FormatBytes(export.Bytes);
		float sizeRight = bounds.Right - 22f - statusWidth;
		float titleWidth = sizeRight - MeasureTextWidth(_captionFont, size) - 8f - titleLeft;
		DrawText(canvas, EllipsizeText(title, _bodyFont, titleWidth), titleLeft, midY + 5f, SKTextAlign.Left, _bodyFont, _textPaint);
		_textPaint.Color = GetMutedTextColor(153, opacity);
		DrawText(canvas, size, sizeRight, midY + 4f, SKTextAlign.Right, _captionFont, _textPaint);
	}

	private void DrawVideoStatusIcon(SKCanvas canvas, float x, float y, float radius, float opacity)
	{
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Video, x, y, radius * 2.1f, GetAccentColor().WithAlpha((byte)(240f * opacity)));
	}

	private void DrawSideLiveActivity(SKCanvas canvas, SKRect bounds, float opacity, LiveActivity activity, PanelContent content, double nowSeconds)
	{
		float midX = bounds.MidX;
		float iconY = bounds.Top + bounds.Width / 2f;
		switch (activity)
		{
			case LiveActivity.Call:
				DrawMicIcon(canvas, midX, iconY, 8f, content.Call.Muted, opacity);
				RegisterHit(IslandHit.MicToggle, SKRect.Create(bounds.Left, bounds.Top, bounds.Width, bounds.Width));
				DrawStackedStatusValue(canvas, bounds, ActiveDurationTracker.FormatDuration(content.Call.Elapsed), opacity);
				break;
			case LiveActivity.Recording:
				{
					ObsState obsState = content.Obs;
					float pulse = (ReduceMotion ? 1f : (0.7f + 0.3f * (float)Math.Abs(Math.Sin(nowSeconds * Math.PI))));
					_fillPaint.Color = _dangerRed.WithAlpha((byte)(255f * opacity * pulse));
					canvas.DrawCircle(midX, iconY, 5f, _fillPaint);
					double startedAt = (obsState.Streaming ? obsState.StreamingSince : obsState.RecordingSince);
					DrawStackedStatusValue(canvas, bounds, ActiveDurationTracker.FormatDuration(TimeSpan.FromSeconds(Math.Max(0.0, nowSeconds - startedAt))), opacity);
					break;
				}
			case LiveActivity.Download:
				DrawDownloadIcon(canvas, midX, iconY, 8f, opacity);
				if (content.Downloads.Count != 0)
				{
					if (content.DownloadFraction is float fraction)
					{
						DrawStackedStatusValue(canvas, bounds, FormatPercent(fraction), opacity);
					}
					float top = content.DownloadFraction.HasValue ? bounds.MidY + 14f : bounds.Top + bounds.Width;
					DrawDownloadProgressBar(canvas, new SKRect(midX - 1.5f, top, midX + 1.5f, bounds.Bottom - 14f), opacity, content.DownloadFraction, content.Downloads[0].IsStalled, nowSeconds);
				}
				break;
			case LiveActivity.Export:
				DrawVideoStatusIcon(canvas, midX, iconY, 8f, opacity);
				break;
			case LiveActivity.Agent:
				{
					AgentSession? agent = content.Agents.Lead;
					if (agent is not null)
					{
						DrawAgentAvatar(canvas, SKRect.Create(midX - 8f, iconY - 8f, 16f, 16f), agent, false, opacity, false, content.Agents.Now, true);
					}
					break;
				}
			default:
				if (content.Timer.IsActive())
				{
					FocusTimer timer = content.Timer;
					DrawCircularTimerProgress(canvas, midX, iconY, 8f, timer.GetProgress(content.TimerNow), opacity, timer.Phase == TimerPhase.Break);
					DrawStackedStatusValue(canvas, bounds, FocusTimer.FormatDuration(timer.GetRemaining(content.TimerNow)), opacity);
				}
				break;
		}
	}

	private void DrawStackedStatusValue(SKCanvas canvas, SKRect bounds, string value, float opacity)
	{
		int separator = value.LastIndexOf(':');
		string primary = separator > 0 ? value[..separator] : value;
		string secondary = separator > 0 ? value[(separator + 1)..] : "";
		float baseline = bounds.MidY + 4f;
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		DrawText(canvas, primary, bounds.MidX, baseline - 2f, SKTextAlign.Center, _monoCaptionFont, _textPaint);
		if (secondary.Length != 0)
		{
			_textPaint.Color = GetMutedTextColor(153, opacity);
			DrawText(canvas, secondary, bounds.MidX, baseline + 13f, SKTextAlign.Center, _monoCaptionFont, _textPaint);
		}
	}

	internal static SKRect GetActivitySegmentBounds(float start, float length, ref AxisRect track)
	{
		SKRect bounds = track.Bounds;
		return track.IsVertical
			? SKRect.Create(bounds.Left, bounds.Top + start, bounds.Width, length)
			: SKRect.Create(bounds.Left + start, bounds.Top, length, bounds.Height);
	}
}
