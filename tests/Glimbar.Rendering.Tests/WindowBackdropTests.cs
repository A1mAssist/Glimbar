using System.Windows.Threading;
using Glimbar.Core.Clipboard;
using Glimbar.Platform.Graphics;
using Glimbar.Windowing;
using SkiaSharp;
using Xunit;

namespace Glimbar.Tests;

public sealed class WindowBackdropTests
{
	[Fact]
	public void ReplacingAndCancellingAFirstFrameWaitCannotRevealAnOlderPopup()
	{
		var dispatcher = Dispatcher.CurrentDispatcher;
		var wait = new WindowBackdrop.FirstFrameWait();
		int calls = 0;
		wait.Begin(dispatcher, () => calls += 10);
		wait.Begin(dispatcher, () => calls++);
		wait.Complete();
		wait.Complete();
		wait.Begin(dispatcher, () => calls += 100);
		wait.Cancel();
		wait.Complete();
		Assert.Equal(1, calls);
	}

	[Fact]
	public void MissingGlassFrameReleasesPlacementOnceEvenWhenTheImageArrivesLater()
	{
		var dispatcher = Dispatcher.CurrentDispatcher;
		var frame = new DispatcherFrame();
		var watchdog = new DispatcherTimer(DispatcherPriority.Background, dispatcher)
		{
			Interval = TimeSpan.FromSeconds(3)
		};
		watchdog.Tick += (_, _) => frame.Continue = false;
		var wait = new WindowBackdrop.FirstFrameWait();
		int calls = 0;
		wait.Begin(dispatcher, () =>
		{
			calls++;
			frame.Continue = false;
		});
		watchdog.Start();
		try
		{
			Dispatcher.PushFrame(frame);
			Assert.Equal(1, calls);
			wait.Complete();
			Assert.Equal(1, calls);
		}
		finally
		{
			watchdog.Stop();
			wait.Cancel();
		}
	}

	[Fact]
	public void ColdSwipeWaitsForGlassAndResumesOnceAfterTheSpring()
	{
		var motion = new WindowBackdrop.Interaction();
		Assert.False(motion.UpdatePause(active: true));
		Assert.False(motion.Paused);
		Assert.True(motion.UpdatePause(hasImage: true));
		Assert.True(motion.Paused);
		Assert.False(motion.UpdatePause(active: true));
		Assert.True(motion.UpdatePause(hasImage: false));
		Assert.False(motion.Paused);
		Assert.True(motion.UpdatePause(hasImage: true));
		Assert.True(motion.UpdatePause(active: false));
		Assert.False(motion.Paused);
		Assert.False(motion.UpdatePause(active: false));
	}

	[Fact]
	public void SwipeEndingBeforeTheFirstFrameDoesNotFreezeALateImage()
	{
		var motion = new WindowBackdrop.Interaction();
		motion.UpdatePause(active: true);
		motion.UpdatePause(active: false);
		Assert.False(motion.UpdatePause(hasImage: true));
		Assert.False(motion.Paused);
		Assert.True(motion.UpdatePause(active: true));
		Assert.True(motion.Paused);
	}

	[Theory]
	[InlineData(SKColorType.Bgra8888, false)]
	[InlineData(SKColorType.Rgba8888, true)]
	public void TintedPixelsMatchSkiaEvenOnARecycledBuffer(SKColorType format, bool compact)
	{
		using var bitmap = new SKBitmap(new SKImageInfo(12, 8, format, SKAlphaType.Premul), 64);
		bitmap.Erase(SKColors.White);
		bitmap.SetPixel(2, 3, new SKColor(100, 40, 12));
		bitmap.SetPixel(3, 3, new SKColor(30, 210, 90, 85));
		bitmap.SetPixel(2, 4, SKColors.Blue);
		bitmap.SetPixel(3, 4, SKColors.Transparent);
		using var image = SKImage.FromBitmap(bitmap);
		var backdrop = new GlassBackdrop(image, new SKPointI(-100, 60), 0.5f, 0.25f);
		double total = 0;
		for (int y = 3; y < 5; y++)
		for (int x = 2; x < 4; x++)
		{
			var color = bitmap.GetPixel(x, y);
			total += (0.0722 * color.Blue + 0.7152 * color.Green + 0.2126 * color.Red) / 255;
		}
		using var expected = new SKBitmap(12, 8, SKColorType.Bgra8888, SKAlphaType.Premul);
		using var canvas = new SKCanvas(expected);
		var output = new byte[expected.ByteCount];
		Array.Fill(output, (byte)255);
		Verify(new PixelRect(-92, 72, 8, 8), (float)(total / 4));
		Verify(new PixelRect(0, 0, 8, 8), backdrop.Luminance);

		void Verify(PixelRect bounds, float brightness)
		{
			var tint = new SKColor(23, 36, 50);
			float opacity = compact ? 0.36f + 0.34f * brightness : 0.58f + 0.32f * brightness;
			canvas.Clear(SKColors.Transparent);
			canvas.DrawImage(image, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest));
			canvas.DrawColor(tint.WithAlpha((byte)(255 * opacity)), SKBlendMode.SrcOver);
			Assert.True(WindowBackdrop.TryTint(backdrop, bounds, tint, compact, output));
			Assert.Equal(expected.Bytes, output);
		}
	}
}
