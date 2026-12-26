using System;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering;

// The live backdrop stays in Windows. Only geometry, colour, tint and rim go into the snapshot.
internal sealed class NativeGlassSurfaceCache : IDisposable
{
	private readonly record struct Key(
		SKRect Bounds, float Radius, float Scale, SKColor Color, float TintOpacity, float Flare, float Edge, IslandSide Side,
		float RimStrength, nint Context);

	private static readonly SKSamplingOptions NearestSampling = new(SKFilterMode.Nearest);

	private SKShader? _shader;
	private Key? _shaderKey;
	private SKImage? _snapshot;
	private SKRectI _snapshotBounds;
	private Key? _snapshotKey;
	private Key? _pendingKey;
	private SKPaint? _paint;
	private SKRoundRect? _roundClip;

	private SKPaint Paint => _paint ??= new SKPaint { IsAntialias = true };

	public bool TryDraw(SKCanvas canvas, SKPath? path, SKRect surfaceBounds, float radius,
		SKRect deviceBounds, float radiusPixels, float scale, SKColor color,
		float flarePixels, float edge, IslandSide side, float rimStrength)
	{
		nint contextHandle = canvas.Context != null ? (nint)canvas.Context.Handle : 0;
		var key = new Key(deviceBounds, radiusPixels, scale, color, LiquidGlassShader.NativeTintOpacity,
			flarePixels, edge, side, rimStrength, contextHandle);
		if (!EnsureShader(key))
		{
			DisposeSnapshot();
			return false;
		}
		if (_snapshot == null || _snapshotKey != key)
		{
			if (_pendingKey != key)
			{
				DisposeSnapshot();
				_pendingKey = key;
				return DrawDirect(canvas, path, surfaceBounds, radius, key);
			}
			DisposeSnapshot();
			if (!CaptureSnapshot(canvas, key))
			{
				_pendingKey = null;
				return DrawDirect(canvas, path, surfaceBounds, radius, key);
			}
		}
		int save = canvas.Save();
		try
		{
			if (path is null)
				ClipRounded(canvas, surfaceBounds, radius);
			else
				canvas.ClipPath(path, SKClipOperation.Intersect, antialias: true);
			canvas.ResetMatrix();
			canvas.DrawImage(_snapshot!, _snapshotBounds.Left, _snapshotBounds.Top, NearestSampling);
		}
		finally
		{
			canvas.RestoreToCount(save);
		}
		return true;
	}

	private bool EnsureShader(Key key)
	{
		if (_shaderKey == key)
			return _shader != null;
		SKShader? shader = LiquidGlassShader.CreateNativeGlassShader(key.Bounds, key.Radius, key.Scale,
			key.Color, key.TintOpacity, key.Flare, key.Edge, key.Side, key.RimStrength);
		_shader?.Dispose();
		_shader = shader;
		_shaderKey = key;
		DisposeSnapshot();
		return shader != null;
	}

	private bool DrawDirect(SKCanvas canvas, SKPath? path, SKRect surfaceBounds, float radius, Key key)
	{
		if (_shader == null)
			return false;
		SKRect drawRect = key.Side is IslandSide.Left or IslandSide.Right
			? SKRect.Inflate(key.Bounds, 2f, 2f + key.Flare)
			: SKRect.Inflate(key.Bounds, 2f + key.Flare, 2f);
		int save = canvas.Save();
		try
		{
			if (path is null)
				ClipRounded(canvas, surfaceBounds, radius);
			else
				canvas.ClipPath(path, SKClipOperation.Intersect, antialias: true);
			canvas.ResetMatrix();
			SKPaint paint = Paint;
			paint.Shader = _shader;
			canvas.DrawRect(drawRect, paint);
			return true;
		}
		finally
		{
			Paint.Shader = null;
			canvas.RestoreToCount(save);
		}
	}

	private bool CaptureSnapshot(SKCanvas canvas, Key key)
	{
		SKRect drawRect = key.Side is IslandSide.Left or IslandSide.Right
			? SKRect.Inflate(key.Bounds, 2f, 2f + key.Flare)
			: SKRect.Inflate(key.Bounds, 2f + key.Flare, 2f);
		int left = (int)MathF.Floor(drawRect.Left);
		int top = (int)MathF.Floor(drawRect.Top);
		int right = (int)MathF.Ceiling(drawRect.Right);
		int bottom = (int)MathF.Ceiling(drawRect.Bottom);
		int width = right - left;
		int height = bottom - top;
		if (width <= 0 || height <= 0 || width > 4096 || height > 4096 || (long)width * height > 4_000_000)
			return false;
		SKImageInfo info = new(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
		using SKSurfaceProperties properties = new(SKPixelGeometry.Unknown);
		using SKSurface? surface = canvas.Context != null
			? SKSurface.Create(canvas.Context, budgeted: true, info, properties)
			: SKSurface.Create(info);
		if (surface == null)
			return false;
		SKCanvas target = surface.Canvas;
		target.Clear(SKColors.Transparent);
		target.Translate(-left, -top);
		SKPaint paint = Paint;
		paint.Shader = _shader;
		try
		{
			target.DrawRect(drawRect, paint);
		}
		finally
		{
			paint.Shader = null;
		}
		SKImage? image = surface.Snapshot();
		if (image == null)
			return false;
		_snapshot = image;
		_snapshotBounds = new SKRectI(left, top, right, bottom);
		_snapshotKey = key;
		_pendingKey = null;
		return true;
	}

	private void ClipRounded(SKCanvas canvas, SKRect bounds, float radius)
	{
		_roundClip ??= new SKRoundRect();
		_roundClip.SetRect(bounds, radius, radius);
		canvas.ClipRoundRect(_roundClip, SKClipOperation.Intersect, antialias: true);
	}

	private void DisposeSnapshot()
	{
		_snapshot?.Dispose();
		_snapshot = null;
		_snapshotKey = null;
		_pendingKey = null;
	}

	public void Reset()
	{
		_shader?.Dispose();
		_shader = null;
		_shaderKey = null;
		DisposeSnapshot();
	}

	public void Dispose()
	{
		_roundClip?.Dispose();
		_roundClip = null;
		_paint?.Dispose();
		_paint = null;
		Reset();
	}
}
