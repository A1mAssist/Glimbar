using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Glimbar.Platform.Graphics;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Rendering.Painters;

internal abstract class IslandPainterBase(IIslandPaintContext context)
{
	protected IIslandPaintContext Context { get; } = context;
	protected static readonly SKSamplingOptions MipmapSampling = new(SKFilterMode.Linear, SKMipmapMode.Linear);
	// Device-pixel snapshots are drawn at their own scale, so bilinear is exact and
	// avoids building a mip chain for every full-panel snapshot.
	protected static readonly SKSamplingOptions SnapshotSampling = new(SKFilterMode.Linear);

	protected SKPaint _fillPaint => Context.FillPaint;
	protected SKPaint _textPaint => Context.TextPaint;
	protected SKPaint _hairlineStrokePaint => Context.HairlineStrokePaint;
	protected SKFont _bodyFont => Context.BodyFont;
	protected SKFont _captionFont => Context.CaptionFont;
	protected SKFont _titleFont => Context.TitleFont;
	protected SKFont _monoCaptionFont => Context.MonoCaptionFont;
	protected SKFont _monoTitleFont => Context.MonoTitleFont;
	protected SKFont _monoBodyFont => Context.MonoBodyFont;
	protected SKFont _largeTitleFont => Context.LargeTitleFont;
	protected SKColor _successGreen => Context.SuccessGreen;
	protected SKColor _warningOrange => Context.WarningOrange;
	protected SKColor _dangerRed => Context.DangerRed;
	protected SKColor _connectivityBlue => Context.ConnectivityBlue;
	protected SKColor _removeRed => Context.RemoveRed;
	protected SKColor _liveGreen => Context.LiveGreen;
	protected SKColor _pinOrange => Context.PinOrange;
	protected SKColor _seriesBlue => Context.SeriesBlue;
	protected SKColor _seriesPurple => Context.SeriesPurple;
	protected ThemePalette Theme => Context.Theme;
	protected bool ReduceMotion => Context.ReduceMotion;
	protected bool NetworkInBits => Context.NetworkInBits;
	protected bool StatsFahrenheit => Context.StatsFahrenheit;
	protected IslandSide Side => Context.Side;
	protected bool OverlayBars => Context.OverlayBars;
	protected bool ClearSurface => Context.ClearSurface;
	protected IslandMetrics _metrics => Context.Metrics;
	protected float _frameDeltaSeconds => Context.FrameDeltaSeconds;
	protected SKColor _tilePositiveGreen => Context.TilePositiveGreen;
	protected SKColor _tileNegativeRed => Context.TileNegativeRed;
	protected SKColor _subtleWhite => Context.SubtleWhite;
	protected SKColor _translucentWhite => Context.TranslucentWhite;
	protected bool _renderingWidget => Context.RenderingWidget;
	protected double _animationClock => Context.AnimationClock;

