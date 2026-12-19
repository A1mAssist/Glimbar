using System;
using System.Collections.Generic;
using Glimbar.App;
using Glimbar.Core.Common;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Rendering;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Widgets;

internal sealed partial class LyricsDrawerWidget
{
	private void ClearBackdrop()
	{
		_backdrop?.Dispose();
		_backdrop = null;
	}

	private static ArtPalette BuildPalette(SKImage image)
	{
		try
		{
			using SKBitmap bitmap = new SKBitmap(24, 24, SKColorType.Rgba8888, SKAlphaType.Premul);
			using (SKCanvas canvas = new SKCanvas(bitmap))
			{
				canvas.DrawImage(image, new SKRect(0f, 0f, 24f, 24f), new SKSamplingOptions(SKFilterMode.Linear));
			}
			RgbColor[] colors = new RgbColor[576];
			for (int y = 0; y < 24; y++)
			{
				for (int x = 0; x < 24; x++)
				{
					SKColor pixel = bitmap.GetPixel(x, y);
					colors[y * 24 + x] = new RgbColor(pixel.Red, pixel.Green, pixel.Blue);
				}
			}
			return ArtPalette.FromColors(colors);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Lyrics palette: " + exception.Message);
			return ArtPalette.Default;
		}
	}

	private static SKColor ToSKColor(RgbColor color)
	{
		return new SKColor(color.R, color.G, color.B);
	}

	private SKImage? GetBackdrop(int width, int height)
	{
		if (_backdrop != null || _artwork == null || width <= 0 || height <= 0)
		{
			return _backdrop;
		}
		try
		{
			SKImageInfo info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
			using SKSurface surface = SKSurface.Create(info);
			SKCanvas canvas = surface.Canvas;
			canvas.Clear(_topColor);
			float zoom = Math.Max((float)width / (float)_artwork.Width, (float)height / (float)_artwork.Height) * 1.25f;
			float scaledWidth = (float)_artwork.Width * zoom;
			float scaledHeight = (float)_artwork.Height * zoom;
			using SKImageFilter imageFilter = SKImageFilter.CreateBlur((float)width / 7f, (float)width / 7f);
			using SKPaint imagePaint = new SKPaint
			{
				ImageFilter = imageFilter,
				IsAntialias = true
			};
			canvas.DrawImage(_artwork, SKRect.Create(((float)width - scaledWidth) / 2f, ((float)height - scaledHeight) / 2f, scaledWidth, scaledHeight), new SKSamplingOptions(SKFilterMode.Linear), imagePaint);
			using SKShader shader = SKShader.CreateLinearGradient(new SKPoint(0f, 0f), new SKPoint(0f, height), new SKColor[3]
			{
				_topColor.WithAlpha(176),
				_topColor.WithAlpha(216),
				_topColor.WithAlpha(242)
			}, new float[3] { 0f, 0.55f, 1f }, SKShaderTileMode.Clamp);
			using SKPaint gradientPaint = new SKPaint
			{
				Shader = shader
			};
			canvas.DrawRect(info.Rect, gradientPaint);
			_backdrop = surface.Snapshot();
		}
		catch (Exception exception)
		{
			AppLogger.Log("Lyrics backdrop: " + exception.Message);
		}
		return _backdrop;
	}

