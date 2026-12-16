using Glimbar.Core.Integrations;
using Glimbar.Rendering;
using Glimbar.Scene;

namespace Glimbar.Tests;

public sealed class CardPanelControllerModeRulesTests
{
	private static readonly CardPanelModeState Open = new()
	{
		OpenRequested = true,
		AllowExpansionWithoutMedia = true
	};

	[Theory]
	[InlineData(HudKind.Reminder, IslandMode.Hud)]
	[InlineData(HudKind.Welcome, IslandMode.Hud)]
	[InlineData(HudKind.Notification, IslandMode.Hud)]
	[InlineData(HudKind.Copied, IslandMode.Hud)]
	[InlineData(HudKind.TimerDone, IslandMode.Hud)]
	[InlineData(HudKind.Volume, IslandMode.Expanded)]
	[InlineData(HudKind.Charging, IslandMode.Expanded)]
	public void OpeningOverAnOverlay_RespectsBlockingHudOnlyWhileVisible(HudKind kind, IslandMode expected)
	{
		var state = Open with { OverlayActive = true, HudVisible = true, HudKind = kind };
		Assert.Equal(expected, CardPanelModeRules.DetermineMode(state));
		Assert.Equal(IslandMode.Expanded, CardPanelModeRules.DetermineMode(state with { HudVisible = false }));
	}

	[Fact]
	public void ForcedSlimAppliesUntilThePanelIsOpened()
	{
		var state = Open with { ForceSlim = true, OverlayActive = true };
		Assert.Equal(IslandMode.Slim, CardPanelModeRules.DetermineMode(state with { OpenRequested = false }));
		Assert.Equal(IslandMode.Expanded, CardPanelModeRules.DetermineMode(state));
	}

	[Fact]
	public void DefaultStateIsIdleAndCoveredStateCanOpenNormally()
	{
		Assert.Equal(IslandMode.Idle, CardPanelModeRules.DetermineMode(new CardPanelModeState()));
		var state = new CardPanelModeState { Covered = true, SlimWhenCovered = true };
		Assert.Equal(IslandMode.Slim, CardPanelModeRules.DetermineMode(state));
		state = state with { OpenRequested = true, AllowExpansionWithoutMedia = true };
		Assert.Equal(IslandMode.Expanded, CardPanelModeRules.DetermineMode(state));
	}

	[Fact]
	public void DefaultControllerAllowsPanelSelectionAndExpansion()
	{
		var controller = new CardPanelController(new IslandMetrics());
		Assert.Equal(IslandMode.Idle, controller.Mode);
		Assert.True(controller.CanExpand);
		Assert.True(controller.IsPanelAvailable(CardPanel.Shelf));
		Assert.True(controller.IsPanelAvailable(CardPanel.Clipboard));

		controller.SelectPanel(CardPanel.Shelf);
		controller.SetOpenRequested(true);

		Assert.Equal(IslandMode.Expanded, controller.Mode);
		Assert.Equal(CardPanel.Shelf, controller.CurrentPanel);
	}

