using System;
using System.Collections.Generic;
using Glimbar.Rendering;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

// The primary bar owns the resamples. All bars, flyouts and Peek borrow them on the render thread.
internal sealed class TaskbarIconSizes : IDisposable
{
	internal const int Capacity = 192;
	// The immutable image ID identifies the pixels without pinning old shell snapshots in the cache.
	private readonly Dictionary<(long ImageId, int Pixels), SKImage> _images = new();
	private readonly LruCacheIndex<(long ImageId, int Pixels)> _order = new();

	internal SKImage Fit(SKImage source, int pixels)
	{
		if (pixels <= 0 || (source.Width == pixels && source.Height == pixels)) return source;
		var key = (source.UniqueId, pixels);
		if (_images.TryGetValue(key, out var cached))
		{
			_order.Touch(key);
			return cached;
		}

		var fitted = Resize(source, pixels);
		_images.Add(key, fitted);
		_order.Add(key);
		if (_order.EvictOldestIfOver(Capacity, out var oldest) && _images.Remove(oldest, out var evicted))
			evicted.Dispose();
		return fitted;
	}

	private static SKImage Resize(SKImage source, int pixels)
	{
		// Half-size passes preserve thin details on smaller screens. Enlarge low-res tray icons in one pass.
		bool halve = source.Width / 2 >= pixels && source.Height / 2 >= pixels;
		int width = halve ? source.Width / 2 : pixels;
		int height = halve ? source.Height / 2 : pixels;
		var sampling = halve ? new SKSamplingOptions(SKFilterMode.Linear)
			: new SKSamplingOptions(source.Width < pixels ? SKCubicResampler.CatmullRom : SKCubicResampler.Mitchell);
		using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
		surface.Canvas.Clear(SKColors.Transparent);
		surface.Canvas.DrawImage(source, SKRect.Create(width, height), sampling);
		if (width == pixels && height == pixels) return surface.Snapshot();
		using var intermediate = surface.Snapshot();
		return Resize(intermediate, pixels);
	}

	public void Dispose()
	{
		foreach (var image in _images.Values) image.Dispose();
		_images.Clear();
		_order.Clear();
	}
}
