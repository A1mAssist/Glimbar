using System;
using System.Buffers;
using System.Collections.Generic;
using System.Threading;
using SkiaSharp;

namespace Glimbar.Rendering;

public record struct TileHit(Hit Hit, SKRect Rect);

/// <summary>A BGRA frame. Dispose a rendered frame once the UI has copied its pixels.</summary>
public sealed record TilePicture : IDisposable
{
	// Record copies share the lease. A caller-supplied array is never returned to the pool.
	private sealed class PixelLease(byte[] buffer)
	{
		private byte[]? _buffer = buffer;
		public byte[] Pixels => Volatile.Read(ref _buffer) ?? [];

		public void Release()
		{
			if (Interlocked.Exchange(ref _buffer, null) is { } rented)
				ArrayPool<byte>.Shared.Return(rented);
		}
	}

	private readonly PixelLease? _lease;
	private byte[]? _pixels;
	public byte[] Pixels { get => _pixels ?? _lease?.Pixels ?? []; set => _pixels = value; }
	public int Width { get; set; }
	public int Height { get; set; }
	public double WidthDip { get; set; }
	public double HeightDip { get; set; }
	public IReadOnlyList<TileHit>? Hits { get; set; }

	public TilePicture(byte[] pixels, int width, int height, double widthDip, double heightDip, IReadOnlyList<TileHit>? hits = null)
	{
		Pixels = pixels;
		Width = width;
		Height = height;
		WidthDip = widthDip;
		HeightDip = heightDip;
		Hits = hits;
	}

	private TilePicture(byte[] pixels, SKImageInfo info, float widthDip, float heightDip, IReadOnlyList<TileHit> hits)
		: this([], info.Width, info.Height, widthDip, heightDip, hits)
	{
		_pixels = null;
		_lease = new PixelLease(pixels);
	}

	internal static unsafe TilePicture? ReadFrom(SKSurface surface, SKImageInfo info, float widthDip, float heightDip,
		IReadOnlyList<TileHit> hits)
	{
		byte[] pixels = ArrayPool<byte>.Shared.Rent(info.BytesSize);
		TilePicture? frame = null;
		try
		{
			fixed (byte* destination = pixels)
			{
				if (!surface.ReadPixels(info, (nint)destination, info.RowBytes, 0, 0))
					return null;
			}
			frame = new TilePicture(pixels, info, widthDip, heightDip, hits);
			return frame;
		}
		finally
		{
			if (frame == null)
				ArrayPool<byte>.Shared.Return(pixels);
		}
	}

	public Hit HitTest(double x, double y)
	{
		// Later draws cover earlier ones.
		if (Hits is not { } hits) return Hit.None;
		for (int i = hits.Count - 1; i >= 0; --i)
		{
			var target = hits[i];
			if (target.Rect.Contains((float)x, (float)y))
				return target.Hit;
		}
		return Hit.None;
	}

	public void Deconstruct(out byte[] pixels, out int width, out int height, out double widthDip,
		out double heightDip, out IReadOnlyList<TileHit>? hits) =>
		(pixels, width, height, widthDip, heightDip, hits) = (Pixels, Width, Height, WidthDip, HeightDip, Hits);

	public void Dispose() => _lease?.Release();
}