	[Theory]
	[InlineData(0)]
	[InlineData(3)]
	public void RepositionDuringPanelSwitchCommitsTheDestinationBeforeSnappingBounds(int elapsedFrames)
	{
		var metrics = new IslandMetrics();
		var controller = new CardPanelController(metrics);
		controller.SelectPanel(CardPanel.Shelf);
		controller.SetOpenRequested(true);
		controller.SnapToTargets();
		controller.SelectPanel(CardPanel.Clipboard);
		for (int frame = 0; frame < elapsedFrames; frame++)
			controller.AdvanceAnimations(1f / 60);
		Assert.Equal(CardPanel.Shelf, controller.CurrentPanel);

		controller.SnapToTargets();
		Assert.Equal(CardPanel.Clipboard, controller.CurrentPanel);
		Assert.Equal((metrics.ExpandedWidth, metrics.ClipboardHeight), (controller.Width, controller.Height));
		Assert.Equal(1f, controller.ExpandedOpacity);
		Assert.False(controller.IsAnimating);
		for (int frame = 0; frame < 90; frame++)
			controller.AdvanceAnimations(1f / 60);
		Assert.Equal(CardPanel.Clipboard, controller.CurrentPanel);
		Assert.False(controller.IsAnimating);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void RepositionAndMediaChangesPreserveTheConfiguredLayout(bool side)
	{
		var metrics = new IslandMetrics();
		var controller = new CardPanelController(metrics);
		controller.SetTopGap(8f);
		controller.SetIdleWidth(152f);
		controller.SetSidePlacement(side);
		controller.SnapToTargets();
		Assert.Equal(side ? (metrics.SideIdleWidth, metrics.SideIdleHeight) : (152f, metrics.IdleHeight),
			(controller.Width, controller.Height));

		controller.SetLiveActivity(LiveActivity.Download);
		controller.SnapToTargets();
		Assert.Equal(side ? (metrics.SideCompactWidth, metrics.SideActivityHeight) : (metrics.DownloadPillWidth, metrics.CompactHeight),
			(controller.Width, controller.Height));

		controller.SetMediaSessionAvailable(true);
		controller.SetTitleInPill(true);
		controller.SnapToTargets();
		Assert.Equal(side ? (metrics.SideCompactWidth, metrics.SideCompactHeight) : (metrics.CompactTitleWidth, metrics.CompactHeight),
			(controller.Width, controller.Height));
	}

	[Fact]
	public void SnapSettlesBothCaptureAnimationsWithoutChangingTheSelection()
	{
		var controller = new CardPanelController(new IslandMetrics());
		controller.OpenCaptures(CaptureKind.Screenshot);
		controller.SetCaptureTarget(3, 5);
		controller.SetCaptureScrollTarget(40, 100);
		controller.SelectCapture(2);
		controller.AdvanceAnimations(1f / 60);
		Assert.True(controller.IsAnimating);

		controller.SnapToTargets();
		Assert.Equal(3f, controller.CapturePosition);
		Assert.Equal(40f, controller.CaptureScrollOffset);
		Assert.Equal(2, controller.SelectedCaptureIndex);
		Assert.False(controller.IsAnimating);
	}

	[Theory]
	[InlineData(HudKind.Notification, 380f, 72f, true)]
	[InlineData(HudKind.Reminder, 400f, 72f, true)]
	[InlineData(HudKind.Volume, 236f, 36f, false)]
	public void HudKeepsItsNormalSize(HudKind kind, float expectedWidth, float expectedHeight, bool expectedLarge)
	{
		var controller = new CardPanelController(new IslandMetrics());
		controller.UpdateHud(true, kind);
		controller.SnapToTargets();

		Assert.Equal(IslandMode.Hud, controller.Mode);
		Assert.Equal(expectedWidth, controller.PanelSize.X);
		Assert.Equal(expectedHeight, controller.PanelSize.Y);
		Assert.Equal(expectedLarge, controller.UsesLargeHud);
	}

	[Fact]
	public void HiddenUntilHoverCanShowPlayingMediaWithoutRevealingPausedPlayers()
	{
		var state = new CardPanelModeState { HasMediaSession = true, HiddenUntilHover = true };
		Assert.Equal(IslandMode.Hidden, CardPanelModeRules.DetermineMode(state));
		var playing = state with { MediaPlaying = true };
		Assert.Equal(IslandMode.Hidden, CardPanelModeRules.DetermineMode(playing));
		Assert.Equal(IslandMode.Compact, CardPanelModeRules.DetermineMode(playing with { ShowMediaWhenHidden = true }));
		Assert.Equal(IslandMode.Hidden, CardPanelModeRules.DetermineMode(playing with { ShowMediaWhenHidden = true, MediaPlaying = false }));
		var recording = state with { CurrentLiveActivity = LiveActivity.Recording };
		Assert.Equal(IslandMode.Compact, CardPanelModeRules.DetermineMode(recording));
		Assert.Equal(IslandMode.Slim, CardPanelModeRules.DetermineMode(recording with { Covered = true, SlimWhenCovered = true }));
	}

	[Fact]
	public void MediaVisibilitySettingRecomputesTheLiveControllerMode()
	{
		var controller = new CardPanelController(new IslandMetrics());
		controller.SetHiddenUntilHover(true);
		controller.SetMediaSessionAvailable(true);
		controller.SetMediaPlaying(true);
		Assert.Equal(IslandMode.Hidden, controller.Mode);

		controller.SetShowMediaWhenHidden(true);
		Assert.Equal(IslandMode.Compact, controller.Mode);
		controller.SetMediaPlaying(false);
		Assert.Equal(IslandMode.Hidden, controller.Mode);

		controller.SetLiveActivity(LiveActivity.Recording);
		Assert.Equal(IslandMode.Compact, controller.Mode);
	}

	[Fact]
	public void IdleFaceDoesNotHideTimerOrDownload()
	{
		var state = new CardPanelModeState { HasMediaSession = true, AnimateIdleFace = true };
		Assert.Equal(IslandMode.Idle, CardPanelModeRules.DetermineMode(state));
		Assert.Equal(IslandMode.Compact, CardPanelModeRules.DetermineMode(state with { FocusTimerActive = true }));
		Assert.Equal(IslandMode.Compact, CardPanelModeRules.DetermineMode(state with { CurrentLiveActivity = LiveActivity.Download }));
		Assert.Equal(IslandMode.Compact, CardPanelModeRules.DetermineMode(state with { AnimateIdleFace = false }));
	}

	[Fact]
	public void OverlayTakesPrecedenceWhenExpansionIsUnavailable()
	{
		var state = Open with { AllowExpansionWithoutMedia = false };
		Assert.Equal(IslandMode.Idle, CardPanelModeRules.DetermineMode(state));
		Assert.Equal(IslandMode.Overlay, CardPanelModeRules.DetermineMode(state with { OverlayActive = true }));
		Assert.Equal(IslandMode.Hud, CardPanelModeRules.DetermineMode(state with { OverlayActive = true, HudVisible = true }));
	}
}
