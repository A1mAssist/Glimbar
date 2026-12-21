using System;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering;

internal sealed class GlassHighlightCache : IDisposable
{
	private readonly SKPaint _paint = new() { IsAntialias = true };
	private SKShader? _shader;
	private (SKRect Rect, IslandSide Side) _key;

	public void DrawPath(SKCanvas canvas, SKPath path, SKRect bounds, IslandSide side)
	{
		canvas.DrawPath(path, GetPaint(bounds, side));
	}

	public void DrawRoundedRect(SKCanvas canvas, SKRect bounds, float radius, IslandSide side)
	{
		canvas.DrawRoundRect(bounds, radius, radius, GetPaint(bounds, side));
	}

	private SKPaint GetPaint(SKRect bounds, IslandSide side)
	{
		if (_shader == null || _key != (bounds, side))
		{
			SKShader? previousShader = _shader;
			var (start, end) = side switch
			{
				IslandSide.Left => (new SKPoint(bounds.Left, bounds.Top), new SKPoint(bounds.Left + bounds.Width * 0.55f, bounds.Top)),
				IslandSide.Right => (new SKPoint(bounds.Right, bounds.Top), new SKPoint(bounds.Right - bounds.Width * 0.55f, bounds.Top)),
				IslandSide.Bottom => (new SKPoint(bounds.Left, bounds.Bottom), new SKPoint(bounds.Left, bounds.Bottom - bounds.Height * 0.55f)),
				_ => (new SKPoint(bounds.Left, bounds.Top), new SKPoint(bounds.Left, bounds.Top + bounds.Height * 0.55f)),
			};
			float thickness = side is IslandSide.Left or IslandSide.Right ? bounds.Width : bounds.Height;
			byte alpha = (byte)(38f * Math.Clamp((thickness - 4f) / 16f, 0.2f, 1f));
			_shader = SKShader.CreateLinearGradient(start, end, new SKColor[2]
			{
				new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, alpha),
				new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, 0)
			}, SKShaderTileMode.Clamp);
			_paint.Shader = _shader;
			previousShader?.Dispose();
			_key = (Rect: bounds, Side: side);
		}
		return _paint;
	}

	public void Dispose()
	{
		_paint.Dispose();
		_shader?.Dispose();
		_shader = null;
	}
}
