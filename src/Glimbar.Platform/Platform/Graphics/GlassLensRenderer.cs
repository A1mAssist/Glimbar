using System;
using System.Collections.Generic;
using System.Threading;
using SkiaSharp;

namespace Glimbar.Platform.Graphics;

internal sealed class GlassLensRenderer : IDisposable
{
	public record struct GlassCardGeometry(SKRect Card, float Radius, float Bend, float Scale, SKRect Flat);

	public record struct GlassPlacement(int ShiftX, int ShiftY, float Shrink, int Width, int Height, int Stride, SKColorType Type);

	private struct GlassSampleOffset
	{
		public int BaseByteOffset;

		public int RightByteDelta;

		public int BottomByteDelta;

		public float FractionX;

		public float FractionY;
	}

	private static readonly Cache _cache = new(48 * 1024 * 1024);

	// Widget and capture threads can draw concurrently. Only idle raster lenses are shared;
	// a checked-out lens still counts against the process budget but cannot be evicted.
	internal sealed class Cache(long byteLimit)
	{
		private const int MaxIdle = 8;
		private const int IdleTimeoutMs = 30_000;
		private readonly List<GlassLensRenderer> _idle = new(MaxIdle);
		private long _reservedBytes;
		private Timer? _cleanup;

		internal unsafe GlassLensRenderer? Rent(GlassCardGeometry geometry)
		{
			lock (_idle)
			{
				for (int i = _idle.Count - 1; i >= 0; i--)
				{
					var lens = _idle[i];
					if (lens._geometry != geometry) continue;
					_idle.RemoveAt(i);
					return lens;
				}
			}

			SKRect card = geometry.Card;
			var origin = new SKPointI((int)MathF.Floor(card.Left), (int)MathF.Floor(card.Top));
			int width = (int)MathF.Ceiling(card.Right) - origin.X;
			int height = (int)MathF.Ceiling(card.Bottom) - origin.Y;
			// A mutable BGRA bitmap and its immutable SKImage snapshot each own their pixels.
			if (width <= 0 || height <= 0 || (long)width * height > byteLimit / (2 * sizeof(uint))) return null;
			using var mask = new SKBitmap(width, height, SKColorType.Alpha8, SKAlphaType.Premul);
			int[] offsets = BuildMask(geometry, origin, mask, out int count);
			long bytes = 2L * width * height * sizeof(uint) + offsets.LongLength * sizeof(int)
				+ (long)count * (7 * sizeof(float) + 3 * sizeof(GlassSampleOffset));
			lock (_idle)
			{
				// Don't displace hot entries if even evicting every idle lens wouldn't suffice.
				long excess = _reservedBytes + bytes - byteLimit;
				int victims = 0;
				while (excess > 0)
				{
					if (victims == _idle.Count) return null;
					excess -= _idle[victims++]._bufferBytes;
				}
				while (victims-- > 0) EvictOldest();
				_reservedBytes += bytes;
			}
			try
			{
				return new GlassLensRenderer(geometry, origin, mask, offsets, count, bytes);
			}
			catch
			{
				lock (_idle) _reservedBytes -= bytes;
				throw;
			}
		}

		internal void Return(GlassLensRenderer lens, bool reusable)
		{
			lock (_idle)
			{
				if (!reusable)
				{
					Release(lens);
					return;
				}
				if (_idle.Count == MaxIdle) EvictOldest();
				lens._idleSince = Environment.TickCount64;
				_idle.Add(lens);
				_cleanup ??= new Timer(_ => Expire(Environment.TickCount64), null, IdleTimeoutMs, IdleTimeoutMs);
			}
		}

		internal void Expire(long now)
		{
			lock (_idle)
			{
				while (_idle.Count > 0 && now - _idle[0]._idleSince >= IdleTimeoutMs) EvictOldest();
				if (_idle.Count != 0) return;
				_cleanup?.Dispose();
				_cleanup = null;
			}
		}

		private void EvictOldest()
		{
			var lens = _idle[0];
			_idle.RemoveAt(0);
			Release(lens);
		}

		private void Release(GlassLensRenderer lens)
		{
			_reservedBytes -= lens._bufferBytes;
			lens.Dispose();
		}
	}

	private readonly GlassCardGeometry _geometry;
	private readonly long _bufferBytes;
	private long _idleSince;

	private readonly int[] _samplePixelOffsets;

	private readonly float[] _sampleX;

