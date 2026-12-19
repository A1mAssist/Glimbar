using System;
using System.Collections.Generic;
using Glimbar.Core.Agents;
using Glimbar.Platform.Windows;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed partial class NotificationPainter(IIslandPaintContext context, ScrollingPainter scrolling, AgentsPainter agents) : IslandPainterBase(context)
{
	private readonly ScrollingPainter _scrolling = scrolling;
	private readonly AgentsPainter _agents = agents;
	private readonly Dictionary<(SKRect Bounds, SKColor Top, SKColor Bottom), SKShader> _noticeIconGradientShaders = new();
	private NotificationItem? _previousNotification;
	private int _previousNotificationIndex;
	private float _notificationSlide;

	internal bool NoticeClockTime { get; set; }

	internal (float Content, float Viewport) NoticeScrollMetrics { get; private set; }

	internal void DrawNotificationHud(SKCanvas canvas, SKRect bounds, float opacity, HudContent hud)
	{
		NotificationItem? notification = hud.Notification;
		if (notification is null)
		{
			return;
		}
		RegisterHit(IslandHit.Notification, bounds);
		bool hasStack = hud.StackCount > 1;
		int selectedIndex = Math.Clamp(hud.StackIndex, 0, Math.Max(0, hud.StackCount - 1));
		float slide = AdvanceNotificationSlide(notification, selectedIndex, opacity, _frameDeltaSeconds);
		if (hasStack)
		{
			DrawNotificationStackLayers(canvas, bounds, opacity, hud.StackCount - 1 - selectedIndex);
			DrawNotificationStackIndicator(canvas, bounds, opacity, selectedIndex, hud.StackCount);
		}

		float indicatorWidth = hasStack ? MeasureNotificationStackIndicator(hud.StackCount) : 0f;
		float cardOpacity = opacity * (1f - MathF.Abs(slide) * 0.8f);
		canvas.Save();
		canvas.Translate(0f, slide * 18f);
		DrawNotificationCard(canvas, bounds, cardOpacity, notification, indicatorWidth);
		canvas.Restore();
	}

	internal float AdvanceNotificationSlide(NotificationItem notification, int selectedIndex, float opacity, float deltaSeconds)
	{
		// Two deliveries can have identical record values. Only a new instance starts a slide.
		if (!ReferenceEquals(notification, _previousNotification))
		{
			bool animateChange = _previousNotification is not null && opacity > 0.5f;
			float direction = selectedIndex > _previousNotificationIndex ? 1f : -1f;
			_notificationSlide = animateChange ? direction : 0f;
			_previousNotification = notification;
		}
		_previousNotificationIndex = selectedIndex;
		_notificationSlide = EaseValueTowardsTarget(_notificationSlide, 0f, 16f, deltaSeconds);
		if (MathF.Abs(_notificationSlide) > 0.01f)
		{
			RequestRedraw();
		}
		else
		{
			_notificationSlide = 0f;
		}
		return _notificationSlide;
	}

	private float MeasureNotificationStackIndicator(int stackCount)
	{
		if (stackCount > 5)
		{
			return MeasureTextWidth(_monoCaptionFont, "9/9") + 6f;
		}
		return 12f;
	}

	private void DrawNotificationStackIndicator(SKCanvas canvas, SKRect bounds, float opacity, int selectedIndex, int stackCount)
	{
		float right = bounds.Right - 16f;
		if (stackCount > 5)
		{
			_textPaint.Color = GetMutedTextColor(153, opacity);
			DrawText(canvas, $"{selectedIndex + 1}/{stackCount}", right + 2f, bounds.MidY + 4f, SKTextAlign.Right, _monoCaptionFont, _textPaint);
			return;
		}
		float indicatorHeight = (stackCount - 1) * 8f + 10f;
		float top = bounds.MidY - indicatorHeight / 2f;
		for (int index = 0; index < stackCount; index++)
		{
			bool selected = index == selectedIndex;
			float dotHeight = selected ? 10f : 4f;
			_fillPaint.Color = selected ? GetAccentColor().WithAlpha((byte)(230f * opacity))
				: GetForegroundColor().WithAlpha((byte)(76f * opacity));
			canvas.DrawRoundRect(SKRect.Create(right - 2f, top, 4f, dotHeight), 2f, 2f, _fillPaint);
			top += dotHeight + 4f;
		}
	}

	private void DrawNotificationStackLayers(SKCanvas canvas, SKRect bounds, float opacity, int remaining)
	{
		if (remaining > 0)
		{
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)(28f * opacity));
			float radius = ScaleByPanelFactor(6f);
			var layer = new SKRect(bounds.Left + 44f, bounds.Bottom - 7f, bounds.Right - 44f, bounds.Bottom + 6f);
			canvas.DrawRoundRect(layer, radius, radius, _fillPaint);
		}
	}

	private void DrawNotificationCard(SKCanvas canvas, SKRect bounds, float opacity, NotificationItem notification, float indicatorWidth)
	{
		byte alpha = (byte)(255f * opacity);
		const float iconSize = 36f;
		SKRect iconBounds = SKRect.Create(bounds.Left + 18f, bounds.MidY - iconSize / 2f, iconSize, iconSize);
		float iconRadius = ScaleByPanelFactor(9f);
		if (notification.Icon != null)
		{
			canvas.Save();
			ClipRoundRect(canvas, iconBounds, iconRadius);
			canvas.DrawImage(notification.Icon, GetAspectFillRect(notification.Icon, iconBounds), MipmapSampling, GetSolidPaintForColor(GetForegroundColor().WithAlpha(alpha)));
			canvas.Restore();
		}
		else
		{
			_fillPaint.Color = GetContrastColor().WithAlpha((byte)(31f * opacity));
			DrawRoundRect(canvas, iconBounds, iconRadius, _fillPaint);
			if (GetNoticeAgentKind(notification.Glyph) is AgentKind agentKind)
			{
				_agents.DrawAgentBrandGlyph(canvas, agentKind, iconBounds.MidX, iconBounds.MidY, iconSize * 0.54f, AgentsPainter.GetAgentKindColor(agentKind).WithAlpha(alpha));
			}
			else if (notification.Glyph != NoticeGlyph.None)
			{
				DrawNoticeGlyph(canvas, notification.Glyph, iconBounds.MidX, iconBounds.MidY, iconSize * 0.5f, GetForegroundColor().WithAlpha((byte)(224f * opacity)));
			}
			else
			{
				_textPaint.Color = GetForegroundColor().WithAlpha((byte)(204f * opacity));
				string initial = notification.AppName.Length > 0 ? notification.AppName[..1].ToUpperInvariant() : "•";
				DrawText(canvas, initial, iconBounds.MidX, iconBounds.MidY + 6f, SKTextAlign.Center, _titleFont, _textPaint);
			}
		}
		float textLeft = iconBounds.Right + 14f;
		float textWidth = bounds.Right - 18f - indicatorWidth - textLeft;
		_textPaint.Color = GetForegroundColor().WithAlpha(alpha);
		DrawText(canvas, EllipsizeText(notification.Title, _titleFont, textWidth), textLeft, bounds.MidY - 4f, SKTextAlign.Left, _titleFont, _textPaint);
		_textPaint.Color = GetMutedTextColor(153, opacity);
		string body = notification.Body.Length > 0 ? notification.Body : notification.AppName;
		DrawText(canvas, EllipsizeText(body, _bodyFont, textWidth), textLeft, bounds.MidY + 16f, SKTextAlign.Left, _bodyFont, _textPaint);
	}

	private void DrawPanelFooter(SKCanvas canvas, SKRect panelBounds, SKRect inset, float opacity, string summary, string actionLabel, IslandHit hit)
	{
		float summaryWidth = summary.Length > 0 ? MeasureTextWidth(_captionFont, summary) : 0f;
		float actionWidth = MeasureTextWidth(_captionFont, actionLabel);
		float totalWidth = summaryWidth + (summaryWidth > 0f ? 14f : 0f) + actionWidth;
		float left = inset.MidX - totalWidth / 2f;
		float baseline = panelBounds.Bottom - 8f;
		if (summaryWidth > 0f)
		{
			_textPaint.Color = GetMutedTextColor(128, opacity);
			DrawText(canvas, summary, left, baseline, SKTextAlign.Left, _captionFont, _textPaint);
			left += summaryWidth + 14f;
		}
		_textPaint.Color = GetMutedTextColor(153, opacity);
		DrawText(canvas, actionLabel, left, baseline, SKTextAlign.Left, _captionFont, _textPaint);
		RegisterHit(hit, SKRect.Create(left - 8f, panelBounds.Bottom - 20f, actionWidth + 16f, 18f));
	}

	internal override void ResetCaches(bool releaseSurfaces)
	{
		InvalidateNoticeCaches();
		if (releaseSurfaces)
			DisposeResources();
	}

	internal override void DisposeResources()
	{
		InvalidateNoticeCaches();
		ClearNoticeIconGradientShaders();
	}
}
