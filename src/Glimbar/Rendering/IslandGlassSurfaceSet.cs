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

	public SKPaint Paint => _captured.Paint;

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
		return cache.TryDraw(canvas, path, surfaceBounds, radius, deviceBounds, radiusPixels, scale, color,
			flarePixels, edge, side, rimStrength);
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
	}
}
