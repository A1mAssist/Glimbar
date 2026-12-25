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

public sealed class IslandIndicatorTests : IDisposable
{
	private readonly CardPanelController _controller = new(new IslandMetrics()) { AgentsEnabled = true };
	private readonly IslandRenderer _renderer = new(new IslandMetrics()) { Theme = ThemePalette.Resolve("pureblack", "blue") };
	private readonly SKBitmap _frame = new(512, 320);
	private double _time;

	private SKRect Draw(PanelContent content, HudContent hud = default, double elapsed = 1d / 60)
	{
		_time += elapsed;
		_controller.SnapToTargets();
		using SKCanvas canvas = new(_frame);
		canvas.Clear(SKColors.Transparent);
		_renderer.DrawFrame(canvas, 1f, _frame.Width, _controller, MediaSnapshot.Empty, null, hud, content, DateTimeOffset.UnixEpoch, _time);
		return _renderer.GetIslandBounds(_controller, _frame.Width);
	}

	private SKColor AgentEdge(AgentKind kind, AgentSignalKind signal = AgentSignalKind.Waiting, bool companion = false)
	{
		var board = AgentSessionCollection.Empty.ApplySignal(new AgentSignal(kind, "id", "project", signal, label: "Aster"), DateTimeOffset.UnixEpoch);
		_controller.SetLiveActivities(call: false, recording: false, agent: true, export: false, download: false);
		var bounds = Draw(PanelContent.Empty with { Agents = new AgentsPanelState(board, DateTimeOffset.UnixEpoch, true) });
		if (companion)
			bounds = _renderer.GetCompanionBounds(_controller, _frame.Width);
		return _frame.GetPixel((int)bounds.MidX, (int)bounds.Top + 1);
	}

	[Theory]
	// The 56/255 avatar tint composited over pure black, including the custom label "Aster".
	[InlineData(AgentKind.Codex, AgentSignalKind.Prompt, 56, 56, 56)]
	[InlineData(AgentKind.Claude, AgentSignalKind.Waiting, 48, 26, 19)]
	[InlineData(AgentKind.Kiki, AgentSignalKind.Done, 44, 14, 6)]
	[InlineData(AgentKind.Custom, AgentSignalKind.Error, 11, 46, 19)]
	public void BothSlotsUseTheAvatarTintInsteadOfStatusOrTheme(AgentKind kind, AgentSignalKind signal, int red, int green, int blue)
	{
		_renderer.ReduceMotion = true;
		SKColor edge = AgentEdge(kind, signal);
		Assert.InRange((int)edge.Red, red - 1, red + 1);
		Assert.InRange((int)edge.Green, green - 1, green + 1);
		Assert.InRange((int)edge.Blue, blue - 1, blue + 1);
		_controller.SetFocusTimerActive(true);
		_renderer.SyncCompanionWhileHidden(_controller);
		Assert.Equal(edge, AgentEdge(kind, signal, companion: true));
	}

	[Fact]
	public void WorkingRimTracksClockAndGeometryAndRebuildsAfterSurfaceRelease()
	{
		var board = AgentSessionCollection.Empty.ApplySignal(new AgentSignal(AgentKind.Codex, "id", "project", AgentSignalKind.Prompt), DateTimeOffset.UnixEpoch);
		var painter = new AgentsPainter(_renderer);
		using var bitmap = new SKBitmap(80, 48);
		using var canvas = new SKCanvas(bitmap);
		byte[] Render(SKRect rect)
		{
			canvas.Clear(SKColors.Transparent);
			painter.DrawAgentAvatar(canvas, rect, board.Lead!, false, 1f, false);
			return bitmap.Bytes;
		}
		try
		{
			var first = SKRect.Create(6.25f, 10f, 24f, 24f);
			var moved = SKRect.Create(38.5f, 8f, 28f, 28f);
			byte[] initial = Render(first);
			Assert.Equal(initial, Render(first));
			Draw(PanelContent.Empty, elapsed: 0.25);
			Assert.NotEqual(initial, Render(first));
			Assert.True(_renderer.NeedsAnimationFrame);
			byte[] shifted = Render(moved);
			painter.ResetCaches(releaseSurfaces: true);
			Assert.Equal(shifted, Render(moved));
		}
		finally { painter.DisposeResources(); }
	}

