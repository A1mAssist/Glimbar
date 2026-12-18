using System;
using System.Collections.Generic;
using SkiaSharp;

namespace Glimbar.Rendering;

internal sealed class ChromaCpuBitmapCache<TKey> : IDisposable where TKey : struct
{
	private ChromaCpuRasterizer? _rasterizer;
	private SKBitmap? _bitmap;
	private TKey _key;
	private bool _hasKey;
	private float _renderedAt = float.NaN;

	public SKBitmap? Bitmap => _bitmap;

	public ChromaCpuRasterizer Rasterizer => _rasterizer ??= new ChromaCpuRasterizer();

	public float RenderedAt => _renderedAt;

	public bool Prepare(TKey key, int width, int height)
	{
		if (_bitmap != null && _hasKey && EqualityComparer<TKey>.Default.Equals(_key, key))
			return false;
		_bitmap?.Dispose();
		_bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
		_key = key;
		_hasKey = true;
		_renderedAt = float.NaN;
		return true;
	}

	public void MarkRendered(float time) => _renderedAt = time;

	public void Dispose()
	{
		_bitmap?.Dispose();
		_bitmap = null;
		_hasKey = false;
		_renderedAt = float.NaN;
	}
}
