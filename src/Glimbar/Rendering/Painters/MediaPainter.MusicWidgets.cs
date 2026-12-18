using System;
using System.Diagnostics.CodeAnalysis;
using Glimbar.Windowing;
using Glimbar.Core.Widgets;
using Glimbar.Scene;
using SkiaSharp;
using Glimbar.Services.Integrations;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Rendering.Painters;

internal sealed partial class MediaPainter
{
	private MediaSnapshot _mediaSnapshot = MediaSnapshot.Empty;
	private SKImage? _widgetArtwork;
	private float _recordAngle;
	private SKFont? _mediaTitleFont;
	private SKFont? _mediaCaptionFont;
	private static readonly float[] MusicOverlayGradientStops = [0f, 1f];
	private readonly SKColor[] _musicGradientColors = new SKColor[2];
	private SKPaint? _recordSheen;
	private SKPaint? _musicGradientPaint;
	private SKShader? _musicCoverShader;
	private (SKRect Bounds, float Opacity, SKColor Accent) _musicCoverShaderKey;
	private SKShader? _musicOverlayShader;
	private (SKRect Bounds, float Opacity, bool Compact) _musicOverlayShaderKey;
	private (SKPoint Center, float Opacity) _recordSheenKey;
	private SKPath? _recordLabel;
	private float _recordLabelRadius;

	internal SKFont? MediaTitleFont
	{
		get => _mediaTitleFont;
		set => _mediaTitleFont = value;
	}

	internal SKFont? MediaCaptionFont
	{
		get => _mediaCaptionFont;
		set => _mediaCaptionFont = value;
	}

	internal static SKSize? GetMusicWidgetSize(WidgetTiles tile)
	{
		return tile switch
		{
			WidgetTiles.MusicCover => (SKSize?)new SKSize(196f, 196f),
			WidgetTiles.MusicRecord => new SKSize(300f, 128f),
			_ => null,
		};
	}

	[MemberNotNull(nameof(_mediaTitleFont), nameof(_mediaCaptionFont))]
	private void EnsureMusicWidgetFonts()
	{
		if (_mediaTitleFont == null)
		{
			_mediaTitleFont = new SKFont(FontCatalog.GetTypefaceForCurrentLanguage(SKFontStyleWeight.SemiBold) ?? SKTypeface.Default, 14.5f)
			{
				Subpixel = true
			};
		}
		if (_mediaCaptionFont == null)
		{
			_mediaCaptionFont = new SKFont(FontCatalog.GetTypefaceForCurrentLanguage(SKFontStyleWeight.Normal) ?? SKTypeface.Default, 11.5f)
			{
				Subpixel = true
			};
		}
	}

