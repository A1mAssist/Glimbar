using System;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

public sealed partial class TaskbarOverlayRenderer
{
	private const float AppIconSize = 24f;
	private const float BadgeSize = 16f;
	private const float BadgeOverhang = 3f;
	private const float IndicatorHeight = 3f;
	private const float IndicatorOffset = 6.5f;
	private static readonly SKColor FailedProgressColor = new(255, 69, 58);
	private static SKColor BadgeSurface => s_lightSurface ? new SKColor(249, 249, 249) : new SKColor(43, 42, 51);
	private static SKColor BadgeForeground => s_lightSurface ? new SKColor(28, 28, 30) : SKColors.White;

	private void DrawAppSlot(SKCanvas canvas, SKRect bounds, TaskbarApp app, TaskbarScene scene, float scale)
	{
		var normalBounds = SKRect.Create(bounds.MidX - AppIconSize / 2f, bounds.MidY - AppIconSize / 2f - 2f, AppIconSize, AppIconSize);
		float size = AppIconSize * scale;
		bool enlarged = scale > 1f;
		var iconBounds = enlarged
			? SKRect.Create(bounds.MidX - size / 2f, normalBounds.Bottom - size, size, size)
			: SnapIconBounds(normalBounds);

		bool flashing = app.IsFlashing;
		float attentionPulse = flashing ? GetAttentionPulse() : 0f;
		if (flashing)
		{
			DrawAttentionHighlight(canvas, iconBounds, attentionPulse);
			using var attentionState = new CanvasState(canvas);
			float iconScale = 1f + AttentionIconGrowth * attentionPulse;
			canvas.Scale(iconScale, iconScale, iconBounds.MidX, iconBounds.MidY);
			DrawAppIcon(canvas, iconBounds, app, scene, enlarged);
			DrawSlotBadge(canvas, iconBounds, app, scene);
		}
		else
		{
			DrawAppIcon(canvas, iconBounds, app, scene, enlarged);
			DrawSlotBadge(canvas, iconBounds, app, scene);
		}
		if (app.IsRunning)
		{
			DrawRunningIndicator(canvas, bounds, app, attentionPulse);
		}
	}

	private void DrawAppIcon(SKCanvas canvas, SKRect bounds, TaskbarApp app, TaskbarScene scene, bool enlarged)
	{
		if (enlarged && scene.LargeIcons != null && scene.LargeIcons.TryGetValue(app.AppKey, out var largeIcon))
		{
			DrawIconImage(canvas, largeIcon, bounds);
		}
		else if (scene.AppIcons.TryGetValue(app.AppKey, out var icon))
		{
			DrawIconImage(canvas, icon, bounds);
		}
		else
		{
			bool loading = scene.IconLoading(app.AppKey);
			canvas.DrawRoundRect(bounds, 7f, 7f, Fill(ContrastColor.WithAlpha(38)));
			if (!loading)
			{
				string initial = app.Name.Length > 0 ? char.ToUpperInvariant(app.Name[0]).ToString() : "?";
				DrawText(canvas, initial, bounds.MidX, bounds.MidY + _initialFont.Size * 0.36f, _initialFont, PrimaryColor);
			}
		}
	}

	private void DrawSlotBadge(SKCanvas canvas, SKRect iconBounds, TaskbarApp app, TaskbarScene scene)
	{
		if (app.IsRunning && scene.BadgeOf is not null)
		{
			// A window badge may disappear between selecting the window and reading its image.
			if (GetPreferredWindowBadge(app, scene) is { } badgeImage)
			{
				float badgeWidth = badgeImage.Height > 0
					? BadgeSize * badgeImage.Width / badgeImage.Height
					: BadgeSize;
				DrawIconImage(canvas, badgeImage, GetBadgeBounds(iconBounds, badgeWidth));
				return;
			}
		}

		if (scene.AppBadgeOf?.Invoke(app.AppKey) is { IsEmpty: false } badge)
		{
			DrawAppBadge(canvas, iconBounds, badge);
		}
	}

	private SKRect GetBadgeBounds(SKRect icon, float width) => SnapIconBounds(SKRect.Create(
		icon.Right - width + BadgeOverhang, icon.Top - BadgeOverhang, width, BadgeSize));

