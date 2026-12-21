using System;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering;

internal sealed class IslandGlassSurfaceCache : IDisposable
{
	private readonly record struct ShaderKey(
		long ImageId, SKPointI ImageOrigin, float ImageScale, float Luminance,
		SKRect Bounds, float Radius, float Scale, SKColor Color, SKPointI WindowOrigin,
		float Flare, float Edge, IslandSide Side, float RimStrength);

	private readonly record struct SnapshotKey(
		long ImageId, SKPointI ImageOrigin, float ImageScale, float Luminance,
		SKRect Bounds, float Radius, float Scale, SKColor Color, SKPointI WindowOrigin,
		float Flare, float Edge, IslandSide Side, float RimStrength, nint Context);

	private static readonly SKSamplingOptions NearestSampling = new(SKFilterMode.Nearest);

	private SKShader? _shader;
	private ShaderKey? _shaderKey;
	private SKImage? _snapshot;
	private SKRectI _snapshotBounds;
	private SnapshotKey? _snapshotKey;
	private SnapshotKey? _pendingKey;
	private SKPaint? _paint;
	private SKRoundRect? _roundClip;

	public SKPaint Paint => _paint ??= new SKPaint { IsAntialias = true };

	public SKShader? GetOrCreateShader(GlassBackdrop backdrop, SKRect bounds, float radiusPixels, float scale,
		SKColor color, SKPointI windowOrigin, float flarePixels, float edge, IslandSide side, float rimStrength)
	{
		var key = new ShaderKey(backdrop.Image.UniqueId, backdrop.Origin, backdrop.Scale, backdrop.Luminance,
			bounds, radiusPixels, scale, color, windowOrigin, flarePixels, edge, side, rimStrength);
		if (_shader is null || _shaderKey != key)
		{
			SKShader? shader = LiquidGlassShader.CreateGlassShader(backdrop, bounds, radiusPixels, scale,
				color, windowOrigin, flarePixels, edge, side, rimStrength);
			_shader?.Dispose();
			_shader = shader;
			_shaderKey = key;
			if (shader == null)
				DisposeSnapshot();
		}
		return _shader;
	}

	public void ResetShader()
	{
		_shader?.Dispose();
		_shader = null;
		_shaderKey = null;
		DisposeSnapshot();
	}

	public bool TryDrawSnapshot(SKCanvas canvas, SKPath? path, SKRect surfaceBounds, float radius)
	{
		if (_shader is null || _shaderKey is not { } shaderKey)
			return false;
		// Raster canvases share the same shader output, so context 0 keys a CPU snapshot too.
		nint contextHandle = canvas.Context != null ? (nint)canvas.Context.Handle : 0;
		var key = new SnapshotKey(shaderKey.ImageId, shaderKey.ImageOrigin, shaderKey.ImageScale, shaderKey.Luminance,
			shaderKey.Bounds, shaderKey.Radius, shaderKey.Scale, shaderKey.Color, shaderKey.WindowOrigin,
			shaderKey.Flare, shaderKey.Edge, shaderKey.Side, shaderKey.RimStrength, contextHandle);
		if (_snapshot == null || _snapshotKey != key)
		{
			if (_pendingKey != key)
			{
				DisposeSnapshot();
				_pendingKey = key;
				return false;
			}
			DisposeSnapshot();
			if (!CaptureSnapshot(canvas, key))
			{
				_pendingKey = null;
				return false;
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

	public void Dispose()
	{
		_paint?.Dispose();
		_paint = null;
		ResetShader();
	}

	private bool CaptureSnapshot(SKCanvas canvas, SnapshotKey key)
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
		// Skia copies the clip into the canvas state. Only the call needs the wrapper.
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
}
