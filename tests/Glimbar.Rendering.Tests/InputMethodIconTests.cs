using Glimbar.Core.Activities;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Rendering.Painters;
using Glimbar.Scene;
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