	private void DrawAppBadge(SKCanvas canvas, SKRect icon, AppBadge badge)
	{
		SKColor surface = BadgeSurface;
		SKColor foreground = BadgeForeground;
		float centerX = icon.Right - BadgeSize / 2f + BadgeOverhang;
		float centerY = icon.Top + BadgeSize / 2f - BadgeOverhang;
		if (badge.Count <= 0)
		{
			const float dotSize = 8.5f;
			var dot = SKRect.Create(centerX - dotSize / 2f, centerY - dotSize / 2f, dotSize, dotSize);
			canvas.DrawOval(dot, Fill(surface));
			DrawBadgeRing(canvas, dot, dotSize / 2f);
			return;
		}
		string text = badge.Text;
		float width = MathF.Max(BadgeSize, MeasureText(text, _badgeFont) + 9f);
		SKRect bounds = GetBadgeBounds(icon, width);
		canvas.DrawRoundRect(bounds, BadgeSize / 2f, BadgeSize / 2f, Fill(surface));
		DrawBadgeRing(canvas, bounds, BadgeSize / 2f);
		DrawText(canvas, text, bounds.MidX, bounds.MidY + _badgeFont.Size * 0.36f, _badgeFont, foreground);
	}

	private void DrawBadgeRing(SKCanvas canvas, SKRect bounds, float radius)
	{
		SKColor ring = s_lightSurface ? new SKColor(0, 0, 0, 34) : new SKColor(255, 255, 255, 42);
		PrepareStatusStroke(ring);
		_strokePaint.StrokeWidth = 1f;
		canvas.DrawRoundRect(SKRect.Inflate(bounds, -0.5f, -0.5f), MathF.Max(0f, radius - 0.5f), MathF.Max(0f, radius - 0.5f), _strokePaint);
	}

	private void DrawRunningIndicator(SKCanvas canvas, SKRect bounds, TaskbarApp app, float attentionPulse)
	{
		TaskProgress progress = app.Progress;
		if (progress.Kind != TaskProgressKind.None)
		{
			DrawTaskProgress(canvas, bounds, progress);
			return;
		}

		if (app.IsFlashing)
		{
			float flashWidth = app.IsActive ? 18f + 7f * attentionPulse : 13f + 11f * attentionPulse;
			float height = IndicatorHeight + attentionPulse;
			float top = bounds.Bottom - IndicatorOffset - (height - IndicatorHeight);
			var glow = SKRect.Create(bounds.MidX - flashWidth / 2f - 2f, top - 1f, flashWidth + 4f, height + 2f);
			canvas.DrawRoundRect(glow, (height + 2f) / 2f, (height + 2f) / 2f,
				Fill(AttentionColor.WithAlpha((byte)MathF.Round(32f + 58f * attentionPulse))));
			var flashMarker = SKRect.Create(bounds.MidX - flashWidth / 2f, top, flashWidth, height);
			canvas.DrawRoundRect(flashMarker, height / 2f, height / 2f, Fill(AttentionColor));
			return;
		}

		bool active = app.IsActive;
		float width = active ? 16f : 6f;
		var paint = Fill(active ? Theme.Accent : SecondaryColor);
		var marker = SKRect.Create(bounds.MidX - width / 2f, bounds.Bottom - IndicatorOffset, width, IndicatorHeight);
		canvas.DrawRoundRect(marker, 1.5f, 1.5f, paint);
	}

	private void DrawTaskProgress(SKCanvas canvas, SKRect bounds, TaskProgress progress)
	{
		var track = SKRect.Create(bounds.MidX - 12f, bounds.Bottom - IndicatorOffset, 24f, IndicatorHeight);
		SKColor color = progress.Kind switch
		{
			TaskProgressKind.Failed => FailedProgressColor,
			TaskProgressKind.Paused => AttentionColor,
			_ => Theme.Accent
		};
		if (progress.Kind == TaskProgressKind.Busy)
		{
			var paint = Fill(color);
			for (int dot = -1; dot <= 1; dot++)
			{
				canvas.DrawCircle(track.MidX + dot * 7f, track.MidY, 1.5f, paint);
			}
			return;
		}

		canvas.DrawRoundRect(track, 1.5f, 1.5f, Fill(ContrastColor.WithAlpha(56)));
		float width = MathF.Max(IndicatorHeight, track.Width * Math.Clamp(progress.Fraction, 0f, 1f));
		canvas.DrawRoundRect(SKRect.Create(track.Left, track.Top, width, track.Height), 1.5f, 1.5f, Fill(color));
	}
}
