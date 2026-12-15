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
	private const float BadgeOverhang = 5f;
	private const float IndicatorHeight = 3f;
	private const float IndicatorOffset = 6.5f;
	private static readonly SKColor BadgeColor = new(232, 17, 35);
	private static readonly SKColor FailedProgressColor = new(255, 69, 58);
	private static readonly AppBadge ExplorerBadge = new(0, BadgeGlyph.NewMessage);

	private void DrawAppSlot(SKCanvas canvas, SKRect bounds, TaskbarApp app, TaskbarScene scene, float scale)
	{
		var normalBounds = SKRect.Create(bounds.MidX - AppIconSize / 2f, bounds.MidY - AppIconSize / 2f - 2f, AppIconSize, AppIconSize);
		float size = AppIconSize * scale;
		bool enlarged = scale > 1f;
		var iconBounds = enlarged
			? SKRect.Create(bounds.MidX - size / 2f, normalBounds.Bottom - size, size, size)
			: SnapIconBounds(normalBounds);

		DrawAppIcon(canvas, iconBounds, app, scene, enlarged);
		DrawSlotBadge(canvas, iconBounds, app, scene);
		if (app.IsRunning)
		{
			DrawRunningIndicator(canvas, bounds, app);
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
		if (app.IsRunning && scene.BadgeOf is { } getWindowBadge)
		{
			nint? window = TrayAppResolver.FindPreferredWindowHandle(app.Windows, getWindowBadge, static (get, handle) => get(handle) != null);
			// A window badge may disappear between selecting the window and reading its image.
			if (window is nint handle && getWindowBadge(handle) is { } badgeImage)
			{
				DrawIconImage(canvas, badgeImage, GetBadgeBounds(iconBounds, BadgeSize));
				return;
			}
		}

		if (scene.AppBadgeOf?.Invoke(app.AppKey) is { IsEmpty: false } badge)
		{
			DrawAppBadge(canvas, iconBounds, badge);
		}
		else if (app.IsRunning && scene.ExplorerBadgeOf?.Invoke(app.AppKey) == true)
		{
			DrawAppBadge(canvas, iconBounds, ExplorerBadge);
		}
	}

	private SKRect GetBadgeBounds(SKRect icon, float width) => SnapIconBounds(SKRect.Create(
		icon.Right - width + BadgeOverhang, icon.Bottom - BadgeSize + BadgeOverhang, width, BadgeSize));

	private void DrawAppBadge(SKCanvas canvas, SKRect icon, AppBadge badge)
	{
		var paint = Fill(BadgeColor);
		if (badge.Count <= 0)
		{
			const float dotSize = 9f;
			var dot = SKRect.Create(icon.Right - dotSize + BadgeOverhang - 2f, icon.Bottom - dotSize + BadgeOverhang - 2f, dotSize, dotSize);
			canvas.DrawOval(dot, paint);
			return;
		}
		string text = badge.Text;
		float width = MathF.Max(BadgeSize, MeasureText(text, _badgeFont) + 9f);
		SKRect bounds = GetBadgeBounds(icon, width);
		canvas.DrawRoundRect(bounds, BadgeSize / 2f, BadgeSize / 2f, paint);
		DrawText(canvas, text, bounds.MidX, bounds.MidY + _badgeFont.Size * 0.36f, _badgeFont, SKColors.White);
	}

	private void DrawRunningIndicator(SKCanvas canvas, SKRect bounds, TaskbarApp app)
	{
		TaskProgress progress = app.Progress;
		if (progress.Kind != TaskProgressKind.None)
		{
			DrawTaskProgress(canvas, bounds, progress);
			return;
		}

		bool active = app.IsActive;
		float width = active ? 16f : 6f;
		var paint = Fill(app.IsFlashing ? AttentionColor : active ? Theme.Accent : SecondaryColor);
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
