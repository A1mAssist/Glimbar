using System;
using System.IO;
using Glimbar.Platform.Windows;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class ShellThumbnailTimeoutTests
{
	[Fact]
	public void ValidImageReturnsThumbnailWithinTimeout()
	{
		string folder = Path.Combine(Path.GetTempPath(), "GlimbarThumbnailTests", Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(folder);
		try
		{
			string path = Path.Combine(folder, "sample.png");
			using (SKBitmap bitmap = new SKBitmap(24, 16))
			using (SKImage image = SKImage.FromBitmap(bitmap))
			using (SKData data = image.Encode(SKEncodedImageFormat.Png, 100))
			using (FileStream stream = File.Create(path))
				data.SaveTo(stream);

			var result = ShellIconExtractor.GetShellImageWithTimeout(path, 64, 64, thumbnailOnly: false, timeoutMilliseconds: 5000);

			Assert.False(result.TimedOut);
			Assert.Null(result.Error);
			Assert.NotNull(result.Image);
			using (result.Image)
			{
				Assert.True(result.Image!.Width <= 64);
				Assert.True(result.Image.Height <= 64);
			}
		}
		finally
		{
			Directory.Delete(folder, recursive: true);
		}
	}

	[Fact]
	public void MissingFileReturnsWithoutWaitingForTimeout()
	{
		string path = Path.Combine(Path.GetTempPath(), "GlimbarThumbnailTests", Guid.NewGuid().ToString("N") + ".png");

		var stopwatch = System.Diagnostics.Stopwatch.StartNew();
		var result = ShellIconExtractor.GetShellImageWithTimeout(path, 64, 64, thumbnailOnly: false, timeoutMilliseconds: 5000);

		Assert.False(result.TimedOut);
		Assert.Null(result.Image);
		Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(3));
	}
}
