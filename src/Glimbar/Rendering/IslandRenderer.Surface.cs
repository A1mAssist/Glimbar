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
		(Theme.Pill.Alpha == byte.MaxValue || Theme.Glass && (NativeGlassBackdrop || IslandBackdrop != null || UseSlimSurface));

	private float GetGlassEdgeStrength(SKRect bounds)
	{
		return Math.Clamp(((IsSideDocked() ? bounds.Width : bounds.Height) - 4f) / 16f, 0.2f, 1f);
	}

	private readonly IslandGlassSurfaceSet _glassSurfaces = new();

	public bool NativeGlassBackdrop { get; set; }

	private bool TryDrawLiquidGlassSurface(SKCanvas canvas, SKPath? path, SKRect bounds, float radius, float flare)
	{
		var (deviceBounds, scale, radiusPixels, flarePixels, edge) = GetSurfaceShaderGeometry(canvas, bounds, radius, flare);
		float rimStrength = GetGlassEdgeStrength(bounds) * (IsSideDocked() ? 0.5f : 1f);
		if (NativeGlassBackdrop)
			return _glassSurfaces.TryDrawNative(canvas, path, bounds, radius, deviceBounds, radiusPixels, scale,
				Theme.Pill, flarePixels, edge, Side, rimStrength, companion: false);
		GlassBackdrop? backdrop = IslandBackdrop;
		if (backdrop is null)
		{
			_glassSurfaces.ResetShader();
			return false;
		}
		SKShader? shader = _glassSurfaces.GetOrCreateShader(backdrop, deviceBounds, radiusPixels, scale,
			Theme.Pill, WindowOrigin, flarePixels, edge, Side, rimStrength);
		if (shader != null && _glassSurfaces.TryDrawSnapshot(canvas, path, bounds, radius))
			return true;
		return shader != null && DrawShaderPath(canvas, path, bounds, radius, shader, deviceBounds, flarePixels);
	}

	internal void ResetGlassSurfaceShader()
	{
		_glassSurfaces.ResetShader();
		DisposeChromaCpuSurface();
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

	private readonly ChromaCpuBitmapCache<ChromaCpuSurfaceKey> _chromaCpuSurface = new();
	private SKBitmap? _chromaCpuMask;
	private (SKRect Bounds, float Radius, float FlarePixels, IslandSide Side, bool HasPath,
		int Left, int Top, int Width, int Height, SKMatrix Matrix)? _chromaCpuMaskKey;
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
		if (_chromaCpuSurface.Prepare(key, width, height))
		{
			_chromaCpuTinted = false;
			_chromaCpuMasked = false;
		}
		SKBitmap bitmap = _chromaCpuSurface.Bitmap!;
		bool pixelsChanged = false;
		if (_chromaCpuSurface.RenderedAt != time)
		{
			_chromaCpuSurface.Rasterizer.RenderOpaque(finish, deviceBounds, radiusPixels, scale, rimWidth,
				flarePixels, edge, Side, ChromaPart.Whole, time, left, top, 1f,
				width, height, bitmap.GetPixels(), bitmap.RowBytes);
			_chromaCpuTinted = false;
			_chromaCpuMasked = false;
			_chromaCpuSurface.MarkRendered(time);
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
			_chromaCpuMasked = ChromaCpuTint.Apply(bitmap, _chromaTintBgra!, _chromaTintSnapshot!.Width,
				tintOffsetX, tintOffsetY, _chromaCpuMask);
			_chromaCpuTinted = true;
			pixelsChanged = true;
		}
		bool masked = bakeTint && _chromaCpuTinted && _chromaCpuMasked;
		if (pixelsChanged)
		{
			bitmap.NotifyPixelsChanged();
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
			canvas.DrawBitmap(bitmap, left, top, new SKSamplingOptions(SKFilterMode.Nearest), null);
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
		_chromaCpuSurface.Dispose();
		_chromaCpuMask?.Dispose();
		_chromaCpuMask = null;
		_chromaCpuMaskKey = null;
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
		if (_chromaCpuSurface.Bitmap is null)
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
		var paint = _glassSurfaces.Paint;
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
			IslandSide.Bottom => deviceBounds.Bottom,
			_ => deviceBounds.Top,
		};
		if (!hasFlare) return (deviceBounds, scaleX, radiusPixels, 0f, edge);

		float thickness = IsSideDocked() ? bounds.Width : bounds.Height;
		float flarePixels = MathF.Min(flare, thickness / 2f) * scaleX;
		SKRect shaderBounds = Side switch
		{
			IslandSide.Left => new SKRect(deviceBounds.Left - radiusPixels, deviceBounds.Top, deviceBounds.Right, deviceBounds.Bottom),
			IslandSide.Right => new SKRect(deviceBounds.Left, deviceBounds.Top, deviceBounds.Right + radiusPixels, deviceBounds.Bottom),
			IslandSide.Bottom => new SKRect(deviceBounds.Left, deviceBounds.Top, deviceBounds.Right, deviceBounds.Bottom + radiusPixels),
			_ => new SKRect(deviceBounds.Left, deviceBounds.Top - radiusPixels, deviceBounds.Right, deviceBounds.Bottom),
		};
		return (shaderBounds, scaleX, radiusPixels, flarePixels, edge);
	}

}
