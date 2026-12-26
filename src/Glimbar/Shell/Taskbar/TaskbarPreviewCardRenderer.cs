using System;
using System.Collections.Generic;
using Glimbar.Core.Security;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Scene;
using SkiaSharp;

namespace Glimbar.Shell.Taskbar;

public sealed class TaskbarPreviewCardRenderer : IDisposable
{
	public const float PanelCornerRadius = 16f;
	public const float CardCornerRadius = 10f;
	public const float PictureCornerRadius = 4f;
	public const float SlideDistance = 6f;

	private const float CloseGlyphSize = 16f;
	private const float CloseButtonCornerRadius = 7f;
	private const float MediaButtonCornerRadius = 7f;
	private const float MediaPlayPauseGlyphSize = 15f;
	private const float MediaSkipGlyphSize = 13f;
	private const float MaxFallbackIconSize = 32f;
	private static readonly SKColor CloseButtonColor = new(229, 62, 53);

	private readonly TextShaperCache _textShaper = new();
	private readonly Dictionary<(string Title, float Width), string> _fittedTitles = new();
	private readonly SKPaint _opacityPaint = new() { IsAntialias = true };
	private readonly SKPaint _panelFillPaint = new() { IsAntialias = true };
	private readonly SKPaint _glassPaint = new() { IsAntialias = true };
	private readonly SKPaint _outlinePaint = new() { IsAntialias = true, Style = SKPaintStyle.Stroke };
	private readonly SKPaint _highlightPaint = new() { IsAntialias = true };
	private readonly SKPaint _closeFillPaint = new() { IsAntialias = true };
	private readonly SKPaint _mediaHighlightPaint = new() { IsAntialias = true };
	private readonly SKPaint _backgroundPaint = new() { IsAntialias = true };
	private readonly SKPaint _picturePaint = new() { IsAntialias = true };
	private readonly SKPaint _iconPaint = new() { IsAntialias = false };
	private readonly SKPaint _titlePaint = new() { IsAntialias = true };
	private readonly SKRoundRect _panelClip = new();
	private readonly SKRoundRect _pictureClip = new();
	private readonly NativeGlassSurfaceCache _nativeGlass = new();
	private SKShader? _glassBackgroundShader;
	private (long ImageId, SKPointI ImageOrigin, float ImageScale, float Luminance,
		SKRect Bounds, float Radius, float Scale, SKColor Color, SKPointI ScreenOrigin, float Tint)? _glassBackgroundKey;
	private SKFont _titleFont = CreateTitleFont();
	private bool _lightSurface;
	private float _renderScale = 1f;

	public ThemePalette Theme
	{
		get;
		set
		{
			if (field != value) ResetBackdrop();
			field = value;
		}
	} = ThemePalette.Resolve("black", "white");
	public SKPointI ScreenOrigin { get; set; }
	public GlassBackdrop? Backdrop { get; set; }
	public bool NativeBackdrop { get; set; }
	internal TaskbarIconSizes? SharedIconSizes { get; set; }

	public bool CanUseDisplayPixelGeometry() => Theme.Pill.Alpha == byte.MaxValue || (Theme.Glass && (Backdrop is not null || NativeBackdrop));

	private SKColor GetContrastColor() => _lightSurface ? SKColors.Black : SKColors.White;

	private SKColor GetTitleColor() => _lightSurface ? new SKColor(28, 28, 30) : SKColors.White.WithAlpha(242);

	private SKColor GetCloseGlyphColor() => _lightSurface ? new SKColor(28, 28, 30, 160) : SKColors.White.WithAlpha(180);

	public static float GetSlideOffset(float fadeProgress) => SlideDistance * (1f - Math.Clamp(fadeProgress, 0f, 1f));

	// The foreground, backdrop, thumbnails and input all move in the same client pixels.
	internal static SKRect GetPanelPixelBounds(PreviewPanel panel, float scale, float fadeProgress) =>
		SKRect.Create(0f, GetSlideOffset(fadeProgress) * scale, panel.Width * scale, panel.Height * scale);

