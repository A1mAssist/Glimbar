using System;
using Glimbar.Core.Common;
using Glimbar.Platform.Graphics;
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
	private (SKRect Bar, bool Island, bool Top, float SlotsLeft, float Extra, float? Peak, float Middle) _outlineKey;
	private readonly ChromaCpuBitmapCache<ChromaCpuBackdropKey> _chromaCpu = new();
	private readonly NativeGlassSurfaceCache _nativeGlass = new();
	private SKShader? _backdropShader;
	private BackdropShaderKey? _backdropShaderKey;

	private readonly record struct ChromaCpuBackdropKey(
		string FinishKey, float Light, float Hold, SKRect Bounds, float Radius, float Scale,
		float Flare, float Edge, IslandSide Side, float Rim, int Left, int Top, int Width, int Height);

	private readonly record struct BackdropShaderKey(
		bool Chroma, nint Context, SKRect Bounds, SKRect BasePixels, float Radius, float Scale, float Flare,
		float EdgePosition, IslandSide Side, float Rim, SKColor Pill, string? FinishKey, float Light, float Hold,
		long ImageId, SKPointI ImageOrigin, float ImageScale, float Luminance, float Tint, SKPointI WindowOrigin, long TimeBucket);

	private float GetCornerRadius(SKRect bar)
	{
		float halfSize = MathF.Min(bar.Width, bar.Height) / 2f;
		return IsIslandStyle ? halfSize : MathF.Min(CornerRadius, halfSize);
	}

	private SKPath GetTaskbarPath(SKRect bar, DockSwell? swell, float slotsLeft)
	{
		// Keep only the last outline. Slot arrays and theme colours don't affect the lift curve.
		var key = (bar, IsIslandStyle, Edge == IslandSide.Top, slotsLeft, swell?.Extra ?? 0f, swell?.Peak, swell?.Middle ?? 0f);
		if (_outline is not null && _outlineKey == key) return _outline;

		if (Edge == IslandSide.Top)
			_outlineBuilder.AddRect(bar);
		else
			BuildDockPath(bar, swell, slotsLeft);
		_outline?.Dispose();
		_outlineKey = key;
		return _outline = _outlineBuilder.Detach();
	}

	private void BuildDockPath(SKRect bar, DockSwell? swell, float slotsLeft)
	{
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
	}

	private void DrawBackdrop(SKCanvas canvas, SKPath outline, SKRect raisedBar, SKRect bar)
	{
		if (Theme.Acrylic)
		{
			if (!NativeGlassBackdrop && Backdrop is { } captured)
			{
				using var restore = new CanvasState(canvas);
				canvas.ClipPath(outline, SKClipOperation.Intersect, antialias: true);
				canvas.ResetMatrix();
				LiquidGlassShader.DrawCapturedAcrylic(canvas, captured, ScreenOrigin, Theme.Pill);
			}
			else
				canvas.DrawPath(outline, Fill(Theme.Pill));
			return;
		}
		if (NativeGlassBackdrop && Theme.Glass)
		{
			SKMatrix nativeTransform = canvas.TotalMatrix;
			float nativeScale = MathF.Sqrt(nativeTransform.ScaleX * nativeTransform.ScaleX + nativeTransform.SkewY * nativeTransform.SkewY);
			SKRect nativeBasePixels = nativeTransform.MapRect(bar);
			SKRect nativeBounds = nativeTransform.MapRect(raisedBar);
			float nativeRadius = MathF.Min(nativeBasePixels.Width, nativeBasePixels.Height) / 2f;
			float nativeFlare = 0f;
			float nativeEdge = 0f;
			if (!IsIslandStyle)
			{
				nativeRadius = CornerRadius * nativeScale;
				nativeFlare = MathF.Min(FlareRadius, raisedBar.Height / 2f) * nativeScale;
				nativeEdge = ExtendPastScreenEdge(ref nativeBounds, nativeRadius);
			}
			IslandSide nativeSide = IsIslandStyle ? IslandSide.Bottom : Edge;
			if (_nativeGlass.TryDraw(canvas, outline, bar, 0f, nativeBounds, nativeRadius, nativeScale,
				Theme.Pill, nativeFlare, nativeEdge, nativeSide, 1f))
			{
				return;
			}
		}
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
			SKShader? shader = GetBackdropShader(canvas, shaderBounds, basePixels, radius, scale, flare, edgePosition);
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

		// Let wallpaper separate the black camera silhouette from the default strip. Pure black stays opaque.
		var color = Edge == IslandSide.Top && Theme.Name == ThemePalette.DefaultSurfaceKey ? Theme.Pill.WithAlpha(168) : Theme.Pill;
		canvas.DrawPath(outline, Fill(color));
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
		IslandSide side = IsIslandStyle ? IslandSide.Top : Edge;
		float time = IslandClock.GetAnimationSeconds();
		var key = new ChromaCpuBackdropKey(finish.Key, finish.Light, finish.Hold, shaderBounds, radius, scale,
			flare, edgePosition, side, rim, left, top, width, height);
		_chromaCpu.Prepare(key, width, height);
		SKBitmap bitmap = _chromaCpu.Bitmap!;
		if (_chromaCpu.RenderedAt != time)
		{
			_chromaCpu.Rasterizer.RenderOpaque(finish, shaderBounds, radius, scale, rim, flare, edgePosition,
				side, ChromaPart.Whole, time, left, top, 1f, width, height,
				bitmap.GetPixels(), bitmap.RowBytes);
			bitmap.NotifyPixelsChanged();
			_chromaCpu.MarkRendered(time);
		}
		using var restore = new CanvasState(canvas);
		canvas.ClipPath(outline, SKClipOperation.Intersect, antialias: true);
		canvas.ResetMatrix();
		canvas.DrawBitmap(bitmap, left, top, new SKSamplingOptions(SKFilterMode.Nearest), null);
		return true;
	}

	private float ExtendPastScreenEdge(ref SKRect bounds, float radius)
	{
		float edge;
		switch (Edge)
		{
			case IslandSide.Top:
				// Only the bottom edge of the full-width menu can refract the backdrop.
				edge = bounds.Top;
				bounds.Top -= radius;
				bounds.Left -= radius;
				bounds.Right += radius;
				break;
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
		if (Theme.Glass && Backdrop is { } backdrop)
		{
			SKShader? glass = LiquidGlassShader.CreateGlassShader(backdrop, bounds, radius, scale, Theme.Pill, ScreenOrigin,
				flare, edgePosition, IsIslandStyle ? IslandSide.Bottom : Edge);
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
			IsIslandStyle ? IslandSide.Top : Edge, rim);
	}

	private SKShader? GetBackdropShader(SKCanvas canvas, SKRect bounds, SKRect basePixels, float radius, float scale,
		float flare, float edgePosition)
	{
		GlassBackdrop? backdrop = Theme.Glass ? Backdrop : null;
		ChromaFinish? finish = Theme.Chroma;
		IslandSide side = IsIslandStyle ? (finish is not null ? IslandSide.Top : IslandSide.Bottom) : Edge;
		float rim = finish is not null ? ChromaShader.GetRimWidth(basePixels, scale) : 0f;
		double interval = Math.Clamp(IslandClock.FrameIntervalSeconds, 1.0 / 120.0, 1.0 / 15.0);
		long timeBucket = finish is not null
			? (long)Math.Floor(IslandClock.GetAnimationSeconds() / interval)
			: 0L;
		var key = new BackdropShaderKey(
			finish is not null,
			canvas.Context?.Handle ?? 0,
			bounds, basePixels, radius, scale, flare, edgePosition, side, rim, Theme.Pill,
			finish?.Key, finish?.Light ?? 0f, finish?.Hold ?? 0f,
			backdrop?.Image.UniqueId ?? 0L, backdrop?.Origin ?? default, backdrop?.Scale ?? 0f,
			backdrop?.Luminance ?? 0f, backdrop is null ? 0f : DisplayColorFilter.BlurLook.Tint, ScreenOrigin, timeBucket);
		if (_backdropShader is not null && _backdropShaderKey == key)
		{
			return _backdropShader;
		}
		SKShader? shader = CreateBackdropShader(bounds, basePixels, radius, scale, flare, edgePosition);
		_backdropShader?.Dispose();
		_backdropShader = shader;
		_backdropShaderKey = key;
		return shader;
	}

	internal void ResetBackdrop()
	{
		DisposeStaticFrame();
		DisposeBackdropShader();
		_nativeGlass.Reset();
		_chromaCpu.Dispose();
	}

	private void DisposeBackdropShader()
	{
		_backdropShader?.Dispose();
		_backdropShader = null;
		_backdropShaderKey = null;
	}

	private void DrawOutline(SKCanvas canvas, SKPath outline, SKRect raisedBar, float dpiScale)
	{
		_strokePaint.Color = Theme.Edge?.WithAlpha(102) ?? ContrastColor.WithAlpha((byte)(Theme.Glass ? 48 : 30));
		_strokePaint.StrokeWidth = 1f / dpiScale;
		_strokePaint.StrokeCap = SKStrokeCap.Butt;
		_strokePaint.StrokeJoin = SKStrokeJoin.Miter;
		float inset = IsIslandStyle ? -2f : 1f;
		float top = raisedBar.Top - 2f;
		float bottom = IsIslandStyle ? raisedBar.Bottom + 2f : raisedBar.Bottom - 0.5f / dpiScale;
		using var restore = new CanvasState(canvas);
		canvas.ClipRect(new SKRect(raisedBar.Left - FlareRadius + inset, top, raisedBar.Right + FlareRadius - inset, bottom));
		canvas.DrawPath(outline, _strokePaint);
	}
}
