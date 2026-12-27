using Glimbar.Core.Activities;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using SkiaSharp;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class CompanionMotionTests : IDisposable
{
	private readonly SKBitmap _frame = new(560, 360);
	private readonly CardPanelController _panel;
	private readonly IslandRenderer _renderer;
	private double _time;

	public CompanionMotionTests()
	{
		var metrics = new IslandMetrics();
		_panel = new CardPanelController(metrics);
		_panel.SetFocusTimerActive(true);
		_panel.SetMediaSessionAvailable(true);
		_renderer = new IslandRenderer(metrics)
		{
			Theme = ThemePalette.Resolve("pureblack", "blue"), StageHeight = _frame.Height, SideCenterY = _frame.Height / 2f
		};
	}

	private SKRect Draw(float seconds = 0f)
	{
		_panel.AdvanceAnimations(seconds);
		_time += seconds;
		using var canvas = new SKCanvas(_frame);
		canvas.Clear(SKColors.Transparent);
		_renderer.DrawFrame(canvas, 1f, _frame.Width, _panel, MediaSnapshot.Empty, null, default,
			PanelContent.Empty, DateTimeOffset.UnixEpoch, _time);
		if (!_renderer.TryGetCompanionWindowShape(out var circle, out _, out var opacity)) return default;
		Assert.Equal(1f, opacity);
		return circle;
	}

	[Fact]
	public void MenuCompanionMatchesTheLiveCapsuleAndReturnsToItsHitTarget()
	{
		_panel.SetCompactMetrics(MenuBarLayout.MetricsForIsland(false, _panel.TopGap, 1f));
		_panel.SnapToTargets();
		var circle = Draw();
		var main = _renderer.GetIslandBounds(_panel, _frame.Width);
		Assert.Equal((6.5f, 39.5f, 5f), (circle.Top, circle.Bottom, circle.Left - main.Right));
		_panel.SetOpenRequested(true);
		Assert.True(Draw(1f / 30f).MidX < circle.MidX);
		_panel.SetOpenRequested(false);
		for (int i = 0; i < 90 && _panel.IsAnimating; i++) Draw(1f / 60f);
		Assert.Equal(circle, Draw());
		Assert.Equal(IslandHit.Companion, _renderer.HitTest(circle.MidX, circle.MidY).Kind);
	}

	[Fact]
	public void DepartingTimerKeepsItsGlyphButCannotPaintOrReceiveClicksOverThePill()
	{
		_panel.SnapToTargets();
		var dock = Draw();
		Assert.Equal(IslandHit.Companion, _renderer.HitTest(dock.MidX, dock.MidY).Kind);
		_panel.SetFocusTimerActive(false);
		Assert.True(_panel.IsAnimating);
		var circle = Draw(0.065f);
		var main = _renderer.GetIslandBounds(_panel, _frame.Width);
		Assert.InRange(circle.MidX, main.Right, dock.MidX - 1f);
		Assert.NotEqual(IslandHit.Companion, _renderer.HitTest(circle.MidX, circle.MidY).Kind);
		Assert.True(HasBrightPixel((int)main.Right + 1, (int)circle.Right));
		circle = Draw(0.035f);
		main = _renderer.GetIslandBounds(_panel, _frame.Width);
		Assert.True(circle.MidX < main.Right && circle.Right > main.Right);
		Assert.False(HasBrightPixel((int)circle.MidX - 5, (int)main.Right - 2));
		Assert.True(Draw(0.12f).IsEmpty);
		Assert.False(_panel.IsAnimating);

		bool HasBrightPixel(int left, int right)
		{
			for (int y = (int)circle.MidY - 5; y <= (int)circle.MidY + 5; y++)
				for (int x = left; x < right; x++)
					if (_frame.GetPixel(x, y).Red > 100) return true;
			return false;
		}
	}

	[Theory]
	[InlineData(IslandSide.Top, 1.3f)]
	[InlineData(IslandSide.Bottom, 0.8f)]
	[InlineData(IslandSide.Left, 1f)]
	[InlineData(IslandSide.Right, 1.2f)]
	public void OpeningAndReversingUseOneAxisAndThePaintedGlassOutline(IslandSide side, float zoom)
	{
		bool vertical = side is IslandSide.Left or IslandSide.Right;
		float Along(SKRect rect) => vertical ? rect.MidY : rect.MidX;
		float Across(SKRect rect) => vertical ? rect.MidX : rect.MidY;
		_renderer.Theme = ThemePalette.Resolve(vertical ? "acrylic" : "glass", "blue");
		_renderer.NativeGlassBackdrop = !vertical;
		_renderer.Side = side;
		_renderer.OpenScale = zoom;
		_panel.SetSidePlacement(vertical);
		_panel.SnapToTargets();
		var dock = Draw();
		var main = _renderer.GetIslandBounds(_panel, _frame.Width);
		Assert.Equal(5f, vertical ? dock.Top - main.Bottom : dock.Left - main.Right, 3);
		_panel.SetOpenRequested(true);
		var moving = Draw(1f / 30f);
		Assert.Equal(Across(dock), Across(moving), 3);
		Assert.True(Along(moving) < Along(dock));
		_panel.SetOpenRequested(false);
		Assert.Equal(moving, Draw());
		Assert.True(Along(Draw(0.001f)) < Along(moving)); // Retarget, don't restart at zero velocity.
		_panel.SetOpenRequested(true);
		Assert.True(Draw(0.16f).IsEmpty);
		Assert.False(_renderer.GetWindowShape().CompanionActive);
		_panel.SnapToTargets();
		_panel.SetOpenRequested(false);
		Assert.True(Draw(0.12f).IsEmpty);
		int visibleFrames = 0;
		for (int i = 0; i < 50 && _panel.IsAnimating; i++)
		{
			var circle = Draw(1f / 60f);
			var shape = _renderer.GetWindowShape();
			Assert.Equal(!circle.IsEmpty, shape.CompanionActive);
			if (circle.IsEmpty) continue;
			visibleFrames++;
			Assert.Equal(Across(dock), Across(circle), 3);
			Assert.InRange(Along(circle), Along(dock) - dock.Width / 2f, Along(dock) + 1f);
			Assert.Equal(circle.MidX, shape.Companion.Bounds.MidX, 3);
			Assert.Equal(circle.MidY, shape.Companion.Bounds.MidY, 3);
			Assert.Equal(circle.Width, shape.Companion.Bounds.Width, 3);
		}
		Assert.True(visibleFrames > 1);
		Assert.Equal(dock, Draw());
	}

	[Fact]
	public void ANewWiderPrimaryAbsorbsTheOldCompanionFromItsVisibleLocation()
	{
		_panel.SetTitleInPill(true);
		Assert.True(_panel.SwapCompanion());
		_panel.SnapToTargets();
		var dock = Draw();
		_renderer.CompanionPointer = new SKPoint(dock.MidX, dock.MidY);
		var hover = Draw(0.1f);
		Assert.True(hover.Width > dock.Width);
		Assert.Equal(IslandHit.Companion, _renderer.HitTest(hover.Right - 0.2f, hover.MidY).Kind);
		_renderer.PressedHit = new Hit(IslandHit.Companion);
		Assert.True(Draw(0.06f).Width < dock.Width);
		_renderer.PressedHit = Hit.None;
		_renderer.CompanionPointer = null;
		_panel.SetFocusTimerActive(false);
		Assert.Equal(IslandActivity.Media, _panel.PrimaryActivity);
		var moving = Draw(0.04f);
		Assert.InRange(moving.MidX, dock.MidX - 8f, dock.MidX);
		Assert.True(Draw(0.08f).IsEmpty);
		Assert.Equal(IslandHit.None, _renderer.HitTest(dock.Right + 40f, dock.MidY).Kind);
	}

	[Fact]
	public void RestartingACompanionUsesPanelTimeAndReducedMotionSettlesImmediately()
	{
		// Pin media so restarting the timer doesn't also change the primary slot.
		Assert.True(_panel.SwapCompanion());
		Assert.True(_panel.SwapCompanion());
		_panel.SnapToTargets();
		var dock = Draw();
		Assert.True(_panel.SetFocusTimerActive(false));
		_panel.AnimationSpeedMultiplier = AnimationSpeed.GetMultiplier(AnimationSpeed.Relaxed);
		var slow = Draw(0.06f / _panel.AnimationSpeedMultiplier);
		Assert.True(_panel.SetFocusTimerActive(true));
		_panel.SnapToTargets();
		Assert.Equal(dock, Draw());
		Assert.True(_panel.SetFocusTimerActive(false));
		_panel.AnimationSpeedMultiplier = AnimationSpeed.GetMultiplier(AnimationSpeed.Quick);
		Assert.Equal(slow, Draw(0.06f / _panel.AnimationSpeedMultiplier));
		Assert.True(_panel.SetFocusTimerActive(true));
		Assert.Equal(slow, Draw());
		Assert.True(Draw(0.001f).MidX < slow.MidX);
		_panel.ReduceMotion = _renderer.ReduceMotion = true;
		Assert.Equal(dock, Draw());
		Assert.False(_panel.IsAnimating);
		_panel.SetFocusTimerActive(false);
		Assert.True(Draw().IsEmpty);
	}

	public void Dispose()
	{
		_renderer.Dispose();
		_frame.Dispose();
	}
}
