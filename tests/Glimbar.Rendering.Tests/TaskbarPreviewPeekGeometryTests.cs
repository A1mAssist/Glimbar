using Glimbar.Core.Security;
using Glimbar.Platform.Graphics;
using Glimbar.Shell.Taskbar;
using SkiaSharp;
using Xunit;

namespace Glimbar.Tests;

public sealed class TaskbarPreviewPeekGeometryTests
{
	private static readonly PreviewPanel Panel =
		GridLayout.LayoutWindowGrid(new[] { (1600f, 900f) }, 0f, 800f, hasMediaToolbar: true);
	private static readonly PreviewWindow[] Windows = { new(0x123, "Window", true, false, 1600, 900) };

	[Theory]
	[InlineData(1f)]
	[InlineData(1.25f)]
	[InlineData(1.5f)]
	[InlineData(1.75f)]
	[InlineData(2f)]
	public void GlassKeepsItsFullHeightAndFollowsThePaintedPanelInBothDirections(float scale)
	{
		using var renderer = new TaskbarPreviewCardRenderer
		{
			Theme = ThemePalette.Resolve("glass", "blue"), NativeBackdrop = true
		};
		using var bitmap = new SKBitmap((int)MathF.Ceiling(Panel.Width * scale), (int)MathF.Ceiling((Panel.Height + 8f) * scale));
		using var canvas = new SKCanvas(bitmap);
		int x = bitmap.Width / 2;
		foreach (float fade in new[] { 0.25f, 0.65f, 1f, 0.5f, 0.1f })
		{
			SKRect bounds = TaskbarPreviewCardRenderer.GetPanelPixelBounds(Panel, scale, fade);
			Assert.Equal(6f * (1f - fade) * scale, bounds.Top, 3);
			Assert.Equal(Panel.Height * scale, bounds.Height, 3);
			int end = (int)MathF.Ceiling(bounds.Bottom);
			Assert.True(TaskbarPreviewController.IsInsidePanel(Panel, scale, fade, x, end - 1));
			Assert.False(TaskbarPreviewController.IsInsidePanel(Panel, scale, fade, x, end));
			renderer.DrawPreviewPanel(canvas, scale, Panel, [], default, fade);
			Assert.NotEqual(0, bitmap.GetPixel(x, end - 2).Alpha);
			Assert.Equal(0, bitmap.GetPixel(x, end).Alpha);
		}
	}

	[Fact]
	public void CapturedAcrylicUsesScreenPixelsAndOneFixedTintInsideTheRoundedClip()
	{
		using var source = new SKBitmap(128, 128);
		source.Erase(SKColors.Red);
		source.Erase(SKColors.Blue, new SKRectI(48, 0, 128, 128));
		using var image = SKImage.FromBitmap(source);
		using var renderer = new TaskbarPreviewCardRenderer
		{
			Theme = new ThemePalette("acrylic", SKColors.Black.WithAlpha(128), true, SKColors.White),
			ScreenOrigin = new SKPointI(-1100, 400),
			Backdrop = new GlassBackdrop(image, new SKPointI(-1140, 384), 0.5f, 0.25f)
		};
		using var bitmap = new SKBitmap(400, 400);
		using var canvas = new SKCanvas(bitmap);
		renderer.DrawPreviewPanel(canvas, 1.5f, Panel, [], default);
		// The red/blue boundary is 48 / 0.25 - 40 = 152 client pixels, independent of DPI.
		Assert.Equal(new SKColor(127, 0, 0), bitmap.GetPixel(142, 100));
		Assert.Equal(new SKColor(0, 0, 127), bitmap.GetPixel(162, 100));
		Assert.Equal(0, bitmap.GetPixel(0, 0).Alpha);
		renderer.NativeBackdrop = true;
		renderer.DrawPreviewPanel(canvas, 1.5f, Panel, [], default);
		Assert.Equal(renderer.Theme.Pill, bitmap.GetPixel(142, 100));
	}

	[Fact]
	public void PeekFollowsThePictureAsTheSlideAnimationMovesIt()
	{
		PreviewRect picture = Assert.Single(Panel.Cards).Picture;
		int nearTop = (int)MathF.Floor(picture.Top) + 3;
		int nearBottom = (int)MathF.Floor(picture.Bottom) + 3;

		Assert.Equal(0x123, TaskbarPreviewController.HitTestPointer(Panel, Windows, 1f, 1f,
			(int)MidX(picture), nearTop).Peek);
		Assert.Equal(0, TaskbarPreviewController.HitTestPointer(Panel, Windows, 1f, 0f,
			(int)MidX(picture), nearTop).Peek);
		Assert.Equal(0x123, TaskbarPreviewController.HitTestPointer(Panel, Windows, 1f, 0f,
			(int)MidX(picture), nearBottom).Peek);
		Assert.Equal(0, TaskbarPreviewController.HitTestPointer(Panel, Windows, 1f, 1f,
			(int)MidX(picture), nearBottom).Peek);
	}

	[Theory]
	[InlineData(1.0f)]
	[InlineData(1.25f)]
	[InlineData(1.5f)]
	[InlineData(2.0f)]
	public void PeekUsesScaledClientPixelsAndRejectsNonPictureAreas(float scale)
	{
		PreviewCard card = Assert.Single(Panel.Cards);
		Assert.Equal(0x123, TaskbarPreviewController.HitTestPointer(Panel, Windows, scale, 1f,
			(int)MathF.Round(MidX(card.Picture) * scale), (int)MathF.Round(MidY(card.Picture) * scale)).Peek);
		Assert.Equal(0, TaskbarPreviewController.HitTestPointer(Panel, Windows, scale, 1f,
			(int)MathF.Round(MidX(card.Title) * scale), (int)MathF.Round(MidY(card.Title) * scale)).Peek);
		foreach (var (area, action) in new[] { (card.Close, PreviewAction.Close), (card.Previous, PreviewAction.Previous),
			(card.PlayPause, PreviewAction.PlayPause), (card.Next, PreviewAction.Next) })
		{
			var (hit, peek) = TaskbarPreviewController.HitTestPointer(Panel, Windows, scale, 1f,
				(int)MathF.Round(MidX(area) * scale), (int)MathF.Round(MidY(area) * scale));
			Assert.Equal(action, hit?.Action);
			Assert.Equal(0, peek);
		}
		var border = TaskbarPreviewController.HitTestPointer(Panel, Windows, scale, 1f,
			(int)(MidX(card.Card) * scale), (int)((card.Card.Bottom - 1f) * scale));
		Assert.Equal(PreviewAction.Card, border.Hit?.Action);
		Assert.Equal(0, border.Peek);
	}

	private static float MidX(PreviewRect rect) => rect.Left + rect.Width / 2f;

	private static float MidY(PreviewRect rect) => rect.Top + rect.Height / 2f;

	[Fact]
	public void ClientHitAreaAlsoFollowsTheSlideOffset()
	{
		Assert.False(TaskbarPreviewController.IsInsidePanel(Panel, 1f, 0f, 10, 3));
		Assert.True(TaskbarPreviewController.IsInsidePanel(Panel, 1f, 0f, 10, 6));
		Assert.True(TaskbarPreviewController.IsInsidePanel(Panel, 1f, 0f, 10, (int)Panel.Height + 5));
		Assert.True(TaskbarPreviewController.IsInsidePanel(Panel, 1f, 1f, 10, 3));
		Assert.True(TaskbarPreviewController.IsInsidePanel(Panel, 1f, 1f, 10, 6));
		Assert.False(TaskbarPreviewController.IsInsidePanel(Panel, 1f, 1f, 10, (int)Panel.Height + 5));
	}
}