	public void DrawPreviewPanel(SKCanvas canvas, float dpiScale, PreviewPanel panel,
		IReadOnlyList<PreviewContent> contents, PreviewPointer pointer, float fadeProgress = 1f, bool rightToLeft = false)
	{
		canvas.Clear(SKColors.Transparent);
		if (panel.Cards.Count == 0 || fadeProgress <= 0f)
		{
			return;
		}

		_lightSurface = Theme.LightSurface;
		_renderScale = dpiScale;
		using var frame = new SKAutoCanvasRestore(canvas);
		canvas.Translate(0f, GetPanelPixelBounds(panel, dpiScale, fadeProgress).Top);
		canvas.Scale(dpiScale);
		if (fadeProgress < 1f)
		{
			// Composite the whole panel once so overlapping elements fade together.
			_opacityPaint.Color = SKColors.White.WithAlpha((byte)(255f * fadeProgress));
			canvas.SaveLayer(_opacityPaint);
		}

		var panelBounds = new SKRect(0f, 0f, panel.Width, panel.Height);
		DrawPanelBackground(canvas, panelBounds);
		DrawPanelOutline(canvas, panelBounds, dpiScale);
		for (int index = 0; index < panel.Cards.Count && index < contents.Count; index++)
		{
			PreviewHit? hover = pointer.Over is { } hit && hit.Index == index ? hit : null;
			DrawPreviewCard(canvas, panel.Cards[index], contents[index], hover, pointer.Pressed, rightToLeft);
		}
	}

	private void DrawPanelBackground(SKCanvas canvas, SKRect bounds)
	{
		if (NativeBackdrop && Theme.Glass && !Theme.Acrylic && TryDrawNativeGlassBackground(canvas, bounds))
		{
			return;
		}
		if (!NativeBackdrop && Theme.Glass && TryDrawGlassBackground(canvas, bounds))
		{
			return;
		}
		_panelFillPaint.Color = Theme.Pill;
		canvas.DrawRoundRect(bounds, PanelCornerRadius, PanelCornerRadius, _panelFillPaint);
	}

	private bool TryDrawNativeGlassBackground(SKCanvas canvas, SKRect bounds)
	{
		SKMatrix transform = canvas.TotalMatrix;
		return _nativeGlass.TryDraw(canvas, null, bounds, PanelCornerRadius, transform.MapRect(bounds),
			PanelCornerRadius * transform.ScaleX, transform.ScaleX, Theme.Pill, 0f, 0f, IslandSide.Top, 1f);
	}

	private bool TryDrawGlassBackground(SKCanvas canvas, SKRect bounds)
	{
		if (Backdrop is not { } backdrop)
		{
			return false;
		}
		SKMatrix transform = canvas.TotalMatrix;
		SKRect pixelBounds = transform.MapRect(bounds);
		using (new SKAutoCanvasRestore(canvas))
		{
			_panelClip.SetRect(bounds, PanelCornerRadius, PanelCornerRadius);
			canvas.ClipRoundRect(_panelClip, SKClipOperation.Intersect, antialias: true);
			canvas.ResetMatrix();
			if (Theme.Acrylic)
			{
				LiquidGlassShader.DrawCapturedAcrylic(canvas, backdrop, ScreenOrigin, Theme.Pill);
				return true;
			}
			float radius = PanelCornerRadius * transform.ScaleX;
			var key = (backdrop.Image.UniqueId, backdrop.Origin, backdrop.Scale, backdrop.Luminance,
				pixelBounds, radius, transform.ScaleX, Theme.Pill, ScreenOrigin, DisplayColorFilter.BlurLook.Tint);
			if (_glassBackgroundShader is null || _glassBackgroundKey != key)
			{
				SKShader? shader = LiquidGlassShader.CreateGlassShader(backdrop, pixelBounds,
					radius, transform.ScaleX, Theme.Pill, ScreenOrigin);
				_glassBackgroundShader?.Dispose();
				_glassBackgroundShader = shader;
				_glassBackgroundKey = key;
			}
			if (_glassBackgroundShader is null)
				return false;
			_glassPaint.Shader = _glassBackgroundShader;
			canvas.DrawRect(SKRect.Inflate(pixelBounds, 2f, 2f), _glassPaint);
			_glassPaint.Shader = null;
		}
		return true;
	}

	private void DrawPanelOutline(SKCanvas canvas, SKRect bounds, float dpiScale)
	{
		_outlinePaint.Color = Theme.Edge?.WithAlpha(102) ?? GetContrastColor().WithAlpha((byte)(Theme.Glass ? 48 : 30));
		_outlinePaint.StrokeWidth = 1f / dpiScale;
		float inset = 0.5f / dpiScale;
		float radius = PanelCornerRadius - inset;
		canvas.DrawRoundRect(SKRect.Inflate(bounds, -inset, -inset), radius, radius, _outlinePaint);
	}