	private void DrawPlaybackControls(SKCanvas canvas, float x, float y, float gap, float size, MediaSnapshot media, SKColor color, float opacity)
	{
		SKColor disabled = color.WithAlpha((byte)((float)(int)color.Alpha * 0.4f));
		SKRect playPause = SKRect.Create(x - 16f, y - 16f, 32f, 32f);
		SKRect previous = SKRect.Create(x - gap - 14f, y - 14f, 28f, 28f);
		SKRect next = SKRect.Create(x + gap - 14f, y - 14f, 28f, 28f);
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.SkipBack, previous.MidX, previous.MidY, size * 0.8f, media.CanSkipPrevious ? color : disabled);
		IconPainter.DrawCenteredIcon(canvas, media.IsPlaying ? GlimbarIcon.Pause : GlimbarIcon.Play, playPause.MidX, playPause.MidY, size, color);
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.SkipForward, next.MidX, next.MidY, size * 0.8f, media.CanSkipNext ? color : disabled);
		if (!(opacity < 0.5f))
		{
			if (media.CanSkipPrevious)
			{
				RegisterHit(IslandHit.Previous, previous);
			}
			RegisterHit(IslandHit.PlayPause, playPause);
			if (media.CanSkipNext)
			{
				RegisterHit(IslandHit.Next, next);
			}
		}
	}

	private void DrawEmptyMusicWidget(SKCanvas canvas, SKRect bounds, float opacity)
	{
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Music, bounds.MidX, bounds.MidY - 10f, 22f, GetMutedTextColor(128, opacity));
		_textPaint.Color = GetMutedTextColor(153, opacity);
		DrawText(canvas, EllipsizeText(GlimbarLocalization.Translate("Nothing playing"), _captionFont, bounds.Width - 24f), bounds.MidX, bounds.MidY + 18f, SKTextAlign.Center, _captionFont, _textPaint);
	}

	internal void DrawCoverWidget(SKCanvas canvas, SKRect bounds, float opacity)
	{
		MediaSnapshot media = _mediaSnapshot;
		if (!media.HasSession)
		{
			DrawEmptyMusicWidget(canvas, bounds, opacity);
			return;
		}
		EnsureMusicWidgetFonts();
		canvas.Save();
		ClipRoundRect(canvas, bounds, ScaleByPanelFactor(16f));
		SKImage? artwork = _widgetArtwork;
		if (artwork != null)
		{
			canvas.DrawImage(artwork, GetAspectFillRect(artwork, bounds), MipmapSampling, GetSolidPaintForColor(SKColors.White.WithAlpha((byte)(255f * opacity))));
		}
		else
		{
			SKColor accent = GetAccentColor();
			_musicGradientPaint ??= new SKPaint();
			if (_musicCoverShader is null || _musicCoverShaderKey != (bounds, opacity, accent))
			{
				_musicGradientColors[0] = accent.WithAlpha((byte)(112f * opacity));
				_musicGradientColors[1] = new SKColor(16, 16, 20, (byte)(240f * opacity));
				SKShader shader = SKShader.CreateLinearGradient(new SKPoint(bounds.Left, bounds.Top), new SKPoint(bounds.Right, bounds.Bottom),
					_musicGradientColors, SKShaderTileMode.Clamp);
				_musicGradientPaint.Shader = shader;
				_musicCoverShader?.Dispose();
				_musicCoverShader = shader;
				_musicCoverShaderKey = (bounds, opacity, accent);
			}
			_musicGradientPaint.Shader = _musicCoverShader;
			canvas.DrawRect(bounds, _musicGradientPaint);
			_musicGradientPaint.Shader = null;
			if (bounds.Height >= 100f)
			{
				IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Music, bounds.MidX, bounds.Top + bounds.Height * 0.36f, 30f, SKColors.White.WithAlpha((byte)(128f * opacity)));
			}
		}
		bool compact = bounds.Height < 100f;
		float gradientTop = (compact ? bounds.Top : (bounds.Top + bounds.Height * 0.4f));
		_musicGradientPaint ??= new SKPaint();
		if (_musicOverlayShader is null || _musicOverlayShaderKey != (bounds, opacity, compact))
		{
			_musicGradientColors[0] = SKColors.Black.WithAlpha((byte)((float)(compact ? 112 : 0) * opacity));
			_musicGradientColors[1] = SKColors.Black.WithAlpha((byte)(216f * opacity));
			SKShader shader2 = SKShader.CreateLinearGradient(new SKPoint(0f, gradientTop), new SKPoint(0f, bounds.Bottom),
				_musicGradientColors, MusicOverlayGradientStops, SKShaderTileMode.Clamp);
			_musicGradientPaint.Shader = shader2;
			_musicOverlayShader?.Dispose();
			_musicOverlayShader = shader2;
			_musicOverlayShaderKey = (bounds, opacity, compact);
		}
		_musicGradientPaint.Shader = _musicOverlayShader;
		canvas.DrawRect(SKRect.Create(bounds.Left, gradientTop, bounds.Width, bounds.Bottom - gradientTop), _musicGradientPaint);
		_musicGradientPaint.Shader = null;
		canvas.Restore();
		float textLeft = bounds.Left + 14f;
		float textWidth = bounds.Width - 28f;
		MusicRows rows = global::Glimbar.Core.Widgets.Data.MusicRowsLayout.BuildExpanded(bounds.Height);
		float trackY = bounds.Top + rows.LineY;
		_textPaint.Color = SKColors.White.WithAlpha((byte)(184f * opacity));
		DrawText(canvas, EllipsizeText(media.Artist, _mediaCaptionFont, textWidth), textLeft, bounds.Top + rows.ArtistY, SKTextAlign.Left, _mediaCaptionFont, _textPaint);
		_textPaint.Color = SKColors.White.WithAlpha((byte)(255f * opacity));
		DrawText(canvas, EllipsizeText(media.Title, _mediaTitleFont, textWidth), textLeft, bounds.Top + rows.TitleY, SKTextAlign.Left, _mediaTitleFont, _textPaint);
		SKRect rect2 = SKRect.Create(textLeft, trackY - 1f, textWidth, 3f);
		_fillPaint.Color = SKColors.White.WithAlpha((byte)(64f * opacity));
		DrawRoundRect(canvas, rect2, 1.5f, _fillPaint);
		if (media.Timeline.HasDuration)
		{
			float progress = (float)Math.Clamp(media.Timeline.GetProgress(DateTimeOffset.Now), 0.0, 1.0);
			_fillPaint.Color = SKColors.White.WithAlpha((byte)(230f * opacity));
			DrawRoundRect(canvas, SKRect.Create(rect2.Left, rect2.Top, rect2.Width * progress, rect2.Height), 1.5f, _fillPaint);
		}
		DrawPlaybackControls(canvas, bounds.MidX, bounds.Top + rows.ButtonsY, rows.Gap, rows.Glyph, media, SKColors.White.WithAlpha((byte)(255f * opacity)), opacity);
	}

	internal void DrawRecordWidget(SKCanvas canvas, SKRect bounds, float opacity)
	{
		MediaSnapshot media = _mediaSnapshot;
		if (!media.HasSession)
		{
			DrawEmptyMusicWidget(canvas, bounds, opacity);
			return;
		}
		EnsureMusicWidgetFonts();
		float radius = Math.Min(bounds.Height - 16f, bounds.Width * 0.46f) / 2f;
		SKPoint center = new SKPoint(bounds.Left + 10f + radius, bounds.MidY);
		if (media.IsPlaying)
		{
			_recordAngle = (media.Timeline.HasDuration ? ((float)(media.Timeline.GetPosition(DateTimeOffset.Now).TotalSeconds * 200.0 % 360.0)) : ((float)(_animationClock * 200.0 % 360.0)));
		}
		DrawVinylRecord(canvas, center, radius, _recordAngle, opacity);
		float textLeft = center.X + radius + 14f;
		float textWidth = bounds.Right - 12f - textLeft;
		MusicRows rows = global::Glimbar.Core.Widgets.Data.MusicRowsLayout.BuildCompact(bounds.Height);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		DrawText(canvas, EllipsizeText(media.Title, _mediaTitleFont, textWidth), textLeft, bounds.Top + rows.TitleY, SKTextAlign.Left, _mediaTitleFont, _textPaint);
		_textPaint.Color = GetMutedTextColor(176, opacity);
		DrawText(canvas, EllipsizeText(media.Artist, _mediaCaptionFont, textWidth), textLeft, bounds.Top + rows.ArtistY, SKTextAlign.Left, _mediaCaptionFont, _textPaint);
		DrawPlaybackControls(canvas, textLeft + textWidth / 2f, bounds.Top + rows.ButtonsY, rows.Gap, rows.Glyph, media, GetForegroundColor().WithAlpha((byte)(255f * opacity)), opacity);
	}

	private void DrawVinylRecord(SKCanvas canvas, SKPoint center, float radius, float angle, float opacity)
	{
		_fillPaint.Color = new SKColor(14, 14, 16, (byte)(255f * opacity));
		canvas.DrawCircle(center, radius, _fillPaint);
		_hairlineStrokePaint.StrokeWidth = 0.6f;
		for (float grooveRadius = radius * 0.42f; grooveRadius < radius - 2f; grooveRadius += 2.6f)
		{
			_hairlineStrokePaint.Color = SKColors.White.WithAlpha((byte)((float)(16 + (int)(grooveRadius * 7f) % 9) * opacity));
			canvas.DrawCircle(center, grooveRadius, _hairlineStrokePaint);
		}
		float labelRadius = radius * 0.36f;
		canvas.Save();
		canvas.Translate(center.X, center.Y);
		canvas.RotateDegrees(angle);
		if (_recordLabel == null || _recordLabelRadius != labelRadius)
		{
			using var builder = new SKPathBuilder();
			builder.AddCircle(0f, 0f, labelRadius);
			_recordLabel?.Dispose();
			_recordLabel = builder.Detach();
			_recordLabelRadius = labelRadius;
		}
		canvas.ClipPath(_recordLabel, SKClipOperation.Intersect, antialias: true);
		{
			SKRect labelBounds = SKRect.Create(0f - labelRadius, 0f - labelRadius, labelRadius * 2f, labelRadius * 2f);
			SKImage? artwork = _widgetArtwork;
			if (artwork != null)
			{
				canvas.DrawImage(artwork, GetAspectFillRect(artwork, labelBounds), MipmapSampling, GetSolidPaintForColor(SKColors.White.WithAlpha((byte)(255f * opacity))));
			}
			else
			{
				_fillPaint.Color = GetAccentColor().WithAlpha((byte)(255f * opacity));
				canvas.DrawCircle(0f, 0f, labelRadius, _fillPaint);
				bool lightAccent = (GetAccentColor().Red * 299 + GetAccentColor().Green * 587 + GetAccentColor().Blue * 114) / 1000 > 160;
				_fillPaint.Color = (lightAccent ? new SKColor(24, 24, 28) : SKColors.White).WithAlpha((byte)(176f * opacity));
				canvas.DrawRect(SKRect.Create((0f - labelRadius) * 0.08f, (0f - labelRadius) * 0.85f, labelRadius * 0.16f, labelRadius * 0.5f), _fillPaint);
			}
		}
		canvas.Restore();
		_fillPaint.Color = new SKColor(14, 14, 16, (byte)(255f * opacity));
		canvas.DrawCircle(center, Math.Max(1.6f, radius * 0.04f), _fillPaint);
		if (_recordSheen == null || _recordSheenKey != (center, opacity))
		{
			var clear = SKColors.White.WithAlpha(0);
			using var shader = SKShader.CreateSweepGradient(center,
				[clear, SKColors.White.WithAlpha((byte)(34f * opacity)), clear,
				 clear, SKColors.White.WithAlpha((byte)(24f * opacity)), clear],
				[0f, 0.12f, 0.24f, 0.5f, 0.62f, 0.74f]);
			_recordSheen ??= new SKPaint { IsAntialias = true };
			_recordSheen.Shader = shader;
			_recordSheenKey = (center, opacity);
		}
		canvas.DrawCircle(center, radius, _recordSheen);
	}

	private void DisposeMusicWidgetResources()
	{
		_musicGradientPaint?.Dispose();
		_musicGradientPaint = null;
		_musicCoverShader?.Dispose();
		_musicCoverShader = null;
		_musicOverlayShader?.Dispose();
		_musicOverlayShader = null;
		_recordSheen?.Dispose();
		_recordSheen = null;
		_recordLabel?.Dispose();
		_recordLabel = null;
		_mediaTitleFont?.Dispose();
		_mediaTitleFont = null;
		_mediaCaptionFont?.Dispose();
		_mediaCaptionFont = null;
	}
}