	[Fact]
	public void LeadSwitchAnimatesAndOpeningNeutralizesTheEdge()
	{
		SKColor start = AgentEdge(AgentKind.Codex);
		SKColor changing = AgentEdge(AgentKind.Kiki);
		Assert.True(_renderer.NeedsAnimationFrame);
		Assert.True(_renderer.NeedsRedraw);
		for (int i = 0; i < 24 && _renderer.NeedsAnimationFrame; i++)
			AgentEdge(AgentKind.Kiki);
		Assert.False(_renderer.NeedsAnimationFrame);
		SKColor end = AgentEdge(AgentKind.Kiki);
		Assert.InRange((int)changing.Blue, end.Blue + 1, start.Blue - 1);
		_controller.SetOpenRequested(true);
		Assert.Equal(new SKColor(42, 42, 42), AgentEdge(AgentKind.Kiki));
		_controller.SetOpenRequested(false);
		Assert.Equal(end, AgentEdge(AgentKind.Kiki));
		_renderer.ReduceMotion = true;
		_renderer.Theme = ThemePalette.Resolve("purewhite", "blue");
		Assert.Equal(new SKColor(205, 205, 206), AgentEdge(AgentKind.Codex));
	}

	[Theory]
	[InlineData(IslandSide.Top)]
	[InlineData(IslandSide.Left)]
	public void LevelRetargetsFromVisibleFillAndResetsAfterHiding(IslandSide side)
	{
		bool vertical = side == IslandSide.Left;
		_controller.SetSidePlacement(vertical);
		_controller.SetHiddenUntilHover(true);
		_renderer.Side = side;
		_renderer.StageHeight = _frame.Height;
		_renderer.SideCenterY = _frame.Height / 2f;
		int Fill(HudKind kind, int percent, double elapsed = 1d / 60)
		{
			_controller.UpdateHud(true, kind);
			var hud = new HudContent { Kind = kind, Volume = new(percent / 100f, false), Brightness = new(true, percent) };
			SKRect bounds = Draw(PanelContent.Empty, hud, elapsed);
			int count = 0;
			for (int i = 0; i < (vertical ? bounds.Height : bounds.Width); i++)
			{
				var pixel = vertical ? _frame.GetPixel((int)bounds.MidX, (int)bounds.Top + i)
					: _frame.GetPixel((int)bounds.Left + i, (int)bounds.MidY);
				if (pixel.Blue - pixel.Red > 120) count++;
			}
			return count;
		}

		int low = Fill(HudKind.Volume, 20);
		Assert.True(low > 0);
		int rising = Fill(HudKind.Brightness, 80, 0.5);
		Assert.True(_renderer.NeedsAnimationFrame);
		Assert.True(_renderer.NeedsRedraw);
		int falling = Fill(HudKind.Volume, 20);
		Assert.InRange(falling, low + 1, rising - 1);
		int up = Fill(HudKind.Volume, 90);
		int high = Fill(HudKind.Brightness, 80);
		for (int i = 0; i < 30 && _renderer.NeedsAnimationFrame; i++)
			high = Fill(HudKind.Brightness, 80);
		Assert.False(_renderer.NeedsAnimationFrame);
		Assert.False(_renderer.NeedsRedraw);
		Assert.InRange(up, falling + 1, high - 1);
		Assert.InRange(rising, low + 1, high - 1);
		Assert.InRange(Fill(HudKind.Brightness, 0), 1, high - 1);
		_controller.UpdateHud(false, HudKind.Brightness);
		Draw(PanelContent.Empty);
		Assert.Equal(IslandMode.Hidden, _controller.Mode);
		Assert.Equal(low, Fill(HudKind.Volume, 20));
		_renderer.ReduceMotion = true;
		Assert.Equal(high, Fill(HudKind.Brightness, 80));
		Assert.Equal(0, Fill(HudKind.Volume, 0));
		Assert.False(_renderer.NeedsAnimationFrame);
	}

	public void Dispose()
	{
		_renderer.Dispose();
		_frame.Dispose();
	}
}
