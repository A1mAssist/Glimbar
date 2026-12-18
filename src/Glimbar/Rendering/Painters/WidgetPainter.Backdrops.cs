using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed partial class WidgetPainter
{
	private SKPaint? _widgetShadowPaint, _backgroundCopyPaint;
	private SKPaint? _widgetFlowPaint;
	private SKPaint? _widgetFlowSurfacePaint;
	private SKSurface? _widgetFlowSurface;
	private ChromaCpuRasterizer? _widgetChromaCpuRasterizer;
	private byte[]? _widgetFlowPixels;
	private SKPaint? _widgetAcrylicPaint;
	private SKImageFilter? _widgetAcrylicFilter;
	private float _widgetAcrylicBlurSigma;
	private readonly record struct WidgetBackground(uint ImageId, SKPointI Origin, float Scale, float Luminance,
		SKRect Bounds, float PixelScale, float Roundness, SKColor Tint, float BlurTint, bool Acrylic, bool CpuLens);
	private readonly Dictionary<SKPointI, (WidgetBackground Key, SKImage? Image)> _widgetBackgrounds = new();
	private readonly Dictionary<(string Finish, float Left, float Top, float Right, float Bottom, float Radius, float Scale), SKImage> _chromaImageCache = new();

	private void PaintWidgetBase(SKSurface surface, SKImageInfo info, SKRect bounds, float scale)
	{
		var canvas = surface.Canvas;
		var source = WidgetBackdrop;
		if (source == null || !Theme.Glass || info.BytesSize > 4 * 1024 * 1024)
		{
			canvas.Clear(SKColors.Transparent);
			canvas.Scale(scale);
			DrawWidgetBackground(canvas, bounds);
			return;
		}

		// Each wallpaper frame is immutable. Cache only the background, never content or hits.
		// Wait for the same frame twice so live wallpapers don't allocate a snapshot per draw.
		var key = new WidgetBackground(source.Image.UniqueId, source.Origin, source.Scale, source.Luminance,
			bounds, scale, ScaleByPanelFactor(1f), Theme.Pill, DisplayColorFilter.BlurLook.Tint, Theme.Acrylic, LiquidGlassShader.UseGlassLensRenderer);
		bool found = _widgetBackgrounds.TryGetValue(WidgetOrigin, out var cached);
		bool repeated = found && cached.Key == key;
		if (repeated && cached.Image != null && cached.Image.Width == info.Width && cached.Image.Height == info.Height)
		{
			_backgroundCopyPaint ??= new SKPaint { BlendMode = SKBlendMode.Src };
			canvas.DrawImage(cached.Image, 0, 0, SKSamplingOptions.Default, _backgroundCopyPaint);
			canvas.Scale(scale);
			return;
		}

		canvas.Clear(SKColors.Transparent);
		canvas.Scale(scale);
		DrawWidgetBackground(canvas, bounds);
		if (!found && _widgetBackgrounds.Count >= WidgetSurfaceLimit)
		{
			foreach (var entry in _widgetBackgrounds) entry.Value.Image?.Dispose();
			_widgetBackgrounds.Clear();
		}
		cached.Image?.Dispose();
		_widgetBackgrounds[WidgetOrigin] = (key, repeated ? surface.Snapshot() : null);
	}

	private void DrawWidgetBackground(SKCanvas canvas, SKRect bounds)
	{
		bool drawn = Theme.Acrylic
			? TryDrawAcrylicWidgetBackground(canvas, bounds)
			: Theme.Glass && TryDrawGlassWidgetBackground(canvas, bounds);
		if (drawn) return;
		if (Theme.Chroma is { } finish && TryDrawChromaWidgetBackground(canvas, bounds, finish)) return;

		_fillPaint.Color = Theme.Glass
			? Theme.Pill.WithAlpha(Math.Max(Theme.Pill.Alpha, (byte)192))
			: Theme.Name == "black" ? new SKColor(22, 22, 24) : Theme.Pill;
		DrawRoundRect(canvas, bounds, ScaleByPanelFactor(16f), _fillPaint);
		if (Theme.Glass)
		{
			Context.DrawGlassHighlightRect(canvas, bounds, ScaleByPanelFactor(16f), true);
		}
		_fillPaint.Color = _subtleWhite;
		DrawRoundRect(canvas, bounds, ScaleByPanelFactor(16f), _fillPaint);
	}

	private bool TryDrawChromaWidgetBackground(SKCanvas canvas, SKRect bounds, ChromaFinish finish)
	{
		SKMatrix totalMatrix = canvas.TotalMatrix;
		SKRect deviceBounds = totalMatrix.MapRect(bounds);
		float scaleX = totalMatrix.ScaleX;
		if (_desktopView.HasValue && !IslandClock.IsPaused() && TryDrawAnimatedChromaWidget(canvas, deviceBounds, finish, ScaleByPanelFactor(16f) * scaleX, scaleX))
		{
			return true;
		}
		SKImage? widgetImage = GetOrCreateChromaWidgetImage(finish, deviceBounds, ScaleByPanelFactor(16f) * scaleX, scaleX);
		if (widgetImage == null)
		{
			return false;
		}
		canvas.Save();
		canvas.ResetMatrix();
		canvas.DrawImage(widgetImage, MathF.Floor(deviceBounds.Left), MathF.Floor(deviceBounds.Top), SKSamplingOptions.Default);
		canvas.Restore();
		return true;
	}

	private bool TryDrawAnimatedChromaWidget(SKCanvas canvas, SKRect bounds, ChromaFinish finish, float radius, float scale)
	{
		float pixelLeft = MathF.Floor(bounds.Left);
		float pixelTop = MathF.Floor(bounds.Top);
		int pixelWidth = (int)(MathF.Ceiling(bounds.Right) - pixelLeft);
		int pixelHeight = (int)(MathF.Ceiling(bounds.Bottom) - pixelTop);
		SKRect localBounds = new SKRect(bounds.Left - pixelLeft, bounds.Top - pixelTop, bounds.Right - pixelLeft, bounds.Bottom - pixelTop);
		SKImage? rimImage = GetOrCreateChromaWidgetImage(finish, bounds, radius, scale, true);
		if (rimImage == null)
		{
			return false;
		}
		int downsampleFactor = Math.Max(2, (int)MathF.Round(scale * 2f));
		int flowWidth = (pixelWidth + downsampleFactor - 1) / downsampleFactor;
		int flowHeight = (pixelHeight + downsampleFactor - 1) / downsampleFactor;
		var flowInfo = new SKImageInfo(flowWidth, flowHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
		SKImage? flowImage;
		if (canvas.Context == null)
		{
			int byteCount = flowWidth * flowHeight * 4;
			if (_widgetFlowPixels == null || _widgetFlowPixels.Length != byteCount)
			{
				_widgetFlowPixels = new byte[byteCount];
			}
			GCHandle pin = GCHandle.Alloc(_widgetFlowPixels, GCHandleType.Pinned);
			try
			{
				_widgetChromaCpuRasterizer ??= new ChromaCpuRasterizer();
				_widgetChromaCpuRasterizer.RenderOpaque(finish, localBounds, radius, scale,
					ChromaShader.GetRimWidth(localBounds, scale), 0f, 0f, IslandSide.Top, ChromaPart.Flow,
					IslandClock.GetAnimationSeconds(), 0f, 0f, downsampleFactor, flowWidth, flowHeight,
					pin.AddrOfPinnedObject(), flowWidth * 4);
			}
			finally
			{
				pin.Free();
			}
			flowImage = SKImage.FromPixelCopy(flowInfo, _widgetFlowPixels, flowWidth * 4);
		}
		else
		{
			if (_widgetFlowSurface == null || _widgetFlowSurface.Canvas.DeviceClipBounds.Width != flowWidth ||
				_widgetFlowSurface.Canvas.DeviceClipBounds.Height != flowHeight)
			{
				_widgetFlowSurface?.Dispose();
				_widgetFlowSurface = SKSurface.Create(flowInfo);
				if (_widgetFlowSurface == null)
				{
					return false;
				}
			}
			using (SKShader? flowSource = ChromaShader.CreateShader(finish, localBounds, radius, scale, 0f, 0f,
				IslandSide.Top, null, ChromaPart.Flow))
			{
				if (flowSource == null)
				{
					return false;
				}
				SKCanvas flowCanvas = _widgetFlowSurface.Canvas;
				flowCanvas.Clear(SKColors.Transparent);
				int save = flowCanvas.Save();
				_widgetFlowSurfacePaint ??= new SKPaint { BlendMode = SKBlendMode.Src };
				_widgetFlowSurfacePaint.Shader = flowSource;
				flowCanvas.Scale(1f / downsampleFactor);
				flowCanvas.DrawRect(0f, 0f, flowWidth * downsampleFactor, flowHeight * downsampleFactor, _widgetFlowSurfacePaint);
				_widgetFlowSurfacePaint.Shader = null;
				flowCanvas.RestoreToCount(save);
				flowCanvas.Flush();
			}
			flowImage = _widgetFlowSurface.Snapshot();
		}
		if (flowImage == null)
		{
			return false;
		}
		using (flowImage)
		{
			canvas.Save();
			canvas.ResetMatrix();
			canvas.Translate(pixelLeft, pixelTop);
			using SKShader flowShader = flowImage.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, new SKSamplingOptions(SKFilterMode.Linear), SKMatrix.CreateScale(downsampleFactor, downsampleFactor));
			_widgetFlowPaint ??= new SKPaint { IsAntialias = true };
			_widgetFlowPaint.Shader = flowShader;
			DrawRoundRect(canvas, localBounds, MathF.Min(radius, MathF.Min(localBounds.Width, localBounds.Height) / 2f), _widgetFlowPaint);
			_widgetFlowPaint.Shader = null;
			canvas.DrawImage(rimImage, 0f, 0f, SKSamplingOptions.Default);
			canvas.Restore();
			return true;
		}
	}

	private SKImage? GetOrCreateChromaWidgetImage(ChromaFinish finish, SKRect bounds, float radius, float scale, bool edgeOnly = false)
	{
		(string, float, float, float, float, float, float) key = (edgeOnly ? (finish.Key + " edge") : finish.Key, bounds.Left, bounds.Top, bounds.Right, bounds.Bottom, radius, scale);
		if (_chromaImageCache.TryGetValue(key, out SKImage? cached))
		{
			return cached;
		}
		float pixelLeft = MathF.Floor(bounds.Left);
		float pixelTop = MathF.Floor(bounds.Top);
		int pixelWidth = (int)MathF.Ceiling(bounds.Right) - (int)pixelLeft;
		int pixelHeight = (int)MathF.Ceiling(bounds.Bottom) - (int)pixelTop;
		SKRect localBounds = new SKRect(bounds.Left - pixelLeft, bounds.Top - pixelTop, bounds.Right - pixelLeft, bounds.Bottom - pixelTop);
		byte[]? pixels = (edgeOnly ? ChromaShader.RenderRimPixels(finish, localBounds, pixelWidth, pixelHeight, radius, scale) : ChromaShader.RenderSurfacePixels(finish, localBounds, pixelWidth, pixelHeight, radius, scale));
		if (pixels == null)
		{
			return null;
		}
		SKImage widgetImage = SKImage.FromPixelCopy(new SKImageInfo(pixelWidth, pixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul), pixels, pixelWidth * 4);
		if (widgetImage == null)
		{
			return null;
		}
		if (_chromaImageCache.Count >= 6)
		{
			ClearChromaImageCache();
		}
		_chromaImageCache[key] = widgetImage;
		return widgetImage;
	}

	internal void ClearChromaImageCache()
	{
		foreach (SKImage image in _chromaImageCache.Values)
		{
			image.Dispose();
		}
		_chromaImageCache.Clear();
	}

	private bool TryDrawGlassWidgetBackground(SKCanvas canvas, SKRect bounds)
	{
		GlassBackdrop? backdrop = WidgetBackdrop;
		if (backdrop is null)
		{
			return false;
		}
		SKMatrix totalMatrix = canvas.TotalMatrix;
		SKRect deviceBounds = totalMatrix.MapRect(bounds);
		float scaleX = totalMatrix.ScaleX;
		canvas.Save();
		canvas.ResetMatrix();
		bool drawn = LiquidGlassShader.TryDrawLightlyTintedLens(canvas, deviceBounds, ScaleByPanelFactor(16f) * scaleX, scaleX, backdrop, Theme.Pill, WidgetOrigin);
		canvas.Restore();
		return drawn;
	}

	private bool TryDrawAcrylicWidgetBackground(SKCanvas canvas, SKRect bounds)
	{
		GlassBackdrop? backdrop = WidgetBackdrop;
		if (backdrop is null)
		{
			return false;
		}
		SKMatrix totalMatrix = canvas.TotalMatrix;
		SKRect deviceBounds = totalMatrix.MapRect(bounds);
		float scaleX = totalMatrix.ScaleX;
		float backdropScale = backdrop.Scale;
		SKRect source = SKRect.Create((float)(WidgetOrigin.X - backdrop.Origin.X) * backdropScale, (float)(WidgetOrigin.Y - backdrop.Origin.Y) * backdropScale, deviceBounds.Width * backdropScale, deviceBounds.Height * backdropScale);
		float radius = ScaleByPanelFactor(16f) * scaleX;
		canvas.Save();
		canvas.ResetMatrix();
		ClipRoundRect(canvas, deviceBounds, radius);
		float blurSigma = 18f * scaleX;
		if (_widgetAcrylicFilter == null || _widgetAcrylicBlurSigma != blurSigma)
		{
			_widgetAcrylicPaint ??= new SKPaint();
			_widgetAcrylicFilter?.Dispose();
			_widgetAcrylicFilter = SKImageFilter.CreateBlur(blurSigma, blurSigma, SKShaderTileMode.Clamp);
			_widgetAcrylicPaint.ImageFilter = _widgetAcrylicFilter;
			_widgetAcrylicBlurSigma = blurSigma;
		}
		canvas.DrawImage(backdrop.Image, source, deviceBounds, new SKSamplingOptions(SKFilterMode.Linear), _widgetAcrylicPaint);
		SKColor tint = Theme.Pill;
		float brightnessBoost = Math.Clamp((backdrop.Luminance - 0.5f) / 0.5f, 0f, 1f);
		_fillPaint.Color = tint.WithAlpha((byte)Math.Min(224, tint.Alpha + (int)(48f * brightnessBoost)));
		DrawRoundRect(canvas, deviceBounds, radius, _fillPaint);
		canvas.Restore();
		Context.DrawGlassHighlightRect(canvas, bounds, ScaleByPanelFactor(16f), true);
		return true;
	}

	private void DrawWidgetBorder(SKCanvas canvas, SKRect bounds)
	{
		if (!Theme.Glass || Theme.Acrylic || WidgetBackdrop is null || Theme.Edge.HasValue)
		{
			_hairlineStrokePaint.StrokeWidth = 1f;
			_hairlineStrokePaint.Color = Theme.Edge?.WithAlpha((byte)(Theme.Glass ? 102 : 76)) ?? GetContrastColor().WithAlpha((byte)(Theme.Glass ? 46 : 31));
			DrawRoundRect(canvas, SKRect.Inflate(bounds, -0.5f, -0.5f), ScaleByPanelFactor(15.5f), _hairlineStrokePaint);
		}
	}
}
