using Glimbar.Core.Activities;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Rendering.Painters;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using SkiaSharp;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class InputMethodIconTests
{
	[Theory]
	[InlineData((int)GlimbarIcon.PinyinInput)]
	[InlineData((int)GlimbarIcon.EnglishInput)]
	[InlineData((int)GlimbarIcon.InputMethod)]
	public void InputMethodBadgeGlyphsRender(int iconValue)
	{
		GlimbarIcon icon = (GlimbarIcon)iconValue;
		using SKBitmap bitmap = new(new SKImageInfo(64, 64, SKColorType.Bgra8888, SKAlphaType.Premul));
		using (SKCanvas canvas = new(bitmap))
		{
			canvas.Clear(SKColors.Transparent);
			IconPainter.DrawIconInBoundsDirect(canvas, icon, new SKRect(8f, 8f, 56f, 56f), SKColors.White);
		}
		Assert.Contains(bitmap.Pixels, pixel => pixel.Alpha > 0);
	}

	[Fact]
	public void InputSwitchWidthUsesRenderedTextWithinHudAndScreenLimits()
	{
		var metrics = new IslandMetrics();
		using var renderer = new IslandRenderer(metrics);
		float Width(string name, float available = 400f) => HudPainter.MeasureInputSwitchWidth(renderer, name, available);

		Assert.InRange(Width("英语（美国）") * 1.5f, 250f, 285f);
		Assert.InRange(Width("微软拼音") * 1.5f, 250f, 285f);
		Assert.True(Width("") < Width("微软拼音"));
		Assert.True(Width("iiiiiiiiii") < Width("WWWWWWWWWW"));
		Assert.Equal(metrics.HudWidth, Width(new string('W', 50)));
		Assert.Equal(148f, Width("English (United States)", 148f));
	}

	[Fact]
	public void InputSwitchRetargetsTheVisibleSpringWithoutResizingOtherHuds()
	{
		var metrics = new IslandMetrics();
		var panel = new CardPanelController(metrics);
		panel.SetInputSwitchWidth(168f);
		panel.UpdateHud(true, HudKind.InputSwitch);
		panel.SnapToTargets();
		Assert.Equal(168f, panel.Width);
		Assert.Equal(metrics.HudHeight, panel.Height);

		panel.SetInputSwitchWidth(240f);
		panel.UpdateHud(true, HudKind.InputSwitch);
		panel.AdvanceAnimations(1f / 60f);
		Assert.InRange(panel.Width, 168.01f, 239.99f);
		Assert.Equal(1f, panel.HudProgress);
		panel.ReduceMotion = true;
		panel.SetInputSwitchWidth(182f);
		Assert.Equal(182f, panel.Width);
		panel.UpdateHud(true, HudKind.Volume);
		panel.SnapToTargets();
		Assert.Equal(metrics.HudWidth, panel.Width);
	}

	[Fact]
	public void NarrowInputSwitchKeepsBothIconsClearOfTheTitle()
	{
		var metrics = new IslandMetrics();
		using var renderer = new IslandRenderer(metrics) { Theme = ThemePalette.Resolve("pureblack", "blue") };
		var hud = new HudContent { Kind = HudKind.InputSwitch, Message = "English (United States)", InputBadge = "ENG" };
		var panel = new CardPanelController(metrics);
		panel.SetInputSwitchWidth(HudPainter.MeasureInputSwitchWidth(renderer, hud.Message, 148f));
		panel.UpdateHud(true, hud.Kind);
		panel.SnapToTargets();
		using var frame = new SKBitmap(400, 96);
		using var canvas = new SKCanvas(frame);
		canvas.Clear(SKColors.Transparent);
		renderer.DrawFrame(canvas, 2f, 200f, panel, MediaSnapshot.Empty, null, hud, PanelContent.Empty, DateTimeOffset.UnixEpoch, 1);
		var bounds = renderer.GetIslandBounds(panel, 200f);
		bool HasInk(float left, float right)
		{
			for (int x = (int)(left * 2); x < right * 2; x++)
			for (int y = (int)(bounds.Top * 2); y < bounds.Bottom * 2; y++)
				if (frame.GetPixel(x, y).Red > 100) return true;
			return false;
		}
		Assert.True(HasInk(bounds.Left + 14, bounds.Left + 34));
		Assert.False(HasInk(bounds.Left + 35, bounds.Left + 43));
		Assert.True(HasInk(bounds.Left + 44, bounds.Right - 44));
		Assert.False(HasInk(bounds.Right - 43, bounds.Right - 35));
		Assert.True(HasInk(bounds.Right - 34, bounds.Right - 14));
	}

	[Fact]
	public void InputSwitchHudFadesAccentKeylineToNeutral()
	{
		ThemePalette theme = ThemePalette.Resolve("black", "white");
		var keyline = new IslandKeyline(theme, false, false, 1f, 0f, null);
		SKColor tinted = keyline.ResolveDisplayed(PanelContent.Empty,
			IslandActivity.FocusTimer, IslandActivity.FocusTimer, false, 0f, 0f);
		SKColor neutral = keyline.ResolveDisplayed(PanelContent.Empty,
			IslandActivity.FocusTimer, IslandActivity.FocusTimer, false, 0f, 1f);

		Assert.Equal(theme.Accent.WithAlpha(56), tinted);
		Assert.Equal(SKColors.White.WithAlpha(42), neutral);
	}

	[Fact]
	public void InputSwitchKeylineStaysNeutralWhileHudCollapses()
	{
		var controller = new CardPanelController(new IslandMetrics());
		controller.UpdateHud(true, HudKind.InputSwitch);
		controller.SnapToTargets();
		controller.UpdateHud(false, HudKind.InputSwitch);

		bool sawCollapse = false;
		for (int frame = 0; frame < 300; frame++)
		{
			controller.AdvanceAnimations(1f / 60f);
			float progress = controller.HudProgress;
			if (progress <= 0.001f || progress >= 0.999f)
				continue;
			sawCollapse = true;
			Assert.Equal(1f, IslandKeyline.NeutralWeight(HudKind.InputSwitch, progress));
		}

		Assert.True(sawCollapse);
		Assert.Equal(0f, controller.HudProgress, precision: 3);
		Assert.Equal(0f, IslandKeyline.NeutralWeight(HudKind.InputSwitch, controller.HudProgress));
		Assert.Equal(0f, IslandKeyline.NeutralWeight(HudKind.Volume, 0.5f));
	}
}