	protected override void Draw(SKCanvas canvas)
	{
		LyricsDrawerFrame frame = ComputeFrame();
		float scale = frame.Scale;
		LyricsView view = _getLyricsView();
		_lastView = view;
		double nowSeconds = _clock.Elapsed.TotalSeconds;
		canvas.Clear(SKColors.Transparent);
		SKColor background = ToSKColor(_palette.Background);
		SKColor accent = ToSKColor(_palette.Accent);
		_topColor = BlendColor(_topColor, background, 0.12f);
		_accentColor = BlendColor(_accentColor, accent, 0.12f);
		_isTimed = !ColorsClose(_topColor, background) || !ColorsClose(_accentColor, accent);
		_nextAdvanceAtSeconds = nowSeconds + (view.Media.IsPlaying ? PlayingRefreshIntervalSeconds : PausedRefreshIntervalSeconds);
		float radius = 22f * scale;
		using SKRoundRect rect = new SKRoundRect(frame.Card, radius);
		canvas.Save();
		canvas.ClipRoundRect(rect, SKClipOperation.Intersect, antialias: true);
		_surfacePaint.Color = _topColor;
		canvas.DrawRect(frame.Card, _surfacePaint);
		SKImage? backdrop = GetBackdrop((int)frame.Card.Width, (int)frame.Card.Height);
		if (backdrop != null)
		{
			canvas.DrawImage(backdrop, 0f, 0f, SKSamplingOptions.Default, _imagePaint);
		}
		DrawHeader(canvas, frame, view);
		MediaSnapshot media = view.Media;
		if (!view.Enabled)
		{
			DrawEmptyState(canvas, frame, GlimbarLocalization.Translate("Lyrics are off"), GlimbarLocalization.Translate("Turn them on to see the words of whatever is playing. The title, artist, album and length go to LRCLIB (lrclib.net) to find them; nothing else."), true);
		}
		else if (!media.HasSession)
		{
			DrawEmptyState(canvas, frame, GlimbarLocalization.Translate("Nothing is playing"), GlimbarLocalization.Translate("Play a song and its lyrics show up here."), false);
		}
		else if (view.Lyrics.Failed)
		{
			DrawEmptyState(canvas, frame, GlimbarLocalization.Translate("Couldn't reach the lyrics library"), GlimbarLocalization.Translate("LRCLIB isn't answering right now. Trying again in a moment."), false);
		}
		else if (view.Lyrics.Pending || view.Lyrics.Key.Length == 0)
		{
			DrawEmptyState(canvas, frame, GlimbarLocalization.Translate("Finding the lyrics…"), "", false);
		}
		else
		{
			LyricSheet? lyricSheet = view.Lyrics.Sheet;
			if (lyricSheet is null || !LyricsDocumentParser.IsUsable(lyricSheet))
			{
				DrawEmptyState(canvas, frame, GlimbarLocalization.Translate("No lyrics for this song"), GlimbarLocalization.Translate("LRCLIB doesn't have this one yet."), false);
			}
			else
			{
				DrawLyrics(canvas, frame, lyricSheet, media, nowSeconds);
			}
		}
		DrawProgress(canvas, frame, media);
		canvas.Restore();
		if (_isTimed || nowSeconds < _scrollFreezeUntilSeconds)
		{
			_nextAdvanceAtSeconds = 0.0;
		}
		SetActiveRefresh(_nextAdvanceAtSeconds > 0.0 && !view.Media.IsPlaying);
		_strokePaint.StrokeWidth = 1f * scale;
		_strokePaint.Color = new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, 31);
		using SKRoundRect borderRect = new(SKRect.Inflate(frame.Card, -0.5f, -0.5f), radius - 0.5f);
		canvas.DrawRoundRect(borderRect, _strokePaint);
	}

	private void DrawHeader(SKCanvas canvas, LyricsDrawerFrame frame, LyricsView view)
	{
		float scale = frame.Scale;
		MediaSnapshot media = view.Media;
		using SKRoundRect artRect = new(frame.Art, 10f * scale);
		if (_artwork != null)
		{
			canvas.Save();
			canvas.ClipRoundRect(artRect, SKClipOperation.Intersect, antialias: true);
			ImagePainter.DrawCropped(canvas, _artwork, frame.Art, new SKSamplingOptions(SKFilterMode.Linear), _imagePaint);
			canvas.Restore();
		}
		else
		{
			_surfacePaint.Color = new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, 26);
			canvas.DrawRoundRect(artRect, _surfacePaint);
		}
		float textLeft = frame.Art.Right + 12f * scale;
		float textRight = frame.Close.Left - 10f * scale;
		SKFont titleFont = GetFont(BoldTypeface, 15f * scale);
		_textPaint.Color = new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, 242);
		_textShaper.DrawText(canvas, _textShaper.Ellipsize(media.HasSession ? media.Title : GlimbarLocalization.Translate("Lyrics"), titleFont, textRight - textLeft), textLeft, frame.Art.MidY - 3f * scale, SKTextAlign.Left, titleFont, _textPaint);
		SKFont artistFont = GetFont(RegularTypeface, 13f * scale);
		_textPaint.Color = new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, 153);
		_textShaper.DrawText(canvas, _textShaper.Ellipsize(media.Artist, artistFont, textRight - textLeft), textLeft, frame.Art.MidY + 15f * scale, SKTextAlign.Left, artistFont, _textPaint);
		if (_hoveredPart == LyricsDrawerPart.Close)
		{
			_surfacePaint.Color = new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, 38);
			canvas.DrawCircle(frame.Close.MidX, frame.Close.MidY, frame.Close.Width / 2f, _surfacePaint);
		}
		_strokePaint.StrokeWidth = 1.6f * scale;
		_strokePaint.Color = new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, 204);
		float closeRadius = 4.5f * scale;
		canvas.DrawLine(frame.Close.MidX - closeRadius, frame.Close.MidY - closeRadius, frame.Close.MidX + closeRadius, frame.Close.MidY + closeRadius, _strokePaint);
		canvas.DrawLine(frame.Close.MidX + closeRadius, frame.Close.MidY - closeRadius, frame.Close.MidX - closeRadius, frame.Close.MidY + closeRadius, _strokePaint);
	}

	private void DrawEmptyState(SKCanvas canvas, LyricsDrawerFrame frame, string title, string subtitle, bool showTurnOnButton)
	{
		float scale = frame.Scale;
		using SKFont titleFont = new SKFont(BoldTypeface, 17f * scale);
		using SKFont subtitleFont = new SKFont(RegularTypeface, 13f * scale);
		_textPaint.Color = new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, 230);
		_textShaper.DrawText(canvas, title, frame.Body.MidX, frame.Body.MidY - 10f * scale, SKTextAlign.Center, titleFont, _textPaint);
		var lines = WrapLines(subtitle, subtitleFont, frame.Body.Width - 20f * scale);
		if (subtitle.Length > 0)
		{
			_textPaint.Color = new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, 153);
			float baseline = frame.Body.MidY + 14f * scale;
			foreach (string text in lines)
			{
				_textShaper.DrawText(canvas, text, frame.Body.MidX, baseline, SKTextAlign.Center, subtitleFont, _textPaint);
				baseline += 18f * scale;
			}
		}
		if (!showTurnOnButton)
		{
			return;
		}
		SKRect button = frame.TurnOn;
		button.Offset(0f, Math.Max(0, lines.Length - 2) * 18f * scale);
		_surfacePaint.Color = ((_hoveredPart == LyricsDrawerPart.TurnOn) ? _accentColor : _accentColor.WithAlpha(224));
		using SKRoundRect buttonRect = new(button, button.Height / 2f);
		canvas.DrawRoundRect(buttonRect, _surfacePaint);
		_textPaint.Color = ((GetBrightness(_accentColor) > 0.6f) ? new SKColor(16, 16, 18) : SKColors.White);
		using SKFont buttonFont = new SKFont(BoldTypeface, 13f * scale);
		_textShaper.DrawText(canvas, GlimbarLocalization.Translate("Turn on lyrics"), button.MidX, button.MidY + 4.5f * scale, SKTextAlign.Center, buttonFont, _textPaint);
		_turnOnButtonBounds = button;
	}

	private void DrawLyrics(SKCanvas canvas, LyricsDrawerFrame frame, LyricSheet sheet, MediaSnapshot media, double nowSeconds)
	{
		float scale = frame.Scale;
		List<LyricsLinePlacement> placements = BuildLinePlacements(sheet, frame.Body.Width, scale);
		if (placements.Count == 0)
		{
			return;
		}
		TimeSpan position = media.Timeline.GetPosition(DateTimeOffset.Now);
		int currentIndex = Math.Max(0, LyricsDocumentParser.GetLineIndex(sheet, position, media.Timeline.HasDuration ? media.Timeline.Duration : TimeSpan.Zero));
		double rate = media.Timeline.Rate;
		if (sheet.Synced)
		{
			int nextIndex = sheet.FindLineIndex(position) + 1;
			if (media.IsPlaying && rate > 0.0 && nextIndex < sheet.Lines.Count)
			{
				_nextAdvanceAtSeconds = Math.Min(_nextAdvanceAtSeconds, nowSeconds + Math.Max(0.0, (sheet.Lines[nextIndex].At - position).TotalSeconds / rate));
			}
		}
		else if (media.IsPlaying)
		{
			_nextAdvanceAtSeconds = Math.Min(_nextAdvanceAtSeconds, nowSeconds + 1.0);
		}
		float listTop = frame.Body.Top + frame.Body.Height * 0.4f;
		float targetOffset = placements[currentIndex].Top + placements[currentIndex].Height / 2f;
		if (!sheet.Synced)
		{
			_lastScrollOffset = targetOffset;
			targetOffset = ClampedDelta.Apply(_lastScrollOffset, _scrollTarget, placements[placements.Count - 1].Top + placements[placements.Count - 1].Height);
		}
		if (float.IsNaN(_scrollOffset))
		{
			_scrollOffset = targetOffset;
		}
		if (sheet.Synced && nowSeconds < _scrollFreezeUntilSeconds)
		{
			targetOffset = _frozenScrollOffset;
		}
		_scrollOffset += (targetOffset - _scrollOffset) * 0.16f;
		if (Math.Abs(targetOffset - _scrollOffset) > 0.5f)
		{
			_isTimed = true;
		}
		SKRect clip = frame.Body;
		if (!sheet.Synced)
		{
			clip.Top = DrawUntimedHint(canvas, clip, scale);
		}
		canvas.Save();
		canvas.ClipRect(clip);
		foreach (LyricsLinePlacement placement in placements)
		{
			float lineTop = listTop + placement.Top - _scrollOffset;
			if (lineTop + placement.Height < clip.Top - 40f * scale || lineTop > clip.Bottom + 40f * scale)
			{
				continue;
			}
			int distance = Math.Abs(placement.Index - currentIndex);
			bool isCurrent = sheet.Synced && placement.Index == currentIndex;
			float edgeFade = Math.Clamp(Math.Min(lineTop + placement.Height - clip.Top, clip.Bottom - lineTop) / (60f * scale), 0f, 1f);
			float opacity;
			if (sheet.Synced)
			{
				opacity = (isCurrent ? 1f : MathF.Max(0.16f, 0.5f - (float)distance * 0.1f));
			}
			else
			{
				opacity = 0.85f;
			}
			if (placement.Index == _hoveredLineIndex && !isCurrent)
			{
				opacity = MathF.Min(1f, opacity + 0.25f);
			}
			opacity *= edgeFade;
			if (opacity <= 0.01f)
			{
				continue;
			}
			SKFont font = GetFont(placement.Face, _lyricFontSize * scale * (isCurrent ? 1f : 0.92f));
			_textPaint.Color = (isCurrent ? BlendColor(SKColors.White, _accentColor, 0.25f) : SKColors.White).WithAlpha((byte)(255f * opacity));
			float baseline = lineTop + _lineHeight * scale * 0.72f;
			foreach (string text in placement.Rows)
			{
				if (BidiTextSegmenter.ContainsRightToLeft(text))
				{
					_textShaper.DrawText(canvas, text, frame.Body.Right, baseline, SKTextAlign.Right, font, _textPaint);
				}
				else
				{
					_textShaper.DrawText(canvas, text, frame.Body.Left, baseline, SKTextAlign.Left, font, _textPaint);
				}
				baseline += _lineHeight * scale;
			}
		}
		canvas.Restore();
		_listTop = listTop;
	}

	private float DrawUntimedHint(SKCanvas canvas, SKRect bounds, float scale)
	{
		SKFont font = GetFont(RegularTypeface, 12f * scale);
		_textPaint.Color = new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, 153);
		float baseline = bounds.Top + 14f * scale;
		string[] lines = WrapLines(GlimbarLocalization.Translate("Not timed to the song. Scroll to follow along."), font, bounds.Width);
		foreach (string text in lines)
		{
			_textShaper.DrawText(canvas, text, bounds.MidX, baseline, SKTextAlign.Center, font, _textPaint);
			baseline += 16f * scale;
		}
		return baseline - 4f * scale;
	}

	private void DrawProgress(SKCanvas canvas, LyricsDrawerFrame frame, MediaSnapshot media)
	{
		if (media.HasSession && media.Timeline.HasDuration)
		{
			float progress = (float)media.Timeline.GetProgress(DateTimeOffset.Now);
			_surfacePaint.Color = new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, 38);
			using SKRoundRect trackRect = new(frame.Bar, frame.Bar.Height / 2f);
			canvas.DrawRoundRect(trackRect, _surfacePaint);
			SKRect filledBar = new SKRect(frame.Bar.Left, frame.Bar.Top, frame.Bar.Left + frame.Bar.Width * progress, frame.Bar.Bottom);
			_surfacePaint.Color = _accentColor;
			using SKRoundRect filledRect = new(filledBar, frame.Bar.Height / 2f);
			canvas.DrawRoundRect(filledRect, _surfacePaint);
		}
	}

	private static SKColor BlendColor(SKColor from, SKColor targetColor, float amount)
	{
		return new SKColor((byte)((float)(int)from.Red + (float)(targetColor.Red - from.Red) * amount), (byte)((float)(int)from.Green + (float)(targetColor.Green - from.Green) * amount), (byte)((float)(int)from.Blue + (float)(targetColor.Blue - from.Blue) * amount), (byte)((float)(int)from.Alpha + (float)(targetColor.Alpha - from.Alpha) * amount));
	}

	private static bool ColorsClose(SKColor left, SKColor right)
	{
		if (Math.Abs(left.Red - right.Red) <= 8 && Math.Abs(left.Green - right.Green) <= 8 && Math.Abs(left.Blue - right.Blue) <= 8)
		{
			return Math.Abs(left.Alpha - right.Alpha) <= 8;
		}
		return false;
	}

	private static float GetBrightness(SKColor color)
	{
		return (float)(int)Math.Max(color.Red, Math.Max(color.Green, color.Blue)) / 255f;
	}
}
