using System;
using System.IO;
using Glimbar.App;
using Glimbar.Core.Media;
using Glimbar.Core.Input;
using Glimbar.Core.UiSupport;
using Glimbar.Core.Widgets.Data;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed class HudPainter(
	IIslandPaintContext context,
	RemindersPainter reminders,
	LiveActivitiesPainter liveActivities) : IslandPainterBase(context)
{
	private const float HudSidePadding = 16f;
	private const float HudIconCenter = 24f;
	private const float HudTextLeft = 44f;
	private const float HudPercentGap = 12f;
	private const float InputKeyboardSize = 20f;
	private const float InputBadgeIconSize = 16f;
	private const float InputTitleInset = HudTextLeft + 8f;
	private const float InputMinLabeledWidth = 168f;

	internal static readonly Lazy<SKImage?> WelcomeLogo = new(LoadWelcomeLogo);
	private static readonly SKPath SparklePath = CreateSparklePath();
	private static readonly SKColor NotificationBlue = new(10, 132, byte.MaxValue);
	private readonly RemindersPainter _reminders = reminders;
	private readonly LiveActivitiesPainter _liveActivities = liveActivities;
	private SKPathBuilder? _bluetoothIconBuilder;
	private readonly VolumeGlyphTransition _volumeGlyph = new();
	private float _displayedLevel = float.NaN;
	private double _sparkleStartedAt = double.NegativeInfinity;
	private bool _wasSparkling;

	internal void Draw(SKCanvas canvas, SKRect bounds, CardPanelController controller, HudContent hud)
	{
		float opacity = controller.HudProgress;
		switch (hud.Kind)
		{
			case HudKind.Volume:
				float volume = Math.Clamp(hud.Volume.Level, 0f, 1f);
				_volumeGlyph.Advance(_frameDeltaSeconds, volume, hud.Volume.Muted, ReduceMotion || _renderingWidget);
				if (_volumeGlyph.IsAnimating)
				{
					RequestAnimationFrameIfMotionEnabled("DrawVolumeHudGlyph");
				}
				DrawLevelHud(canvas, bounds, opacity, GlimbarIcon.Volume1, volume, _volumeGlyph, hud);
				break;
			case HudKind.Brightness:
				float brightness = Math.Clamp(hud.Brightness.Percent, 0, 100) / 100f;
				DrawLevelHud(canvas, bounds, opacity, GlimbarIcon.Sun, brightness);
				break;
			case HudKind.DeviceConnected:
			case HudKind.DeviceDisconnected:
				DrawBluetoothHud(canvas, bounds, opacity, hud);
				break;
			case HudKind.Notification:
				Context.DrawNotificationHudContent(canvas, bounds, opacity, hud);
				break;
			case HudKind.Welcome:
				DrawWelcomeCard(canvas, bounds, opacity);
				break;
			case HudKind.Reminder:
				_reminders.DrawHud(canvas, bounds, opacity, hud);
				break;
			case HudKind.TimerDone:
			case HudKind.Copied:
			case HudKind.DownloadDone:
				DrawConfirmationHud(canvas, bounds, opacity, hud);
				break;
			case HudKind.MicMuted:
			case HudKind.MicLive:
				DrawMicMutedHud(canvas, bounds, opacity, hud.Kind == HudKind.MicMuted);
				break;
			case HudKind.Color:
				DrawColorCopiedHud(canvas, bounds, opacity, hud);
				break;
			case HudKind.LockKey:
				DrawLockKeyHud(canvas, bounds, opacity, hud.Lock);
				break;
			case HudKind.PeripheralLowBattery:
				DrawPeripheralLowBatteryHud(canvas, bounds, opacity, hud.Message);
				break;
			case HudKind.UsbDevice:
				DrawUsbHud(canvas, bounds, opacity, hud.Message);
				break;
			case HudKind.InputSwitch:
				DrawInputSwitchHud(canvas, bounds, opacity, hud, controller.InputSwitchWidth);
				break;
			default:
				DrawBatteryHud(canvas, bounds, opacity, hud);
				break;
		}
	}

	private void DrawLevelHud(SKCanvas canvas, SKRect bounds, float opacity, GlimbarIcon icon, float target,
		VolumeGlyphTransition? volumeGlyph = null, in HudContent hud = default)
	{
		float level = float.IsNaN(_displayedLevel) || _renderingWidget || _displayedLevel == target
			? target : EaseIndicator(_displayedLevel, target);
		if (MathF.Abs(level - target) > 0.001f)
		{
			RequestAnimationFrameIfMotionEnabled();
			RequestRedraw();
		}
		else
			level = target;
		_displayedLevel = level;

		if (Side is IslandSide.Left or IslandSide.Right && bounds.Height > bounds.Width)
		{
			DrawSideLevelHud(canvas, bounds, opacity, icon, target, level, volumeGlyph, hud);
			return;
		}

		float iconX = bounds.Left + (icon == GlimbarIcon.Sun ? 27f : 25f);
		if (hud.VolumeAppName != null)
			DrawVolumeApp(canvas, hud, iconX, bounds.MidY, 22f, opacity);
		else if (volumeGlyph != null)
		{
			VolumeGlyphPainter.Draw(canvas, volumeGlyph, iconX, bounds.MidY, 22f, GetForegroundColor().WithAlpha((byte)(255f * opacity)));
		}
		else
		{
			IconPainter.DrawCenteredIcon(canvas, icon, iconX, bounds.MidY, 22f, GetForegroundColor().WithAlpha((byte)(255f * opacity)));
		}
		float labelRight = bounds.Right - HudSidePadding;
		float labelWidth = MathF.Max(MeasureTextWidth(_monoBodyFont, "100%"), MeasureTextWidth(_monoBodyFont, "0%"));
		var track = new SKRect(bounds.Left + 50f, bounds.MidY - 3f, MathF.Max(bounds.Left + 50f, labelRight - labelWidth - HudPercentGap), bounds.MidY + 3f);
		if (track.Width > 0.5f)
		{
			_fillPaint.Color = GetTrackBackgroundColor().WithAlpha((byte)(51f * opacity));
			canvas.DrawRoundRect(track, 3f, 3f, _fillPaint);
			if (level > 0f)
			{
				_fillPaint.Color = GetAccentColor().WithAlpha((byte)(255f * opacity));
				track.Right = track.Left + track.Width * level;
				canvas.DrawRoundRect(track, 3f, 3f, _fillPaint);
			}
		}
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
		DrawText(canvas, $"{LevelPercent(target)}%", labelRight, bounds.MidY + 5f, SKTextAlign.Right, _monoBodyFont, _textPaint);
	}

	private void DrawVolumeApp(SKCanvas canvas, in HudContent hud, float x, float y, float size, float opacity)
	{
		var rect = SKRect.Create(x - size / 2f, y - size / 2f, size, size);
		var ink = GetForegroundColor().WithAlpha((byte)(255 * opacity));
		if (hud.VolumeAppIcon is { } image)
			canvas.DrawImage(image, rect, MipmapSampling, GetSolidPaintForColor(ink));
		else
		{
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)(46 * opacity));
			canvas.DrawRoundRect(rect, 6f, 6f, _fillPaint);
			_textPaint.Color = ink;
			string initial = hud.VolumeAppName is { Length: > 0 } name ? System.Globalization.StringInfo.GetNextTextElement(name) : "?";
			DrawText(canvas, initial, x, y + 4f, SKTextAlign.Center, _captionFont, _textPaint);
		}
		if (!hud.Volume.Muted) return;
		float badgeX = rect.Right - 1f, badgeY = rect.Bottom - 2f;
		_fillPaint.Color = new SKColor(202, 45, 55, (byte)(255 * opacity));
		canvas.DrawCircle(badgeX, badgeY, 7f, _fillPaint);
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.VolumeX, badgeX, badgeY, 11f, SKColors.White.WithAlpha(ink.Alpha));
	}

	private static SKImage? LoadWelcomeLogo()
	{
		try
		{
			using Stream? stream = typeof(HudPainter).Assembly.GetManifestResourceStream("Glimbar.Assets.logo-128.png");
			if (stream == null)
			{
				return null;
			}
			using SKData data = SKData.Create(stream);
			return SKImage.FromEncodedData(data);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Welcome logo: " + exception.Message);
			return null;
		}
	}

	private void DrawWelcomeCard(SKCanvas canvas, SKRect bounds, float opacity)
	{
		byte alpha = (byte)(255f * opacity);
		SKRect logoBounds = SKRect.Create(bounds.Left + 16f, bounds.MidY - 20f, 40f, 40f);
		SKImage? logo = WelcomeLogo.Value;
		if (logo != null)
		{
			canvas.DrawImage(logo, logoBounds, MipmapSampling, GetSolidPaintForColor(GetForegroundColor().WithAlpha(alpha)));
		}
		float textLeft = logoBounds.Right + 12f;
		float textWidth = bounds.Right - 18f - textLeft;
		_textPaint.Color = GetForegroundColor().WithAlpha(alpha);
		DrawText(canvas, EllipsizeText(GlimbarLocalization.Translate("Glimbar is running"), _titleFont, textWidth), textLeft, bounds.MidY - 4f, SKTextAlign.Left, _titleFont, _textPaint);
		_textPaint.Color = GetMutedTextColor(153, opacity);
		DrawText(canvas, EllipsizeText(GlimbarLocalization.Translate("Play music and hover here. Settings: tray icon."), _bodyFont, textWidth), textLeft, bounds.MidY + 16f, SKTextAlign.Left, _bodyFont, _textPaint);
	}

	private void DrawConfirmationHud(SKCanvas canvas, SKRect bounds, float opacity, HudContent hud)
	{
		byte alpha = (byte)(255f * opacity);
		float midY = bounds.MidY;
		float checkX = bounds.Left + 22f;
		_fillPaint.Color = GetAccentColor().WithAlpha(alpha);
		canvas.DrawCircle(checkX, midY, 8f, _fillPaint);
		_hairlineStrokePaint.StrokeWidth = 2f;
		_hairlineStrokePaint.Color = Theme.Pill.WithAlpha(alpha);
		canvas.DrawLine(checkX - 3.5f, midY, checkX - 1f, midY + 2.8f, _hairlineStrokePaint);
		canvas.DrawLine(checkX - 1f, midY + 2.8f, checkX + 4f, midY - 2.8f, _hairlineStrokePaint);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
		DrawText(canvas, EllipsizeText(hud.Message, _bodyFont, bounds.Right - 16f - (checkX + 16f)), checkX + 16f, midY + 5f, SKTextAlign.Left, _bodyFont, _textPaint);
	}

	private void DrawMicMutedHud(SKCanvas canvas, SKRect bounds, float opacity, bool muted)
	{
		float midY = bounds.MidY;
		float iconX = bounds.Left + HudIconCenter;
		_liveActivities.DrawMicIcon(canvas, iconX, midY, 11f, muted, opacity);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
		DrawText(canvas, GlimbarLocalization.Translate("Microphone"), bounds.Left + HudTextLeft, midY + 5f, SKTextAlign.Left, _bodyFont, _textPaint);
		_textPaint.Color = (muted ? _dangerRed : _successGreen).WithAlpha((byte)(255f * opacity));
		DrawText(canvas, GlimbarLocalization.Translate(muted ? "Muted" : "Live"), bounds.Right - HudSidePadding, midY + 5f, SKTextAlign.Right, _bodyFont, _textPaint);
	}

	private void DrawLockKeyHud(SKCanvas canvas, SKRect bounds, float opacity, LockChange change)
	{
		byte alpha = (byte)(255f * opacity);
		float midY = bounds.MidY;
		float iconX = bounds.Left + 24f;
		IconPainter.DrawCenteredIcon(canvas, change.Key switch
		{
			LockKey.CapsLock => GlimbarIcon.ArrowBigUpDash,
			LockKey.NumLock => GlimbarIcon.Hash,
			_ => GlimbarIcon.ArrowDownUp,
		}, iconX, midY, 22f, change.On ? GetAccentColor().WithAlpha(alpha) : GetForegroundColor().WithAlpha((byte)(160f * opacity)));
		LockKey lockKey = change.Key;
		bool enabled = change.On;
		string label = lockKey switch
		{
			LockKey.CapsLock => (!enabled) ? GlimbarLocalization.Translate("Caps Lock off") : GlimbarLocalization.Translate("Caps Lock on"),
			LockKey.NumLock => (!enabled) ? GlimbarLocalization.Translate("Num Lock off") : GlimbarLocalization.Translate("Num Lock on"),
			_ => (!enabled) ? GlimbarLocalization.Translate("Scroll Lock off") : GlimbarLocalization.Translate("Scroll Lock on"),
		};
		float indicatorX = bounds.Right - 20f;
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
		DrawText(canvas, EllipsizeText(label, _bodyFont, indicatorX - 12f - (iconX + 20f)), iconX + 20f, midY + 5f, SKTextAlign.Left, _bodyFont, _textPaint);
		if (change.On)
		{
			_fillPaint.Color = GetAccentColor().WithAlpha(alpha);
			canvas.DrawCircle(indicatorX, midY, 4f, _fillPaint);
		}
		else
		{
			_hairlineStrokePaint.StrokeWidth = 1.5f;
			_hairlineStrokePaint.Color = GetForegroundColor().WithAlpha((byte)(102f * opacity));
			canvas.DrawCircle(indicatorX, midY, 3.5f, _hairlineStrokePaint);
		}
	}

	private void DrawPeripheralLowBatteryHud(SKCanvas canvas, SKRect bounds, float opacity, string message)
	{
		byte alpha = (byte)(255f * opacity);
		float midY = bounds.MidY;
		float iconX = bounds.Left + 24f;
		SKColor warning = ControlsPainter.GetBatteryColor(10, false);
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Battery, iconX, midY, 22f, warning.WithAlpha(alpha));
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
		DrawText(canvas, EllipsizeText(message, _bodyFont, bounds.Right - 16f - (iconX + 20f)), iconX + 20f, midY + 5f, SKTextAlign.Left, _bodyFont, _textPaint);
	}

	private void DrawUsbHud(SKCanvas canvas, SKRect bounds, float opacity, string message)
	{
		byte alpha = (byte)(255f * opacity);
		float midY = bounds.MidY;
		float iconX = bounds.Left + 24f;
		_fillPaint.Color = GetAccentColor().WithAlpha(alpha);
		canvas.DrawRoundRect(SKRect.Create(iconX - 9f, midY - 6f, 18f, 12f), 3f, 3f, _fillPaint);
		_fillPaint.Color = Theme.Pill.WithAlpha(alpha);
		canvas.DrawRect(SKRect.Create(iconX + 3f, midY - 2.5f, 3.5f, 5f), _fillPaint);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
		DrawText(canvas, EllipsizeText(message, _bodyFont, bounds.Right - 16f - (iconX + 20f)), iconX + 20f, midY + 5f, SKTextAlign.Left, _bodyFont, _textPaint);
	}

	internal static float MeasureInputSwitchWidth(IIslandPaintContext context, string title, float availableWidth)
	{
		float width = MathF.Ceiling(context.MeasureTextWidth(context.BodyFont, title)) + 2f * InputTitleInset;
		if (title.Length > 0) width = MathF.Max(width, InputMinLabeledWidth);
		return MathF.Min(width, MathF.Min(availableWidth, context.Metrics.HudWidth));
	}

	private void DrawInputSwitchHud(SKCanvas canvas, SKRect bounds, float opacity, HudContent hud, float targetWidth)
	{
		const float iconEdge = HudIconCenter + InputKeyboardSize / 2f;
		if (bounds.Width < 2f * iconEdge) return;
		SKColor ink = GetForegroundColor().WithAlpha((byte)(230f * opacity));
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Keyboard, bounds.Left + HudIconCenter, bounds.MidY, InputKeyboardSize, ink);
		float badgeX = bounds.Right - HudIconCenter;
		if (hud.InputBadge == "中")
		{
			_textPaint.Color = ink;
			DrawText(canvas, hud.InputBadge, badgeX, bounds.MidY + 5f, SKTextAlign.Center, _bodyFont, _textPaint);
		}
		else if (!string.IsNullOrEmpty(hud.InputBadge))
		{
			var icon = hud.InputBadge is "英" or "ENG" ? GlimbarIcon.EnglishInput : GlimbarIcon.InputMethod;
			IconPainter.DrawCenteredIcon(canvas, icon, badgeX, bounds.MidY, InputBadgeIconSize, ink);
		}

		// Fit the title once for the target width, then fade it in as the spring clears the icons.
		string title = EllipsizeText(hud.Message, _bodyFont, targetWidth - 2f * HudTextLeft);
		float gap = (bounds.Width - MeasureTextWidth(_bodyFont, title)) / 2f - iconEdge;
		float reveal = Math.Clamp(gap / (HudTextLeft - iconEdge), 0f, 1f);
		_textPaint.Color = ink.WithAlpha((byte)(ink.Alpha * reveal));
		DrawText(canvas, title, bounds.MidX, bounds.MidY + 5f, SKTextAlign.Center, _bodyFont, _textPaint);
	}

	private void DrawBluetoothHud(SKCanvas canvas, SKRect bounds, float opacity, HudContent hud)
	{
		byte alpha = (byte)(255f * opacity);
		float midY = bounds.MidY;
		bool connected = hud.Kind == HudKind.DeviceConnected;
		DrawBluetoothIcon(canvas, bounds.Left + 24f, midY, 1f, (connected ? NotificationBlue : GetForegroundColor()).WithAlpha(alpha));
		float right = bounds.Right - 16f;
		float left = bounds.Left + 46f;
		string label = connected ? hud.Device.Name : hud.Device.Name + "  disconnected";
		int? battery = connected ? hud.Device.BatteryPercent : null;
		float availableWidth = right - left - (battery.HasValue ? 44f : 0f);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
		DrawText(canvas, EllipsizeText(label, _bodyFont, availableWidth), left, midY + 5f, SKTextAlign.Left, _bodyFont, _textPaint);
		if (battery is int percent)
		{
			_textPaint.Color = GetBatteryColor(percent, false).WithAlpha(alpha);
			DrawText(canvas, $"{percent}%", right, midY + 5f, SKTextAlign.Right, _bodyFont, _textPaint);
		}
	}

	private void DrawBatteryHud(SKCanvas canvas, SKRect bounds, float opacity, HudContent hud)
	{
		byte alpha = (byte)(255f * opacity);
		float midY = bounds.MidY;
		int percent = Math.Clamp(hud.Power.Percent, 0, 100);
		SKColor batteryColor = GetBatteryColor(percent, hud.Kind == HudKind.Charging);
		float iconLeft = bounds.Left + 14f;
		SKRect iconBounds = SKRect.Create(iconLeft, midY - 14f, 28f, 28f);
		bool charging = hud.Kind == HudKind.Charging;
		IconPainter.DrawIconInBounds(canvas, charging ? GlimbarIcon.BatteryCharging : GlimbarIcon.Battery, iconBounds, (charging ? _liveGreen : GetForegroundColor()).WithAlpha((byte)(208f * opacity)));
		if (!charging)
		{
			float scale = iconBounds.Width / 24f;
			_fillPaint.Color = batteryColor.WithAlpha(alpha);
			SKRect fill = SKRect.Create(iconBounds.Left + 4f * scale, iconBounds.Top + 9f * scale, 12f * scale * (float)percent / 100f, 6f * scale);
			if (fill.Width > 0.5f)
			{
				canvas.DrawRoundRect(fill, 1f, 1f, _fillPaint);
			}
		}
		string message = hud.Kind switch
		{
			HudKind.Charging => GlimbarLocalization.Translate("Charging"),
			HudKind.Unplugged => GlimbarLocalization.Translate("On battery"),
			HudKind.LowBattery => (percent <= 10) ? GlimbarLocalization.Translate("Battery critical") : GlimbarLocalization.Translate("Low battery"),
			_ => "",
		};
		if (hud.Message.Length > 0)
		{
			message = ((message.Length > 0) ? (message + ", " + hud.Message) : hud.Message);
		}
		string percentText = $"{percent}%";
		float percentWidth = MeasureTextWidth(_monoCaptionFont, percentText);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(204f * opacity));
		DrawText(canvas, EllipsizeText(message, _bodyFont, bounds.Right - 16f - percentWidth - 10f - (iconLeft + 40f)), iconLeft + 40f, midY + 5f, SKTextAlign.Left, _bodyFont, _textPaint);
		_textPaint.Color = batteryColor.WithAlpha(alpha);
		DrawText(canvas, percentText, bounds.Right - 16f, midY + 5f, SKTextAlign.Right, _monoCaptionFont, _textPaint);
	}

	internal static int LevelPercent(float level) => (int)MathF.Round(Math.Clamp(level, 0f, 1f) * 100f, MidpointRounding.AwayFromZero);

	private void DrawSideLevelHud(SKCanvas canvas, SKRect bounds, float opacity, GlimbarIcon icon, float target, float level,
		VolumeGlyphTransition? volumeGlyph, in HudContent hud)
	{
		byte alpha = (byte)(255f * opacity);
		float midX = bounds.MidX;
		if (hud.VolumeAppName != null)
			DrawVolumeApp(canvas, hud, midX, bounds.Top + bounds.Width / 2f, 18f, opacity);
		else if (volumeGlyph != null)
		{
			VolumeGlyphPainter.Draw(canvas, volumeGlyph, midX, bounds.Top + bounds.Width / 2f, 18f, GetForegroundColor().WithAlpha(alpha));
		}
		else
		{
			IconPainter.DrawCenteredIcon(canvas, icon, midX, bounds.Top + bounds.Width / 2f, 18f, GetForegroundColor().WithAlpha(alpha));
		}
		SKRect rect = new SKRect(midX - 3f, bounds.Top + bounds.Width, midX + 3f, bounds.Bottom - 35f);
		_fillPaint.Color = GetTrackBackgroundColor().WithAlpha((byte)(51f * opacity));
		canvas.DrawRoundRect(rect, 3f, 3f, _fillPaint);
		if (level > 0f)
		{
			_fillPaint.Color = GetAccentColor().WithAlpha(alpha);
			canvas.DrawRoundRect(new SKRect(rect.Left, rect.Bottom - rect.Height * level, rect.Right, rect.Bottom), 3f, 3f, _fillPaint);
		}
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
		DrawText(canvas, $"{LevelPercent(target)}%", midX, bounds.Bottom - 14f, SKTextAlign.Center, _monoBodyFont, _textPaint);
	}

	private void DrawColorCopiedHud(SKCanvas canvas, SKRect bounds, float opacity, HudContent hud)
	{
		byte alpha = (byte)(255f * opacity);
		ScreenColor color = hud.Color;
		float midY = bounds.MidY;
		SKRect swatch = SKRect.Create(bounds.Left + 12f, midY - 9f, 18f, 18f);
		_fillPaint.Color = new SKColor(color.R, color.G, color.B, alpha);
		float radius = ScaleByPanelFactor(6f);
		canvas.DrawRoundRect(swatch, radius, radius, _fillPaint);
		_hairlineStrokePaint.StrokeWidth = 1f;
		_hairlineStrokePaint.Color = GetForegroundColor().WithAlpha((byte)(80f * opacity));
		canvas.DrawRoundRect(swatch, radius, radius, _hairlineStrokePaint);
		_textPaint.Color = GetAccentColor().WithAlpha((byte)(192f * opacity));
		string label = GlimbarLocalization.Translate("copied");
		float labelWidth = MeasureTextWidth(_captionFont, label);
		DrawText(canvas, label, bounds.Right - 14f, midY + 4f, SKTextAlign.Right, _captionFont, _textPaint);
		float textLeft = swatch.Right + 10f;
		_textPaint.Color = GetForegroundColor().WithAlpha(alpha);
		DrawText(canvas, color.Hex, textLeft, midY + 5f, SKTextAlign.Left, _bodyFont, _textPaint);
		textLeft += MeasureTextWidth(_bodyFont, color.Hex) + 10f;
		_textPaint.Color = GetMutedTextColor(160, opacity);
		DrawText(canvas, EllipsizeText($"rgb({color.R},{color.G},{color.B})", _captionFont, bounds.Right - 22f - labelWidth - textLeft), textLeft, midY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
	}

	internal void UpdateAnimation(float hudProgress, HudKind kind)
	{
		if (hudProgress <= 0.001f || kind is not (HudKind.Volume or HudKind.Brightness))
			_displayedLevel = float.NaN;
		bool sparkling = hudProgress > 0.05f && kind is HudKind.TimerDone or HudKind.Reminder;
		if (sparkling && !_wasSparkling)
		{
			_sparkleStartedAt = _animationClock;
		}
		_wasSparkling = sparkling;
	}

	internal void DrawSparkles(SKCanvas canvas, SKRect bounds)
	{
		float elapsed = (float)(_animationClock - _sparkleStartedAt);
		if (ReduceMotion || elapsed < 0f || elapsed > 1.8f)
		{
			return;
		}
		RequestRedraw();
		for (int index = 0; index < 12; index++)
		{
			float jitter = GetParticleRandomFraction(index * 7 + 3);
			float angle = ((float)index + jitter * 0.6f) / 12f * MathF.PI * 2f;
			float distance = 10f + 14f * GetParticleRandomFraction(index * 13 + 5);
			float x = bounds.MidX + MathF.Cos(angle) * (bounds.Width / 2f + distance);
			float y = bounds.MidY + MathF.Sin(angle) * (bounds.Height / 2f + distance * 0.7f);
			if (y < bounds.Top - 2f)
			{
				y = bounds.Bottom + distance * 0.5f;
			}
			float delay = GetParticleRandomFraction(index * 31 + 11) * 0.7f;
			float progress = (elapsed - delay) / 0.9f;
			if (progress > 0f && progress < 1f)
			{
				float intensity = MathF.Sin(progress * MathF.PI);
				SKColor color = ((index % 3 == 0) ? GetForegroundColor() : GetAccentColor()).WithAlpha((byte)(230f * intensity));
				DrawSparkle(canvas, x, y + (1f - progress) * 3f, (3f + 4f * GetParticleRandomFraction(index * 5 + 1)) * intensity, color);
			}
		}
	}

	private SKColor GetTrackBackgroundColor() => GetContrastColor().WithAlpha(51);

	private static SKColor GetBatteryColor(int percent, bool charging) => ControlsPainter.GetBatteryColor(percent, charging);

	private void DrawBluetoothIcon(SKCanvas canvas, float x, float y, float scale, SKColor color)
	{
		_hairlineStrokePaint.StrokeWidth = 1.6f;
		_hairlineStrokePaint.Color = color;
		var builder = _bluetoothIconBuilder ??= new SKPathBuilder();
		builder.Reset();
		builder.MoveTo(x - 4f * scale, y - 4.5f * scale);
		builder.LineTo(x + 4f * scale, y + 4f * scale);
		builder.LineTo(x, y + 8f * scale);
		builder.LineTo(x, y - 8f * scale);
		builder.LineTo(x + 4f * scale, y - 4f * scale);
		builder.LineTo(x - 4f * scale, y + 4.5f * scale);
		using SKPath path = builder.Detach();
		canvas.DrawPath(path, _hairlineStrokePaint);
	}

	private static float GetParticleRandomFraction(int seed)
	{
		int hash = seed * -1640531535;
		int mixed = (hash ^ (hash >>> 15)) * -2048144777;
		return (float)(uint)((mixed ^ (mixed >>> 13)) & 0xFFFFFF) / 16777216f;
	}

	private void DrawSparkle(SKCanvas canvas, float x, float y, float radius, SKColor color)
	{
		if (radius < 0.3f)
		{
			return;
		}
		canvas.Save();
		canvas.Translate(x, y);
		canvas.Scale(radius);
		_fillPaint.Shader = null;
		_fillPaint.Color = color;
		canvas.DrawPath(SparklePath, _fillPaint);
		canvas.Restore();
	}

	private static SKPath CreateSparklePath()
	{
		using var builder = new SKPathBuilder();
		builder.MoveTo(0f, -1f);
		builder.QuadTo(0.28f, -0.28f, 1f, 0f);
		builder.QuadTo(0.28f, 0.28f, 0f, 1f);
		builder.QuadTo(-0.28f, 0.28f, -1f, 0f);
		builder.QuadTo(-0.28f, -0.28f, 0f, -1f);
		builder.Close();
		return builder.Detach();
	}

	internal override void DisposeResources()
	{
		_bluetoothIconBuilder?.Dispose();
		_bluetoothIconBuilder = null;
	}
}
