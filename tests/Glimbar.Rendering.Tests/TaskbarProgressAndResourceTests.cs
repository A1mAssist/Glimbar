using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Graphics;
using Glimbar.Shell.Taskbar;
using SkiaSharp;
using Xunit;

namespace Glimbar.Tests;

public sealed class TaskbarProgressAndResourceTests
{
	[Fact]
	public void ShellProgressFillsOnlyTheReportedFractionAndDisablingRestoresTheRunningMarker()
	{
		using var renderer = new TaskbarOverlayRenderer { Theme = new ThemePalette("black", SKColors.Black, false, SKColors.Lime) };
		var window = new TaskWindow(1, "copy", "Copying 98%", false, false, false);
		var scene = new TaskbarScene([new TaskbarApp("copy", "Copy", null, [window], false)],
			new Dictionary<string, SKImage>(), [], default, TaskbarExtras.Empty, DateTime.UnixEpoch, _ => true);
		var layout = renderer.BuildArrangement(scene);
		var slot = Assert.Single(layout.Slots, item => item.Slot.Kind == TaskbarSlotKind.App);
		const int scale = 2, width = 600, height = 80;
		using var bitmap = new SKBitmap(width * scale, height * scale);
		using var canvas = new SKCanvas(bitmap);
		int center = (int)((TaskbarOverlayRenderer.GetSlotOriginX(width, layout, scale) + slot.X + slot.Slot.Width / 2f) * scale);
		SKColor Pixel(int x) => bitmap.GetPixel(center + scale * x, (height - 5) * scale);
		void Render(int flags, int value)
		{
			window.Progress = TaskProgress.FromShellProgress(flags, value);
			renderer.DrawTaskbar(canvas, scale, width, height, scene, layout, layout.Width, TaskbarPointer.None);
		}
		Render(0, 0);
		var idle = Pixel(-10);
		Assert.Equal(SKColors.Black, idle);
		Render(2, 0);
		Assert.NotEqual(SKColors.Lime, Pixel(-10));
		Render(2, TaskProgress.MaxProgressValue / 2);
		Assert.Equal(SKColors.Lime, Pixel(-2));
		Assert.NotEqual(SKColors.Lime, Pixel(2));
		Render(8, TaskProgress.MaxProgressValue);
		Assert.Equal(new SKColor(255, 159, 10), Pixel(8));
		Render(4, TaskProgress.MaxProgressValue);
		Assert.Equal(new SKColor(255, 69, 58), Pixel(8));
		Render(1, 0);
		Assert.Equal(SKColors.Lime, Pixel(-7));
		Assert.Equal(idle, Pixel(-4));
		renderer.ShowAppProgress = false;
		Render(2, TaskProgress.MaxProgressValue);
		Assert.Equal(idle, Pixel(-10));
		Assert.NotEqual(idle, Pixel(0));
	}

	[Fact]
	public void IconSizesShareAcrossDisplaysAndReleaseOnlyOwnedResamples()
	{
		using var bitmap = new SKBitmap(96, 96);
		bitmap.Erase(SKColors.Red);
		using var source = SKImage.FromBitmap(bitmap);
		using var primary = new TaskbarOverlayRenderer();
		var sizes = primary.IconSizes;
		var oldest = sizes.Fit(source, 24);
		Assert.Same(source, sizes.Fit(source, 96));
		using (var secondary = new TaskbarOverlayRenderer { SharedIconSizes = sizes })
		{
			Assert.Same(oldest, secondary.IconSizes.Fit(source, 24));
			using var pixels = oldest.PeekPixels();
			Assert.Equal(SKColors.Red, pixels.GetPixelColor(12, 12));
		}
		Assert.NotEqual(0, oldest.Handle);
		bitmap.Erase(SKColors.Blue);
		using (var changed = SKImage.FromBitmap(bitmap))
		using (var pixels = sizes.Fit(changed, 24).PeekPixels())
			Assert.Equal(SKColors.Blue, pixels.GetPixelColor(12, 12));
		var kept = sizes.Fit(source, 48);
		for (int i = 25; i <= TaskbarIconSizes.Capacity + 25; i++)
		{
			sizes.Fit(source, i);
			Assert.Same(kept, sizes.Fit(source, 48));
		}
		Assert.Equal(0, oldest.Handle);
		sizes.Dispose();
		Assert.Equal(0, kept.Handle);
		Assert.NotEqual(0, source.Handle);
	}

	[Fact]
	public void PreviewRepaintsLeaveLiveStreamsAloneButNeverSkipAnimationLayoutOrRetries()
	{
		Assert.False(TaskbarPreviewController.NeedsThumbnailUpdate(1, 1.01, 1f, 1f));
		Assert.True(TaskbarPreviewController.NeedsThumbnailUpdate(1, 1.01, 0.99f, 1f));
		Assert.True(TaskbarPreviewController.NeedsThumbnailUpdate(double.MinValue, 1.01, 1f, 1f));
		Assert.True(TaskbarPreviewController.NeedsThumbnailUpdate(1, 1.5, 1f, 1f));
		var sessions = new Dictionary<nint, DwmThumbnailSession>();
		using var kept = TaskbarPreviewController.GetOrCreateThumbnailSession(sessions, 12);
		TaskbarPreviewController.GetOrCreateThumbnailSession(sessions, 11);
		TaskbarPreviewController.GetOrCreateThumbnailSession(sessions, 13);
		TaskbarPreviewController.ReconcileThumbnailSessions(sessions,
			[new(12, "Kept", true, false, 500, 400), new(13, "Overflow", false, false, 400, 300)], 1);
		Assert.Same(kept, Assert.Single(sessions).Value);
	}

	[Fact]
	public void MostlyBlankCutoffCountsTheLastPixelAndRoundsUpAtTwoPercent()
	{
		using var bitmap = new SKBitmap(101, 1);
		bitmap.Erase(SKColors.Black);
		bitmap.SetPixel(0, 0, SKColors.White);
		bitmap.SetPixel(1, 0, SKColors.Red);
		using var below = SKImage.FromBitmap(bitmap);
		Assert.True(TaskbarThumbnailCache.IsMostlyBlankImage(below));
		bitmap.SetPixel(100, 0, new SKColor(0, 0, 24));
		using var above = SKImage.FromBitmap(bitmap);
		Assert.False(TaskbarThumbnailCache.IsMostlyBlankImage(above));
	}

	[Theory]
	[InlineData(SKColorType.Bgra8888)]
	[InlineData(SKColorType.Rgba8888)]
	public void ThumbnailCheckSkipsRowPaddingAndCountsTranslucentHighlights(SKColorType type)
	{
		using var bitmap = new SKBitmap(new SKImageInfo(25, 2, type, SKAlphaType.Premul), 128);
		bitmap.GetPixelSpan().Fill(255);
		bitmap.Erase(new SKColor(23, 23, 23));
		using var dark = SKImage.FromBitmap(bitmap);
		Assert.True(TaskbarThumbnailCache.IsMostlyBlankImage(dark));
		bitmap.SetPixel(24, 1, new SKColor(32, 0, 0, 64));
		using var highlighted = SKImage.FromBitmap(bitmap);
		Assert.False(TaskbarThumbnailCache.IsMostlyBlankImage(highlighted));
	}
}
