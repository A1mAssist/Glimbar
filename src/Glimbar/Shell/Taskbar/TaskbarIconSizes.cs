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
	private readonly Dictionary<(long ImageId, int Pixels, bool TrayMask, bool DarkSurface), SKImage> _images = new();
	private readonly LruCacheIndex<(long ImageId, int Pixels, bool TrayMask, bool DarkSurface)> _order = new();

	internal SKImage Fit(SKImage source, int pixels, bool trayMask = false, bool darkSurface = false)
	{
		if (pixels <= 0 || (!trayMask && source.Width == pixels && source.Height == pixels)) return source;
		var key = (source.UniqueId, pixels, trayMask, trayMask && darkSurface);
		if (_images.TryGetValue(key, out var cached))
		{
			_order.Touch(key);
			return cached;
		}

		var fitted = trayMask ? TrayMask(source, pixels, darkSurface) : Resize(source, pixels);
		_images.Add(key, fitted);
		_order.Add(key);
		if (_order.EvictOldestIfOver(Capacity, out var oldest) && _images.Remove(oldest, out var evicted))
			evicted.Dispose();
		return fitted;
	}

	private static SKImage TrayMask(SKImage source, int pixels, bool darkSurface)
	{
		int size = Math.Clamp(source.Width, pixels, pixels * 2);
		using var scaled = source.Width == size && source.Height == size ? null : Resize(source, size);
		using var bitmap = SKBitmap.FromImage(scaled ?? source);
		var colors = bitmap.Pixels;

		// Sample the silhouette edges; matching colors alone do not make a removable tile.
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
		int left = size, top = size, right = 0, bottom = 0;
		bool hasColor = false;
		for (int i = 0; i < colors.Length; i++)
		{
			var c = colors[i];
			int x = i % size, y = i / size;
			// Small shell icons can have a translucent outermost row around an opaque disk.
			if (c.Alpha >= 64)
			{
				left = Math.Min(left, x);
				top = Math.Min(top, y);
				right = Math.Max(right, x + 1);
				bottom = Math.Max(bottom, y + 1);
			}
			if (c.Alpha < 160) continue;
			solid++;
			int contrast = Contrast(c);
			if (contrast > 70)
			{
				details++;
				hasColor |= Math.Max(c.Red, Math.Max(c.Green, c.Blue)) - Math.Min(c.Red, Math.Min(c.Green, c.Blue)) > 64;
				inset = Math.Min(inset, Math.Min(Math.Min(x, y), size - 1 - Math.Max(x, y)));
			}
			peak = Math.Max(peak, contrast);
			low = Math.Min(low, Tone(c));
			high = Math.Max(high, Tone(c));
		}
		// A disk fills about 79% of its bounds. Its rim is part of the logo, unlike a rectangular backing.
		int area = (right - left) * (bottom - top);
		bool centralGlyph = uniform && inset > 0 && details > solid * .08f && details < solid * .55f;
		bool tile = centralGlyph && solid > area * .85f;
		bool badge = centralGlyph && !tile && solid > area * .65f;
		if (!tile) inset = 0;
		// White cutouts in a pictorial mark are highlights, not holes to invert against dark glass.
		var outside = darkSurface && tile && hasColor && low < 96 && backing is { Red: >= 224, Green: >= 224, Blue: >= 224 }
			? FindExterior() : null;
		float radius = MathF.Max(1.35f, size * .055f);
		if (outside != null) inset = Math.Max(0, inset - (int)MathF.Ceiling(radius));
		int width = size - 2 * inset;
		using var mask = new SKBitmap(width, width, SKColorType.Alpha8, SKAlphaType.Premul);
		var coverage = mask.GetPixelSpan();
		for (int y = 0; y < width; y++)
		for (int x = 0; x < width; x++)
		{
			int i = (y + inset) * size + x + inset;
			var c = colors[i];
			if (outside != null)
			{
				coverage[y * mask.RowBytes + x] = outside[i]
					? OutlineAlpha(outside, size, x + inset, y + inset, radius)
					: (byte)MathF.Round(c.Alpha * (.08f + .92f * Tone(c) / 255f));
				continue;
			}
			// Tiles expose the glyph; badges retain their rim and knock out the glyph.
			float opacity = tile || badge ? (Contrast(c) - 24f) / (peak - 48f)
				: high - low > 55 ? .38f + .62f * (Tone(c) - low) / (high - low) : 1f;
			if (badge) opacity = 1f - opacity;
			coverage[y * mask.RowBytes + x] = (byte)MathF.Round(c.Alpha * Math.Clamp(opacity, 0f, 1f));
		}
		if (width == pixels) return SKImage.FromBitmap(mask);
		using var result = mask.Resize(new SKSizeI(pixels, pixels), new SKSamplingOptions(SKCubicResampler.CatmullRom));
		return SKImage.FromBitmap(result);

		bool[]? FindExterior()
		{
			// On small tray bitmaps, antialiasing can be the only barrier around a light detail.
			int threshold = source.Width < 24 ? 70 : 120;
			var exterior = new bool[colors.Length];
			var pending = new Queue<int>();
			void Visit(int i)
			{
				if (exterior[i] || colors[i].Alpha >= 160 && Contrast(colors[i]) > threshold) return;
				exterior[i] = true;
				pending.Enqueue(i);
			}
			// The tile check guarantees a connected border with no foreground pixels.
			Visit(0);
			while (pending.TryDequeue(out int i))
			{
				if (i % size > 0) Visit(i - 1);
				if (i % size < size - 1) Visit(i + 1);
				if (i >= size) Visit(i - size);
				if (i < colors.Length - size) Visit(i + size);
			}
			for (int i = 0; i < colors.Length; i++)
				if (!exterior[i] && colors[i].Alpha >= 160 && Contrast(colors[i]) < 48) return exterior;
			return null;
		}
	}

	private static byte OutlineAlpha(bool[] outside, int size, int x, int y, float radius)
	{
		int pad = (int)MathF.Ceiling(radius);
		int nearest = int.MaxValue;
		for (int row = Math.Max(0, y - pad); row <= Math.Min(size - 1, y + pad); row++)
		for (int col = Math.Max(0, x - pad); col <= Math.Min(size - 1, x + pad); col++)
		{
			if (outside[row * size + col]) continue;
			int dx = col - x, dy = row - y;
			nearest = Math.Min(nearest, dx * dx + dy * dy);
		}
		return (byte)MathF.Round(255f * Math.Clamp(radius + .5f - MathF.Sqrt(nearest), 0f, 1f));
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
