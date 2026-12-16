using System;
using Glimbar.Windowing;
using Glimbar.Scene;
using SkiaSharp;
using Glimbar.Services.Integrations;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private SKPathBuilder? _bluetoothIconBuilder;

	private void DrawMediaVolumeControls(SKCanvas canvas, SKRect bounds, MediaSnapshot media, float opacity, SKPoint? pointer)
	{
		MusicVolume musicVolume = MusicVolume;
		bool showLyrics = media.HasSession && (HasLyrics || IsLyricsDrawerOpen);
		float centerY = bounds.Top + 153f - 4f;
		float width = (showLyrics ? (24f + (musicVolume.Available ? 10f : 0f)) : 0f) + (musicVolume.Available ? 108f : 0f);
		if (width <= 0f)
		{
			return;
		}
		float left = bounds.MidX - width / 2f;
		if (showLyrics)
		{
			SKRect lyricsButton = SKRect.Create(left, centerY - 11f, 24f, 22f);
			float lyricsHover = GetHitAlpha(IslandHit.Lyrics, IsPointInRect(pointer, lyricsButton));
			_fillPaint.Color = (IsLyricsDrawerOpen ? GetAccentColor().WithAlpha((byte)(56f * opacity)) : GetContrastColor().WithAlpha((byte)(46f * lyricsHover * opacity)));
			if (IsLyricsDrawerOpen || lyricsHover > 0.003f)
			{
				DrawRoundRect(canvas, lyricsButton, ScaleByPanelFactor(7f), _fillPaint);
			}
			DrawLyricsIcon(canvas, lyricsButton.MidX, lyricsButton.MidY + 0.5f, opacity);
			RegisterHit(IslandHit.Lyrics, SKRect.Inflate(lyricsButton, 2f, 2f));
			left = lyricsButton.Right + 10f;
		}
		if (!musicVolume.Available)
		{
			return;
		}
		SKRect muteButton = SKRect.Create(left, centerY - 9f, 18f, 18f);
		SKRect slider = new SKRect(left + 24f, centerY - 7f, left + 108f, centerY + 7f);
		float level = (musicVolume.Muted ? 0f : Math.Clamp(musicVolume.Level, 0f, 1f));
		float muteHover = GetHitAlpha(IslandHit.MusicMute, IsPointInRect(pointer, SKRect.Inflate(muteButton, 3f, 2f)));
		GlimbarIcon volumeIcon;
		if (level <= 0.001f)
		{
			volumeIcon = GlimbarIcon.VolumeX;
		}
		else
		{
			volumeIcon = ((level > 0.5f) ? GlimbarIcon.Volume : GlimbarIcon.Volume1);
		}
		IconPainter.DrawCenteredIcon(canvas, volumeIcon, muteButton.MidX, muteButton.MidY, 15f, GetForegroundColor().WithAlpha((byte)((176f + 79f * muteHover) * opacity)));
		RegisterHit(IslandHit.MusicMute, SKRect.Inflate(muteButton, 3f, 2f));
		SKRect sliderHit = new SKRect(slider.Left - 7f, centerY - 9f, slider.Right + 7f, centerY + 9f);
		bool dragging = PressedHit.Kind == IslandHit.MusicVolume;
		float volumeHover = GetHitAlpha(IslandHit.MusicVolume, dragging || IsPointInRect(pointer, sliderHit));
		float thickness = 3f + 3f * volumeHover;
		SKRect track = new SKRect(slider.Left, centerY - thickness / 2f, slider.Right, centerY + thickness / 2f);
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)(38f * opacity));
		DrawRoundRect(canvas, track, thickness / 2f, _fillPaint);
		if (level > 0f)
		{
			_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
			DrawRoundRect(canvas, new SKRect(track.Left, track.Top, track.Left + MathF.Max(thickness, track.Width * level), track.Bottom), thickness / 2f, _fillPaint);
		}
		RegisterHit(IslandHit.MusicVolume, sliderHit);
		bool showLabel = dragging || musicVolume.ShownUntil > _animationClock;
		float labelOpacity = GetHitAlpha(IslandHit.None, showLabel);
		if (labelOpacity > 0.01f)
		{
			string levelLabel = musicVolume.Muted
				? GlimbarLocalization.Translate("Muted")
				: $"{(int)MathF.Round(musicVolume.Level * 100f)}%";
			_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * labelOpacity * opacity));
			float labelWidth = bounds.Right - 22f - MeasureTextWidth(_monoCaptionFont, "-00:00") - 8f - (slider.Right + 8f);
			DrawText(canvas, EllipsizeText(levelLabel, _monoCaptionFont, MathF.Max(24f, labelWidth)), slider.Right + 8f, centerY + 4f, SKTextAlign.Left, _monoCaptionFont, _textPaint);
		}
		if (showLabel)
		{
			RequestAnimationFrame("DrawMusicVolume");
		}
	}

	private void DrawSeekTooltip(SKCanvas canvas, string text, float x, float y, float opacity)
	{
		float width = MeasureTextWidth(_monoCaptionFont, text) + 12f;
		SKRect rect = new SKRect(x - width / 2f, y - 17f, x + width / 2f, y);
		_fillPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		float radius = ScaleByPanelFactor(6f);
		canvas.DrawRoundRect(rect, radius, radius, _fillPaint);
		_textPaint.Color = GetInvertedForegroundColor().WithAlpha((byte)(255f * opacity));
		DrawText(canvas, text, rect.MidX, rect.Bottom - 5f, SKTextAlign.Center, _monoCaptionFont, _textPaint);
	}

	private void DrawLyricsIcon(SKCanvas canvas, float x, float y, float opacity)
	{
		SKColor color = (IsLyricsDrawerOpen ? GetAccentColor() : GetForegroundColor()).WithAlpha((byte)((IsLyricsDrawerOpen ? 255 : 192) * opacity));
		SKRect rect = SKRect.Create(x - 7f, y - 6f, 14f, 10f);
		_hairlineStrokePaint.StrokeWidth = 1.4f;
		_hairlineStrokePaint.Color = color;
		canvas.DrawRoundRect(rect, 3f, 3f, _hairlineStrokePaint);
		canvas.DrawLine(x - 3f, rect.Bottom, x - 5f, rect.Bottom + 3f, _hairlineStrokePaint);
		canvas.DrawLine(x - 4f, y - 2.6f, x + 4f, y - 2.6f, _hairlineStrokePaint);
		canvas.DrawLine(x - 4f, y + 0.6f, x + 1.5f, y + 0.6f, _hairlineStrokePaint);
	}

	private void DrawBluetoothIcon(SKCanvas canvas, float x, float y, float scale, SKColor color)
	{
		_hairlineStrokePaint.StrokeWidth = 1.6f;
		_hairlineStrokePaint.Color = color;
		var builder = _bluetoothIconBuilder ??= new SKPathBuilder();
		builder.Reset();
		builder.MoveTo(x - 4f * scale, y - 4.5f * scale);
		builder.LineTo(x + 4f * scale, y + 4f * scale);
		builder.LineTo(x, y + 8f * scale);
		builder.LineTo(x, y - 8f * scale);
		builder.LineTo(x + 4f * scale, y - 4f * scale);
		builder.LineTo(x - 4f * scale, y + 4.5f * scale);
		using SKPath path = builder.Detach();
		canvas.DrawPath(path, _hairlineStrokePaint);
	}
}