	private readonly float[] _sampleY;

	private readonly float[] _sampleNormalX;

	private readonly float[] _sampleNormalY;

	private readonly float[] _sampleAlpha;

	private readonly float[] _sampleHighlight;

	private readonly float[] _sampleAlphaBytes;

	private readonly SKBitmap _bitmap;

	private readonly SKPointI _bitmapOrigin;

	private GlassPlacement _placement;

	private GlassSampleOffset[]? _samples;

	private SKImage? _renderedImage;

	private (long ImageId, int ShiftX, int ShiftY, float Scale, SKColor Tint, float TintAmount)? _renderedKey;

	private static int[] BuildMask(GlassCardGeometry geometry, SKPointI origin, SKBitmap mask, out int count)
	{
		var (card, radius, _, _, flat) = geometry;
		int left = origin.X, top = origin.Y;
		int width = mask.Width, height = mask.Height;
		using (SKCanvas maskCanvas = new SKCanvas(mask))
		{
			using SKPaint paint = new SKPaint
			{
				Color = SKColors.White,
				IsAntialias = true
			};
			maskCanvas.Clear(SKColors.Transparent);
			maskCanvas.Translate(-left, -top);
			maskCanvas.DrawRoundRect(card, radius, radius, paint);
		}
		// The mask and its stride are fixed. Do not query Skia for each pixel, including
		// the flat middle that is drawn separately by DrawLensCore.
		var pixels = mask.GetPixelSpan();
		int stride = mask.RowBytes;
		int flatLeft = Math.Clamp((int)MathF.Ceiling(flat.Left) - left, 0, width);
		int flatRight = Math.Clamp((int)MathF.Ceiling(flat.Right) - left, flatLeft, width);
		int flatTop = Math.Clamp((int)MathF.Ceiling(flat.Top) - top, 0, height);
		int flatBottom = Math.Clamp((int)MathF.Ceiling(flat.Bottom) - top, flatTop, height);
		if (flat.Width < 1f) flatRight = flatLeft;
		int maxSamples = width * height - (flatRight - flatLeft) * (flatBottom - flatTop);
		var offsets = new int[maxSamples];
		count = 0;
		for (int index = 0; index < height; index++)
		{
			var row = pixels.Slice(index * stride, width);
			bool hasCore = index >= flatTop && index < flatBottom;
			for (int column = 0; column < width; column++)
			{
				if (hasCore && column == flatLeft) column = flatRight;
				if (column < width && row[column] != 0) offsets[count++] = index * width + column;
			}
		}
		return offsets;
	}

