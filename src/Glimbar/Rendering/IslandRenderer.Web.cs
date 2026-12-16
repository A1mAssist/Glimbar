using System;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	private void DrawWebPanel(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content)
	{
		SKRect panelBounds = new SKRect(bounds.Left + 16f, bounds.Top + 28f, bounds.Right - 16f, bounds.Bottom - 12f);
		WebState webState = content.Web;
		SKPoint? pointer = GetPanelPointer();
		float tileWidth = (panelBounds.Width - 12f) / 3f;
		int rowCount = Math.Max(1, (int)((panelBounds.Height - 28f + 6f) / 52f));
		int visibleTileCount = Math.Min(webState.Tiles.Count, rowCount * 3);
		for (int tileIndex = 0; tileIndex < visibleTileCount; tileIndex++)
		{
			SKRect tileBounds = SKRect.Create(panelBounds.Left + (float)(tileIndex % 3) * (tileWidth + 6f), panelBounds.Top + (float)(tileIndex / 3) * 52f, tileWidth, 46f);
			WebTile tile = webState.Tiles[tileIndex];
			bool isActive = webState.Alive && webState.ActiveKey == tile.Site.Key;
			DrawWebTile(canvas, tileBounds, tile, tileIndex, isActive, isActive, opacity, pointer);
		}
		string statusMessage;
		if (webState.Open)
		{
			statusMessage = GlimbarLocalization.Translate("Type an address, then + pins the page here.");
		}
		else
		{
			statusMessage = (webState.Alive ? GlimbarLocalization.Translate("Playing in the background.") : GlimbarLocalization.Translate("Add a site: any page, signed in, one click away."));
		}
		float footerCenterY = bounds.Bottom - 20f;
		float footerX = panelBounds.Left;
		if (webState.Alive)
		{
			footerX = DrawActionButton(canvas, footerX, footerCenterY, webState.Open ? GlimbarLocalization.Translate("Hide") : GlimbarLocalization.Translate("Show"), null, false, IslandHit.WebHide, opacity, pointer) + 6f;
			footerX = DrawActionButton(canvas, footerX, footerCenterY, GlimbarLocalization.Translate("Stop"), null, false, IslandHit.WebStop, opacity, pointer) + 10f;
		}
		_textPaint.Color = GetMutedTextColor(128, opacity);
		DrawText(canvas, EllipsizeText(statusMessage, _captionFont, panelBounds.Right - footerX), footerX, footerCenterY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
	}

	private SKColor GetWebTileTint(WebTile tile)
	{
		string siteKey = tile.Site.Key;
		if (!(siteKey == "youtube") && !(siteKey == "ytmusic"))
		{
			if (siteKey == "spotify")
			{
				return _spotifyGreen;
			}
			return GetIconTint(tile.Icon, new SKColor(142, 155, 174));
		}
		return _youtubeRed;
	}

	private void DrawWebTile(SKCanvas canvas, SKRect bounds, WebTile tile, int index, bool selected, bool playing, float opacity, SKPoint? pointer)
	{
		byte alpha = (byte)(255f * opacity);
		float hoverAlpha = GetHitAlpha(IslandHit.WebTile, IsPointInRect(pointer, bounds), index);
		SKRoundRect tileShape = new SKRoundRect(bounds, ScaleByPanelFactor(14f));
		if (tile.Site.Key == BrowserChromeController.AddSite.Key)
		{
			using (SKPathEffect pathEffect = SKPathEffect.CreateDash(new float[2] { 4f, 4f }, 0f))
			{
				_hairlineStrokePaint.StrokeWidth = 1.2f;
				_hairlineStrokePaint.PathEffect = pathEffect;
				_hairlineStrokePaint.Color = GetForegroundColor().WithAlpha((byte)((51f + 48f * hoverAlpha) * opacity));
				canvas.DrawRoundRect(tileShape, _hairlineStrokePaint);
				_hairlineStrokePaint.PathEffect = null;
				string addLabel = GlimbarLocalization.Translate("Add a site");
				float addContentWidth = MeasureTextWidth(_captionFont, addLabel) + 20f;
				IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Plus, bounds.MidX - addContentWidth / 2f + 6f, bounds.MidY, 14f, GetForegroundColor().WithAlpha((byte)((144f + 80f * hoverAlpha) * opacity)));
				_textPaint.Color = GetForegroundColor().WithAlpha((byte)((176f + 64f * hoverAlpha) * opacity));
				DrawText(canvas, addLabel, bounds.MidX - addContentWidth / 2f + 20f, bounds.MidY + 4f, SKTextAlign.Left, _captionFont, _textPaint);
				RegisterHit(IslandHit.WebTile, bounds, index);
				return;
			}
		}
		SKColor tint = GetWebTileTint(tile);
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)(16f * opacity));
		canvas.DrawRoundRect(tileShape, _fillPaint);
		canvas.Save();
		canvas.ClipRoundRect(tileShape, SKClipOperation.Intersect, antialias: true);
		using (SKShader iconGlow = SKShader.CreateRadialGradient(new SKPoint(bounds.Left + 20f, bounds.MidY), bounds.Width * 0.8f, new SKColor[2]
		{
			tint.WithAlpha((byte)((64f + 48f * hoverAlpha) * opacity)),
			tint.WithAlpha(0)
		}, SKShaderTileMode.Clamp))
		{
			_fillPaint.Color = SKColors.White;
			_fillPaint.Shader = iconGlow;
			canvas.DrawRect(bounds, _fillPaint);
			_fillPaint.Shader = null;
		}
		canvas.Restore();
		if (selected)
		{
			_hairlineStrokePaint.StrokeWidth = 1.5f;
			_hairlineStrokePaint.Color = tint.WithAlpha((byte)(224f * opacity));
			canvas.DrawRoundRect(new SKRoundRect(SKRect.Inflate(bounds, -0.75f, -0.75f), ScaleByPanelFactor(13.25f)), _hairlineStrokePaint);
		}
		RegisterHit(IslandHit.WebTile, bounds, index);
		SKRect iconBounds = SKRect.Create(bounds.Left + 10f, bounds.MidY - 15f, 30f, 30f);
		SKImage? siteIcon = tile.Icon;
		if (siteIcon != null && Math.Min(siteIcon.Width, siteIcon.Height) >= 48)
		{
			canvas.Save();
			canvas.ClipRoundRect(new SKRoundRect(iconBounds, ScaleByPanelFactor(9f)), SKClipOperation.Intersect, antialias: true);
			_fillPaint.Color = GetContrastColor().WithAlpha(alpha);
			canvas.DrawRect(iconBounds, _fillPaint);
			canvas.DrawImage(siteIcon, GetAspectFillRect(siteIcon, iconBounds), _mipmapSampling, GetSolidPaintForColor(SKColors.White.WithAlpha(alpha)));
			canvas.Restore();
			_hairlineStrokePaint.StrokeWidth = 1f;
			_hairlineStrokePaint.Color = GetContrastColor().WithAlpha((byte)(34f * opacity));
			canvas.DrawRoundRect(new SKRoundRect(SKRect.Inflate(iconBounds, -0.5f, -0.5f), ScaleByPanelFactor(8.5f)), _hairlineStrokePaint);
		}
		else
		{
			_fillPaint.Color = Theme.Pill.WithAlpha((byte)(176f * opacity));
			canvas.DrawRoundRect(new SKRoundRect(iconBounds, ScaleByPanelFactor(9f)), _fillPaint);
			SKRect insetBounds = SKRect.Inflate(iconBounds, -5f, -5f);
			SKImage? insetIcon = tile.Icon;
			if (insetIcon != null)
			{
				canvas.Save();
				canvas.ClipRoundRect(new SKRoundRect(insetBounds, 5f), SKClipOperation.Intersect, antialias: true);
				canvas.DrawImage(insetIcon, GetAspectFillRect(insetIcon, insetBounds), _mipmapSampling, GetSolidPaintForColor(SKColors.White.WithAlpha(alpha)));
				canvas.Restore();
			}
			else
			{
				DrawWebSiteLogo(canvas, insetBounds, tile.Site.Key, opacity);
			}
		}
		float textLeft = iconBounds.Right + 8f;
		bool hovered = IsPointInRect(pointer, bounds);
		float textRight = bounds.Right - ((tile.Removable && (hovered || hoverAlpha > 0.02f)) ? 22f : 8f);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(240f * opacity));
		DrawText(canvas, EllipsizeText(tile.Site.Name, _captionFont, textRight - textLeft), textLeft, bounds.MidY - 1f, SKTextAlign.Left, _captionFont, _textPaint);
		string subtitle = (playing ? GlimbarLocalization.Translate("Playing") : GetWebSiteHost(tile.Site.Url));
		float subtitleLeft = textLeft;
		if (playing)
		{
			for (int barIndex = 0; barIndex < 3; barIndex++)
			{
				float barHeight = (ReduceMotion ? 5f : (2.5f + 5.5f * (0.5f + 0.5f * MathF.Sin((float)_animationClock * 7f + (float)barIndex * 1.9f))));
				_fillPaint.Color = tint.WithAlpha(alpha);
				canvas.DrawRect(SKRect.Create(subtitleLeft + (float)barIndex * 3.2f, bounds.MidY + 11f - barHeight, 2f, barHeight), _fillPaint);
			}
			subtitleLeft += 13f;
			RequestAnimationFrameIfMotionEnabled("DrawWebTile");
		}
		_textPaint.Color = (playing ? tint : GetForegroundColor()).WithAlpha((byte)((float)(playing ? 255 : 115) * opacity));
		DrawText(canvas, EllipsizeText(subtitle, _captionFont, textRight - subtitleLeft), subtitleLeft, bounds.MidY + 12f, SKTextAlign.Left, _captionFont, _textPaint);
		if (tile.Removable && (hovered || hoverAlpha > 0.02f))
		{
			SKRect unpinBounds = SKRect.Create(bounds.Right - 22f, bounds.Top + 4f, 18f, 18f);
			DrawCloseIcon(canvas, unpinBounds.MidX, unpinBounds.MidY, 2.6f, GetForegroundColor().WithAlpha((byte)(176f * MathF.Max(hoverAlpha, 0.4f) * opacity)));
			if (hovered)
			{
				RegisterHit(IslandHit.WebUnpin, SKRect.Inflate(unpinBounds, 2f, 2f), index);
			}
		}
	}

	private static string GetWebSiteHost(string url)
	{
		if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
		{
			return url;
		}
		if (!uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
		{
			return uri.Host;
		}
		return uri.Host.Substring(4);
	}

	private void DrawWebSiteLogo(SKCanvas canvas, SKRect bounds, string siteId, float opacity)
	{
		byte alpha = (byte)(255f * opacity);
		float size = MathF.Min(bounds.Width, bounds.Height);
		SKRect logoBounds = SKRect.Create(bounds.MidX - size / 2f, bounds.MidY - size / 2f, size, size);
		if (!(siteId == "youtube"))
		{
			if (!(siteId == "ytmusic"))
			{
				if (siteId == "spotify")
				{
					DrawLogoPath(canvas, SpotifyLogo.Value, logoBounds, _spotifyGreen.WithAlpha(alpha));
				}
				else
				{
					IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Globe, bounds.MidX, bounds.MidY, 18f, GetForegroundColor().WithAlpha((byte)(192f * opacity)));
				}
			}
			else
			{
				_fillPaint.Color = GetForegroundColor().WithAlpha(alpha);
				canvas.DrawCircle(logoBounds.MidX, logoBounds.MidY, size * 7.3f / 24f, _fillPaint);
				DrawLogoPath(canvas, YouTubeMusicLogo.Value, logoBounds, _youtubeRed.WithAlpha(alpha));
			}
		}
		else
		{
			_fillPaint.Color = GetForegroundColor().WithAlpha(alpha);
			canvas.DrawRect(ScaleLogoRect(logoBounds, 8.5f, 7.5f, 8f, 9f), _fillPaint);
			DrawLogoPath(canvas, YouTubeLogo.Value, logoBounds, _youtubeRed.WithAlpha(alpha));
		}
	}

	private static SKRect ScaleLogoRect(SKRect bounds, float x, float y, float width, float height)
	{
		float scale = bounds.Width / 24f;
		return SKRect.Create(bounds.Left + x * scale, bounds.Top + y * scale, width * scale, height * scale);
	}

	private void DrawLogoPath(SKCanvas canvas, SKPath path, SKRect bounds, SKColor color)
	{
		_fillPaint.Color = color;
		canvas.Save();
		canvas.Translate(bounds.Left, bounds.Top);
		canvas.Scale(bounds.Width / 24f);
		canvas.DrawPath(path, _fillPaint);
		canvas.Restore();
	}

	private static SKPath ParseIconPath(string svgPath)
	{
		SKPath path = SKPath.ParseSvgPathData(svgPath) ?? new SKPath();
		path.FillType = SKPathFillType.EvenOdd;
		return path;
	}
}
