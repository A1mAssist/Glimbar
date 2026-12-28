using Glimbar.App;
using Glimbar.App.Features.Diagnostics;
using Glimbar.Core.Diagnostics;
using Glimbar.Core.Widgets;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using SkiaSharp;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class StatsWidgetTests
{
	[Fact]
	public void ResourceRequestsFollowTheItemsThatFitOnEachMonitor()
	{
		var metrics = new IslandMetrics();
		var panel = new CardPanelController(metrics) { ReduceMotion = true };
		panel.SetOverlayActive(true);
		panel.SnapToTargets();
		using var renderer = new IslandRenderer(metrics) { ReduceMotion = true };
		using var surface = SKSurface.Create(new SKImageInfo(1200, 100));
		var settings = new AppSettings { OverlayFps = false, OverlayClock = false, OverlayFrametime = false };
		var content = PanelContent.Empty with { OverlayItems = settings.OverlayItems };
		StatsDemand Draw(int width)
		{
			renderer.DrawFrame(surface.Canvas, 1, width, panel, MediaSnapshot.Empty, null, default, content, DateTimeOffset.UnixEpoch, 1);
			return SystemStatsCoordinator.OverlayDemand(renderer.OverlayStripPlan.Items);
		}

		Assert.Equal(StatsDemand.Cpu | StatsDemand.CpuTemperature, Draw(145));
		Assert.Equal(StatsDemand.Overview | StatsDemand.Network, Draw(1200));
		Assert.Equal(StatsDemand.Network, SystemStatsCoordinator.OverlayDemand(OverlayItem.Upload));
		Assert.Equal(StatsDemand.None, SystemStatsCoordinator.OverlayDemand(OverlayItem.Clock | OverlayItem.Fps | OverlayItem.Frametime));
	}

	[Fact]
	public async Task SwitchingSourcesBypassesThePollDelayAndClearsHiddenReadings()
	{
		bool locked = false;
		using var reader = new SystemStatsReader { IsSessionLocked = () => locked };
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(6));
		reader.RequestSampleIfDue(60, StatsDemand.Memory);
		while (reader.Current == StatsSnapshot.Empty) await Task.Delay(10, timeout.Token);
		Assert.True(reader.Current.MemoryAvailable);
		Assert.False(reader.Current.CpuAvailable);
		reader.RequestSampleIfDue(60, StatsDemand.Cpu);
		while (reader.Current.MemoryAvailable) await Task.Delay(10, timeout.Token);
		var cpu = reader.Current;
		Assert.False(cpu.GpuAvailable || cpu.GpuMemoryAvailable || cpu.GpuPerformanceAvailable);
		Assert.False(cpu.NetworkAvailable || cpu.DiskAvailable || cpu.ProcessesAvailable);
		Assert.Equal(0, cpu.TotalGb);
		locked = true;
		reader.RequestSampleIfDue(60, StatsDemand.Overview);
		while (reader.Current != StatsSnapshot.Empty) await Task.Delay(10, timeout.Token);
	}

	[Fact]
	public void DetailsUseTheFullPanelAndRestoreTheOneRowGrid()
	{
		var metrics = new IslandMetrics();
		var panel = new CardPanelController(metrics);
		panel.UpdateWidgetColumnCount(1);
		panel.SetTickerStripVisible(true);
		panel.SelectPanel(CardPanel.Widgets);
		panel.SetOpenRequested(true);
		float gridHeight = metrics.WidgetsOneRowHeight + metrics.TickerStripHeight;
		Assert.Equal(gridHeight, panel.PanelLayoutSize.Y);

		panel.SetStatsDetailsOpen(true);
		Assert.Equal(metrics.WidgetsHeight + metrics.TickerStripHeight, panel.PanelLayoutSize.Y);
		panel.SetStatsDetailsOpen(false);
		Assert.Equal(gridHeight, panel.PanelLayoutSize.Y);

		panel.SetStatsDetailsOpen(true);
		panel.SelectPanel(CardPanel.Shelf);
		panel.SnapToTargets();
		panel.SelectPanel(CardPanel.Widgets);
		panel.SnapToTargets();
		Assert.False(panel.StatsDetailsOpen);
		Assert.Equal(gridHeight, panel.Height);

		panel.SetStatsDetailsOpen(true);
		panel.SnapToTargets();
		panel.SetOpenRequested(false);
		Assert.Equal(1, panel.WidgetColumnCount);
		Assert.Equal(metrics.WidgetsHeight + metrics.TickerStripHeight, panel.PanelLayoutSize.Y);
		panel.SnapToTargets();
		panel.SelectPanel(CardPanel.Widgets);
		panel.SetOpenRequested(true);
		Assert.False(panel.StatsDetailsOpen);
		Assert.Equal(gridHeight, panel.PanelLayoutSize.Y);
	}

	[Fact]
	public void DetailsReplaceGridHitsUntilBack()
	{
		var metrics = new IslandMetrics();
		var panel = new CardPanelController(metrics) { ReduceMotion = true };
		panel.SelectPanel(CardPanel.Widgets);
		panel.SetOpenRequested(true);
		panel.SnapToTargets();
		var content = PanelContent.Empty with { Widgets = [WidgetTiles.Clock, WidgetTiles.Weather, WidgetTiles.Stats, WidgetTiles.Timer] };
		using var renderer = new IslandRenderer(metrics) { ReduceMotion = true };
		using var surface = SKSurface.Create(new SKImageInfo(440, 240));
		void Draw() => renderer.DrawFrame(surface.Canvas, 1, 440, panel, MediaSnapshot.Empty, null, default, content, DateTimeOffset.UnixEpoch, 1);
		var bounds = renderer.GetIslandBounds(panel, 440);
		Hit Tile() => renderer.HitTest(bounds.Left + 100, bounds.Top + 144);
		Hit Bell() => renderer.HitTest(bounds.MidX, bounds.Top + 104);

		Draw();
		Assert.Equal(new Hit(IslandHit.StatsOpen, (int)WidgetTiles.Stats), Tile());
		Assert.Equal(IslandHit.RemindersOpen, Bell().Kind);
		panel.SetStatsDetailsOpen(true);
		Draw();
		Assert.Equal(IslandHit.StatsBack, renderer.HitTest(bounds.Left + 28, bounds.Top + 40).Kind);
		Assert.Equal(IslandHit.WidgetSettings, renderer.HitTest(bounds.Right - 28, bounds.Top + 40).Kind);
		Assert.Equal(IslandHit.Body, Tile().Kind);
		Assert.Equal(IslandHit.Body, Bell().Kind);
		panel.SetStatsDetailsOpen(false);
		Draw();
		Assert.Equal(IslandHit.StatsOpen, Tile().Kind);
		Assert.Equal(IslandHit.RemindersOpen, Bell().Kind);
	}

	[Fact]
	public void ExtraSensorsAndMissingSamplesDoNotChangeTheOverviewOrInjectZeros()
	{
		using var renderer = new IslandRenderer(new IslandMetrics()) { Theme = ThemePalette.Resolve("black", "blue"), StatsFahrenheit = true };
		var stats = new StatsSnapshot(100, 97, 83, 0, 0, 13.3, 16, 93, 83);
		byte[] Draw(StatsSnapshot sample, double time)
		{
			var content = PanelContent.Empty with { Stats = sample, TimerNow = time };
			using var image = renderer.RenderWidgetPicture(WidgetTiles.Stats, content, DateTimeOffset.UnixEpoch, 1);
			Assert.NotNull(image);
			return image.Pixels.AsSpan(0, image.Width * image.Height * 4).ToArray();
		}

		var first = Draw(stats, 1);
		Assert.False(first.AsSpan().SequenceEqual(Draw(StatsSnapshot.Empty, 2)));
		var next = Draw(stats with { DownBytesPerSec = 50000, DiskReadBytesPerSec = 10000, GpuFanRpm = 2000 }, 3);
		Assert.True(first.AsSpan().SequenceEqual(next));
	}
}