	private void DrawPreviewCard(SKCanvas canvas, PreviewCard card, PreviewContent content, PreviewHit? hover,
		bool pressed, bool rightToLeft)
	{
		bool onCard = hover is { Action: PreviewAction.Card };
		if (onCard || content.Active)
		{
			byte highlightAlpha = hover switch
			{
				{ Action: PreviewAction.Card } when pressed => 22,
				{ Action: PreviewAction.Card } => 36,
				_ => 18
			};
			_highlightPaint.Color = GetContrastColor().WithAlpha(highlightAlpha);
			canvas.DrawRoundRect(ToSKRect(card.Card), CardCornerRadius, CardCornerRadius, _highlightPaint);
		}
		if (content.Icon is { } icon)
		{
			DrawIcon(canvas, icon, ToSKRect(card.Icon));
		}
		DrawCardTitle(canvas, content.Title, card.Title, rightToLeft);
		DrawCloseButton(canvas, ToSKRect(card.Close), hover is { Action: PreviewAction.Close }, pressed);
		if (content.MediaControls is { } media && card.MediaToolbar.Width > 0f)
		{
			DrawMediaControls(canvas, card, media, hover, pressed);
		}
		DrawPreviewContent(canvas, card, content);
	}

	private void DrawCloseButton(SKCanvas canvas, SKRect bounds, bool hovered, bool pressed)
	{
		if (hovered)
		{
			_closeFillPaint.Color = pressed ? CloseButtonColor.WithAlpha(200) : CloseButtonColor;
			canvas.DrawRoundRect(bounds, CloseButtonCornerRadius, CloseButtonCornerRadius, _closeFillPaint);
		}
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.X, bounds.MidX, bounds.MidY, CloseGlyphSize,
			hovered ? SKColors.White : GetCloseGlyphColor());
	}

	private void DrawMediaControls(SKCanvas canvas, PreviewCard card, PreviewMediaControls media, PreviewHit? hover, bool pressed)
	{
		DrawMediaButton(canvas, ToSKRect(card.Previous), GlimbarIcon.SkipBack, MediaSkipGlyphSize, media.CanSkipPrevious,
			hover is { Action: PreviewAction.Previous }, pressed, filled: false);
		DrawMediaButton(canvas, ToSKRect(card.PlayPause), media.IsPlaying ? GlimbarIcon.Pause : GlimbarIcon.Play,
			MediaPlayPauseGlyphSize, true, hover is { Action: PreviewAction.PlayPause }, pressed, filled: true);
		DrawMediaButton(canvas, ToSKRect(card.Next), GlimbarIcon.SkipForward, MediaSkipGlyphSize, media.CanSkipNext,
			hover is { Action: PreviewAction.Next }, pressed, filled: false);
	}

	private void DrawMediaButton(SKCanvas canvas, SKRect bounds, GlimbarIcon icon, float glyphSize, bool enabled,
		bool hovered, bool pressed, bool filled)
	{
		if (enabled && hovered)
		{
			_mediaHighlightPaint.Color = GetContrastColor().WithAlpha(pressed ? (byte)48 : (byte)30);
			canvas.DrawRoundRect(bounds, MediaButtonCornerRadius, MediaButtonCornerRadius, _mediaHighlightPaint);
		}
		SKColor color = enabled ? GetTitleColor() : GetContrastColor().WithAlpha(_lightSurface ? (byte)86 : (byte)92);
		IconPainter.DrawCenteredIcon(canvas, icon, bounds.MidX, bounds.MidY, glyphSize, color, filled);
	}

	private void DrawPreviewContent(SKCanvas canvas, PreviewCard card, PreviewContent content)
	{
		SKRect room = ToSKRect(card.PictureRoom);
		_backgroundPaint.Color = GetContrastColor().WithAlpha(20);
		canvas.DrawRoundRect(room, PictureCornerRadius, PictureCornerRadius, _backgroundPaint);
		if (content.Picture is { } picture)
		{
			SKRect pictureBounds = ToSKRect(card.Picture);
			using var restore = new SKAutoCanvasRestore(canvas);
			_pictureClip.SetRect(pictureBounds, PictureCornerRadius, PictureCornerRadius);
			canvas.ClipRoundRect(_pictureClip, SKClipOperation.Intersect, antialias: true);
			canvas.DrawImage(picture, pictureBounds, new SKSamplingOptions(SKCubicResampler.Mitchell), _picturePaint);
			return;
		}

		if ((content.LargeIcon ?? content.Icon) is { } fallbackIcon)
		{
			float size = MathF.Min(MaxFallbackIconSize, MathF.Min(room.Width, room.Height) - 8f);
			if (size > 4f)
			{
				DrawIcon(canvas, fallbackIcon, SKRect.Create(room.MidX - size / 2f, room.MidY - size / 2f, size, size));
			}
		}
	}

	private void DrawIcon(SKCanvas canvas, SKImage image, SKRect bounds)
	{
		bounds = SnapIconBounds(bounds);
		if (SharedIconSizes != null && image.Width == image.Height && image.Width > bounds.Width * _renderScale + 0.5f)
			image = SharedIconSizes.Fit(image, (int)MathF.Round(bounds.Width * _renderScale));
		bool nativeSize = Math.Abs(image.Width - bounds.Width * _renderScale) < 0.5f
			&& Math.Abs(image.Height - bounds.Height * _renderScale) < 0.5f;
		var sampling = nativeSize ? new SKSamplingOptions(SKFilterMode.Nearest) : new SKSamplingOptions(SKCubicResampler.Mitchell);
		canvas.DrawImage(image, bounds, sampling, _iconPaint);
	}

	private SKRect SnapIconBounds(SKRect bounds)
	{
		float Snap(float value) => MathF.Round(value * _renderScale) / _renderScale;
		return SKRect.Create(Snap(bounds.Left), Snap(bounds.Top), Snap(bounds.Width), Snap(bounds.Height));
	}

	private static SKRect ToSKRect(PreviewRect rect) => new(rect.Left, rect.Top, rect.Right, rect.Bottom);

	public void RefreshLanguageFont()
	{
		_titleFont.Dispose();
		_titleFont = CreateTitleFont();
		_fittedTitles.Clear();
	}

	private static SKFont CreateTitleFont()
	{
		SKTypeface typeface = FontCatalog.GetTypefaceForCurrentLanguage(SKFontStyleWeight.Medium)
			?? SKTypeface.FromFamilyName("Segoe UI Variable", SKFontStyleWeight.Medium, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright);
		return new SKFont(typeface)
		{
			Subpixel = true,
			Edging = SKFontEdging.SubpixelAntialias,
			Hinting = FontCatalog.GetHintingMode(typeface)
		};
	}

	private void DrawCardTitle(SKCanvas canvas, string title, PreviewRect bounds, bool rightToLeft)
	{
		if (bounds.Width <= 0f)
		{
			return;
		}
		_titlePaint.Color = GetTitleColor();
		float baseline = bounds.Top + bounds.Height / 2f + _titleFont.Size * 0.36f;
		float x = rightToLeft ? bounds.Right : bounds.Left;
		SKTextAlign alignment = rightToLeft ? SKTextAlign.Right : SKTextAlign.Left;
		_textShaper.DrawText(canvas, GetFittedTitle(title, bounds.Width), x, baseline, alignment, _titleFont, _titlePaint);
	}

	private string GetFittedTitle(string title, float width)
	{
		if (_fittedTitles.TryGetValue((title, width), out string? cached))
		{
			return cached;
		}
		if (_fittedTitles.Count > 64)
		{
			_fittedTitles.Clear();
		}
		return _fittedTitles[(title, width)] = _textShaper.Ellipsize(NormalizeTitle(title), _titleFont, width);
	}

	private static string NormalizeTitle(string title) => title.ReplaceLineEndings(" ").Trim();

	internal void ResetBackdrop()
	{
		_nativeGlass.Reset();
		_glassBackgroundShader?.Dispose();
		_glassBackgroundShader = null;
		_glassBackgroundKey = null;
	}

	public void Dispose()
	{
		_opacityPaint.Dispose();
		_panelFillPaint.Dispose();
		_glassPaint.Dispose();
		_outlinePaint.Dispose();
		_highlightPaint.Dispose();
		_closeFillPaint.Dispose();
		_mediaHighlightPaint.Dispose();
		_backgroundPaint.Dispose();
		_picturePaint.Dispose();
		_iconPaint.Dispose();
		_titlePaint.Dispose();
		_panelClip.Dispose();
		_pictureClip.Dispose();
		_nativeGlass.Dispose();
		_glassBackgroundShader?.Dispose();
		_titleFont.Dispose();
		_textShaper.Dispose();
	}
}
