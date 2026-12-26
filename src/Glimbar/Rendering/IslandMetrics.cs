using System;

namespace Glimbar.Rendering;

public sealed record IslandMetrics
{
	public static readonly IslandMetrics Default = new IslandMetrics();

	public float TopOffset { get; set; }

	public float NotchFlare { get; set; }

	public float StagePadding { get; set; }

	public float IdleWidth { get; set; }

	public float IdleHeight { get; set; }

	public float CompactWidth { get; set; }

	public float CompactHeight { get; set; }

	public float CompactTitleWidth { get; set; }

	public float HudWidth { get; set; }

	public float HudHeight { get; set; }

	public float HudSeconds { get; set; }

	public float BatteryHudSeconds { get; set; }

	public float NotificationWidth { get; set; }

	public float NotificationHeight { get; set; }

	public float NotificationSeconds { get; set; }

	public float AttentionSeconds { get; set; }

	public float ReminderCardWidth { get; set; }

	public float WelcomeSeconds { get; set; }

	public float SlimWidth { get; set; }

	public float SlimHeight { get; set; }

	public float ExpandedWidth { get; set; }

	public float ExpandedHeight { get; set; }

	public float ExpandedRadius { get; set; }

	public float MusicHeight { get; set; }

	public float ShelfHeight { get; set; }

	public float ShelfRowStep { get; set; }

	public int ShelfBaseRows { get; set; }

	public int ShelfMaxRows { get; set; }

	public float ClipboardHeight { get; set; }

	public float WidgetsHeight { get; set; }

	public float WidgetsOneRowHeight { get; set; }

	public float TilesHeight { get; set; }

	public float ControlsHeight { get; set; }

	public float LauncherHeight { get; set; }

	public float CapturesHeight { get; set; }

	public float NotificationsHeight { get; set; }

	public float PhoneShareHeight { get; set; }

	public float CallHeight { get; set; }

	public float TabsTop { get; set; }

	public float TabSize { get; set; }

	public float TabSpacing { get; set; }

	public float TimerPillWidth { get; set; }

	public float ActivityPillWidth { get; set; }

	public float DownloadPillWidth { get; set; }

	public float RecordingPillWidth { get; set; }

	public float AgentPillWidth { get; set; }

	public float AgentPillArtSize { get; set; }

	public float AgentPillArtInset { get; set; }

	public float AgentsHeight { get; set; }

	public float ProxyHeight { get; set; }

	public float TickerStripHeight { get; set; }

	public float PrivacyDotRadius { get; set; }

	public float OverlayWidth { get; set; }

	public float OverlayHeight { get; set; }

	public float CompactArtSize { get; set; }

	public float CompactArtInset { get; set; }

	public float CompactArtRadius { get; set; }

	public float ExpandedArtSize { get; set; }

	public float ExpandedArtInset { get; set; }

	public float ExpandedArtTop { get; set; }

	public float ExpandedArtRadius { get; set; }

	public float TitleSize { get; set; }

	public float SubtitleSize { get; set; }

	public float ClockSize { get; set; }

	public float OverlayRestSlackDip { get; set; }

	public float SlimHoverHeight { get; set; }

	public float SideIdleWidth { get; set; }

	public float SideIdleHeight { get; set; }

	public float SideCompactWidth { get; set; }

	public float SideCompactHeight { get; set; }

	public float SideActivityHeight { get; set; }

	public float SideHudHeight { get; set; }

	public float SideMargin { get; set; }

	public float HiddenHoverHeight { get; set; }

	public float HoverSlack { get; set; }

	public float ShelfMaxHeight => ShelfHeight + (float)(ShelfMaxRows - ShelfBaseRows) * ShelfRowStep;

	public float MaxExpandedHeight => MathF.Max(MathF.Max(MathF.Max(MathF.Max(ExpandedHeight, MusicHeight), ShelfMaxHeight), MathF.Max(MathF.Max(PhoneShareHeight, TilesHeight), MathF.Max(ControlsHeight, MathF.Max(LauncherHeight, NotificationsHeight)))), MathF.Max(MathF.Max(MathF.Max(ClipboardHeight, WidgetsHeight + TickerStripHeight), MathF.Max(CallHeight, CapturesHeight)), ProxyHeight));

	public IslandMetrics()
	{
		this.TopOffset = 6f;
		this.NotchFlare = 10f;
		this.StagePadding = 28f;
		this.IdleWidth = 128f;
		this.IdleHeight = 32f;
		this.CompactWidth = 212f;
		this.CompactHeight = 36f;
		this.CompactTitleWidth = 280f;
		this.HudWidth = 276f;
		this.HudHeight = 36f;
		this.HudSeconds = 1.4f;
		this.BatteryHudSeconds = 2.5f;
		this.NotificationWidth = 380f;
		this.NotificationHeight = 72f;
		this.NotificationSeconds = 2.5f;
		this.AttentionSeconds = 5f;
		this.ReminderCardWidth = 400f;
		this.WelcomeSeconds = 10f;
		this.SlimWidth = 96f;
		this.SlimHeight = 5f;
		this.ExpandedWidth = 400f;
		this.ExpandedHeight = 150f;
		this.ExpandedRadius = 36f;
		this.MusicHeight = 166f;
		this.ShelfHeight = 156f;
		this.ShelfRowStep = 96f;
		this.ShelfBaseRows = 1;
		this.ShelfMaxRows = 1;
		this.ClipboardHeight = 196f;
		this.WidgetsHeight = 192f;
		this.WidgetsOneRowHeight = 112f;
		this.TilesHeight = 196f;
		this.ControlsHeight = 204f;
		this.LauncherHeight = 160f;
		this.CapturesHeight = 268f;
		this.NotificationsHeight = 232f;
		this.PhoneShareHeight = 210f;
		this.CallHeight = 176f;
		this.TabsTop = 7f;
		this.TabSize = 12f;
		this.TabSpacing = 22f;
		this.TimerPillWidth = 150f;
		this.ActivityPillWidth = 186f;
		this.DownloadPillWidth = 290f;
		this.RecordingPillWidth = 250f;
		this.AgentPillWidth = 290f;
		this.AgentPillArtSize = 20f;
		this.AgentPillArtInset = 8f;
		this.AgentsHeight = 220f;
		this.ProxyHeight = 244f;
		this.TickerStripHeight = 30f;
		this.PrivacyDotRadius = 3.5f;
		this.OverlayWidth = 440f;
		this.OverlayHeight = 24f;
		this.CompactArtSize = 24f;
		this.CompactArtInset = 6f;
		this.CompactArtRadius = 6f;
		this.ExpandedArtSize = 74f;
		this.ExpandedArtInset = 22f;
		this.ExpandedArtTop = 32f;
		this.ExpandedArtRadius = 14f;
		this.TitleSize = 16f;
		this.SubtitleSize = 13f;
		this.ClockSize = 11f;
		this.OverlayRestSlackDip = 6f;
		this.SlimHoverHeight = 9f;
		this.SideIdleWidth = 32f;
		this.SideIdleHeight = 112f;
		this.SideCompactWidth = 40f;
		this.SideCompactHeight = 164f;
		this.SideActivityHeight = 128f;
		this.SideHudHeight = 154f;
		this.SideMargin = 12f;
		this.HiddenHoverHeight = 6f;
		this.HoverSlack = 12f;
	}
}
