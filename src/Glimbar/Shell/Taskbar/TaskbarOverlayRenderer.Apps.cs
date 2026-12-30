using System;
using Glimbar.Core.Common;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Rendering;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

public sealed partial class TaskbarOverlayRenderer
{
	private const float AppIconSize = 24f;
	private const float BadgeSize = 16f;
	private const float BadgeOverhang = 3f;
	private const float IndicatorHeight = 3f;
	private const float IndicatorOffset = 6.5f;
	internal bool ShowAppProgress
	{
		get;
		set
		{
			if (field != value) DisposeStaticFrame();
			field = value;
		}
	} = true;

	private static readonly SKColor FailedProgressColor = new(255, 69, 58);
	private SKColor BadgeSurface => _lightSurface ? new SKColor(249, 249, 249) : new SKColor(43, 42, 51);
	private SKColor BadgeForeground => _lightSurface ? new SKColor(28, 28, 30) : SKColors.White;

	private void DrawAppSlot(SKCanvas canvas, SKRect bounds, TaskbarApp app, TaskbarScene scene, float scale)
	{
		float iconSize = AppIconSize * IconScale;
		var normalBounds = SKRect.Create(bounds.MidX - iconSize / 2f, bounds.MidY - iconSize / 2f - 2f, iconSize, iconSize);
		bool enlarged = scale > 1f;
		bool flashing = app.IsFlashing || IsAttentionApp(app);
		float attentionPulse = flashing ? GetAttentionPulse() : 0f;
		float breathe = 1f + 0.06f * attentionPulse;
		float size = iconSize * scale * breathe;
		var iconBounds = flashing
			? SKRect.Create(normalBounds.MidX - size / 2f, normalBounds.MidY - size / 2f, size, size)
			: enlarged
				? SKRect.Create(bounds.MidX - size / 2f, normalBounds.Bottom - size, size, size)
				: SnapIconBounds(normalBounds);

		if (flashing)
		{
			DrawAttentionHighlight(canvas, bounds, attentionPulse);
			DrawAttentionGlow(canvas, iconBounds, attentionPulse);
		}
		DrawAppIcon(canvas, iconBounds, app, scene, enlarged, flashing);
		DrawSlotBadge(canvas, iconBounds, app, scene);
		if (app.IsRunning)
		{
			DrawRunningIndicator(canvas, bounds, app, attentionPulse);
			if (scene.AppAudio?.TryGetValue(app.AppKey, out var badge) == true)
				DrawAppAudio(canvas, bounds, badge.Muted, scale);
		}
	}

	private const float AudioInset = 10f;

	internal static bool HitsAppAudio(SKRectI slot, SKPointI point, float scale) => slot.Contains(point.X, point.Y) &&
		point.X - slot.Left < AudioInset * 2 * scale && point.Y - slot.Top < AudioInset * 2 * scale;

	private void DrawAppAudio(SKCanvas canvas, SKRect bounds, bool muted, float scale)
	{
		// Anchor to the upright slot rather than the animated icon so the target stays under the pointer.
		if (IsVertical && scale > 1f)
		{
			float lift = DockLift * (scale - 1f) / 2f;
			bounds.Offset(Edge == IslandSide.Left ? -lift : lift, -lift);
		}
		float x = bounds.Left + AudioInset, y = bounds.Top + AudioInset;
		canvas.DrawCircle(x, y, 8.5f, Fill(BadgeSurface));
		DrawBadgeRing(canvas, SKRect.Create(x - 8.5f, y - 8.5f, 17f, 17f), 8.5f);
		IconPainter.DrawCenteredIcon(canvas, muted ? GlimbarIcon.VolumeX : GlimbarIcon.Volume, x, y, 13f,
			muted ? (_lightSurface ? new SKColor(183, 38, 42) : new SKColor(255, 129, 122)) : BadgeForeground);
	}

	private void DrawAppIcon(SKCanvas canvas, SKRect bounds, TaskbarApp app, TaskbarScene scene, bool enlarged, bool flashing)
	{
		if (enlarged && scene.LargeIcons != null && scene.LargeIcons.TryGetValue(app.AppKey, out var largeIcon))
		{
			DrawIconImage(canvas, largeIcon, bounds);
		}
		else if (scene.AppIcons.TryGetValue(app.AppKey, out var icon))
		{
			// Dock and attention animations use fractional bounds; never quantize those frames.
			if (!enlarged && !flashing && icon.Width == icon.Height && icon.Width > bounds.Width * _renderScale + 0.5f)
				icon = IconSizes.Fit(icon, (int)MathF.Round(bounds.Width * _renderScale));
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
		if (badge.Count <= 0)
		{
			float centerX = icon.Right - BadgeSize / 2f + BadgeOverhang;
			float centerY = icon.Top + BadgeSize / 2f - BadgeOverhang;
			const float dotSize = 8.5f;
			var dot = SKRect.Create(centerX - dotSize / 2f, centerY - dotSize / 2f, dotSize, dotSize);
			canvas.DrawOval(dot, Fill(BadgeSurface));
			DrawBadgeRing(canvas, dot, dotSize / 2f);
			return;
		}
		string text = badge.Text;
		DrawCountBadge(canvas, GetBadgeBounds(icon, CountBadgeWidth(text)), text, BadgeForeground);
	}

	private float CountBadgeWidth(string text) => MathF.Max(BadgeSize, MeasureText(text, _badgeFont) + 9f);

	private void DrawCountBadge(SKCanvas canvas, SKRect bounds, string text, SKColor foreground)
	{
		canvas.DrawRoundRect(bounds, BadgeSize / 2f, BadgeSize / 2f, Fill(BadgeSurface));
		DrawBadgeRing(canvas, bounds, BadgeSize / 2f);
		DrawText(canvas, text, bounds.MidX, bounds.MidY + _badgeFont.Size * 0.36f, _badgeFont, foreground);
	}

	private void DrawBadgeRing(SKCanvas canvas, SKRect bounds, float radius)
	{
		SKColor ring = _lightSurface ? new SKColor(0, 0, 0, 34) : new SKColor(255, 255, 255, 42);
		PrepareStatusStroke(ring);
		_strokePaint.StrokeWidth = 1f;
		canvas.DrawRoundRect(SKRect.Inflate(bounds, -0.5f, -0.5f), MathF.Max(0f, radius - 0.5f), MathF.Max(0f, radius - 0.5f), _strokePaint);
	}

	private void DrawRunningIndicator(SKCanvas canvas, SKRect bounds, TaskbarApp app, float attentionPulse)
	{
		TaskProgress progress = ShowAppProgress ? app.Progress : TaskProgress.None;
		if (progress.Kind != TaskProgressKind.None)
		{
			DrawTaskProgress(canvas, bounds, progress);
			return;
		}

		if (app.IsFlashing)
		{
			// Windows 11's pill extends toward the active width and back.
			float flashWidth = app.IsActive ? 16f : 6f + 10f * attentionPulse;
			var flashMarker = SKRect.Create(bounds.MidX - flashWidth / 2f, bounds.Bottom - IndicatorOffset, flashWidth, IndicatorHeight);
			canvas.DrawRoundRect(flashMarker, 1.5f, 1.5f, Fill(AttentionColor));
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
		float width = track.Width * Math.Clamp(progress.Fraction, 0f, 1f);
		if (width > 0f)
			canvas.DrawRoundRect(SKRect.Create(track.Left, track.Top, width, track.Height), 1.5f, 1.5f, Fill(color));
	}
}
