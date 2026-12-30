using Glimbar.Core.Agents;
using Glimbar.Core.Protocol;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Rendering.Painters;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using SkiaSharp;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class CompactAgentPillTests
{
	[Fact]
	public void ElapsedLabelChangesOnlyOnVisibleBoundariesAndCanRestart()
	{
		using var renderer = new IslandRenderer(new IslandMetrics());
		var painter = new AgentsPainter(renderer);
		string At(double seconds) => painter.PillTime(TimeSpan.FromSeconds(seconds));
		Assert.Equal("59s", At(59.99));
		Assert.Equal("1m", At(60));
		Assert.Same(At(60), At(119.99));
		Assert.Equal("59m", At(3599));
		Assert.Equal("1h 0m", At(3600));
		Assert.Equal("1h 1m", At(3660));
		Assert.Equal("0s", At(-1));
		Assert.Equal("1s", At(1));
	}

	private static AgentSessionCollection Board(int count, string project = "claw-erp", string status = "Working")
	{
		var board = AgentSessionCollection.Empty;
		for (int i = 1; i < count; i++)
			board = board.ApplySignal(new AgentSignal(AgentKind.Codex, i.ToString(), "other", AgentSignalKind.Prompt), DateTimeOffset.UnixEpoch.AddSeconds(-1));
		return board.ApplySignal(new AgentSignal(AgentKind.Codex, "lead", project, AgentSignalKind.Tool, status), DateTimeOffset.UnixEpoch);
	}

	[Fact]
	public void WidthTracksOnlyVisibleContentAndReservesTheClock()
	{
		var metrics = new IslandMetrics();
		using var renderer = new IslandRenderer(metrics);
		float Measure(AgentSessionCollection board, int seconds = 11) =>
			AgentsPainter.MeasurePillWidth(renderer, board, DateTimeOffset.UnixEpoch.AddSeconds(seconds));
		var single = Board(1);
		float width = Measure(single);
		Assert.Equal(width, Measure(single, 9));
		Assert.Equal(width, Measure(single, 60));
		Assert.True(Measure(single, 3600) > width);
		Assert.Equal(width, Measure(single.ApplySignal(new AgentSignal(AgentKind.Codex, "other", "other", AgentSignalKind.Done), DateTimeOffset.UnixEpoch)));
		Assert.True(Measure(Board(2)) > width);
		Assert.True(Measure(Board(4)) > Measure(Board(2)));
		Assert.True(Measure(Board(6)) > Measure(Board(5)));
		Assert.True(Measure(Board(1, status: "Running a command")) > width);
		Assert.Equal(Measure(Board(1, "Codex", "Running a command")),
			Measure(Board(1, "PROJECTLESS_CODEX_TASKS", "Running a command")));
		Assert.Equal(metrics.AgentPillWidth, Measure(Board(8, new string('a', 200), new string('b', 400))));
	}

	[Fact]
	public void GrowthUsesTheSpringAndOnlyStableDropsShrinkEvenWithMediaTitlesEnabled()
	{
		var metrics = new IslandMetrics();
		var panel = new CardPanelController(metrics) { AgentsEnabled = true };
		panel.SetTitleInPill(true);
		panel.SetCompactAgentWidth(200, 0);
		panel.SetLiveActivities(false, false, true, false, false);
		panel.SnapToTargets();
		Assert.Equal(200, panel.Width);
		Assert.True(panel.SetCompactAgentWidth(265, 1));
		panel.AdvanceAnimations(1f / 60);
		Assert.InRange(panel.Width, 200.01f, 264.99f);
		panel.SnapToTargets();
		Assert.False(panel.SetCompactAgentWidth(200, 2));
		Assert.False(panel.SetCompactAgentWidth(265, 2.1));
		Assert.False(panel.SetCompactAgentWidth(200, 2.4));
		Assert.Equal(265, panel.Width);
		Assert.True(panel.SetCompactAgentWidth(200, 2.7));
		panel.AdvanceAnimations(1f / 60);
		Assert.InRange(panel.Width, 200.01f, 264.99f);
		panel.ReduceMotion = true;
		Assert.True(panel.SetCompactAgentWidth(190, 3));
		Assert.Equal(190, panel.Width);
		panel.SetFocusTimerActive(true);
		panel.SnapToTargets();
		Assert.False(panel.SetCompactAgentWidth(250, 3.5));
		Assert.Equal(metrics.TimerPillWidth, panel.Width);
		panel.SetFocusTimerActive(false);
		panel.SetSidePlacement(true);
		panel.SnapToTargets();
		Assert.False(panel.SetCompactAgentWidth(275, 4));
		Assert.Equal(metrics.SideCompactWidth, panel.Width);
	}

	[Theory]
	[InlineData(1, "PROJECTLESS_CODEX_TASKS", "\u5de5\u4f5c\u4e2d", 11)]
	[InlineData(4, "claw-erp", "Running a command", 180)]
	[InlineData(8, "claw-erp", "Working", 11)]
	public void RenderedPillKeepsItsHitBoxAndOnlyShowsOtherActiveDots(int count, string project, string status, int seconds)
	{
		var metrics = new IslandMetrics();
		using var renderer = new IslandRenderer(metrics) { Theme = ThemePalette.Resolve("pureblack", "blue"), ReduceMotion = true };
		var panel = new CardPanelController(metrics) { AgentsEnabled = true };
		var board = Board(count, project, status);
		var now = DateTimeOffset.UnixEpoch.AddSeconds(seconds);
		panel.SetCompactAgentWidth(AgentsPainter.MeasurePillWidth(renderer, board, now), 0);
		panel.SetLiveActivities(false, false, true, false, false);
		panel.SnapToTargets();
		using var frame = new SKBitmap(720, 96);
		using var canvas = new SKCanvas(frame);
		canvas.Clear(new SKColor(145, 145, 145));
		var content = PanelContent.Empty with { Agents = new AgentsPanelState(board, now, true) };
		renderer.DrawFrame(canvas, 2, 360, panel, MediaSnapshot.Empty, null, default, content, now, seconds);
		var bounds = renderer.GetIslandBounds(panel, 360);
		if (count == 1) Assert.True(bounds.Width < metrics.AgentPillWidth - 30);
		Assert.Equal(IslandHit.AgentPill, renderer.HitTest(bounds.MidX, bounds.MidY).Kind);
		Assert.Equal(IslandHit.None, renderer.HitTest(bounds.Right + 1, bounds.MidY).Kind);
		int dots = 0;
		bool previous = false;
		for (int x = (int)(bounds.MidX * 2); x < (int)(bounds.Right * 2); x++)
		{
			var pixel = frame.GetPixel(x, (int)(bounds.MidY * 2));
			bool cyan = pixel.Blue - pixel.Red > 90;
			if (cyan && !previous) dots++;
			previous = cyan;
		}
		Assert.Equal(Math.Min(count - 1, 4), dots);
	}
}
