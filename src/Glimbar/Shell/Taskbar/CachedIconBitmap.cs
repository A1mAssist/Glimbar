using System;
using Glimbar.Core.Security;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

internal sealed class CachedIconBitmap : IDisposable
{
	private readonly SKImage? _image;

	public SKImage OriginalImage { get; }

	public CachedIconBitmap(SKImage originalImage)
	{
		OriginalImage = originalImage;
		const int maxWidth = 400;
		if (originalImage.Width <= maxWidth)
		{
			return;
		}
		int scaledHeight = Math.Max(1, originalImage.Height * maxWidth / originalImage.Width);
		using SKSurface surface = SKSurface.Create(new SKImageInfo(maxWidth, scaledHeight, SKColorType.Bgra8888, SKAlphaType.Premul));
		if (surface != null)
		{
			surface.Canvas.DrawImage(originalImage, SKRect.Create(maxWidth, scaledHeight), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
			_image = surface.Snapshot();
		}
	}

	public SKImage GetImage(float scale)
	{
		if (_image == null || !CardGeometry.IsCompactWidth(scale))
		{
			return OriginalImage;
		}
		return _image;
	}

	public void Dispose()
	{
		_image?.Dispose();
		OriginalImage.Dispose();
	}
}
