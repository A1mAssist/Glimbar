using System;
using Glimbar.Core.Activities;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Scene;

namespace Glimbar.Rendering;

internal static class CardPanelSpringTargets
{
	internal const float ActivityRowHeight = 32f;

	public static SpringVector Idle(IslandMetrics metrics, float idleWidth, bool sidePlacement)
	{
		return OrientForSidePlacement(sidePlacement, idleWidth, metrics.IdleHeight, metrics.SideIdleWidth, metrics.SideIdleHeight);
	}

	public static SpringVector Expanded(
		IslandMetrics metrics,
		CardPanel panel,
		int shelfRowCount,
		bool hasActiveCapture,
		int widgetColumnCount,
		bool showTickerStrip,
		int activityCount = 0)
	{
		float height = GetPanelHeight(metrics, panel, shelfRowCount, hasActiveCapture, widgetColumnCount, showTickerStrip, activityCount);
		return new SpringVector(metrics.ExpandedWidth, height);
	}

	public static SpringVector Compact(
		IslandMetrics metrics,
		bool sidePlacement,
		bool hasMediaSession,
		IslandActivity primaryActivity,
		bool titleInPill,
		float? compactMediaTitleWidth = null,
		float? compactAgentWidth = null)
	{
		return sidePlacement
			? new SpringVector(metrics.SideCompactWidth, primaryActivity == IslandActivity.Media ? metrics.SideCompactHeight : metrics.SideActivityHeight)
			: new SpringVector(GetCompactPillWidth(metrics, hasMediaSession, primaryActivity, titleInPill, compactMediaTitleWidth, compactAgentWidth), metrics.CompactHeight);
	}

	public static SpringVector Slim(IslandMetrics metrics, bool sidePlacement)
	{
		return OrientForSidePlacement(sidePlacement, metrics.SlimWidth, metrics.SlimHeight, metrics.SlimHeight, metrics.SlimWidth);
	}

	public static SpringVector Hud(IslandMetrics metrics, HudKind hudKind, bool sidePlacement, float inputSwitchWidth)
	{
		if (hudKind == HudKind.InputSwitch)
		{
			return new SpringVector(inputSwitchWidth, metrics.HudHeight);
		}
		if (hudKind == HudKind.Reminder)
		{
			return new SpringVector(metrics.ReminderCardWidth, metrics.NotificationHeight);
		}
		if (CardPanelModeRules.IsNotificationSizedHud(hudKind))
		{
			return new SpringVector(metrics.NotificationWidth, metrics.NotificationHeight);
		}
		return sidePlacement && hudKind is HudKind.Volume or HudKind.Brightness
			? new SpringVector(metrics.SideCompactWidth, metrics.SideHudHeight)
			: new SpringVector(metrics.HudWidth, metrics.HudHeight);
	}

	public static SpringVector Overlay(IslandMetrics metrics, float stripWidth)
	{
		return new SpringVector(stripWidth, metrics.OverlayHeight);
	}

	public static SpringVector Hidden(IslandMetrics metrics, bool sidePlacement)
	{
		return OrientForSidePlacement(sidePlacement, metrics.SlimWidth, 0f, 0f, metrics.SlimWidth);
	}

	public static float TopOffset(IslandMode mode, bool notchShape, float topGap)
	{
		bool hideTopOffset = mode is IslandMode.Slim or IslandMode.Hidden;
		return (hideTopOffset || notchShape) ? 0f : topGap;
	}

	public static SpringVector CompactArtAnchor(IslandMetrics metrics, bool sidePlacement, float compactArtworkInset)
	{
		if (!sidePlacement)
		{
			return new SpringVector(compactArtworkInset, (metrics.CompactHeight - metrics.CompactArtSize) / 2f);
		}
		return new SpringVector((metrics.SideCompactWidth - metrics.CompactArtSize) / 2f, (metrics.SideCompactWidth - metrics.CompactArtSize) / 2f);
	}

	public static float GetPanelHeight(
		IslandMetrics metrics,
		CardPanel panel,
		int shelfRowCount,
		bool hasActiveCapture,
		int widgetColumnCount,
		bool showTickerStrip,
		int activityCount = 0)
	{
		return panel switch
		{
			CardPanel.Activities => 42f + ActivityRowHeight * activityCount,
			CardPanel.Shelf => metrics.ShelfHeight + (float)Math.Clamp(shelfRowCount - metrics.ShelfBaseRows, 0, metrics.ShelfMaxRows - metrics.ShelfBaseRows) * metrics.ShelfRowStep,
			CardPanel.Phone => metrics.PhoneShareHeight,
			CardPanel.Controls => metrics.ControlsHeight,
			CardPanel.Launcher => !hasActiveCapture ? metrics.LauncherHeight : metrics.CapturesHeight,
			CardPanel.Clipboard => metrics.ClipboardHeight,
			CardPanel.Notifications => metrics.NotificationsHeight,
			CardPanel.Tiles => metrics.TilesHeight,
			CardPanel.Widgets => ((widgetColumnCount == 1) ? metrics.WidgetsOneRowHeight : metrics.WidgetsHeight) + (showTickerStrip ? metrics.TickerStripHeight : 0f),
			CardPanel.Call => metrics.CallHeight,
			CardPanel.Agents => metrics.AgentsHeight,
			CardPanel.Proxy => metrics.ProxyHeight,
			CardPanel.Media => metrics.MusicHeight,
			_ => metrics.ExpandedHeight,
		};
	}

	private static SpringVector OrientForSidePlacement(bool sidePlacement, float horizontalWidth, float horizontalHeight, float sideWidth, float sideHeight)
	{
		return sidePlacement
			? new SpringVector(sideWidth, sideHeight)
			: new SpringVector(horizontalWidth, horizontalHeight);
	}

	private static float GetCompactPillWidth(IslandMetrics metrics, bool hasMediaSession, IslandActivity primaryActivity,
		bool titleInPill, float? compactMediaTitleWidth, float? compactAgentWidth)
	{
		if (primaryActivity == IslandActivity.Media && hasMediaSession)
		{
			return titleInPill ? compactMediaTitleWidth ?? metrics.CompactTitleWidth : metrics.CompactWidth;
		}
		switch (primaryActivity)
		{
			case IslandActivity.FocusTimer:
				return metrics.TimerPillWidth;
			case IslandActivity.Download:
			case IslandActivity.Export:
				return metrics.DownloadPillWidth;
			case IslandActivity.Call:
				return metrics.ActivityPillWidth;
			case IslandActivity.Recording:
				return metrics.RecordingPillWidth;
			case IslandActivity.Agent:
				return compactAgentWidth ?? metrics.AgentPillWidth;
		}
		return metrics.TimerPillWidth;
	}
}
