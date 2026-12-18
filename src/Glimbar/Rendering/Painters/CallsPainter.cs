using System;
using System.Collections.Generic;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed partial class CallsPainter(IIslandPaintContext context, ControlsPainter controls) : IslandPainterBase(context)
{
	private readonly ControlsPainter _controls = controls;
	private float _micLevel;
	private float _outputLevel;
	private SKImage? _cameraFrameImage;
	private long _cameraFrameId = -1L;

	internal void DrawCallPanel(SKCanvas canvas, SKRect rect, float opacity, PanelContent content)
	{
		SKRect panel = new SKRect(rect.Left + 16f, rect.Top + 28f, rect.Right - 16f, rect.Bottom - 12f);
		CallState call = content.Call;
		SKPoint? pointer = GetPanelPointer();
		_micLevel = SmoothAudioLevel(_micLevel, call.Muted ? 0f : call.MicLevel);
		_outputLevel = SmoothAudioLevel(_outputLevel, call.SpeakerLevel);
		if (call.InCall || call.MicTest || call.MicLevel > 0.003f || call.SpeakerLevel > 0.003f || _micLevel > 0.003f || _outputLevel > 0.003f)
		{
			RequestAnimationFrameIfMotionEnabled("DrawCall");
		}
		SKRect mediaBounds = new SKRect(panel.Left, panel.Top, panel.Left + 128f, panel.Bottom);
		if (content.CallPreview)
		{
			DrawCallPreview(canvas, mediaBounds, call, opacity, content, pointer);
		}
		else
		{
			DrawCallMicButton(canvas, mediaBounds, call, opacity, pointer);
		}
		float detailsLeft = mediaBounds.Right + 14f;
		if (content.Picker.Kind != DevicePickerKind.None)
		{
			_controls.DrawDevicePicker(canvas, new SKRect(detailsLeft, panel.Top, panel.Right, panel.Bottom), content.Picker, opacity);
			return;
		}
		SKRect details = new SKRect(detailsLeft, panel.Top, panel.Right, panel.Bottom);
		if (call.InCall)
		{
			DrawCallStatusLine(canvas, details, call, opacity);
		}
		else
		{
			if (FindUpcomingOrActiveMeeting(content.Events) is { } nextMeeting)
			{
				DrawCalendarEventRow(canvas, details, nextMeeting.Meeting, nextMeeting.Index, opacity, pointer);
			}
			else
			{
				_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
				DrawText(canvas, GlimbarLocalization.Translate("Ready for calls"), detailsLeft, panel.Top + 14f, SKTextAlign.Left, _bodyFont, _textPaint);
				_textPaint.Color = GetMutedTextColor(153, opacity);
				DrawText(canvas, EllipsizeText(GlimbarLocalization.Translate("Test your mic and speaker before you join."), _captionFont, details.Width), detailsLeft, panel.Top + 31f, SKTextAlign.Left, _captionFont, _textPaint);
			}
		}
		SKRect outputRow = SKRect.Create(detailsLeft, panel.Top + 44f, details.Width, 27f);
		_controls.DrawAudioDeviceRow(canvas, outputRow, GlimbarIcon.Headphones, (content.OutputName.Length > 0) ? content.OutputName : GlimbarLocalization.Translate("Speaker"), _outputLevel, IslandPaintColors.WorkingCyan, IslandHit.CallOutput, IslandHit.CallTestSound, GlimbarLocalization.Translate("Test"), false, opacity, pointer);
		SKRect inputRow = SKRect.Create(detailsLeft, outputRow.Bottom + 6f, details.Width, 27f);
		_controls.DrawAudioDeviceRow(canvas, inputRow, call.Muted ? GlimbarIcon.MicOff : GlimbarIcon.Mic, (content.InputName.Length > 0) ? content.InputName : GlimbarLocalization.Translate("Microphone"), _micLevel, _liveGreen, IslandHit.CallInput, IslandHit.CallTestMic, call.MicTest ? GlimbarLocalization.Translate("Listening") : GlimbarLocalization.Translate("Test"), call.MicTest, opacity, pointer);
		float actionY = panel.Bottom - 13f;
		DrawCallActionButton(canvas, detailsLeft, actionY, GlimbarIcon.Camera, content.CallPreview ? GlimbarLocalization.Translate("Camera on") : GlimbarLocalization.Translate("Check camera"), content.CallPreview ? new SKColor?(GetForegroundColor()) : ((SKColor?)null), IslandHit.CallPreview, opacity, pointer);
		if (call.MicTest)
		{
			_textPaint.Color = GetMutedTextColor(153, opacity);
			DrawText(canvas, GlimbarLocalization.Translate("Say something"), panel.Right, actionY + 4f, SKTextAlign.Right, _captionFont, _textPaint);
		}
	}

	private float SmoothAudioLevel(float current, float target)
	{
		target = Math.Clamp(target, 0f, 1f);
		if (ReduceMotion)
		{
			return target;
		}
		if (!(target > current))
		{
			return MathF.Max(target, current - _frameDeltaSeconds * 1.6f);
		}
		return current + (target - current) * MathF.Min(1f, _frameDeltaSeconds * 30f);
	}

	private void DrawCallMicButton(SKCanvas canvas, SKRect rect, CallState call, float opacity, SKPoint? pointer)
	{
		SKPoint center = new SKPoint(rect.MidX, rect.Top + 50f);
		SKRect hitBounds = SKRect.Create(center.X - 32f - 6f, center.Y - 32f - 6f, 76f, 76f);
		float hover = GetHitAlpha(IslandHit.MicToggle, IsPointInRect(pointer, hitBounds));
		float press = GetHitScale(IslandHit.MicToggle, IsPressedHit(IslandHit.MicToggle, pointer, hitBounds));
		float micIntensity = MathF.Sqrt(_micLevel);
		if (!call.Muted && micIntensity > 0.02f)
		{
			for (int ring = 2; ring >= 0; ring--)
			{
				float ringRadius = 36f + (float)(ring + 1) * 6f * micIntensity;
				_fillPaint.Color = _liveGreen.WithAlpha((byte)((float)(48 - ring * 12) * micIntensity * opacity));
				canvas.DrawCircle(center, ringRadius, _fillPaint);
			}
		}
		float buttonRadius = 32f * (1f + 0.04f * hover - 0.06f * press);
		_fillPaint.Color = (call.Muted ? _dangerRed.WithAlpha((byte)(255f * opacity)) : GetContrastColor().WithAlpha((byte)((24f + 16f * hover) * opacity)));
		canvas.DrawCircle(center, buttonRadius, _fillPaint);
		if (!call.Muted && micIntensity > 0.02f)
		{
			_hairlineStrokePaint.StrokeWidth = 2f;
			_hairlineStrokePaint.Color = _liveGreen.WithAlpha((byte)(255f * MathF.Min(1f, micIntensity * 1.5f) * opacity));
			canvas.DrawCircle(center, buttonRadius - 1f, _hairlineStrokePaint);
		}
		IconPainter.DrawCenteredIcon(canvas, call.Muted ? GlimbarIcon.MicOff : GlimbarIcon.Mic, center.X, center.Y, 26f, GetForegroundColor().WithAlpha((byte)(255f * opacity)));
		RegisterHit(IslandHit.MicToggle, hitBounds);
		var (statusLabel, statusColor) = call.Muted
			? (GlimbarLocalization.Translate("Muted"), _dangerRed)
			: micIntensity > 0.15f
				? (GlimbarLocalization.Translate("Hearing you"), _liveGreen)
				: (GlimbarLocalization.Translate("Mic on"), GetForegroundColor().WithAlpha(192));
		_textPaint.Color = statusColor.WithAlpha((byte)((float)(int)statusColor.Alpha * opacity));
		DrawText(canvas, statusLabel, center.X, rect.Top + 102f, SKTextAlign.Center, _captionFont, _textPaint);
		_textPaint.Color = GetMutedTextColor(115, opacity);
		string[] hintLines = WrapPreviewText(call.Muted ? GlimbarLocalization.Translate("Click to talk") : GlimbarLocalization.Translate("Click to mute"), _captionFont, rect.Width - 6f, 2);
		for (int line = 0; line < hintLines.Length; line++)
		{
			DrawText(canvas, hintLines[line], center.X, rect.Top + 116f + (float)line * 13f, SKTextAlign.Center, _captionFont, _textPaint);
		}
	}

	private void DrawCallPreview(SKCanvas canvas, SKRect bounds, CallState call, float opacity, PanelContent content, SKPoint? pointer)
	{
		float previewHeight = MathF.Round(bounds.Width * 9f / 16f);
		SKRect preview = SKRect.Create(bounds.Left, bounds.Top + 8f, bounds.Width, previewHeight);
		DrawCameraPreview(canvas, preview, opacity, content, true);
		RegisterHit(IslandHit.CallPreview, preview);
		string muteLabel = (call.Muted ? GlimbarLocalization.Translate("Muted") : GlimbarLocalization.Translate("Mute"));
		float buttonWidth = MeasureTextWidth(_captionFont, muteLabel) + 40f;
		DrawCallActionButton(canvas, bounds.MidX - buttonWidth / 2f, preview.Bottom + 24f, call.Muted ? GlimbarIcon.MicOff : GlimbarIcon.Mic, muteLabel, call.Muted ? new SKColor?(_dangerRed) : ((SKColor?)null), IslandHit.MicToggle, opacity, pointer);
	}

	private void DrawCallStatusLine(SKCanvas canvas, SKRect rect, CallState call, float opacity)
	{
		byte alpha = (byte)(255f * opacity);
		string elapsed = FormatCallDuration(call.Elapsed);
		_textPaint.Color = GetForegroundColor().WithAlpha(alpha);
		DrawText(canvas, elapsed, rect.Left, rect.Top + 20f, SKTextAlign.Left, _monoTitleFont, _textPaint);
		string micLabel = (call.Muted ? GlimbarLocalization.Translate("Muted") : GlimbarLocalization.Translate("Live"));
		SKRect micBadge = SKRect.Create(rect.Left + MeasureTextWidth(_monoTitleFont, elapsed) + 10f, rect.Top + 6f, MeasureTextWidth(_captionFont, micLabel) + 22f, 18f);
		SKColor micColor = (call.Muted ? _dangerRed : _liveGreen);
		_fillPaint.Color = micColor.WithAlpha((byte)(46f * opacity));
		DrawRoundRect(canvas, micBadge, ScaleByPanelFactor(9f), _fillPaint);
		float pulse = ((call.Muted || ReduceMotion) ? 1f : (0.55f + 0.45f * MathF.Sin((float)_animationClock * 4f)));
		_fillPaint.Color = micColor.WithAlpha((byte)(255f * pulse * opacity));
		canvas.DrawCircle(micBadge.Left + 9f, micBadge.MidY, 3f, _fillPaint);
		_textPaint.Color = micColor.WithAlpha(alpha);
		DrawText(canvas, micLabel, micBadge.Left + 16f, micBadge.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
		float detailLeft = micBadge.Left;
		(bool, GlimbarIcon, string)[] indicators = new (bool, GlimbarIcon, string)[2]
		{
			(call.CameraOn, GlimbarIcon.Camera, GlimbarLocalization.Translate("Camera on")),
			(call.Sharing, GlimbarIcon.Monitor, GlimbarLocalization.Translate("Sharing"))
		};
		foreach (var (active, icon, label) in indicators)
		{
			if (active)
			{
				SKRect badge = SKRect.Create(detailLeft, micBadge.Top + 25f, MeasureTextWidth(_captionFont, label) + 26f, 15f);
				_fillPaint.Color = IslandPaintColors.WaitingAmber.WithAlpha((byte)(38f * opacity));
				DrawRoundRect(canvas, badge, ScaleByPanelFactor(7.5f), _fillPaint);
				IconPainter.DrawCenteredIcon(canvas, icon, badge.Left + 9f, badge.MidY, 9f, IslandPaintColors.WaitingAmber.WithAlpha(alpha));
				_textPaint.Color = IslandPaintColors.WaitingAmber.WithAlpha(alpha);
				DrawText(canvas, label, badge.Left + 17f, badge.MidY + 3.5f, SKTextAlign.Left, _captionFont, _textPaint);
				detailLeft = badge.Right + 5f;
			}
		}
		string meetingLabel = call.Meeting.Length > 0 ? call.Meeting
			: call.App.Length > 0 ? GlimbarLocalization.TranslateFormat("In {0}", call.App) : "";
		if (meetingLabel.Length > 0 && micBadge.Right - detailLeft > 30f)
		{
			_textPaint.Color = GetMutedTextColor(160, opacity);
			DrawText(canvas, EllipsizeText(meetingLabel, _captionFont, micBadge.Right - detailLeft), detailLeft, micBadge.Top + 36f, SKTextAlign.Left, _captionFont, _textPaint);
		}
	}

	private static (CalendarEvent Meeting, int Index)? FindUpcomingOrActiveMeeting(IReadOnlyList<CalendarEvent> events)
	{
		DateTimeOffset now = DateTimeOffset.Now;
		for (int index = 0; index < events.Count; index++)
		{
			CalendarEvent meeting = events[index];
			if (!meeting.AllDay && meeting.End > now && meeting.Start - now < TimeSpan.FromHours(12))
			{
				return (meeting, index);
			}
		}
		return null;
	}

	private void DrawCalendarEventRow(SKCanvas canvas, SKRect rect, CalendarEvent calendarEvent, int index, float opacity, SKPoint? pointer)
	{
		DateTimeOffset now = DateTimeOffset.Now;
		float textRight = rect.Right;
		string? serviceName = ((calendarEvent.Link.Length > 0) ? global::Glimbar.Core.Widgets.Data.MeetingLinkDetector.GetServiceName(calendarEvent.Link) : null);
		if (calendarEvent.Link.Length > 0)
		{
			string joinLabel = GlimbarLocalization.Translate("Join");
			SKRect joinButton = SKRect.Create(textRight - MeasureTextWidth(_captionFont, joinLabel) - 34f, rect.Top + 4f, MeasureTextWidth(_captionFont, joinLabel) + 34f, 28f);
			float hover = GetHitAlpha(IslandHit.CallJoin, IsPointInRect(pointer, joinButton));
			float press = GetHitScale(IslandHit.CallJoin, IsPressedHit(IslandHit.CallJoin, pointer, joinButton));
			canvas.Save();
			float scale = 1f - 0.06f * press;
			canvas.Scale(scale, scale, joinButton.MidX, joinButton.MidY);
			_fillPaint.Color = IslandPaintColors.Blend(_liveGreen, SKColors.White, 0.12f * hover).WithAlpha((byte)(255f * opacity));
			DrawRoundRect(canvas, joinButton, ScaleByPanelFactor(14f), _fillPaint);
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Video, joinButton.Left + 15f, joinButton.MidY, 13f, GetInvertedForegroundColor().WithAlpha((byte)(255f * opacity)));
			_textPaint.Color = GetInvertedForegroundColor().WithAlpha((byte)(255f * opacity));
			DrawText(canvas, joinLabel, joinButton.Left + 26f, joinButton.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
			canvas.Restore();
			RegisterHit(IslandHit.CallJoin, joinButton, index);
			textRight = joinButton.Left - 8f;
		}
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
		DrawText(canvas, EllipsizeText(calendarEvent.Title, _bodyFont, textRight - rect.Left), rect.Left, rect.Top + 14f, SKTextAlign.Left, _bodyFont, _textPaint);
		bool hasStarted = calendarEvent.Start <= now;
		TimeSpan untilStart = calendarEvent.Start - now;
		string timeLabel;
		if (hasStarted)
		{
			timeLabel = GlimbarLocalization.Translate("Now");
		}
		else if (untilStart < TimeSpan.FromMinutes(1L))
		{
			timeLabel = GlimbarLocalization.Translate("Starting");
		}
		else
		{
			timeLabel = ((untilStart < TimeSpan.FromHours(1)) ? GlimbarLocalization.TranslateFormat("in {0} min", (int)Math.Ceiling(untilStart.TotalMinutes)) : global::Glimbar.Core.Formatting.TimeFormatSetting.FormatTime(calendarEvent.Start.ToLocalTime()));
		}
		bool highlightTime = hasStarted || untilStart < TimeSpan.FromMinutes(5L);
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Calendar, rect.Left + 5f, rect.Top + 27f, 10f, (highlightTime ? _liveGreen : GetForegroundColor().WithAlpha(144)).WithAlpha((byte)(255f * opacity)));
		string subtitle = ((serviceName == null) ? timeLabel : (timeLabel + "  ·  " + serviceName));
		_textPaint.Color = (highlightTime ? _liveGreen.WithAlpha((byte)(255f * opacity)) : GetMutedTextColor(153, opacity));
		DrawText(canvas, EllipsizeText(subtitle, _captionFont, textRight - rect.Left - 15f), rect.Left + 15f, rect.Top + 31f, SKTextAlign.Left, _captionFont, _textPaint);
	}

	private void DrawCameraPreview(SKCanvas canvas, SKRect rect, float opacity, PanelContent content, bool showPreview)
	{
		float radius = ScaleByPanelFactor(12f);
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)(20f * opacity));
		DrawRoundRect(canvas, rect, radius, _fillPaint);
		var frame = GetCameraFrameImage(showPreview ? content.CameraFrame : null);
		if (frame == null)
		{
			string message = (showPreview ? (content.CameraState switch
			{
				CameraState.Denied => GlimbarLocalization.Translate("Camera access is off in Windows"),
				CameraState.NoCamera => GlimbarLocalization.Translate("No camera found"),
				CameraState.Failed => GlimbarLocalization.Translate("The camera could not be opened"),
				_ => GlimbarLocalization.Translate("Starting the camera…"),
			}) : GlimbarLocalization.Translate("Press Preview to see your camera"));
			DrawCenteredEllipsizedText(canvas, rect, opacity, message);
			return;
		}
		canvas.Save();
		ClipRoundRect(canvas, rect, radius);
		float fillScale = Math.Max(rect.Width / (float)frame.Width, rect.Height / (float)frame.Height);
		float frameWidth = (float)frame.Width * fillScale;
		float frameHeight = (float)frame.Height * fillScale;
		SKRect frameBounds = SKRect.Create(rect.MidX - frameWidth / 2f, rect.MidY - frameHeight / 2f, frameWidth, frameHeight);
		canvas.Translate(frameBounds.MidX, frameBounds.MidY);
		canvas.Scale(-1f, 1f);
		canvas.Translate(0f - frameBounds.MidX, 0f - frameBounds.MidY);
		_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		canvas.DrawImage(frame, frameBounds, MipmapSampling, _fillPaint);
		canvas.Restore();
		_fillPaint.Color = GetForegroundColor();
	}

	private static string FormatCallDuration(TimeSpan duration)
	{
		if (!(duration.TotalHours >= 1.0))
		{
			return $"{duration.Minutes}:{duration.Seconds:00}";
		}
		return $"{(int)duration.TotalHours}:{duration.Minutes:00}:{duration.Seconds:00}";
	}

	private void DrawCenteredEllipsizedText(SKCanvas canvas, SKRect bounds, float opacity, string text)
	{
		_textPaint.Color = GetMutedTextColor(153, opacity);
		DrawText(canvas, EllipsizeText(text, _captionFont, bounds.Width - 20f), bounds.MidX, bounds.MidY + 4f, SKTextAlign.Center, _captionFont, _textPaint);
	}

	private SKImage? GetCameraFrameImage(CameraFrame? frame)
	{
		if (frame is null)
		{
			_cameraFrameImage?.Dispose();
			_cameraFrameImage = null;
			_cameraFrameId = -1L;
			return null;
		}
		if (frame.Version == _cameraFrameId)
		{
			return _cameraFrameImage;
		}
		SKImage image = SKImage.FromPixelCopy(new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Opaque), frame.Pixels, frame.Stride);
		if (image == null)
		{
			return _cameraFrameImage;
		}
		_cameraFrameImage?.Dispose();
		_cameraFrameImage = image;
		_cameraFrameId = frame.Version;
		return _cameraFrameImage;
	}

	private float DrawCallActionButton(SKCanvas canvas, float left, float centerY, GlimbarIcon icon, string label, SKColor? background, IslandHit action, float opacity, SKPoint? pointer)
	{
		SKRect bounds = SKRect.Create(left, centerY - 14f, MeasureTextWidth(_captionFont, label) + 40f, 28f);
		float hover = GetHitAlpha(action, IsPointInRect(pointer, bounds));
		float press = GetHitScale(action, IsPressedHit(action, pointer, bounds));
		canvas.Save();
		float scale = 1f - 0.07f * press;
		canvas.Scale(scale, scale, bounds.MidX, bounds.MidY);
		_fillPaint.Color = background?.WithAlpha((byte)(255f * opacity)) ?? GetContrastColor().WithAlpha((byte)((23f + 23f * hover) * opacity));
		DrawRoundRect(canvas, bounds, ScaleByPanelFactor(14f), _fillPaint);
		SKColor ink = background == GetForegroundColor() ? GetInvertedForegroundColor() : GetForegroundColor();
		IconPainter.DrawCenteredIcon(canvas, icon, bounds.Left + 17f, bounds.MidY, 14f, ink.WithAlpha((byte)(255f * opacity)));
		_textPaint.Color = ink.WithAlpha((byte)(255f * opacity));
		DrawText(canvas, label, bounds.Left + 30f, bounds.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
		canvas.Restore();
		RegisterHit(action, bounds);
		return bounds.Right;
	}

	internal override void DisposeResources()
	{
		_cameraFrameImage?.Dispose();
		_cameraFrameImage = null;
		_cameraFrameId = -1L;
	}
}
