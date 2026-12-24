using System;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering;

internal sealed class IslandGlassSurfaceSet : IDisposable
{
	private readonly IslandGlassSurfaceCache _captured = new();
	private readonly NativeGlassSurfaceCache _native = new();
	private readonly NativeGlassSurfaceCache _companionNative = new();
	private readonly SKPath _nativeOutline = new();
	private bool _hasNativeOutline;
	private bool _nativeMainActive;
	private bool _nativeCompanionActive;

	public SKPaint Paint => _captured.Paint;
	public bool NativeMainActive => _nativeMainActive;
	public bool NativeCompanionActive => _nativeCompanionActive;
	public SKPath? NativeOutline => _hasNativeOutline ? _nativeOutline : null;

	public void BeginNativeFrame()
	{
		_nativeMainActive = false;
		_nativeCompanionActive = false;
		_hasNativeOutline = false;
	}

#pragma warning disable CS0618 // Reusing the transformed path avoids allocating every notch frame.
	public void CaptureNativeOutline(SKPath? path, in SKMatrix matrix)
	{
		_hasNativeOutline = false;
		if (path is null)
			return;
		_nativeOutline.Reset();
		_nativeOutline.AddPath(path);
		_nativeOutline.Transform(in matrix);
		_hasNativeOutline = !_nativeOutline.IsEmpty;
	}
#pragma warning restore CS0618

	public SKShader? GetOrCreateShader(GlassBackdrop backdrop, SKRect bounds, float radiusPixels, float scale,
		SKColor color, SKPointI windowOrigin, float flarePixels, float edge, IslandSide side, float rimStrength) =>
		_captured.GetOrCreateShader(backdrop, bounds, radiusPixels, scale, color, windowOrigin, flarePixels, edge, side, rimStrength);

	public bool TryDrawSnapshot(SKCanvas canvas, SKPath? path, SKRect surfaceBounds, float radius) =>
		_captured.TryDrawSnapshot(canvas, path, surfaceBounds, radius);

	public bool TryDrawNative(SKCanvas canvas, SKPath? path, SKRect surfaceBounds, float radius,
		SKRect deviceBounds, float radiusPixels, float scale, SKColor color, float flarePixels, float edge,
		IslandSide side, float rimStrength, bool companion)
	{
		NativeGlassSurfaceCache cache = companion ? _companionNative : _native;
		bool drawn = cache.TryDraw(canvas, path, surfaceBounds, radius, deviceBounds, radiusPixels, scale, color,
			flarePixels, edge, side, rimStrength);
		if (drawn)
		{
			if (companion)
				_nativeCompanionActive = true;
			else
				_nativeMainActive = true;
		}
		return drawn;
	}

	public void ResetShader()
	{
		_captured.ResetShader();
		_native.Reset();
		_companionNative.Reset();
	}

	public void Dispose()
	{
		_captured.Dispose();
		_native.Dispose();
		_companionNative.Dispose();
		_nativeOutline.Dispose();
	}
}
