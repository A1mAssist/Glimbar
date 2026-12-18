using System;
using Glimbar.Core.Common;
using Glimbar.Rendering;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

public sealed partial class TaskbarOverlayRenderer
{
	private const float CornerRadius = 15f;
	private const float FlareRadius = 11f;
	private const float ShaderBleed = 2f;
	private readonly SKPathBuilder _outlineBuilder = new();
	private SKPath? _outline;
	private (SKRect Bar, bool Island, float SlotsLeft, float Extra, float? Peak, float Middle) _outlineKey;
	private ChromaCpuRasterizer? _chromaCpuRasterizer;
	private SKBitmap? _chromaCpuBitmap;
	private ChromaCpuBackdropKey? _chromaCpuKey;
	private float _chromaCpuTime = float.NaN;

	private readonly record struct ChromaCpuBackdropKey(
		string FinishKey, float Light, float Hold, SKRect Bounds, float Radius, float Scale,
		float Flare, float Edge, IslandSide Side, float Rim, int Left, int Top, int Width, int Height);

	private float GetCornerRadius(SKRect bar)
	{
		float halfSize = MathF.Min(bar.Width, bar.Height) / 2f;
		return IsIslandStyle ? halfSize : MathF.Min(CornerRadius, halfSize);
	}

	private SKPath GetTaskbarPath(SKRect bar, DockSwell? swell, float slotsLeft)
	{
		// Keep only the last outline. Slot arrays and theme colours don't affect the lift curve.
		var key = (bar, IsIslandStyle, slotsLeft, swell?.Extra ?? 0f, swell?.Peak, swell?.Middle ?? 0f);
		if (_outline is not null && _outlineKey == key) return _outline;

		float radius = GetCornerRadius(bar);
		float diameter = 2f * radius;
		float flare = MathF.Min(FlareRadius, bar.Height / 2f);
		float control = 0.5523f * flare;
		float leftTop = bar.Top - GetDockLift(swell, bar.Left + radius - slotsLeft);
		float rightTop = bar.Top - GetDockLift(swell, bar.Right - radius - slotsLeft);
		var path = _outlineBuilder;

		// Only the attached bar flares out where it meets the screen edge.
		if (IsIslandStyle)
		{
			path.MoveTo(bar.Left + radius, bar.Bottom);
			path.ArcTo(SKRect.Create(bar.Left, bar.Bottom - diameter, diameter, diameter), 90f, 90f, forceMoveTo: false);
		}
		else
		{
			path.MoveTo(bar.Left - flare, bar.Bottom);
			path.CubicTo(bar.Left - flare + control, bar.Bottom, bar.Left, bar.Bottom - flare + control, bar.Left, bar.Bottom - flare);
		}

		path.LineTo(bar.Left, leftTop + radius);
		path.ArcTo(SKRect.Create(bar.Left, leftTop, diameter, diameter), 180f, 90f, forceMoveTo: false);
		if (swell != null)
		{
			for (float x = bar.Left + radius + 2f; x < bar.Right - radius; x += 2f)
			{
				path.LineTo(x, bar.Top - GetDockLift(swell, x - slotsLeft));
			}
		}
		path.LineTo(bar.Right - radius, rightTop);
		var rightCorner = IsIslandStyle
			? SKRect.Create(bar.Right - diameter, rightTop, diameter, diameter)
			: new SKRect(bar.Right - diameter, rightTop, bar.Right, rightTop + diameter);
		path.ArcTo(rightCorner, 270f, 90f, forceMoveTo: false);

		if (IsIslandStyle)
		{
			path.LineTo(bar.Right, bar.Bottom - radius);
			path.ArcTo(SKRect.Create(bar.Right - diameter, bar.Bottom - diameter, diameter, diameter), 0f, 90f, forceMoveTo: false);
		}
		else
		{
			path.LineTo(bar.Right, bar.Bottom - flare);
			path.CubicTo(bar.Right, bar.Bottom - flare + control, bar.Right + flare - control, bar.Bottom, bar.Right + flare, bar.Bottom);
		}
		path.Close();
		var outline = path.Detach();
		_outline?.Dispose();
		_outlineKey = key;
		return _outline = outline;
	}

	private void DrawBackdrop(SKCanvas canvas, SKPath outline, SKRect raisedBar, SKRect bar)
	{
		if ((Theme.Glass && Backdrop != null) || Theme.Chroma != null)
		{
			// Glass and chroma sample in device pixels. Clip before dropping the layout transform.
			SKMatrix transform = canvas.TotalMatrix;
			float scale = MathF.Sqrt(transform.ScaleX * transform.ScaleX + transform.SkewY * transform.SkewY);
			SKRect basePixels = transform.MapRect(bar);
			SKRect shaderBounds = transform.MapRect(raisedBar);
			float radius = MathF.Min(basePixels.Width, basePixels.Height) / 2f;
			float flare = 0f;
			float edgePosition = 0f;
			if (!IsIslandStyle)
			{
				radius = CornerRadius * scale;
				flare = MathF.Min(FlareRadius, raisedBar.Height / 2f) * scale;
				edgePosition = ExtendPastScreenEdge(ref shaderBounds, radius);
			}
			SKRect fill = IsVertical
				? SKRect.Inflate(shaderBounds, ShaderBleed, ShaderBleed + flare)
				: SKRect.Inflate(shaderBounds, ShaderBleed + flare, ShaderBleed);
			if (Theme.Chroma is { } finish &&
				(UseCpuChroma || canvas.Context == null) &&
				TryDrawChromaBackdrop(canvas, outline, fill, shaderBounds, radius, scale, flare, edgePosition,
					ChromaShader.GetRimWidth(basePixels, scale), finish))
			{
				return;
			}
			using SKShader? shader = CreateBackdropShader(shaderBounds, basePixels, radius, scale, flare, edgePosition);
			if (shader != null)
			{
				using var restore = new CanvasState(canvas);
				canvas.ClipPath(outline, SKClipOperation.Intersect, antialias: true);
				canvas.ResetMatrix();
				var shaderPaint = Fill(SKColors.White);
				shaderPaint.Shader = shader;
				try
				{
					canvas.DrawRect(fill, shaderPaint);
				}
				finally
				{
					shaderPaint.Shader = null;
				}
				return;
			}
		}

		canvas.DrawPath(outline, Fill(Theme.Pill));
	}

