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
	private SKPath? _nativeOutline;
	private SKPath? _outlineSource;
	private SKMatrix _outlineMatrix;

	public SKPaint Paint => _captured.Paint;
	private bool NativeMainActive { get; set; }
	private bool NativeCompanionActive { get; set; }

	internal readonly record struct WindowShape(GlassBackdropShape Main, GlassBackdropShape Companion,
		SKPath? Outline, bool IsNotch, bool MainActive, bool CompanionActive);

	public WindowShape CurrentShape { get; private set; }

	public void CaptureWindowShape(SKCanvas canvas, SKRect bounds, float radius, SKPath? path,
		float presence, bool acrylic, bool coveredByAlbum, SKRect? companionBounds = null, float companionOpacity = 0f)
	{
		bool mainActive = NativeMainActive || (acrylic && !coveredByAlbum);
		bool companionActive = companionBounds.HasValue && (NativeCompanionActive || acrylic);

		// The canvas includes DPI, the snap flyout retreat and panel zoom. The companion's
		// own scale and fade have already been applied to its visual bounds and opacity.
		SKMatrix matrix = canvas.TotalMatrix;
		SKRect pixels = matrix.MapRect(bounds);
		float corner = MathF.Min(radius * matrix.ScaleX, MathF.Min(pixels.Width, pixels.Height) / 2f);
		var main = GlassBackdropShape.RoundedRect(pixels, corner, presence);
		SKPath? outline = mainActive && path is not null ? GetNativeOutline(path, in matrix) : null;
		GlassBackdropShape companion = default;
		if (companionBounds is { } visibleBounds)
		{
			SKRect circle = matrix.MapRect(visibleBounds);
			companion = GlassBackdropShape.RoundedRect(circle, MathF.Min(circle.Width, circle.Height) / 2f, companionOpacity);
		}
		CurrentShape = new WindowShape(main, companion, outline, path is not null, mainActive, companionActive);
	}

	public void BeginNativeFrame()
	{
		CurrentShape = default;
		NativeMainActive = false;
		NativeCompanionActive = false;
	}

	private SKPath GetNativeOutline(SKPath path, in SKMatrix matrix)
	{
		// IslandPathCache replaces the source rather than mutating it when the notch changes.
		if (_nativeOutline is null || !ReferenceEquals(path, _outlineSource) || matrix != _outlineMatrix)
		{
			_nativeOutline ??= new SKPath();
			path.Transform(in matrix, _nativeOutline);
			_outlineSource = path;
			_outlineMatrix = matrix;
		}
		return _nativeOutline;
	}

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
				NativeCompanionActive = true;
			else
				NativeMainActive = true;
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
		_nativeOutline?.Dispose();
	}
}
