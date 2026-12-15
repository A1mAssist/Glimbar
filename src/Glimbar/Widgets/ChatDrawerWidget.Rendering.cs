using Glimbar.Core.Integrations;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Widgets;

internal sealed partial class ChatDrawerWidget
{
	private static SKTypeface SemiboldTypeface => FontCatalog.GetTypefaceForCurrentLanguage(SKFontStyleWeight.SemiBold) ?? _boldTypeface;

	private static SKPath PrepareIconPath(SKPath path)
	{
		path.FillType = SKPathFillType.EvenOdd;
		return path;
	}

	private ChatDrawerFrame ComputeFrame()
	{
		float scale = (float)GetDpiScale();
		float width = base.DrawerWindow?.Width ?? 0;
		float height = base.DrawerWindow?.Height ?? 0;
		SKRect header = new SKRect(0f, 0f, width, _headerHeight * scale);
		float closeSize = 24f * scale;
		SKRect close = SKRect.Create(width - 10f * scale - closeSize, (header.Height - closeSize) / 2f, closeSize, closeSize);
		SKRect messages = new SKRect(_headerPadding * scale, header.Bottom, width - _headerPadding * scale, height - 10f * scale);
		SKRect latest = SKRect.Create(width / 2f - 70f * scale, messages.Bottom - 34f * scale, 140f * scale, 26f * scale);
		return new ChatDrawerFrame(new SKRect(0f, 0f, width, height), header, close, messages, latest, scale);
	}

	protected override void Draw(SKCanvas canvas)
	{
		ChatDrawerFrame frame = ComputeFrame();
		TextLayoutEngine layout = GetTextLayout(frame.Scale);
		ChatView view = _getChatView();
		canvas.Clear(SKColors.Transparent);
		float radius = _appearance.CornerRadius * frame.Scale;
		_buttonPaint.Color = _appearance.Background.WithAlpha(_appearance.Opacity);
		canvas.DrawRoundRect(new SKRoundRect(frame.Card, radius), _buttonPaint);
		if (IsPointerOver && _appearance.SeeThrough)
		{
			_bodyPaint.StrokeWidth = 1f * frame.Scale;
			_bodyPaint.Color = new SKColor(byte.MaxValue, byte.MaxValue, byte.MaxValue, 64);
			canvas.DrawRoundRect(new SKRoundRect(SKRect.Inflate(frame.Card, -0.5f, -0.5f), radius), _bodyPaint);
		}
		float headerOpacity = ((!_appearance.SeeThrough || IsPointerOver) ? 1f : 0f);
		if (headerOpacity > 0f)
		{
			DrawHeader(canvas, frame, view, layout, headerOpacity);
		}
		canvas.Save();
		canvas.ClipRect(frame.Messages);
		DrawMessages(canvas, frame, view, layout);
		canvas.Restore();
		if (_scrollOffset > 0f)
		{
			DrawLatestButton(canvas, frame, layout);
		}
	}

