using System;
using Glimbar.Core.Agents.Activity;
using Glimbar.Core.Media.Lyrics;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private MediaBackdropPalette _backdropPalette;
	private MediaBackdropPalette _backdropTarget;
	private MediaBackdropTone _backdropTone = MediaBackdropTone.Dark;
	private bool _backdropPaletteInitialized;
	private float _backdropReveal;
	private SKShader? _albumFieldBaseShader;
	private SKShader? _albumFieldKeyShader;
	private SKShader? _albumFieldCounterShader;
	private SKRect _albumFieldBounds;
	private MediaBackdropPalette _albumFieldPalette;
	private bool _albumFieldBuilt;
	private SKPaint? _chromaTintPaint;
	private SKColorFilter? _chromaTintFilter;
	private float _chromaTintValue = float.NaN;

	private bool UpdateBackdropPalette(float deltaSeconds)
	{
		MediaPalette? source = _musicCardArtwork?.Palette;
		if (source is null)
		{
			_backdropPaletteInitialized = false;
			_backdropReveal = 0f;
			return false;
		}
		MediaBackdropTone tone = Theme.Chroma is not null
			? MediaBackdropTone.Chroma
			: (_lightSurface ? MediaBackdropTone.Light : MediaBackdropTone.Dark);
		MediaBackdropPalette target = MediaBackdropPalette.From(source.Value, tone);
		if (!_backdropPaletteInitialized || ReduceMotion)
		{
			bool first = !_backdropPaletteInitialized;
			_backdropPalette = target;
			_backdropTarget = target;
			_backdropTone = tone;
			_backdropPaletteInitialized = true;
			if (ReduceMotion)
			{
				_backdropReveal = 1f;
				return false;
			}
			if (first)
			{
				_backdropReveal = 0f;
			}
			return _backdropReveal < 0.999f;
		}
		if (tone != _backdropTone)
		{
			_backdropPalette = target;
			_backdropTarget = target;
			_backdropTone = tone;
			return _backdropReveal < 0.999f;
		}
		_backdropTarget = target;
		_backdropReveal += (1f - _backdropReveal) * (1f - MathF.Exp(-deltaSeconds * 7f));
		if (_backdropReveal >= 0.995f)
		{
			_backdropReveal = 1f;
		}
		float amount = 1f - MathF.Exp(-deltaSeconds * 8.5f);
		_backdropPalette = MediaBackdropPalette.Lerp(_backdropPalette, _backdropTarget, amount);
		bool moving = _backdropReveal < 1f;
		if (_backdropPalette.MaxDifference(_backdropTarget) <= 0.0015f)
		{
			_backdropPalette = _backdropTarget;
		}
		else
		{
			moving = true;
		}
		return moving;
	}

	private void DrawAlbumBackdrop(SKCanvas canvas, SKRect bounds, CardPanelController controller, bool showMedia, bool showIdleFace = false)
	{
		if (_musicCardArtwork == null || !_backdropPaletteInitialized)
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
		float opacity = visibility * _albumBackgroundAmount * _backdropReveal;
		if (opacity <= 0.003f)
		{
			return;
		}
		if (Theme.Chroma is not null)
		{
			DrawChromaAlbumTint(canvas, bounds, controller, MathF.Min(1f, (expanded + compact) * 8f) * _albumBackgroundAmount * _backdropReveal);
			return;
		}
		float flare = GetNotchFlare(controller);
		SKRect overlayBounds = IsSideDocked()
			? SKRect.Inflate(bounds, flare + 6f, flare + 2f)
			: new SKRect(bounds.Left - flare - 2f, bounds.Top - 6f, bounds.Right + flare + 2f, bounds.Bottom);
		EnsureAlbumFieldShaders(bounds, controller);
		canvas.Save();
		_whiteOverlayPaint.BlendMode = SKBlendMode.SrcOver;
		_whiteOverlayPaint.Color = SKColors.White.WithAlpha((byte)(255f * opacity));
		_whiteOverlayPaint.Shader = _albumFieldBaseShader;
		canvas.DrawRect(overlayBounds, _whiteOverlayPaint);
		if (_albumFieldKeyShader is not null)
		{
			_whiteOverlayPaint.Shader = _albumFieldKeyShader;
			canvas.DrawRect(overlayBounds, _whiteOverlayPaint);
		}
		if (_albumFieldCounterShader is not null)
		{
			_whiteOverlayPaint.Shader = _albumFieldCounterShader;
			canvas.DrawRect(overlayBounds, _whiteOverlayPaint);
		}
		_whiteOverlayPaint.Shader = null;
		if (_lightSurface)
		{
			_whiteOverlayPaint.Color = SKColors.White.WithAlpha((byte)(26f * opacity));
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
				_whiteOverlayPaint.Color = SKColors.Black.WithAlpha((byte)(44f * compactWeight * opacity));
				canvas.DrawRect(overlayBounds, _whiteOverlayPaint);
			}
		}
		_whiteOverlayPaint.BlendMode = SKBlendMode.SrcOver;
		canvas.Restore();
	}

	private void EnsureAlbumFieldShaders(SKRect bounds, CardPanelController controller)
	{
		if (_albumFieldBuilt && _albumFieldBounds == bounds && _albumFieldPalette == _backdropPalette)
		{
			return;
		}
		DisposeAlbumFieldShaders();
		MediaBackdropPalette palette = _backdropPalette;
		SKColor[] baseColors =
		[
			ToBackdropColor(palette.Depth.Mix(palette.Primary, 0.16f)),
			ToBackdropColor(palette.Depth.Mix(palette.Primary, 0.62f)),
			ToBackdropColor(palette.Primary.Mix(palette.Secondary, 0.35f).Mix(palette.Depth, 0.22f)),
			ToBackdropColor(palette.Depth.Mix(palette.Secondary, 0.58f)),
			ToBackdropColor(palette.Depth.Mix(palette.Secondary, 0.14f))
		];
		float[] basePositions = [0f, 0.24f, 0.5f, 0.76f, 1f];
		_albumFieldBaseShader = SKShader.CreateLinearGradient(
			new SKPoint(bounds.Left, bounds.Top),
			new SKPoint(bounds.Right, bounds.Bottom),
			baseColors, basePositions, SKShaderTileMode.Clamp);

		if (_backdropTone != MediaBackdropTone.Chroma)
		{
			bool light = _backdropTone == MediaBackdropTone.Light;
			SKRect cover = GetAlbumArtworkBounds(bounds, controller);
			SKPoint keyCenter = cover.IsEmpty
				? new SKPoint(bounds.Left + bounds.Width * 0.18f, bounds.Top + bounds.Height * 0.42f)
				: new SKPoint(cover.MidX, cover.MidY);
			float keyRadius = MathF.Max(bounds.Width * 0.56f, cover.Width * 2.4f);
			SKColor keyCore = ToBackdropColor(palette.Primary.Mix(palette.Highlight, 0.34f), light ? (byte)88 : (byte)138);
			SKColor keyMiddle = ToBackdropColor(palette.Primary.Mix(palette.Highlight, 0.16f), light ? (byte)32 : (byte)50);
			SKColor keyEdge = ToBackdropColor(palette.Highlight, 0);
			_albumFieldKeyShader = SKShader.CreateRadialGradient(
				keyCenter, keyRadius, [keyCore, keyMiddle, keyEdge], [0f, 0.43f, 1f], SKShaderTileMode.Clamp);

			SKPoint counterCenter = new(
				bounds.Left + bounds.Width * 0.86f,
				bounds.Top + bounds.Height * 0.7f);
			float counterRadius = MathF.Max(bounds.Width * 0.44f, bounds.Height * 0.62f);
			SKColor counterCore = ToBackdropColor(palette.Secondary.Mix(palette.Highlight, 0.24f), light ? (byte)72 : (byte)104);
			SKColor counterMiddle = ToBackdropColor(palette.Secondary.Mix(palette.Highlight, 0.1f), light ? (byte)28 : (byte)44);
			SKColor counterEdge = ToBackdropColor(palette.Secondary, 0);
			_albumFieldCounterShader = SKShader.CreateRadialGradient(
				counterCenter, counterRadius, [counterCore, counterMiddle, counterEdge], [0f, 0.45f, 1f], SKShaderTileMode.Clamp);
		}

		_albumFieldBounds = bounds;
		_albumFieldPalette = palette;
		_albumFieldBuilt = true;
	}

	private void DisposeAlbumFieldShaders()
	{
		_albumFieldBaseShader?.Dispose();
		_albumFieldBaseShader = null;
		_albumFieldKeyShader?.Dispose();
		_albumFieldKeyShader = null;
		_albumFieldCounterShader?.Dispose();
		_albumFieldCounterShader = null;
		_albumFieldBuilt = false;
	}

	private static SKColor ToBackdropColor(OkLabColor color, byte alpha = 255)
	{
		RgbColor rgb = color.ToRgb();
		return new SKColor(rgb.R, rgb.G, rgb.B, alpha);
	}

	private void DrawChromaAlbumTint(SKCanvas canvas, SKRect bounds, CardPanelController controller, float opacity)
	{
		if (opacity <= 0.003f || !_backdropPaletteInitialized)
		{
			return;
		}
		EnsureAlbumFieldShaders(bounds, controller);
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
		_chromaTintPaint.Shader = _albumFieldBaseShader;
		var destination = SKRect.Inflate(bounds, bounds.Width * 0.12f + 40f, 40f);
		canvas.DrawRect(destination, _chromaTintPaint);
		_chromaTintPaint.Shader = null;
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
			[new SKColor(0, 0, 0, 14), new SKColor(0, 0, 0, 46), new SKColor(0, 0, 0, 84)],
			[0f, 0.36f, 1f], SKShaderTileMode.Clamp);
		_albumBottomGradient = SKShader.CreateLinearGradient(
			new SKPoint(0f, bounds.Bottom), new SKPoint(0f, AlbumFadeTop(bounds)),
			[new SKColor(0, 0, 0, 92), new SKColor(0, 0, 0, 0)], SKShaderTileMode.Clamp);
		_albumGradientBounds = bounds;
	}

	private void DisposeAlbumBackdropResources()
	{
		_whiteOverlayPaint.Dispose();
		_albumHorizontalGradient?.Dispose();
		_albumBottomGradient?.Dispose();
		DisposeAlbumFieldShaders();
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
		_agentRimShader?.Dispose();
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
