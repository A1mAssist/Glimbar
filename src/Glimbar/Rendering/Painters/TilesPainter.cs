using System;
using System.Collections.Generic;
using Glimbar.Core.Integrations;
using Glimbar.Core.UiSupport;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal sealed class TilesPainter(IIslandPaintContext context) : IslandPainterBase(context)
{
	private static readonly SKColor _tileGoodGreen = new(76, 217, 100);
	private static readonly SKColor _tileWarnAmber = new(byte.MaxValue, 184, 46);
	private static readonly SKColor _tileBadRed = new(byte.MaxValue, 90, 90);
	private readonly SKColor[] _tileShineColors = new SKColor[5];
	private readonly float[] _tileShineStops = new float[5];
	private readonly Dictionary<(SKRect Bounds, SKColor Start, SKColor End), SKShader> _tileCornerGlowShaders = new();
	private readonly Dictionary<(SKRect Bounds, SKColor Color), SKShader> _tileProgressShaders = new();
	private readonly Dictionary<string, (string Before, string Now, double At)> _tileTextTransitions = new();

	private SKShader GetTileCornerGlow(SKRect bounds, SKColor start, SKColor end)
	{
		var key = (bounds, start, end);
		if (_tileCornerGlowShaders.TryGetValue(key, out SKShader? shader))
			return shader;
		if (_tileCornerGlowShaders.Count >= 32)
			ClearTileShaders();
		shader = SKShader.CreateRadialGradient(new SKPoint(bounds.Right, bounds.Top), bounds.Width * 0.9f, new SKColor[2] { start, end }, SKShaderTileMode.Clamp);
		_tileCornerGlowShaders[key] = shader;
		return shader;
	}

	private SKShader GetTileProgressShader(SKRect bounds, SKColor color)
	{
		var key = (bounds, color);
		if (_tileProgressShaders.TryGetValue(key, out SKShader? shader))
			return shader;
		if (_tileProgressShaders.Count >= 32)
			ClearTileShaders();
		shader = SKShader.CreateLinearGradient(new SKPoint(bounds.Left, 0f), new SKPoint(bounds.Right, 0f), new SKColor[2] { color, color }, SKShaderTileMode.Clamp);
		_tileProgressShaders[key] = shader;
		return shader;
	}

	private void ClearTileShaders()
	{
		foreach (SKShader shader in _tileCornerGlowShaders.Values)
			shader.Dispose();
		_tileCornerGlowShaders.Clear();
		foreach (SKShader shader in _tileProgressShaders.Values)
			shader.Dispose();
		_tileProgressShaders.Clear();
	}

	internal void DrawPanel(SKCanvas canvas, SKRect bounds, float opacity, PanelContent content)
	{
		SKRect gridBounds = new(bounds.Left + 16f, bounds.Top + 28f, bounds.Right - 16f, bounds.Bottom - 12f);
		IReadOnlyList<Tile> tiles = content.Tiles;
		if (tiles.Count == 0)
		{
			IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.Gauge, gridBounds.MidX, gridBounds.MidY - 26f, 22f, GetForegroundColor().WithAlpha((byte)(128f * opacity)));
			_textPaint.Color = GetForegroundColor().WithAlpha((byte)(216f * opacity));
			DrawText(canvas, GlimbarLocalization.Translate("No tiles right now"), gridBounds.MidX, gridBounds.MidY + 4f, SKTextAlign.Center, _bodyFont, _textPaint);
			_textPaint.Color = GetMutedTextColor(128, opacity);
			DrawText(canvas, GlimbarLocalization.Translate("Scripts put them here: Glimbar.exe --tile ci main passing"), gridBounds.MidX, gridBounds.MidY + 20f, SKTextAlign.Center, _captionFont, _textPaint);
			return;
		}
		int rowCount = Math.Clamp((tiles.Count + 1) / 2, 1, 4);
		float tileWidth = (gridBounds.Width - 8f) / 2f;
		float tileHeight = (gridBounds.Height - 8f * (float)(rowCount - 1)) / (float)rowCount;
		for (int tileIndex = 0; tileIndex < tiles.Count && tileIndex < rowCount * 2; tileIndex++)
		{
			SKRect tileBounds = SKRect.Create(gridBounds.Left + (float)(tileIndex % 2) * (tileWidth + 8f), gridBounds.Top + (float)(tileIndex / 2) * (tileHeight + 8f), tileWidth, tileHeight);
			DrawTile(canvas, tileBounds, tiles[tileIndex], opacity);
		}
	}

	private void DrawTile(SKCanvas canvas, SKRect bounds, Tile tile, float opacity)
	{
		byte alpha = (byte)(255f * opacity);
		SKColor stateColor = tile.State switch
		{
			TileState.Good => _tileGoodGreen,
			TileState.Warn => _tileWarnAmber,
			TileState.Bad => _tileBadRed,
			_ => GetAccentColor(),
		};
		float tileRadius = ScaleByPanelFactor(16f);
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)(18f * opacity));
		DrawRoundRect(canvas, bounds, tileRadius, _fillPaint);
		canvas.Save();
		ClipRoundRect(canvas, bounds, tileRadius);
		SKShader cornerGlow = GetTileCornerGlow(bounds,
			stateColor.WithAlpha((byte)((float)(tile.State == TileState.Neutral ? 34 : 64) * opacity)),
			stateColor.WithAlpha(0));
		_fillPaint.Color = SKColors.White;
		_fillPaint.Shader = cornerGlow;
		canvas.DrawRect(bounds, _fillPaint);
		_fillPaint.Shader = null;
		canvas.Restore();
		float left = bounds.Left + 12f;
		float right = bounds.Right - 12f;
		bool hasDetailSpace = bounds.Height >= 52f;
		float labelHeight = bounds.Height - (tile.Progress.HasValue ? 10f : 0f);
		float baseline = bounds.Top + (hasDetailSpace ? 20f : labelHeight / 2f + 4f);
		float titleLeft = left;
		if (tile.State is TileState.Good or TileState.Bad)
		{
			canvas.DrawCircle(left + 3.5f, baseline - 4f, 4f, GetGlowPaintForColor(3f, stateColor.WithAlpha((byte)(160f * opacity))));
			_fillPaint.Color = stateColor.WithAlpha(alpha);
			canvas.DrawCircle(left + 3.5f, baseline - 4f, 3.5f, _fillPaint);
			titleLeft += 12f;
		}
		bool useNumericStyle = tile.Value.Length > 0 &&
			(char.IsDigit(tile.Value[0]) || tile.Value[0] is '$' or '+' or '-' or '.' or '£' or '€');
		SKFont valueFont = useNumericStyle
			? hasDetailSpace ? _monoBodyFont : _monoCaptionFont
			: hasDetailSpace ? _bodyFont : _captionFont;
		SKColor valueColor = useNumericStyle || stateColor == GetAccentColor() ? GetForegroundColor() : stateColor;
		float textWidth = right - titleLeft - 8f;
		float titleReserve = MathF.Min(MeasureTextWidth(_captionFont, tile.Title), textWidth * 0.4f);
		float valueWidth = DrawAnimatedTileValue(canvas, tile, right, baseline, textWidth - titleReserve, valueFont, valueColor, opacity);
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(230f * opacity));
		DrawText(canvas, EllipsizeText(tile.Title, _captionFont, textWidth - valueWidth), titleLeft, baseline, SKTextAlign.Left, _captionFont, _textPaint);
		if (hasDetailSpace && tile.Detail.Length > 0)
		{
			_textPaint.Color = GetMutedTextColor(128, opacity);
			DrawText(canvas, EllipsizeText(tile.Detail, _captionFont, right - left), left, baseline + 17f, SKTextAlign.Left, _captionFont, _textPaint);
		}
		if (tile.Progress is not float progress)
			return;
		SKRect trackBounds = hasDetailSpace
			? SKRect.Create(left, bounds.Bottom - 12f, right - left, 5f)
			: SKRect.Create(left, bounds.Bottom - 8f, right - left, 3f);
		float radius = trackBounds.Height / 2f;
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)(20f * opacity));
		canvas.DrawRoundRect(trackBounds, radius, radius, _fillPaint);
		SKRect fillBounds = SKRect.Create(trackBounds.Left, trackBounds.Top, trackBounds.Width * Math.Clamp(progress, 0f, 1f), trackBounds.Height);
		if (!(fillBounds.Width > 0.5f))
			return;
		bool animateShine = progress < 0.999f && !ReduceMotion;
		float shinePosition = animateShine ? (float)(_animationClock * 0.6 % 1.0) : -1f;
		if (animateShine)
		{
			_tileShineColors[0] = stateColor;
			_tileShineColors[1] = stateColor;
			_tileShineColors[2] = IslandPaintColors.Blend(stateColor, SKColors.White, 0.45f);
			_tileShineColors[3] = stateColor;
			_tileShineColors[4] = stateColor;
			_tileShineStops[0] = 0f;
			_tileShineStops[1] = Math.Max(0f, shinePosition - 0.15f);
			_tileShineStops[2] = shinePosition;
			_tileShineStops[3] = Math.Min(1f, shinePosition + 0.15f);
			_tileShineStops[4] = 1f;
			using SKShader progressShader = SKShader.CreateLinearGradient(new SKPoint(fillBounds.Left, 0f), new SKPoint(fillBounds.Right, 0f),
				_tileShineColors, _tileShineStops, SKShaderTileMode.Clamp);
			_fillPaint.Color = GetContrastColor().WithAlpha(alpha);
			_fillPaint.Shader = progressShader;
			canvas.DrawRoundRect(fillBounds, radius, radius, _fillPaint);
			_fillPaint.Shader = null;
			RequestAnimationFrameIfMotionEnabled("DrawTile");
		}
		else
		{
			_fillPaint.Color = GetContrastColor().WithAlpha(alpha);
			_fillPaint.Shader = GetTileProgressShader(fillBounds, stateColor);
			canvas.DrawRoundRect(fillBounds, radius, radius, _fillPaint);
			_fillPaint.Shader = null;
		}
	}

	private float DrawAnimatedTileValue(SKCanvas canvas, Tile tile, float right, float baseline, float maxWidth, SKFont font, SKColor color, float opacity)
	{
		if (!_tileTextTransitions.TryGetValue(tile.Id, out var transition))
			transition = (tile.Value, tile.Value, double.NegativeInfinity);
		if (transition.Now != tile.Value)
			transition = (transition.Now, tile.Value, ReduceMotion ? double.NegativeInfinity : _animationClock);
		_tileTextTransitions[tile.Id] = transition;
		if (_tileTextTransitions.Count > 64)
			_tileTextTransitions.Clear();
		float progress = (float)((_animationClock - transition.At) / 0.3499999940395355);
		string value = EllipsizeText(tile.Value, font, maxWidth);
		float valueWidth = MeasureTextWidth(font, value);
		if (progress >= 0f && progress < 1f)
		{
			string before = EllipsizeText(transition.Before, font, maxWidth);
			valueWidth = MathF.Max(valueWidth, MeasureTextWidth(font, before));
			RequestRedraw();
			float easedProgress = 1f - (1f - progress) * (1f - progress);
			float slideDistance = font.Size * 1.1f;
			canvas.Save();
			canvas.ClipRect(new SKRect(right - valueWidth - 2f, baseline - font.Size - 2f, right + 2f, baseline + 5f));
			_textPaint.Color = color.WithAlpha((byte)(255f * (1f - easedProgress) * opacity));
			DrawText(canvas, before, right, baseline - slideDistance * easedProgress, SKTextAlign.Right, font, _textPaint);
			_textPaint.Color = color.WithAlpha((byte)(255f * easedProgress * opacity));
			DrawText(canvas, value, right, baseline + slideDistance * (1f - easedProgress), SKTextAlign.Right, font, _textPaint);
			canvas.Restore();
			return valueWidth;
		}
		_textPaint.Color = color.WithAlpha((byte)(255f * opacity));
		DrawText(canvas, value, right, baseline, SKTextAlign.Right, font, _textPaint);
		return valueWidth;
	}

	internal override void ResetCaches(bool releaseSurfaces)
	{
		if (releaseSurfaces)
			ClearTileShaders();
	}

	internal override void DisposeResources()
	{
		ClearTileShaders();
		_tileTextTransitions.Clear();
	}
}