	private void DrawHeader(SKCanvas canvas, ChatDrawerFrame frame, ChatView view, TextLayoutEngine layout, float opacity)
	{
		float scale = frame.Scale;
		byte alpha = (byte)(255f * opacity);
		float x = _headerPadding * scale;
		float midY = frame.Header.MidY;
		_textPaint.Color = _appearance.Text.WithAlpha(alpha);
		using (SKFont font = new SKFont(SemiboldTypeface, 13f * scale))
		{
			_textShaper.DrawText(canvas, GlimbarLocalization.Translate("Chat"), x, midY + 4.5f * scale, SKTextAlign.Left, font, _textPaint);
			x += _textShaper.MeasureText(GlimbarLocalization.Translate("Chat"), font) + 12f * scale;
		}
		foreach (ChatSource source in new[] { view.Twitch, view.YouTube })
		{
			if (source.Status != ChatStatus.Off)
			{
				SKRect iconBounds = SKRect.Create(x, midY - 7f * scale, 14f * scale, 14f * scale);
				DrawPlatformIcon(canvas, source.Platform, iconBounds, opacity);
				SKColor statusColor = source.Status switch
				{
					ChatStatus.Live => new SKColor(52, 199, 89),
					ChatStatus.Connecting or ChatStatus.NotLive => new SKColor(byte.MaxValue, 176, 32),
					_ => new SKColor(byte.MaxValue, 69, 58)
				};
				_buttonPaint.Color = statusColor.WithAlpha(alpha);
				canvas.DrawCircle(iconBounds.Right + 1f * scale, iconBounds.Bottom - 1f * scale, 3f * scale, _buttonPaint);
				x = iconBounds.Right + 12f * scale;
			}
		}
		_buttonPaint.Color = _appearance.Text.WithAlpha((byte)((float)((_hoveredPart == ChatDrawerPart.Close) ? 56 : 28) * opacity));
		canvas.DrawRoundRect(new SKRoundRect(frame.Close, frame.Close.Height / 2f), _buttonPaint);
		_bodyPaint.Color = _appearance.Text.WithAlpha((byte)(216f * opacity));
		_bodyPaint.StrokeWidth = 1.5f * scale;
		float closeX = frame.Close.MidX;
		float closeY = frame.Close.MidY;
		float closeRadius = 4f * scale;
		canvas.DrawLine(closeX - closeRadius, closeY - closeRadius, closeX + closeRadius, closeY + closeRadius, _bodyPaint);
		canvas.DrawLine(closeX + closeRadius, closeY - closeRadius, closeX - closeRadius, closeY + closeRadius, _bodyPaint);
	}

	private void DrawLatestButton(SKCanvas canvas, ChatDrawerFrame frame, TextLayoutEngine layout)
	{
		AccentPalette accentPalette = AccentPalette.FromColors(ThemePalette.ToRgb(_appearance.Accent), ThemePalette.ToRgb(_appearance.Background));
		bool hovered = _hoveredPart == ChatDrawerPart.Latest;
		_buttonPaint.Color = ThemePalette.ToSkColor(hovered ? accentPalette.HoverFill : accentPalette.Fill);
		canvas.DrawRoundRect(new SKRoundRect(frame.Latest, frame.Latest.Height / 2f), _buttonPaint);
		SKColor color = ThemePalette.ToSkColor(hovered ? accentPalette.HoverText : accentPalette.Text);
		using SKFont font = new SKFont(SemiboldTypeface, 12f * frame.Scale);
		_textPaint.Color = color;
		_textShaper.DrawText(canvas, GlimbarLocalization.Translate("Latest messages"), frame.Latest.MidX, frame.Latest.MidY + 4.2f * frame.Scale, SKTextAlign.Center, font, _textPaint);
	}

	internal static void DrawPlatformIcon(SKCanvas canvas, ChatPlatform platform, SKRect bounds, float opacity = 1f)
	{
		lock (_platformPaint)
		{
			byte alpha = (byte)(255f * opacity);
			canvas.Save();
			canvas.Translate(bounds.Left, bounds.Top);
			canvas.Scale(bounds.Width / 24f);
			if (platform == ChatPlatform.Twitch)
			{
				_platformPaint.Color = SKColors.White.WithAlpha(alpha);
				canvas.DrawPath(_twitchIconPath, _platformPaint);
				_platformPaint.Color = _twitchPurple.WithAlpha(alpha);
				canvas.DrawPath(_youtubeIconPath, _platformPaint);
			}
			else
			{
				_platformPaint.Color = _youtubeRed.WithAlpha(alpha);
				canvas.DrawRoundRect(new SKRoundRect(new SKRect(0f, 4f, 24f, 20f), 5f), _platformPaint);
				_platformPaint.Color = SKColors.White.WithAlpha(alpha);
				using var builder = new SKPathBuilder();
				builder.MoveTo(9.6f, 8.2f);
				builder.LineTo(16.2f, 12f);
				builder.LineTo(9.6f, 15.8f);
				builder.Close();
				using SKPath playIcon = builder.Detach();
				canvas.DrawPath(playIcon, _platformPaint);
			}
			canvas.Restore();
		}
	}
}
