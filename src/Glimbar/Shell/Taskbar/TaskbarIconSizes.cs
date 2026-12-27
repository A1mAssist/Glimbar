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
	private readonly Dictionary<(long ImageId, int Pixels, bool TrayMask), SKImage> _images = new();
	private readonly LruCacheIndex<(long ImageId, int Pixels, bool TrayMask)> _order = new();

	internal SKImage Fit(SKImage source, int pixels, bool trayMask = false)
	{
		if (pixels <= 0 || (!trayMask && source.Width == pixels && source.Height == pixels)) return source;
		var key = (source.UniqueId, pixels, trayMask);
		if (_images.TryGetValue(key, out var cached))
		{
			_order.Touch(key);
			return cached;
		}

		var fitted = trayMask ? TrayMask(source, pixels) : Resize(source, pixels);
		_images.Add(key, fitted);
		_order.Add(key);
		if (_order.EvictOldestIfOver(Capacity, out var oldest) && _images.Remove(oldest, out var evicted))
			evicted.Dispose();
		return fitted;
	}

	// An alpha-only template can use either menu ink without another readback when wallpaper changes.
	private static SKImage TrayMask(SKImage source, int pixels)
	{
		int size = Math.Clamp(source.Width, pixels, pixels * 2);
		using var scaled = source.Width == size && source.Height == size ? null : Resize(source, size);
		using var bitmap = SKBitmap.FromImage(scaled ?? source);
		var colors = bitmap.Pixels;

		// A backing (e.g. green behind a white chat bubble) has similar colors at all four edges.
		SKColor Edge(int start, int step)
		{
			for (int i = 0; i < size; i++, start += step)
				if (colors[start].Alpha >= 160) return colors[start];
			return SKColors.Transparent;
		}
		int middle = size / 2;
		var backing = Edge(middle * size, 1);
		int Contrast(SKColor c) => Math.Max(Math.Abs(c.Red - backing.Red),
			Math.Max(Math.Abs(c.Green - backing.Green), Math.Abs(c.Blue - backing.Blue)));
		bool uniform = backing.Alpha != 0 && Contrast(Edge(middle * size + size - 1, -1)) < 48
			&& Contrast(Edge(middle, size)) < 48 && Contrast(Edge((size - 1) * size + middle, -size)) < 48;
		static int Tone(SKColor c) => (c.Red * 3 + c.Green * 6 + c.Blue) / 10;
		int solid = 0, details = 0, peak = 0, low = 255, high = 0, inset = size / 8;
		for (int i = 0; i < colors.Length; i++)
		{
			var c = colors[i];
			if (c.Alpha < 160) continue;
			solid++;
			int contrast = Contrast(c);
			if (contrast > 70)
			{
				details++;
				int x = i % size, y = i / size;
				inset = Math.Min(inset, Math.Min(Math.Min(x, y), size - 1 - Math.Max(x, y)));
			}
			peak = Math.Max(peak, contrast);
			low = Math.Min(low, Tone(c));
			high = Math.Max(high, Tone(c));
		}
		// Strip only a backing surrounding a distinct central glyph. Reclaim its empty margins.
		bool tile = uniform && inset > 0 && solid > colors.Length * .55f && details > solid * .08f && details < solid * .55f;
		if (!tile) inset = 0;
		int width = size - 2 * inset;
		using var mask = new SKBitmap(width, width, SKColorType.Alpha8, SKAlphaType.Premul);
		var coverage = mask.GetPixelSpan();
		for (int y = 0; y < width; y++)
		for (int x = 0; x < width; x++)
		{
			var c = colors[(y + inset) * size + x + inset];
			// Keep the silhouette of multicolor marks and the original antialiasing.
			float opacity = tile ? (Contrast(c) - 24f) / (peak - 48f)
				: high - low > 55 ? .38f + .62f * (Tone(c) - low) / (high - low) : 1f;
			coverage[y * mask.RowBytes + x] = (byte)MathF.Round(c.Alpha * Math.Clamp(opacity, 0f, 1f));
		}
		if (width == pixels) return SKImage.FromBitmap(mask);
		using var result = mask.Resize(new SKSizeI(pixels, pixels), new SKSamplingOptions(SKCubicResampler.CatmullRom));
		return SKImage.FromBitmap(result);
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
