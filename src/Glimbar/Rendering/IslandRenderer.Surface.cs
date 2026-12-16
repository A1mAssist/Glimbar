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

	private bool TryDrawLiquidGlassSurface(SKCanvas canvas, SKPath path, SKRect bounds, float radius, float flare)
	{
		GlassBackdrop? backdrop = IslandBackdrop;
		if (backdrop is null)
		{
			return false;
		}
		var (deviceBounds, scale, radiusPixels, flarePixels, edge) = GetSurfaceShaderGeometry(canvas, bounds, radius, flare);
		using SKShader? shader = LiquidGlassShader.CreateGlassShader(backdrop, deviceBounds, radiusPixels, scale, Theme.Pill, WindowOrigin, flarePixels, edge, Side, GetGlassEdgeStrength(bounds) * (IsSideDocked() ? 0.5f : 1f));
		return shader != null && DrawShaderPath(canvas, path, shader, deviceBounds, flarePixels);
	}

	private bool TryDrawChromaSurface(SKCanvas canvas, SKPath path, SKRect bounds, float radius, float flare, ChromaFinish finish)
	{
		var (deviceBounds, scale, radiusPixels, flarePixels, edge) = GetSurfaceShaderGeometry(canvas, bounds, radius, flare);
		float rimWidth = ChromaShader.GetRimWidth(canvas.TotalMatrix.MapRect(bounds), scale);
		using SKShader? shader = ChromaShader.CreateShader(finish, deviceBounds, radiusPixels, scale, flarePixels, edge, Side, rimWidth);
		return shader != null && DrawShaderPath(canvas, path, shader, deviceBounds, flarePixels);
	}

	private SKPaint? _surfaceShaderPaint;

	private bool DrawShaderPath(SKCanvas canvas, SKPath path, SKShader shader, SKRect bounds, float flarePixels)
	{
		var paint = _surfaceShaderPaint ??= new SKPaint { IsAntialias = true };
		int save = canvas.Save();
		try
		{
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

	private SKPaint GetGlassHighlightPaint(SKRect bounds, bool isWidget)
	{
		IslandSide side = isWidget ? IslandSide.Top : Side;
		if (_glassHighlightShader == null || _glassHighlightKey != (bounds, side))
		{
			SKShader? previousShader = _glassHighlightShader;
			var (start, end) = side switch
			{
				IslandSide.Left => (new SKPoint(bounds.Left, bounds.Top), new SKPoint(bounds.Left + bounds.Width * 0.55f, bounds.Top)),
				IslandSide.Right => (new SKPoint(bounds.Right, bounds.Top), new SKPoint(bounds.Right - bounds.Width * 0.55f, bounds.Top)),
				_ => (new SKPoint(bounds.Left, bounds.Top), new SKPoint(bounds.Left, bounds.Top + bounds.Height * 0.55f)),
			};
			float thickness = side == IslandSide.Top ? bounds.Height : bounds.Width;
			byte alpha = (byte)(38f * Math.Clamp((thickness - 4f) / 16f, 0.2f, 1f));
			_glassHighlightShader = SKShader.CreateLinearGradient(start, end, new SKColor[2]
			{
				new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, alpha),
				new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, 0)
			}, SKShaderTileMode.Clamp);
			_glassHighlightPaint.Shader = _glassHighlightShader;
			previousShader?.Dispose();
			_glassHighlightKey = (Rect: bounds, Side: side);
		}
		return _glassHighlightPaint;
	}

	private void DrawGlassHighlight(SKCanvas canvas, SKPath path, SKRect bounds, bool isWidget = false)
	{
		canvas.DrawPath(path, GetGlassHighlightPaint(bounds, isWidget));
	}

	private void DrawGlassHighlightRect(SKCanvas canvas, SKRect bounds, float radius, bool isWidget = false)
	{
		DrawRoundRect(canvas, bounds, radius, GetGlassHighlightPaint(bounds, isWidget));
	}
}
