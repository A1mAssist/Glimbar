using System.Text.Json;
using Glimbar.App;
using Glimbar.App.Features.Settings;
using Glimbar.Core.Activities;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using SkiaSharp;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class IslandActivityManagerTests
{
	[Fact]
	public void IndependentSettingRoundTripsAndRemovingTheTabLeavesBothActivitiesRunning()
	{
		var settings = AppSettings.ParseStoredJson("{}");
		Assert.NotNull(settings);
		Assert.True(settings.ActivityManagerEnabled);
		var disabled = AppSettings.ParseStoredJson(JsonSerializer.Serialize(settings with { ActivityManagerEnabled = false },
			AppJsonSerializerContext.Default.AppSettings));
		Assert.NotNull(disabled);
		var panel = new CardPanelController(new IslandMetrics());
		Assert.False(panel.IsPanelAvailable(CardPanel.Activities));
		panel.SetMediaSessionAvailable(true);
		panel.SetFocusTimerActive(true);
		panel.SelectPanel(CardPanel.Activities);
		panel.SetOpenRequested(true);
		Assert.Equal(CardPanel.Activities, panel.CurrentPanel);
		SettingsPreferencesCoordinator.ApplyPanelAvailability(panel, disabled, false);
		Assert.False(panel.IsPanelAvailable(CardPanel.Activities));
		Assert.Equal(CardPanel.Media, panel.CurrentPanel);
		Assert.True(panel.HasMediaSession && panel.FocusTimerActive);
		panel.SetOpenRequested(false);
		Assert.True(panel.SwapCompanion());
		Assert.Equal(IslandActivity.Media, panel.PrimaryActivity);
		Assert.True(panel.DismissActivity(IslandActivity.FocusTimer));
		panel.SetMediaSessionAvailable(false);
		Assert.Equal(IslandActivity.FocusTimer, panel.PrimaryActivity);
		panel.SetMediaSessionAvailable(true);
		SettingsPreferencesCoordinator.ApplyPanelAvailability(panel, settings, false);
		Assert.True(panel.IsPanelAvailable(CardPanel.Activities));
	}

	[Fact]
	public void ChangingSceneAloneReprojectsButNeverResurrectsAHiddenCall()
	{
		var panel = new CardPanelController(new IslandMetrics());
		var meeting = new AppSettings { ActiveScene = "meeting" };
		bool Update(AppSettings settings) => panel.SetLiveActivities(true, false, false, false, false, settings.ScenePrioritizeCall);
		Assert.True(Update(new AppSettings()));
		panel.SetFocusTimerActive(true);
		Assert.Equal(IslandActivity.FocusTimer, panel.PrimaryActivity);
		Assert.True(Update(meeting));
		Assert.Equal(IslandActivity.Call, panel.PrimaryActivity);
		Assert.False(Update(meeting));
		Assert.True(panel.DismissActivity(IslandActivity.Call));
		Assert.True(Update(new AppSettings()));
		Assert.True(Update(meeting));
		Assert.Equal(IslandActivity.FocusTimer, panel.PrimaryActivity);
		Assert.Equal(IslandActivity.None, panel.CompanionActivity);
	}

	[Fact]
	public void HiddenActivitiesStillCountAndTheLastOneReturnsWhenItsTabGoesAway()
	{
		var panel = new CardPanelController(new IslandMetrics());
		panel.SetLiveActivities(true, true, false, false, false);
		panel.SelectPanel(CardPanel.Activities);
		panel.SetOpenRequested(true);
		var hide = new Hit(IslandHit.ActivityHide, (int)IslandActivity.Recording);
		Assert.True(panel.HandleActivityAction(hide));
		Assert.True(panel.HandleActivityAction(new Hit(IslandHit.ActivityHide, (int)IslandActivity.Call)));
		panel.SetOpenRequested(false);
		Assert.Equal(IslandMode.Idle, panel.Mode);
		Assert.Equal(IslandActivity.None, panel.PrimaryActivity);
		Assert.True(panel.IsPanelAvailable(CardPanel.Activities));
		panel.SetOpenRequested(true);
		Assert.Equal(CardPanel.Widgets, panel.CurrentPanel);
		panel.SelectPanel(CardPanel.Activities);
		panel.SnapToTargets();
		Assert.True(panel.HandleActivityAction(new Hit(IslandHit.ActivityRestore, (int)IslandActivity.Call)));
		panel.SetLiveActivities(false, true, false, false, false);
		Assert.Equal(CardPanel.Widgets, panel.CurrentPanel);
		Assert.False(panel.IsPanelAvailable(CardPanel.Activities));
		Assert.False(panel.HandleActivityAction(hide));
		Assert.Equal(IslandActivity.Recording, panel.ActivitySlots.Project().Primary);
		panel.SetOpenRequested(false);
		Assert.Equal(IslandMode.Compact, panel.Mode);
		Assert.Equal(IslandActivity.Recording, panel.PrimaryActivity);
		Assert.False(panel.DismissActivity(IslandActivity.Recording));
		panel.SetLiveActivities(true, true, false, false, false);
		panel.SelectPanel(CardPanel.Activities);
		panel.SetOpenRequested(true);
		panel.SetLiveActivities(false, false, false, false, false);
		Assert.Equal(CardPanel.Widgets, panel.CurrentPanel);
		Assert.False(panel.IsPanelAvailable(CardPanel.Activities));
		Assert.False(panel.HandleActivityAction(hide));
	}

	[Fact]
	public void ActivityTabOnlyReservesSpaceAndHitsWhileMultipleActivitiesAreAvailable()
	{
		var metrics = new IslandMetrics();
		var panel = new CardPanelController(metrics);
		panel.SetOpenRequested(true);
		using var renderer = new IslandRenderer(metrics) { ReduceMotion = true };
		using var surface = SKSurface.Create(new SKImageInfo(440, 220));
		Hit[] Strip()
		{
			panel.SnapToTargets();
			renderer.DrawFrame(surface.Canvas, 1, 440, panel, MediaSnapshot.Empty, null, default, PanelContent.Empty, DateTimeOffset.UnixEpoch, 1);
			var bounds = renderer.GetIslandBounds(panel, 440);
			return Enumerable.Range(0, (int)bounds.Width).Select(x => renderer.HitTest(bounds.Left + x, bounds.Top + 13)).ToArray();
		}

		var activities = new Hit(IslandHit.Tab, (int)CardPanel.Activities);
		var baseline = Strip();
		Assert.DoesNotContain(activities, baseline);
		Assert.Contains(new Hit(IslandHit.Tab, (int)CardPanel.Widgets), baseline);
		panel.SetFocusTimerActive(true);
		panel.SelectPanel(CardPanel.Activities);
		Assert.Equal(baseline, Strip());
		Assert.Equal(CardPanel.Widgets, panel.CurrentPanel);
		panel.SetLiveActivities(true, false, false, false, false);
		Assert.Contains(activities, Strip());
		panel.SelectPanel(CardPanel.Activities);
		Assert.Contains(activities, Strip());
		Assert.Equal(CardPanel.Activities, panel.CurrentPanel);
		float managerHeight = panel.Height;
		panel.SetFocusTimerActive(false);
		Assert.Equal(CardPanel.Widgets, panel.CurrentPanel);
		Assert.Equal(metrics.WidgetsHeight, panel.PanelLayoutSize.Y);
		panel.AdvanceAnimations(1f / 60f);
		Assert.True(panel.Height > managerHeight && panel.Height < metrics.WidgetsHeight);
		Assert.Equal(baseline, Strip());
		panel.SetActivityManagerEnabled(false);
		panel.SetFocusTimerActive(true);
		Assert.Equal(baseline, Strip());
	}

	[Fact]
	public void LosingTheTabDuringASwitchCancelsEntryButKeepsAnExplicitDestination()
	{
		var panel = new CardPanelController(new IslandMetrics());
		panel.SetMediaSessionAvailable(true);
		panel.SetFocusTimerActive(true);
		panel.SetOpenRequested(true);
		panel.SnapToTargets();
		panel.CyclePanel(-1);
		panel.AdvanceAnimations(1f / 60f);
		panel.SetFocusTimerActive(false);
		panel.SetFocusTimerActive(true);
		panel.SnapToTargets();
		Assert.Equal(CardPanel.Media, panel.CurrentPanel);
		panel.CyclePanel(-1);
		panel.SnapToTargets();
		Assert.Equal(CardPanel.Activities, panel.CurrentPanel);
		panel.SelectPanel(CardPanel.Shelf);
		panel.SetActivityManagerEnabled(false);
		Assert.Equal(CardPanel.Shelf, panel.CurrentPanel);
	}

	[Fact]
	public void NotchCanPinAnOverflowActivityAndRejectsItsHitAfterItEnds()
	{
		var panel = new CardPanelController(new IslandMetrics());
		panel.SetNotchShape(true);
		panel.SetLiveActivities(true, true, false, false, true, prioritizeCall: true);
		Assert.False(panel.SwapCompanion());
		panel.SelectPanel(CardPanel.Activities);
		panel.SetOpenRequested(true);
		var pin = new Hit(IslandHit.ActivityPin, (int)IslandActivity.Download);
		Assert.True(panel.HandleActivityAction(pin));
		Assert.Equal(IslandActivity.Call, panel.PrimaryActivity);
		panel.SetOpenRequested(false);
		Assert.Equal(IslandActivity.Download, panel.PrimaryActivity);
		Assert.Equal(IslandActivity.None, panel.CompanionActivity);
		panel.SelectPanel(CardPanel.Activities);
		panel.SetOpenRequested(true);
		float before = panel.PanelLayoutSize.Y;
		panel.SetLiveActivities(true, true, false, false, false, prioritizeCall: true);
		Assert.True(panel.PanelLayoutSize.Y < before);
		Assert.False(panel.HandleActivityAction(pin));
		panel.SetOpenRequested(false);
		Assert.Equal(IslandActivity.Call, panel.PrimaryActivity);
	}

	[Theory]
	[InlineData(false, 1f)]
	[InlineData(true, 1.25f)]
	public void ExpandedStripAndAllSevenRowsHaveDistinctHits(bool recording, float zoom)
	{
		var metrics = new IslandMetrics();
		var panel = new CardPanelController(metrics) { AgentsEnabled = true, ProxyEnabled = true, ReduceMotion = true };
		panel.SetTilesEnabled(true);
		panel.SetMediaSessionAvailable(true);
		panel.SetFocusTimerActive(true);
		panel.SetLiveActivities(true, true, true, true, true);
		panel.SelectPanel(CardPanel.Widgets);
		panel.SetOpenRequested(true);
		var timer = new FocusTimer();
		timer.Start(0);
		var content = PanelContent.Empty with
		{
			Timer = timer, TimerNow = 62, Recording = new(true, 24), Call = new(true, TimeSpan.FromMinutes(6), false),
			Launcher = PanelContent.Empty.Launcher with { Recording = recording }, Privacy = new(true, false, false),
			Downloads = [new("sample.zip", 100, 40)], Exports = [new("Trip to Tokyo.mp4", 20, 15, 4)]
		};
		var media = MediaSnapshot.Empty with { HasSession = true, Title = "A long track title for the last activity in the list" };
		using var renderer = new IslandRenderer(metrics) { ReduceMotion = true, OpenScale = zoom, Theme = ThemePalette.Resolve("black", "blue") };
		using var surface = SKSurface.Create(new SKImageInfo(1120, 720));
		SKRect bounds = default;
		void Draw()
		{
			panel.SnapToTargets();
			surface.Canvas.Clear(SKColors.Transparent);
			renderer.DrawFrame(surface.Canvas, 2, 560, panel, media, null, default, content, DateTimeOffset.UnixEpoch, 62);
			bounds = renderer.GetIslandBounds(panel, 560);
		}
		Hit At(float x, float y) => renderer.HitTest(bounds.Left + x * zoom, bounds.Top + y * zoom);
		Draw();
		var tabs = Enumerable.Range(0, 400).Select(x => At(x, 13)).Distinct().ToList();
		Assert.Contains(new Hit(IslandHit.PrivacyDot), tabs);
		Assert.Equal(recording, tabs.Contains(new Hit(IslandHit.StopRecording)));
		Assert.Equal(CardPanelController.TabOrder, tabs.Where(h => h.Kind == IslandHit.Tab).Select(h => (CardPanel)h.Index));
		panel.SelectPanel(CardPanel.Activities);
		Draw();
		Assert.True(panel.Height <= metrics.MaxExpandedHeight);
		for (int i = 0; i < 7; i++)
		{
			int id = (int)panel.ActivitySlots.Activities[i];
			float y = 44 + i * 32;
			Assert.Equal(new Hit(IslandHit.ActivityHide, id), At(360, y));
			Assert.Equal(new Hit(IslandHit.ActivityPin, id), At(308, y));
			if (i > 0) Assert.Equal(new Hit(IslandHit.ActivitySwitch, id), At(254, y));
		}
		Hit last = At(308, 236);
		Assert.Equal((int)IslandActivity.Media, last.Index);
		Assert.True(panel.HandleActivityAction(last));
		Draw();
		Assert.Equal(new Hit(IslandHit.ActivityUnpin, last.Index), At(308, 236));
		Assert.True(panel.HandleActivityAction(At(308, 236)));
		Assert.True(panel.HandleActivityAction(At(360, 44)));
		Draw();
		Assert.Equal(new Hit(IslandHit.ActivityRestore, (int)IslandActivity.Call), At(360, 44));
		Assert.True(panel.HandleActivityAction(At(254, 236)));
		panel.SetOpenRequested(false);
		Assert.Equal(IslandActivity.Media, panel.PrimaryActivity);
		Assert.Equal(IslandActivity.Recording, panel.CompanionActivity);
		Draw();
		Assert.NotEqual(IslandHit.ActivityPin, At(308, 44).Kind);
	}
}
