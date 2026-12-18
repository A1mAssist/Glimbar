using System;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Rules;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private IslandSurface ResolveIslandSurface(CardPanelController controller)
	{
		return IslandSurfaceMapper.ResolveSurface(OverlayBackground, Theme.Glass, controller.OverlayActive, controller.Mode == IslandMode.Overlay, UseSlimSurface);
	}

	public void UpdateSurfaceMode(CardPanelController controller)
	{
		_clearSurface = ResolveIslandSurface(controller) == IslandSurface.Clear;
	}

	public bool UseDisplayPixelGeometry => !_clearSurface &&
		(Theme.Pill.Alpha == byte.MaxValue || Theme.Glass && (IslandBackdrop != null || UseSlimSurface));

	private float GetGlassEdgeStrength(SKRect bounds)
	{
		return Math.Clamp(((IsSideDocked() ? bounds.Width : bounds.Height) - 4f) / 16f, 0.2f, 1f);
	}

	private SKShader? _glassSurfaceShader;
	private (long ImageId, SKPointI ImageOrigin, float ImageScale, float Luminance,
		SKRect Bounds, float Radius, float Scale, SKColor Color, SKPointI WindowOrigin,
		float Flare, float Edge, IslandSide Side, float RimStrength)? _glassSurfaceShaderKey;
	private readonly record struct GlassSurfaceCacheKey(
		long ImageId, SKPointI ImageOrigin, float ImageScale, float Luminance,
		SKRect Bounds, float Radius, float Scale, SKColor Color, SKPointI WindowOrigin,
		float Flare, float Edge, IslandSide Side, float RimStrength, nint Context);
	private SKImage? _glassSurfaceSnapshot;
	private SKRectI _glassSurfaceSnapshotBounds;
	private GlassSurfaceCacheKey? _glassSurfaceSnapshotKey;
	private GlassSurfaceCacheKey? _glassSurfacePendingKey;
	private static readonly SKSamplingOptions NearestSampling = new(SKFilterMode.Nearest);

	private bool TryDrawLiquidGlassSurface(SKCanvas canvas, SKPath? path, SKRect bounds, float radius, float flare)
	{
		GlassBackdrop? backdrop = IslandBackdrop;
		if (backdrop is null)
		{
			ResetGlassSurfaceShader();
			return false;
		}
		var (deviceBounds, scale, radiusPixels, flarePixels, edge) = GetSurfaceShaderGeometry(canvas, bounds, radius, flare);
		float rimStrength = GetGlassEdgeStrength(bounds) * (IsSideDocked() ? 0.5f : 1f);
		var key = (backdrop.Image.UniqueId, backdrop.Origin, backdrop.Scale, backdrop.Luminance,
			deviceBounds, radiusPixels, scale, Theme.Pill, WindowOrigin, flarePixels, edge, Side, rimStrength);
		if (_glassSurfaceShader is null || _glassSurfaceShaderKey != key)
		{
			SKShader? shader = LiquidGlassShader.CreateGlassShader(backdrop, deviceBounds, radiusPixels, scale,
				Theme.Pill, WindowOrigin, flarePixels, edge, Side, rimStrength);
			_glassSurfaceShader?.Dispose();
			_glassSurfaceShader = shader;
			_glassSurfaceShaderKey = key;
		}
		if (_glassSurfaceShader != null)
		{
			// Raster canvases share the same shader output, so context 0 keys a CPU snapshot too.
			nint contextHandle = canvas.Context != null ? (nint)canvas.Context.Handle : 0;
			var cacheKey = new GlassSurfaceCacheKey(key.Item1, key.Item2, key.Item3, key.Item4, key.Item5, key.Item6,
				key.Item7, key.Item8, key.Item9, key.Item10, key.Item11, key.Item12, key.Item13, contextHandle);
			if (TryDrawGlassSurfaceSnapshot(canvas, path, bounds, radius, cacheKey))
			{
				return true;
			}
		}
		else
		{
			DisposeGlassSurfaceSnapshot();
		}
		return _glassSurfaceShader != null && DrawShaderPath(canvas, path, bounds, radius, _glassSurfaceShader, deviceBounds, flarePixels);
	}

	internal void ResetGlassSurfaceShader()
	{
		_glassSurfaceShader?.Dispose();
		_glassSurfaceShader = null;
		_glassSurfaceShaderKey = null;
		DisposeGlassSurfaceSnapshot();
	}

	private bool TryDrawGlassSurfaceSnapshot(SKCanvas canvas, SKPath? path, SKRect surfaceBounds, float radius,
		GlassSurfaceCacheKey key)
	{
		if (_glassSurfaceSnapshot == null || _glassSurfaceSnapshotKey != key)
		{
			if (_glassSurfacePendingKey != key)
			{
				DisposeGlassSurfaceSnapshot();
				_glassSurfacePendingKey = key;
				return false;
			}
			DisposeGlassSurfaceSnapshot();
			if (!CaptureGlassSurfaceSnapshot(canvas, key))
			{
				_glassSurfacePendingKey = null;
				return false;
			}
		}
		int save = canvas.Save();
		try
		{
			if (path is null)
				ClipRoundRect(canvas, surfaceBounds, radius);
			else
				canvas.ClipPath(path, SKClipOperation.Intersect, antialias: true);
			canvas.ResetMatrix();
			canvas.DrawImage(_glassSurfaceSnapshot!, _glassSurfaceSnapshotBounds.Left, _glassSurfaceSnapshotBounds.Top,
				NearestSampling);
		}
		finally
		{
			canvas.RestoreToCount(save);
		}
		return true;
	}

	private bool CaptureGlassSurfaceSnapshot(SKCanvas canvas, GlassSurfaceCacheKey key)
	{
		SKRect drawRect = IsSideDocked() ? SKRect.Inflate(key.Bounds, 2f, 2f + key.Flare) : SKRect.Inflate(key.Bounds, 2f + key.Flare, 2f);
		int left = (int)MathF.Floor(drawRect.Left);
		int top = (int)MathF.Floor(drawRect.Top);
		int right = (int)MathF.Ceiling(drawRect.Right);
		int bottom = (int)MathF.Ceiling(drawRect.Bottom);
		int width = right - left;
		int height = bottom - top;
		if (width <= 0 || height <= 0 || width > 4096 || height > 4096 || (long)width * height > 4_000_000)
		{
			return false;
		}
		SKImageInfo info = new(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
		using SKSurfaceProperties properties = new(SKPixelGeometry.Unknown);
		using SKSurface? surface = canvas.Context != null
			? SKSurface.Create(canvas.Context, budgeted: true, info, properties)
			: SKSurface.Create(info);
		if (surface == null)
		{
			return false;
		}
		SKCanvas target = surface.Canvas;
		target.Clear(SKColors.Transparent);
		target.Translate(-left, -top);
		var paint = _surfaceShaderPaint ??= new SKPaint { IsAntialias = true };
		paint.Shader = _glassSurfaceShader;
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
		{
			return false;
		}
		_glassSurfaceSnapshot = image;
		_glassSurfaceSnapshotBounds = new SKRectI(left, top, right, bottom);
		_glassSurfaceSnapshotKey = key;
		_glassSurfacePendingKey = null;
		return true;
	}

	private void DisposeGlassSurfaceSnapshot()
	{
		_glassSurfaceSnapshot?.Dispose();
		_glassSurfaceSnapshot = null;
		_glassSurfaceSnapshotKey = null;
		_glassSurfacePendingKey = null;
	}

	private bool TryDrawChromaSurface(SKCanvas canvas, SKPath? path, SKRect bounds, float radius, float flare,
		ChromaFinish finish, CardPanelController controller, bool showMedia, bool showIdleFace, bool mediaBranch)
	{
		var (deviceBounds, scale, radiusPixels, flarePixels, edge) = GetSurfaceShaderGeometry(canvas, bounds, radius, flare);
		float rimWidth = ChromaShader.GetRimWidth(canvas.TotalMatrix.MapRect(bounds), scale);
		bool bakeTint = false;
		float tint = 0f;
		if (canvas.Context == null && mediaBranch && _musicCardArtwork is not null && _backdropPaletteInitialized)
		{
			float expanded = showMedia ? controller.ExpandedOpacity : 0f;
			float compact = showIdleFace ? 0f : controller.CompactOpacity;
			float visibility = MathF.Max(expanded, compact);
			float opacity = MathF.Min(1f, (expanded + compact) * 8f) * _albumBackgroundAmount * _backdropReveal;
			if (visibility > 0.001f && opacity >= 0.999f)
			{
				EnsureAlbumFieldShaders(bounds, controller);
				tint = (_lightSurface ? 0.34f : 0.62f) * opacity;
				bakeTint = true;
			}
		}
		if ((canvas.Context == null || UseCpuChroma) &&
			TryDrawChromaCpuSurface(canvas, path, bounds, radius, deviceBounds, scale, radiusPixels, flarePixels, edge,
				rimWidth, finish, bakeTint, tint, controller))
		{
			return true;
		}
		using SKShader? shader = ChromaShader.CreateShader(finish, deviceBounds, radiusPixels, scale, flarePixels, edge, Side, rimWidth);
		return shader != null && DrawShaderPath(canvas, path, bounds, radius, shader, deviceBounds, flarePixels);
	}

	private SKPaint? _surfaceShaderPaint;
	private ChromaCpuRasterizer? _chromaCpuRasterizer;
	private SKBitmap? _chromaCpuBitmap;
	private SKBitmap? _chromaCpuMask;
	private (SKRect Bounds, float Radius, float FlarePixels, IslandSide Side, bool HasPath,
		int Left, int Top, int Width, int Height, SKMatrix Matrix)? _chromaCpuMaskKey;
	private ChromaCpuSurfaceKey? _chromaCpuKey;
	private float _chromaCpuTime = float.NaN;
	private bool _chromaCpuTinted;
	private bool _chromaCpuMasked;
	private bool _chromaCpuTintApplied;

	private readonly record struct ChromaCpuSurfaceKey(
		string FinishKey, float Light, float Hold, SKRect Bounds, float Radius, float Scale,
		float Flare, float Edge, IslandSide Side, float RimWidth, int Left, int Top, int Width, int Height,
		int PaletteVersion, bool BakeTint, float Tint);

	private bool TryDrawChromaCpuSurface(SKCanvas canvas, SKPath? path, SKRect surfaceBounds, float radius,
		SKRect deviceBounds, float scale, float radiusPixels, float flarePixels, float edge,
		float rimWidth, ChromaFinish finish, bool bakeTint, float tint, CardPanelController controller)
	{
		SKRect drawRect = IsSideDocked()
			? SKRect.Inflate(deviceBounds, 2f, 2f + flarePixels)
			: SKRect.Inflate(deviceBounds, 2f + flarePixels, 2f);
		int left = (int)MathF.Floor(drawRect.Left);
		int top = (int)MathF.Floor(drawRect.Top);
		int right = (int)MathF.Ceiling(drawRect.Right);
		int bottom = (int)MathF.Ceiling(drawRect.Bottom);
		int width = right - left;
		int height = bottom - top;
		if (width <= 0 || height <= 0 || width > 4096 || height > 4096 || (long)width * height > 4_000_000)
		{
			return false;
		}

		float time = IslandClock.GetAnimationSeconds();
		var key = new ChromaCpuSurfaceKey(finish.Key, finish.Light, finish.Hold, deviceBounds,
			radiusPixels, scale, flarePixels, edge, Side, rimWidth, left, top, width, height,
			bakeTint ? _backdropPaletteVersion : 0, bakeTint, bakeTint ? tint : 0f);
		if (_chromaCpuBitmap == null || _chromaCpuKey != key)
		{
			_chromaCpuBitmap?.Dispose();
			_chromaCpuBitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
			_chromaCpuKey = key;
			_chromaCpuTime = float.NaN;
			_chromaCpuTinted = false;
			_chromaCpuMasked = false;
		}
		bool pixelsChanged = false;
		if (_chromaCpuTime != time)
		{
			_chromaCpuRasterizer ??= new ChromaCpuRasterizer();
			_chromaCpuRasterizer.RenderOpaque(finish, deviceBounds, radiusPixels, scale, rimWidth,
				flarePixels, edge, Side, ChromaPart.Whole, time, left, top, 1f,
				width, height, _chromaCpuBitmap.GetPixels(), _chromaCpuBitmap.RowBytes);
			_chromaCpuTinted = false;
			_chromaCpuMasked = false;
			_chromaCpuTime = time;
			pixelsChanged = true;
		}
		if (bakeTint && !_chromaCpuTinted &&
			TryPrepareChromaCpuTint(canvas, surfaceBounds, tint, left, top, width, height,
				out int tintOffsetX, out int tintOffsetY))
		{
			SKMatrix matrix = canvas.TotalMatrix;
			var maskKey = (surfaceBounds, radius, flarePixels, Side, path is not null, left, top, width, height, matrix);
			if (_chromaCpuMask is null || _chromaCpuMaskKey != maskKey)
			{
				_chromaCpuMask?.Dispose();
				_chromaCpuMask = BuildChromaCpuMask(matrix, path, surfaceBounds, radius, left, top, width, height);
				_chromaCpuMaskKey = maskKey;
				_chromaCpuMasked = false;
			}
			_chromaCpuMasked = ChromaCpuTint.Apply(_chromaCpuBitmap, _chromaTintBgra!, _chromaTintSnapshot!.Width,
				tintOffsetX, tintOffsetY, _chromaCpuMask);
			_chromaCpuTinted = true;
			pixelsChanged = true;
		}
		bool masked = bakeTint && _chromaCpuTinted && _chromaCpuMasked;
		if (pixelsChanged)
		{
			_chromaCpuBitmap.NotifyPixelsChanged();
		}

		int save = canvas.Save();
		try
		{
			if (!masked)
			{
				if (path is null)
					ClipRoundRect(canvas, surfaceBounds, radius);
				else
					canvas.ClipPath(path, SKClipOperation.Intersect, antialias: true);
			}
			canvas.ResetMatrix();
			canvas.DrawBitmap(_chromaCpuBitmap, left, top, new SKSamplingOptions(SKFilterMode.Nearest), null);
			_chromaCpuTintApplied = masked;
			return true;
		}
		finally
		{
			canvas.RestoreToCount(save);
		}
	}

	private void DisposeChromaCpuSurface()
	{
		_chromaCpuBitmap?.Dispose();
		_chromaCpuBitmap = null;
		_chromaCpuMask?.Dispose();
		_chromaCpuMask = null;
		_chromaCpuMaskKey = null;
		_chromaCpuKey = null;
		_chromaCpuTime = float.NaN;
		_chromaCpuTinted = false;
		_chromaCpuMasked = false;
		_chromaCpuTintApplied = false;
	}

	private SKBitmap? BuildChromaCpuMask(SKMatrix matrix, SKPath? path, SKRect bounds, float radius, int left, int top, int width, int height)
	{
		SKBitmap mask = new(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
		using (SKCanvas canvas = new(mask))
		{
			canvas.Clear(SKColors.Transparent);
			canvas.Translate(-left, -top);
			canvas.Concat(matrix);
			if (path is null)
				ClipRoundRect(canvas, bounds, radius);
			else
				canvas.ClipPath(path, SKClipOperation.Intersect, antialias: true);
			using SKPaint paint = new() { Color = SKColors.White };
			canvas.DrawPaint(paint);
		}
		return mask;
	}

	private bool TryPrepareChromaCpuTint(SKCanvas canvas, SKRect bounds, float tint,
		int left, int top, int width, int height, out int offsetX, out int offsetY)
	{
		offsetX = 0;
		offsetY = 0;
		if (_chromaCpuBitmap is null)
		{
			return false;
		}
		EnsureChromaTintShader(bounds, tint);
		SKMatrix matrix = canvas.TotalMatrix;
		var snapshotKey = (bounds, _backdropPaletteVersion, tint, matrix);
		if (_chromaTintSnapshot is null || _chromaTintSnapshotKey != snapshotKey)
		{
			return false;
		}
		offsetX = left - _chromaTintSnapshotBounds.Left;
		offsetY = top - _chromaTintSnapshotBounds.Top;
		if (offsetX < 0 || offsetY < 0 || offsetX + width > _chromaTintSnapshot!.Width ||
			offsetY + height > _chromaTintSnapshot.Height)
		{
			return false;
		}
		if (_chromaTintBgra is null || _chromaTintBgraKey != snapshotKey)
		{
			BuildChromaTintBgra(_chromaTintSnapshot);
			_chromaTintBgraKey = snapshotKey;
		}
		return _chromaTintBgra is not null;
	}

	private void BuildChromaTintBgra(SKBitmap snapshot)
	{
		_chromaTintBgra = ChromaCpuTint.ExtractBgra(snapshot);
	}

	private bool DrawShaderPath(SKCanvas canvas, SKPath? path, SKRect surfaceBounds, float radius,
		SKShader shader, SKRect bounds, float flarePixels)
	{
		var paint = _surfaceShaderPaint ??= new SKPaint { IsAntialias = true };
		int save = canvas.Save();
		try
		{
			if (path is null)
				ClipRoundRect(canvas, surfaceBounds, radius);
			else
				canvas.ClipPath(path, SKClipOperation.Intersect, antialias: true);
			canvas.ResetMatrix();
			paint.Shader = shader;
			canvas.DrawRect(IsSideDocked() ? SKRect.Inflate(bounds, 2f, 2f + flarePixels) : SKRect.Inflate(bounds, 2f + flarePixels, 2f), paint);
			return true;
		}
		finally
		{
			paint.Shader = null;
			canvas.RestoreToCount(save);
		}
	}

	private (SKRect Device, float Scale, float Radius, float FlarePx, float Edge) GetSurfaceShaderGeometry(SKCanvas canvas, SKRect bounds, float radius, float flare)
	{
		SKMatrix totalMatrix = canvas.TotalMatrix;
		SKRect deviceBounds = totalMatrix.MapRect(bounds);
		float scaleX = totalMatrix.ScaleX;
		float radiusPixels = radius * scaleX;
		bool hasFlare = flare > 0.01f;
		float edge = Side switch
		{
			IslandSide.Left => deviceBounds.Left,
			IslandSide.Right => deviceBounds.Right,
			_ => deviceBounds.Top,
		};
		if (!hasFlare) return (deviceBounds, scaleX, radiusPixels, 0f, edge);

		float thickness = IsSideDocked() ? bounds.Width : bounds.Height;
		float flarePixels = MathF.Min(flare, thickness / 2f) * scaleX;
		SKRect shaderBounds = Side switch
		{
			IslandSide.Left => new SKRect(deviceBounds.Left - radiusPixels, deviceBounds.Top, deviceBounds.Right, deviceBounds.Bottom),
			IslandSide.Right => new SKRect(deviceBounds.Left, deviceBounds.Top, deviceBounds.Right + radiusPixels, deviceBounds.Bottom),
			_ => new SKRect(deviceBounds.Left, deviceBounds.Top - radiusPixels, deviceBounds.Right, deviceBounds.Bottom),
		};
		return (shaderBounds, scaleX, radiusPixels, flarePixels, edge);
	}

}