	protected SKColor GetForegroundColor() => Context.ForegroundColor;
	protected SKColor GetContrastColor() => Context.ContrastColor;
	protected SKColor GetAccentColor() => Context.AccentColor;
	protected SKColor GetInvertedForegroundColor() => Context.InvertedForegroundColor;
	protected SKColor GetMutedTextColor(int alpha, float opacity) => Context.MutedTextColor(alpha, opacity);
	protected float ScaleByPanelFactor(float radius) => Context.ScaleByPanelFactor(radius);
	protected float MeasureTextWidth(SKFont font, string text) => Context.MeasureTextWidth(font, text);
	protected string EllipsizeText(string text, SKFont font, float maxWidth) => Context.EllipsizeText(text, font, maxWidth);
	protected string[] WrapPreviewText(string text, SKFont font, float width, int maxLines) =>
		Context.WrapPreviewText(text, font, width, maxLines);
	protected float MeasureSpacedText(SKFont font, string text, float spacing) =>
		Context.MeasureSpacedText(font, text, spacing);
	protected void DrawCenteredSpacedText(SKCanvas canvas, string text, float x, float y, SKFont font, float spacing) =>
		Context.DrawCenteredSpacedText(canvas, text, x, y, font, spacing);
	protected void DrawLeftAlignedSpacedText(SKCanvas canvas, string text, float x, float y, SKFont font, float spacing) =>
		Context.DrawLeftAlignedSpacedText(canvas, text, x, y, font, spacing);
	protected IReadOnlyList<string> WrapTextLines(string text, SKFont font, float maxWidth, int maxLines) =>
		Context.WrapTextLines(text, font, maxWidth, maxLines);
	protected void DrawStackedStatusValue(SKCanvas canvas, SKRect bounds, string value, float opacity)
	{
		int separator = value.LastIndexOf(':');
		string primary = separator > 0 ? value[..separator] : value;
		string secondary = separator > 0 ? value[(separator + 1)..] : "";
		float baseline = bounds.MidY + 4f;
		_textPaint.Color = GetForegroundColor().WithAlpha((byte)(255f * opacity));
		DrawText(canvas, primary, bounds.MidX, baseline - 2f, SKTextAlign.Center, _monoCaptionFont, _textPaint);
		if (secondary.Length != 0)
		{
			_textPaint.Color = GetMutedTextColor(153, opacity);
			DrawText(canvas, secondary, bounds.MidX, baseline + 13f, SKTextAlign.Center, _monoCaptionFont, _textPaint);
		}
	}
	protected IslandRenderer.TextShape GetOrCreateTextShape(string text, SKFont font) =>
		Context.GetOrCreateTextShape(text, font);
	protected float GetAlignedTextLeft(float x, float width, SKTextAlign alignment) =>
		Context.GetAlignedTextLeft(x, width, alignment);
	protected float EaseValueTowardsTarget(float current, float target, float rate, float deltaSeconds) =>
		Context.EaseValueTowardsTarget(current, target, rate, deltaSeconds);
	protected bool IsAnimationPending(float current, float target) => Context.IsAnimationPending(current, target);
	// Don't spend the whole transition on the first frame after an idle interval.
	protected float EaseIndicator(float current, float target) =>
		EaseValueTowardsTarget(current, target, 18f, MathF.Min(_frameDeltaSeconds, 1f / 30f));
	protected static SKColor EaseColorTowardsTarget(SKColor color, SKColor target, float amount) =>
		new(EaseColorChannel(color.Red, target.Red, amount), EaseColorChannel(color.Green, target.Green, amount),
			EaseColorChannel(color.Blue, target.Blue, amount), EaseColorChannel(color.Alpha, target.Alpha, amount));

	private static byte EaseColorChannel(byte current, byte target, float amount)
	{
		if (current == target)
			return current;
		int next = (int)MathF.Round(current + (target - current) * amount);
		if (next == current)
			next += Math.Sign(target - current);
		return (byte)Math.Clamp(next, 0, 255);
	}

