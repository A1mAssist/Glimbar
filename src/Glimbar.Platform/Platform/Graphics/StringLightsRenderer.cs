using System;
using System.Collections.Generic;
using System.Numerics;
using Glimbar.Rendering;
using SkiaSharp;
using Vortice.DirectComposition;

namespace Glimbar.Platform.Graphics;

internal sealed class StringLightsRenderer : IDisposable
{
	private const float BulbWidthDip = 2.8f;

	private const float WireSagDip = 3.2f;

	private const float GarlandSpanDip = 26f;

	private const float EndDecorationSizeDip = 13f;

	private const float WidgetCornerRadiusDip = 16f;

	private const float TopPaddingDip = 8f;

	private const float BottomPaddingDip = 14f;

	private const float HorizontalPaddingDip = 5f;

	private readonly D3D12CompositionRenderer _renderer;

	private readonly int _width;

	private readonly int _paddingX;

	private readonly int _paddingY;

	private readonly IReadOnlyList<(SKPoint At, SKColor Color)> _bulbs;

	public float Scale { get; }

	public IReadOnlyList<(SKPoint At, SKColor Color)> Bulbs
	{
		get
		{
			return _bulbs;
		}
	}

	private StringLightsRenderer(D3D12CompositionRenderer renderer, int width, int paddingX, int paddingY, IReadOnlyList<(SKPoint At, SKColor Color)> bulbs, float scale)
	{
		_renderer = renderer;
		_width = width;
		_paddingX = paddingX;
		_paddingY = paddingY;
		_bulbs = bulbs;
		this.Scale = scale;
	}

	public static StringLightsRenderer? TryCreate(D3D12CompositionRenderer parent, int width, float scale)
	{
		if ((float)width / scale < 60f)
		{
			return null;
		}
		int paddingX = (int)MathF.Ceiling(HorizontalPaddingDip * scale);
		int paddingY = (int)MathF.Ceiling(TopPaddingDip * scale);
		D3D12CompositionRenderer renderer = new D3D12CompositionRenderer();
		try
		{
			renderer.InitializeChild(parent, width + 2 * paddingX, paddingY + (int)MathF.Ceiling(BottomPaddingDip * scale));
			renderer.IDCompositionVisual2.SetBitmapInterpolationMode(BitmapInterpolationMode.NearestNeighbor);
			List<(SKPoint, SKColor)> bulbs = new List<(SKPoint, SKColor)>();
			renderer.RenderFrame((SKCanvas canvas) =>
			{
				canvas.Clear(SKColors.Transparent);
				canvas.Save();
				canvas.Translate(paddingX, paddingY);
				canvas.Scale(scale);
				DrawGarland(canvas, (float)width / scale, scale, bulbs);
				canvas.Restore();
			}, null);
			return new StringLightsRenderer(renderer, width, paddingX, paddingY, bulbs, scale);
		}
		catch
		{
			renderer.Dispose();
			throw;
		}
	}

	private static void DrawGarland(SKCanvas canvas, float width, float scale, List<(SKPoint, SKColor)> bulbs)
	{
		float endInset = 8.8f;
		int spanCount = Math.Max(2, (int)MathF.Round((width - 2f * endInset) / GarlandSpanDip));
		SKPoint[] anchors = new SKPoint[spanCount + 1];
		for (int index = 0; index <= spanCount; index++)
		{
			anchors[index] = new SKPoint(endInset + (width - 2f * endInset) * (float)index / (float)spanCount, 0.8f);
		}
		LightGarlandPainter.DrawWire(canvas, anchors, WireSagDip, 0.8f, 1f);
		foreach (LightGarlandPainter.BulbPlace bulb in LightGarlandPainter.LayoutBulbs(anchors, WireSagDip, 2))
		{
			float tiltDegrees = MathF.Atan(bulb.Slope) * 180f / MathF.PI * 0.35f;
			SKColor color = LightGarlandPainter.GetBulbColor(bulb.Index);
			LightGarlandPainter.DrawBulb(canvas, bulb.At, BulbWidthDip, tiltDegrees, color, 1f, 1f);
			bulbs.Add((new SKPoint(bulb.At.X * scale, (bulb.At.Y + 2.9399998f) * scale), color));
		}
		LightGarlandPainter.DrawHolly(canvas, new SKPoint(anchors[0].X - 2f, anchors[0].Y + 1f), EndDecorationSizeDip, 20f, false, 1f);
		LightGarlandPainter.DrawHolly(canvas, new SKPoint(anchors[^1].X + 2f, anchors[^1].Y + 1f), EndDecorationSizeDip, 20f, true, 1f);
	}

	public bool MatchesWidthAndScale(int width, float scale)
	{
		if (width == _width)
		{
			return scale == Scale;
		}
		return false;
	}

	public void SetPlacement(int x, int y, Vector2 compositionScale)
	{
		_renderer.IDCompositionVisual2.SetTransform(new Matrix3x2(1f / compositionScale.X, 0f, 0f, 1f / compositionScale.Y, (float)(x - _paddingX) / compositionScale.X, (float)(y - _paddingY) / compositionScale.Y));
		_renderer.CommitComposition();
	}

	public void Dispose()
	{
		_renderer.Dispose();
	}
}
