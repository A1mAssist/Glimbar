using System;
using SkiaSharp;

namespace Glimbar.Rendering;

/// <summary>
/// Draws the content in a layer and clears the four corner caps (the bounds minus the rounded
/// rect) inside it. Composited over the background this gives the same anti-aliased outline
/// as canvas.ClipRoundRect(..., antialias: true) without Ganesh rebuilding a rounded-rect clip
/// mask on every frame of the morph (38-66 ms in Flush).
/// Coverage on Ganesh is a lerp: Clear yields dst * (1 - coverage); DstIn became a no-op there.
/// The clear has to stay inside the layer: applied to the canvas it also eats the already
/// anti-aliased background edge a second time (alpha squared).
/// </summary>
internal sealed class RoundedClipMask : IDisposable
{
	private SKPathBuilder? _builder;
	private SKPath? _caps;
	private (SKRect Bounds, float Radius) _geometry;

	private static readonly SKPaint CornerClearPaint = new SKPaint
	{
		IsAntialias = true,
		BlendMode = SKBlendMode.Clear
	};

	private static readonly SKPaint LayerPaint = new SKPaint();

	private const float LayerPadding = 2f;

	// The clear path must run past the layer edge; an AA edge on the layer boundary leaves a 1 px frame.
	private const float ClearOverflow = 8f;

	internal static void BeginLayer(SKCanvas canvas, SKRect bounds) =>
		canvas.SaveLayer(SKRect.Inflate(bounds, LayerPadding, LayerPadding), LayerPaint);

	internal void EndLayer(SKCanvas canvas, SKRect bounds, float radius)
	{
		if (radius > 0f)
		{
			if (_caps is null || _geometry != (bounds, radius))
			{
				_builder ??= new SKPathBuilder();
				_builder.FillType = SKPathFillType.EvenOdd;
				_builder.AddRect(SKRect.Inflate(bounds, LayerPadding + ClearOverflow, LayerPadding + ClearOverflow));
				_builder.AddRoundRect(bounds, radius, radius);
				SKPath caps = _builder.Detach();
				_caps?.Dispose();
				_caps = caps;
				_geometry = (bounds, radius);
			}
			canvas.DrawPath(_caps, CornerClearPaint);
		}
		canvas.Restore();
	}

	public void Dispose()
	{
		_caps?.Dispose();
		_builder?.Dispose();
	}
}
