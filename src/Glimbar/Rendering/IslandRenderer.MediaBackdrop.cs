using System;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private SKPaint? _chromaTintPaint;
	private SKColorFilter? _chromaTintFilter;
	private float _chromaTintValue = float.NaN;

	private void DrawAlbumBackdrop(SKCanvas canvas, SKRect bounds, CardPanelController controller, bool showMedia, bool showIdleFace = false)
	{
		if (_musicCardArtwork == null)
		{
			return;
		}
		float expanded = showMedia ? controller.ExpandedOpacity : 0f;
		float compact = showIdleFace ? 0f : controller.CompactOpacity;
		float visibility = MathF.Max(expanded, compact);
		if (visibility <= 0.001f)
		{
			return;
		}
		float opacity = visibility * _albumBackgroundAmount;
		float glowOpacity = expanded * 0.55f * _playingAmount * _albumBackgroundAmount;
		if (opacity <= 0.003f && glowOpacity <= 0.003f)
		{
			return;
		}
		if (Theme.Chroma is not null)
		{
			DrawChromaAlbumTint(canvas, bounds, MathF.Min(1f, (expanded + compact) * 8f) * _albumBackgroundAmount);
			return;
		}
		float flare = GetNotchFlare(controller);
		SKRect overlayBounds = IsSideDocked()
			? SKRect.Inflate(bounds, flare + 6f, flare + 2f)
			: new SKRect(bounds.Left - flare - 2f, bounds.Top - 6f, bounds.Right + flare + 2f, bounds.Bottom);
		canvas.Save();
		if (opacity > 0.003f && _musicCardArtwork.BlurredBackdrop is { } blurred)
		{
			float drift = ReduceMotion ? 0f : MathF.Sin((float)(_backgroundPlaybackSeconds / 2.6)) * 0.8f;
			float tileWidth = (bounds.Width + 40f) / 5.4f;
			float left = bounds.Left - 20f - (0.2f + drift * 0.3f) * tileWidth;
			var dest = new SKRect(left, bounds.Top - 20f, left + 6f * tileWidth, bounds.Bottom + 20f);
			SKImage image = _lightSurface ? _musicCardArtwork.BrightenedBackdrop ?? blurred : blurred;
			canvas.DrawImage(image, dest, _linearSampling, GetSolidPaintForColor(SKColors.White.WithAlpha((byte)(255f * opacity))));
			if (_lightSurface)
			{
				_whiteOverlayPaint.Color = SKColors.White.WithAlpha((byte)(30f * opacity));
				canvas.DrawRect(overlayBounds, _whiteOverlayPaint);
			}
			else
			{
				EnsureAlbumGradients(bounds);
				_whiteOverlayPaint.Color = SKColors.White.WithAlpha((byte)(255f * opacity));
				_whiteOverlayPaint.Shader = _albumHorizontalGradient;
				canvas.DrawRect(overlayBounds, _whiteOverlayPaint);
				_whiteOverlayPaint.Shader = _albumBottomGradient;
				// Skip the transparent part on raster. Changing the GPU quad also changes
				// interpolation rounding in the visible part during album fades.
				var bottom = overlayBounds;
				if (canvas.Context == null) bottom.Top = MathF.Max(bottom.Top, AlbumFadeTop(bounds));
				canvas.DrawRect(bottom, _whiteOverlayPaint);
				_whiteOverlayPaint.Shader = null;
				float compactWeight = compact / (expanded + compact + 0.0001f);
				if (compactWeight > 0.003f)
				{
					_whiteOverlayPaint.Color = SKColors.Black.WithAlpha((byte)(80f * compactWeight * opacity));
					canvas.DrawRect(overlayBounds, _whiteOverlayPaint);
				}
			}
		}
		if (glowOpacity > 0.003f && _musicCardArtwork.GlowArtwork is { } glow)
		{
			SKRect cover = GetAlbumArtworkBounds(bounds, controller);
			float diameter = 260f * cover.Width / 74f;
			var glowBounds = SKRect.Create(cover.MidX - diameter / 2f, cover.MidY - diameter / 2f, diameter, diameter);
			canvas.DrawImage(glow, glowBounds, _linearSampling, GetSolidPaintForColor(SKColors.White.WithAlpha((byte)(255f * glowOpacity))));
		}
		canvas.Restore();
	}

	private void DrawChromaAlbumTint(SKCanvas canvas, SKRect bounds, float opacity)
	{
		if (opacity <= 0.003f || _musicCardArtwork?.BrightenedBackdrop is not { } backdrop)
		{
			return;
		}

		// White is neutral for Modulate. Keep alpha opaque so the tint preserves the panel's opacity.
		float tint = (_lightSurface ? 0.34f : 0.62f) * opacity;
		float white = 1f - tint;
		ReadOnlySpan<float> matrix =
		[
			tint,   0f,   0f, 0f, white,
			  0f, tint,   0f, 0f, white,
			  0f,   0f, tint, 0f, white,
			  0f,   0f,   0f, 0f, 1f
		];
		if (_chromaTintPaint is null || _chromaTintValue != tint)
		{
			SKColorFilter colorFilter = SKColorFilter.CreateColorMatrix(matrix);
			_chromaTintPaint ??= new SKPaint { BlendMode = SKBlendMode.Modulate };
			_chromaTintPaint.ColorFilter = colorFilter;
			_chromaTintFilter?.Dispose();
			_chromaTintFilter = colorFilter;
			_chromaTintValue = tint;
		}
		var destination = SKRect.Inflate(bounds, bounds.Width * 0.12f + 40f, 40f);
		canvas.DrawImage(backdrop, destination, _linearSampling, _chromaTintPaint);
	}

	private static float AlbumFadeTop(SKRect bounds) => bounds.Bottom - bounds.Height * 0.45f;

	private void EnsureAlbumGradients(SKRect bounds)
	{
		if (_albumHorizontalGradient is not null && _albumBottomGradient is not null && _albumGradientBounds == bounds)
		{
			return;
		}

		_albumHorizontalGradient?.Dispose();
		_albumBottomGradient?.Dispose();
		_albumHorizontalGradient = SKShader.CreateLinearGradient(
			new SKPoint(bounds.Left, 0f), new SKPoint(bounds.Right, 0f),
			[new SKColor(0, 0, 0, 176), new SKColor(0, 0, 0, 96), new SKColor(0, 0, 0, 133)],
			[0f, 0.45f, 1f], SKShaderTileMode.Clamp);
		_albumBottomGradient = SKShader.CreateLinearGradient(
			new SKPoint(0f, bounds.Bottom), new SKPoint(0f, AlbumFadeTop(bounds)),
			[new SKColor(0, 0, 0, 160), new SKColor(0, 0, 0, 0)], SKShaderTileMode.Clamp);
		_albumGradientBounds = bounds;
	}

	private void DisposeAlbumBackdropResources()
	{
		_whiteOverlayPaint.Dispose();
		_albumHorizontalGradient?.Dispose();
		_albumBottomGradient?.Dispose();
		_chromaTintPaint?.Dispose();
		_chromaTintFilter?.Dispose();
		_launchSlotGlowPaint?.Dispose();
		_launchSlotGlowFilter?.Dispose();
		_launchSlotDashEffect?.Dispose();
		_focusTimerGlowPaint?.Dispose();
		_focusTimerGlowFilter?.Dispose();
		_musicGradientPaint?.Dispose();
		_musicCoverShader?.Dispose();
		_musicOverlayShader?.Dispose();
		_playPauseBuilder?.Dispose();
		_widgetFlowPaint?.Dispose();
		_widgetAcrylicPaint?.Dispose();
		_widgetAcrylicFilter?.Dispose();
		_textLetteringPaint?.Dispose();
		_imagePathPaint?.Dispose();
		_shelfPreviewBuilder?.Dispose();
		_shelfPlaceholderBuilder?.Dispose();
		_ambienceSparkleBuilder?.Dispose();
		_moonBuilder?.Dispose();
		_batteryArcBuilder?.Dispose();
		_currencySparklineBuilder?.Dispose();
		_bluetoothIconBuilder?.Dispose();
		_edgeFadePaint?.Dispose();
		_horizontalEdgeFadeShader?.Dispose();
		_verticalEdgeFadeShader?.Dispose();
		_tickerFadePaint?.Dispose();
		_tickerFadeShader?.Dispose();
		_agentUnknownDashEffect?.Dispose();
		_clipboardEmptyDashEffect?.Dispose();
		ClearClipboardFileGradientShaders();
		ClearNoticeIconGradientShaders();
		ClearWeatherGlowShaders();
		ClearCalendarDayGradientShader();
		ClearTileShaders();
		ClearShelfPreviewShaders();
		ClearCometGradientShader();
	}
}
