using System;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

// Shared scrolling chrome: edge fades and strip navigation arrows.
internal sealed class ScrollingPainter(IIslandPaintContext context) : IslandPainterBase(context)
{
	private SKPaint? _edgeFadePaint;
	private SKShader? _horizontalEdgeFadeShader;
	private (SKRect Bounds, bool FadeLeft, bool FadeRight) _horizontalEdgeFadeKey;
	private SKShader? _verticalEdgeFadeShader;
	private (SKRect Bounds, bool FadeTop, bool FadeBottom) _verticalEdgeFadeKey;

	internal void DrawStripNavigation(SKCanvas canvas, SKRect bounds, bool canGoBack, bool canGoForward, float opacity, SKPoint? pointer)
	{
		if (canGoBack)
		{
			DrawStripArrow(canvas, new SKPoint(bounds.Left + 12f, bounds.MidY), GlimbarIcon.ChevronLeft, IslandHit.StripPrevious, opacity, pointer);
		}
		if (canGoForward)
		{
			DrawStripArrow(canvas, new SKPoint(bounds.Right - 12f, bounds.MidY), GlimbarIcon.ChevronRight, IslandHit.StripNext, opacity, pointer);
		}
	}

	private void DrawStripArrow(SKCanvas canvas, SKPoint center, GlimbarIcon icon, IslandHit hit, float opacity, SKPoint? pointer)
	{
		SKRect hitBounds = SKRect.Create(center.X - 13f - 4f, center.Y - 13f - 4f, 34f, 34f);
		float hoverAlpha = GetHitAlpha(hit, IsPointInRect(pointer, hitBounds));
		float pressAmount = GetHitScale(hit, IsPressedHit(hit, pointer, hitBounds));
		float radius = 13f * (1f + 0.12f * hoverAlpha - 0.1f * pressAmount);
		DrawCardShadow(canvas, SKRect.Create(center.X - radius, center.Y - radius, radius * 2f, radius * 2f), radius, opacity, 0f);
		_fillPaint.Color = IslandPaintColors.Blend(Theme.Pill, GetContrastColor(), 0.1f + 0.08f * hoverAlpha).WithAlpha((byte)(242f * opacity));
		canvas.DrawCircle(center, radius, _fillPaint);
		_hairlineStrokePaint.StrokeWidth = 1f;
		_hairlineStrokePaint.Color = GetContrastColor().WithAlpha((byte)((48f + 48f * hoverAlpha) * opacity));
		canvas.DrawCircle(center, radius - 0.5f, _hairlineStrokePaint);
		IconPainter.DrawCenteredIcon(canvas, icon, center.X, center.Y, 15f, GetForegroundColor().WithAlpha((byte)(255f * opacity)));
		RegisterHit(hit, hitBounds);
	}

	internal void ApplyHorizontalEdgeFade(SKCanvas canvas, SKRect bounds, bool fadeLeft, bool fadeRight)
	{
		if (!fadeLeft && !fadeRight)
		{
			return;
		}
		var key = (bounds, fadeLeft, fadeRight);
		if (_horizontalEdgeFadeShader is null || _horizontalEdgeFadeKey != key)
		{
			_horizontalEdgeFadeShader?.Dispose();
			_horizontalEdgeFadeShader = SKShader.CreateLinearGradient(new SKPoint(bounds.Left, 0f), new SKPoint(bounds.Right, 0f), new SKColor[4]
			{
				fadeLeft ? SKColors.Transparent : SKColors.Black,
				SKColors.Black,
				SKColors.Black,
				fadeRight ? SKColors.Transparent : SKColors.Black
			}, new float[4]
			{
				0f,
				18f / bounds.Width,
				1f - 18f / bounds.Width,
				1f
			}, SKShaderTileMode.Clamp);
			_horizontalEdgeFadeKey = key;
		}
		_edgeFadePaint ??= new SKPaint { BlendMode = SKBlendMode.DstIn };
		_edgeFadePaint.Shader = _horizontalEdgeFadeShader;
		canvas.DrawRect(bounds, _edgeFadePaint);
		_edgeFadePaint.Shader = null;
	}

	internal void DrawVerticalEdgeFade(SKCanvas canvas, SKRect bounds, bool fadeTop, bool fadeBottom)
	{
		if (!fadeTop && !fadeBottom)
		{
			return;
		}
		var key = (bounds, fadeTop, fadeBottom);
		if (_verticalEdgeFadeShader is null || _verticalEdgeFadeKey != key)
		{
			_verticalEdgeFadeShader?.Dispose();
			_verticalEdgeFadeShader = SKShader.CreateLinearGradient(new SKPoint(0f, bounds.Top), new SKPoint(0f, bounds.Bottom), new SKColor[4]
			{
				fadeTop ? SKColors.Transparent : SKColors.Black,
				SKColors.Black,
				SKColors.Black,
				fadeBottom ? SKColors.Transparent : SKColors.Black
			}, new float[4]
			{
				0f,
				14f / bounds.Height,
				1f - 14f / bounds.Height,
				1f
			}, SKShaderTileMode.Clamp);
			_verticalEdgeFadeKey = key;
		}
		_edgeFadePaint ??= new SKPaint { BlendMode = SKBlendMode.DstIn };
		_edgeFadePaint.Shader = _verticalEdgeFadeShader;
		canvas.DrawRect(bounds, _edgeFadePaint);
		_edgeFadePaint.Shader = null;
	}

	internal override void DisposeResources()
	{
		_edgeFadePaint?.Dispose();
		_edgeFadePaint = null;
		_horizontalEdgeFadeShader?.Dispose();
		_horizontalEdgeFadeShader = null;
		_verticalEdgeFadeShader?.Dispose();
		_verticalEdgeFadeShader = null;
	}
}