	protected Hit PressedHit => Context.PressedHit;
	protected void DrawText(SKCanvas canvas, string text, float x, float y, SKTextAlign alignment, SKFont font, SKPaint paint) =>
		Context.DrawText(canvas, text, x, y, alignment, font, paint);
	protected void DrawRoundRect(SKCanvas canvas, SKRect rect, float radius, SKPaint paint) =>
		Context.DrawRoundRect(canvas, rect, radius, paint);
	protected void ClipRoundRect(SKCanvas canvas, SKRect rect, float radius) => Context.ClipRoundRect(canvas, rect, radius);
	protected SKPaint GetSolidPaintForColor(SKColor color) => Context.GetSolidPaintForColor(color);
	protected SKPaint GetGlowPaintForColor(float blurRadius, SKColor color) => Context.GetGlowPaintForColor(blurRadius, color);
	protected bool CanRenderWithTypeface(string text, SKFont font) => Context.CanRenderWithTypeface(text, font);
	protected SKRect GetAspectFillRect(SKImage image, SKRect bounds) => Context.GetAspectFillRect(image, bounds);
	protected SKColor GetIconTint(SKImage? image, SKColor color) => Context.GetIconTint(image, color);
	protected TilePicture? RenderTileToReusableSurface(ref SKSurface? surface, float width, float height, float scale,
		Action<SKCanvas> draw) => Context.RenderTileToReusableSurface(ref surface, width, height, scale, draw);
	protected bool IsPointInRect(SKPoint? pointer, SKRect bounds) => Context.IsPointInRect(pointer, bounds);
	protected float GetHitAlpha(IslandHit kind, bool hovered, int index = 0) => Context.GetHitAlpha(kind, hovered, index);
	protected float GetHitScale(IslandHit kind, bool pressed, int index = 0) => Context.GetHitScale(kind, pressed, index);
	protected bool IsPressedHit(IslandHit kind, SKPoint? pointer, SKRect bounds, int index = 0) =>
		Context.IsPressedHit(kind, pointer, bounds, index);
	protected void RegisterHit(IslandHit kind, SKRect bounds, int index = 0) => Context.RegisterHit(kind, bounds, index);
	protected int HitRegionCount => Context.HitRegionCount;
	protected void ClipHitRegions(int first, SKRect clip) => Context.ClipHitRegions(first, clip);
	protected float AnimateScrollOffset(ref float currentValue, float targetValue)
	{
		if (float.IsNaN(currentValue) || ReduceMotion)
		{
			currentValue = targetValue;
		}
		currentValue = EaseValueTowardsTarget(currentValue, targetValue, 14f, _frameDeltaSeconds);
		if (IsAnimationPending(currentValue, targetValue))
		{
			RequestRedraw();
		}
		else
		{
			currentValue = targetValue;
		}
		return currentValue;
	}
	protected void RequestRedraw() => Context.RequestRedraw();
	protected void RequestAnimationFrameIfMotionEnabled([CallerMemberName] string asker = "") =>
		Context.RequestAnimationFrameIfMotionEnabled(asker);
	protected SKPoint? GetPanelPointer() => Context.PanelPointer;
	protected void DrawHoverHighlight(SKCanvas canvas, SKRect bounds, float radius, float hover, float opacity)
	{
		if (hover <= 0.003f)
			return;
		_fillPaint.Color = GetContrastColor().WithAlpha((byte)(46f * hover * opacity));
		DrawRoundRect(canvas, bounds, ScaleByPanelFactor(radius), _fillPaint);
	}
	protected void DrawRoundedOutline(SKCanvas canvas, SKRect bounds, float radius, float opacity)
	{
		_hairlineStrokePaint.StrokeWidth = 1f;
		_hairlineStrokePaint.Color = GetForegroundColor().WithAlpha((byte)(46f * opacity));
		DrawRoundRect(canvas, SKRect.Inflate(bounds, -0.5f, -0.5f), ScaleByPanelFactor(radius), _hairlineStrokePaint);
	}
	protected void DrawCardShadow(SKCanvas canvas, SKRect bounds, float radius, float opacity, float hover)
	{
		SKPaint paint = GetGlowPaintForColor(3f + 3f * hover, SKColors.Black.WithAlpha((byte)((112f + 48f * hover) * opacity)));
		DrawRoundRect(canvas, SKRect.Create(bounds.Left + 2f, bounds.Top + 3f + 2f * hover, bounds.Width - 4f, bounds.Height),
			ScaleByPanelFactor(radius), paint);
	}
	protected void DrawCloseIcon(SKCanvas canvas, float x, float y, float radius, SKColor fromColor)
	{
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.X, x, y, radius * 3.6f, fromColor);
	}
	protected static string FormatRelativeTime(DateTimeOffset time)
	{
		TimeSpan age = DateTimeOffset.Now - time;
		if (age.TotalMinutes < 1) return GlimbarLocalization.Translate("now");
		if (age.TotalHours < 1) return $"{(int)age.TotalMinutes}m";
		if (age.TotalDays < 1) return $"{(int)age.TotalHours}h";
		return $"{(int)age.TotalDays}d";
	}

	internal virtual void ResetCaches(bool releaseSurfaces)
	{
	}

	internal virtual void DisposeResources()
	{
	}
}