	private bool TryDrawChromaBackdrop(SKCanvas canvas, SKPath outline, SKRect fill, SKRect shaderBounds,
		float radius, float scale, float flare, float edgePosition, float rim, ChromaFinish finish)
	{
		int left = (int)MathF.Floor(fill.Left);
		int top = (int)MathF.Floor(fill.Top);
		int right = (int)MathF.Ceiling(fill.Right);
		int bottom = (int)MathF.Ceiling(fill.Bottom);
		int width = right - left;
		int height = bottom - top;
		if (width <= 0 || height <= 0 || width > 8192 || height > 8192 || (long)width * height > 4_000_000)
		{
			return false;
		}
		IslandSide attachedEdge = IsVertical ? Edge : IslandSide.Bottom;
		IslandSide side = IsIslandStyle ? IslandSide.Top : attachedEdge;
		float time = IslandClock.GetAnimationSeconds();
		var key = new ChromaCpuBackdropKey(finish.Key, finish.Light, finish.Hold, shaderBounds, radius, scale,
			flare, edgePosition, side, rim, left, top, width, height);
		if (_chromaCpuBitmap == null || _chromaCpuKey != key)
		{
			_chromaCpuBitmap?.Dispose();
			_chromaCpuBitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
			_chromaCpuKey = key;
			_chromaCpuTime = float.NaN;
		}
		if (_chromaCpuTime != time)
		{
			_chromaCpuRasterizer ??= new ChromaCpuRasterizer();
			_chromaCpuRasterizer.RenderOpaque(finish, shaderBounds, radius, scale, rim, flare, edgePosition,
				side, ChromaPart.Whole, time, left, top, 1f, width, height,
				_chromaCpuBitmap.GetPixels(), _chromaCpuBitmap.RowBytes);
			_chromaCpuBitmap.NotifyPixelsChanged();
			_chromaCpuTime = time;
		}
		using var restore = new CanvasState(canvas);
		canvas.ClipPath(outline, SKClipOperation.Intersect, antialias: true);
		canvas.ResetMatrix();
		canvas.DrawBitmap(_chromaCpuBitmap, left, top, new SKSamplingOptions(SKFilterMode.Nearest), null);
		return true;
	}

	private void DisposeChromaCpuBackdrop()
	{
		_chromaCpuBitmap?.Dispose();
		_chromaCpuBitmap = null;
		_chromaCpuKey = null;
		_chromaCpuTime = float.NaN;
	}

	private float ExtendPastScreenEdge(ref SKRect bounds, float radius)
	{
		float edge;
		switch (Edge)
		{
			case IslandSide.Left:
				edge = bounds.Left;
				bounds.Left -= radius;
				break;
			case IslandSide.Right:
				edge = bounds.Right;
				bounds.Right += radius;
				break;
			default:
				edge = bounds.Bottom;
				bounds.Bottom += radius;
				break;
		}
		return edge;
	}

	private SKShader? CreateBackdropShader(SKRect bounds, SKRect basePixels, float radius, float scale, float flare, float edgePosition)
	{
		IslandSide attachedEdge = IsVertical ? Edge : IslandSide.Bottom;
		if (Theme.Glass && Backdrop is { } backdrop)
		{
			SKShader? glass = LiquidGlassShader.CreateGlassShader(backdrop, bounds, radius, scale, Theme.Pill, ScreenOrigin,
				flare, edgePosition, IsIslandStyle ? IslandSide.Bottom : attachedEdge);
			if (glass != null)
			{
				return glass;
			}
		}
		if (Theme.Chroma is not { } finish)
		{
			return null;
		}
		float rim = ChromaShader.GetRimWidth(basePixels, scale);
		return ChromaShader.CreateShader(finish, bounds, radius, scale, flare, edgePosition,
			IsIslandStyle ? IslandSide.Top : attachedEdge, rim);
	}

	private void DrawOutline(SKCanvas canvas, SKPath outline, SKRect raisedBar, float dpiScale)
	{
		_strokePaint.Color = Theme.Edge?.WithAlpha(102) ?? ContrastColor.WithAlpha((byte)(Theme.Glass ? 48 : 30));
		_strokePaint.StrokeWidth = 1f / dpiScale;
		_strokePaint.StrokeCap = SKStrokeCap.Butt;
		_strokePaint.StrokeJoin = SKStrokeJoin.Miter;
		float inset = IsIslandStyle ? -2f : 1f;
		float bottom = IsIslandStyle ? raisedBar.Bottom + 2f : raisedBar.Bottom - 0.5f / dpiScale;
		using var restore = new CanvasState(canvas);
		canvas.ClipRect(new SKRect(raisedBar.Left - FlareRadius + inset, raisedBar.Top - 2f, raisedBar.Right + FlareRadius - inset, bottom));
		canvas.DrawPath(outline, _strokePaint);
	}
}