	private GlassLensRenderer(GlassCardGeometry geometry, SKPointI origin, SKBitmap mask, int[] offsets, int count, long bytes)
	{
		_geometry = geometry;
		_bufferBytes = bytes;
		_bitmapOrigin = origin;
		_samplePixelOffsets = offsets;
		var (card, radius, bend, scale, _) = geometry;
		int left = origin.X, top = origin.Y;
		int width = mask.Width;
		var pixels = mask.GetPixelSpan();
		int stride = mask.RowBytes;
		_sampleAlphaBytes = new float[count];
		_sampleX = new float[count];
		_sampleY = new float[count];
		_sampleNormalX = new float[count];
		_sampleNormalY = new float[count];
		_sampleAlpha = new float[count];
		_sampleHighlight = new float[count];
		float centerX = (card.Left + card.Right) * 0.5f;
		float centerY = (card.Top + card.Bottom) * 0.5f;
		float halfWidth = (card.Right - card.Left) * 0.5f;
		float halfHeight = (card.Bottom - card.Top) * 0.5f;
		for (int index = 0; index < count; index++)
		{
			int column = _samplePixelOffsets[index] % width;
			int row = _samplePixelOffsets[index] / width;
			_sampleAlphaBytes[index] = pixels[row * stride + column] / 255f;
			float sampleX = left + column + 0.5f;
			float sampleY = top + row + 0.5f;
			_sampleX[index] = sampleX;
			_sampleY[index] = sampleY;
			float offsetX = sampleX - centerX;
			float offsetY = sampleY - centerY;
			float distanceX = MathF.Abs(offsetX) - halfWidth + radius;
			float distanceY = MathF.Abs(offsetY) - halfHeight + radius;
			float outsideX = MathF.Max(distanceX, 0f);
			float outsideY = MathF.Max(distanceY, 0f);
			float cornerDistance = MathF.Sqrt(outsideX * outsideX + outsideY * outsideY);
			float signedDistance = cornerDistance + MathF.Min(MathF.Max(distanceX, distanceY), 0f) - radius;
			float signX = ((offsetX < 0f) ? (-1f) : 1f);
			float signY = ((offsetY < 0f) ? (-1f) : 1f);
			float normalX;
			float normalY;
			if (cornerDistance > 0.0001f)
			{
				normalX = signX * outsideX / cornerDistance;
				normalY = signY * outsideY / cornerDistance;
			}
			else if (distanceX > distanceY)
			{
				normalX = signX;
				normalY = 0f;
			}
			else
			{
				normalX = 0f;
				normalY = signY;
			}
			float edgeWeight = Math.Clamp(1f + signedDistance / (bend * 2.4f), 0f, 1f);
			float refraction = edgeWeight * edgeWeight * edgeWeight;
			_sampleAlpha[index] = refraction;
			_sampleNormalX[index] = (0f - normalX) * bend * refraction;
			_sampleNormalY[index] = (0f - normalY) * bend * refraction;
			float rim = SmoothStep(-2.2f * scale, -0.2f * scale, signedDistance) * (1f - SmoothStep(-0.2f * scale, 0.6f * scale, signedDistance));
			float lightIntensity = 0.35f + 0.65f * Math.Clamp(normalX * -0.55f + normalY * -0.85f, 0f, 1f);
			float topGlow = Math.Clamp(1f - (sampleY - card.Top) / (14f * scale), 0f, 1f);
			_sampleHighlight[index] = rim * lightIntensity * 0.38f + 0.05f * topGlow * topGlow;
		}
		_bitmap = new SKBitmap(width, mask.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
		_bitmap.Erase(SKColors.Transparent);
	}

	private static float SmoothStep(float edge0, float edge1, float value)
	{
		float fraction = Math.Clamp((value - edge0) / (edge1 - edge0), 0f, 1f);
		return fraction * fraction * (3f - 2f * fraction);
	}

	public static bool TryDraw(GlassCardGeometry geometry, SKCanvas canvas, GlassBackdrop backdrop, SKPointI windowOrigin, SKColor tint, float tintAmount)
	{
		var lens = _cache.Rent(geometry);
		if (lens == null) return false;
		bool drawn = false;
		try
		{
			drawn = lens.TryDraw(canvas, backdrop, windowOrigin, tint, tintAmount);
			return drawn;
		}
		finally
		{
			_cache.Return(lens, drawn);
		}
	}

	public unsafe bool TryDraw(SKCanvas canvas, GlassBackdrop backdrop, SKPointI windowOrigin, SKColor tint, float tintAmount)
	{
		float scale = (backdrop.Scale > 0f) ? backdrop.Scale : 1f;
		int shiftX = backdrop.Origin.X - windowOrigin.X;
		int shiftY = backdrop.Origin.Y - windowOrigin.Y;
		var renderedKey = ((long)backdrop.Image.UniqueId, shiftX, shiftY, scale, tint, tintAmount);
		if (_renderedImage != null && _renderedKey == renderedKey)
		{
			canvas.DrawImage(_renderedImage, _bitmapOrigin.X, _bitmapOrigin.Y, SKSamplingOptions.Default);
			return true;
		}
		_renderedImage?.Dispose();
		_renderedImage = null;
		_renderedKey = null;
		using var pixmap = backdrop.Image.PeekPixels();
		if (pixmap is null || pixmap.ColorType is not (SKColorType.Rgba8888 or SKColorType.Bgra8888)) return false;
		GlassPlacement placement = new GlassPlacement(shiftX, shiftY, scale, pixmap.Width, pixmap.Height, pixmap.RowBytes, pixmap.ColorType);
		if (_samples == null || placement != _placement)
		{
			BuildSamples(placement);
		}
		byte* sourcePixels = (byte*)pixmap.GetPixels();
		float tintRed = (float)(int)tint.Red / 255f;
		float tintGreen = (float)(int)tint.Green / 255f;
		float tintBlue = (float)(int)tint.Blue / 255f;
		byte* targetPixels = (byte*)_bitmap.GetPixels();
		fixed (GlassSampleOffset* samples = _samples)
		{
			for (int index = 0; index < _sampleAlphaBytes.Length; index++)
			{
				GlassSampleOffset* channels = samples + index * 3;
				float red = SampleBilinear(sourcePixels, channels);
				float green = SampleBilinear(sourcePixels, channels + 1);
				float blue = SampleBilinear(sourcePixels, channels + 2);
				float tintWeight = Math.Clamp(tintAmount + 0.12f * _sampleAlpha[index], 0f, 0.95f);
				float highlight = _sampleHighlight[index];
				red = Math.Clamp(red + (tintRed - red) * tintWeight + highlight, 0f, 1f);
				green = Math.Clamp(green + (tintGreen - green) * tintWeight + highlight, 0f, 1f);
				blue = Math.Clamp(blue + (tintBlue - blue) * tintWeight + highlight, 0f, 1f);
				float alpha = _sampleAlphaBytes[index] * 255f;
				byte* destination = targetPixels + _samplePixelOffsets[index] * 4;
				*destination = (byte)(blue * alpha + 0.5f);
				destination[1] = (byte)(green * alpha + 0.5f);
				destination[2] = (byte)(red * alpha + 0.5f);
				destination[3] = (byte)(alpha + 0.5f);
			}
		}
		_bitmap.NotifyPixelsChanged();
		_renderedImage = SKImage.FromBitmap(_bitmap);
		_renderedKey = renderedKey;
		canvas.DrawImage(_renderedImage, _bitmapOrigin.X, _bitmapOrigin.Y, SKSamplingOptions.Default);
		return true;
	}

	private void BuildSamples(GlassPlacement placement)
	{
		_placement = placement;
		int redChannel;
		int blueChannel;
		if (placement.Type != SKColorType.Bgra8888)
		{
			redChannel = 0;
			blueChannel = 2;
		}
		else
		{
			redChannel = 2;
			blueChannel = 0;
		}
		var samples = _samples ??= new GlassSampleOffset[_sampleAlphaBytes.Length * 3];
		for (int index = 0; index < _sampleAlphaBytes.Length; index++)
		{
			float x = _sampleX[index];
			float y = _sampleY[index];
			float normalX = _sampleNormalX[index];
			float normalY = _sampleNormalY[index];
			samples[index * 3] = CreateSampleOffset(placement, redChannel, x + normalX * 1.16f, y + normalY * 1.16f);
			samples[index * 3 + 1] = CreateSampleOffset(placement, 1, x + normalX, y + normalY);
			samples[index * 3 + 2] = CreateSampleOffset(placement, blueChannel, x + normalX * 0.84f, y + normalY * 0.84f);
		}
	}

	private static GlassSampleOffset CreateSampleOffset(GlassPlacement placement, int channel, float x, float y)
	{
		float sourceX = (x - (float)placement.ShiftX) * placement.Shrink - 0.5f;
		float sourceY = (y - (float)placement.ShiftY) * placement.Shrink - 0.5f;
		int baseX = (int)MathF.Floor(sourceX);
		int baseY = (int)MathF.Floor(sourceY);
		int maxX = placement.Width - 1;
		int maxY = placement.Height - 1;
		int left = Math.Clamp(baseX, 0, maxX);
		int right = Math.Clamp(baseX + 1, 0, maxX);
		int top = Math.Clamp(baseY, 0, maxY);
		int bottom = Math.Clamp(baseY + 1, 0, maxY);
		return new GlassSampleOffset
		{
			BaseByteOffset = top * placement.Stride + left * 4 + channel,
			RightByteDelta = (right - left) * 4,
			BottomByteDelta = (bottom - top) * placement.Stride,
			FractionX = sourceX - (float)baseX,
			FractionY = sourceY - (float)baseY
		};
	}

	private unsafe static float SampleBilinear(byte* pixels, GlassSampleOffset* offset)
	{
		byte* origin = pixels + offset->BaseByteOffset;
		float topLeft = (int)(*origin);
		float topRight = (int)origin[offset->RightByteDelta];
		float bottomLeft = (int)origin[offset->BottomByteDelta];
		float bottomRight = (int)origin[offset->BottomByteDelta + offset->RightByteDelta];
		float top = topLeft + (topRight - topLeft) * offset->FractionX;
		float bottom = bottomLeft + (bottomRight - bottomLeft) * offset->FractionX;
		return (top + (bottom - top) * offset->FractionY) * (1f / 255f);
	}

	public void Dispose()
	{
		_renderedImage?.Dispose();
		_renderedImage = null;
		_renderedKey = null;
		_bitmap.Dispose();
	}
}
