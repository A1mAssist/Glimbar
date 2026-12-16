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

	private const float CloseGlyphSize = 11f;
	private const float CloseButtonCornerRadius = 7f;
	private const float MaxFallbackIconSize = 32f;
	private const byte GlassTintAlpha = 89;
	private static readonly SKColor CloseButtonColor = new(229, 62, 53);

	private readonly TextShaperCache _textShaper = new();
	private readonly Dictionary<(string Title, float Width), string> _fittedTitles = new();
	private SKFont _titleFont = CreateTitleFont();
	private bool _lightSurface;
	private float _renderScale = 1f;

	public ThemePalette Theme { get; set; } = ThemePalette.Resolve("black", "white");
	public SKPointI ScreenOrigin { get; set; }
	public GlassBackdrop? Backdrop { get; set; }

	public bool CanUseDisplayPixelGeometry() => Theme.Pill.Alpha == byte.MaxValue || (Theme.Glass && Backdrop is not null);

	private SKColor GetContrastColor() => _lightSurface ? SKColors.Black : SKColors.White;

	private SKColor GetTitleColor() => _lightSurface ? new SKColor(28, 28, 30) : SKColors.White.WithAlpha(242);

	private SKColor GetCloseGlyphColor() => _lightSurface ? new SKColor(28, 28, 30, 160) : SKColors.White.WithAlpha(180);

	// The DWM thumbnails and pointer hit tests use the same offset in layout coordinates.
	public static float GetSlideOffset(float fadeProgress) => SlideDistance * (1f - Math.Clamp(fadeProgress, 0f, 1f));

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
		canvas.Scale(dpiScale);
		canvas.Translate(0f, GetSlideOffset(fadeProgress));
		if (fadeProgress < 1f)
		{
			// Composite the whole panel once so overlapping elements fade together.
			using var opacity = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255f * fadeProgress)) };
			canvas.SaveLayer(opacity);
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
		if (Theme.Glass && TryDrawGlassBackground(canvas, bounds))
		{
			return;
		}
		using var fill = new SKPaint { Color = Theme.Pill, IsAntialias = true };
		canvas.DrawRoundRect(bounds, PanelCornerRadius, PanelCornerRadius, fill);
	}

	private bool TryDrawGlassBackground(SKCanvas canvas, SKRect bounds)
	{
		if (Backdrop is not { } backdrop)
		{
			return false;
		}
		SKMatrix transform = canvas.TotalMatrix;
		SKRect pixelBounds = transform.MapRect(bounds);
		using SKShader? shader = LiquidGlassShader.CreateGlassShader(backdrop, pixelBounds,
			PanelCornerRadius * transform.ScaleX, transform.ScaleX, Theme.Pill, ScreenOrigin);
		if (shader is null)
		{
			return false;
		}

		using (new SKAutoCanvasRestore(canvas))
		{
			using var clip = new SKRoundRect(bounds, PanelCornerRadius);
			canvas.ClipRoundRect(clip, SKClipOperation.Intersect, antialias: true);
			canvas.ResetMatrix();
			using var glass = new SKPaint { Shader = shader, IsAntialias = true };
			canvas.DrawRect(SKRect.Inflate(pixelBounds, 2f, 2f), glass);
		}
		using var tint = new SKPaint { Color = Theme.Pill.WithAlpha(GlassTintAlpha), IsAntialias = true };
		canvas.DrawRoundRect(bounds, PanelCornerRadius, PanelCornerRadius, tint);
		return true;
	}

	private void DrawPanelOutline(SKCanvas canvas, SKRect bounds, float dpiScale)
	{
		using var outline = new SKPaint
		{
			Color = Theme.Edge?.WithAlpha(102) ?? GetContrastColor().WithAlpha((byte)(Theme.Glass ? 48 : 30)),
			IsAntialias = true,
			Style = SKPaintStyle.Stroke,
			StrokeWidth = 1f / dpiScale
		};
		float inset = 0.5f / dpiScale;
		float radius = PanelCornerRadius - inset;
		canvas.DrawRoundRect(SKRect.Inflate(bounds, -inset, -inset), radius, radius, outline);
	}

	private void DrawPreviewCard(SKCanvas canvas, PreviewCard card, PreviewContent content, PreviewHit? hover,
		bool pressed, bool rightToLeft)
	{
		if (hover.HasValue || content.Active)
		{
			byte highlightAlpha = hover switch
			{
				null => 18,
				{ OnClose: false } when pressed => 22,
				_ => 36
			};
			using var highlight = new SKPaint { Color = GetContrastColor().WithAlpha(highlightAlpha), IsAntialias = true };
			canvas.DrawRoundRect(ToSKRect(card.Card), CardCornerRadius, CardCornerRadius, highlight);
		}
		if (content.Icon is { } icon)
		{
			DrawIcon(canvas, icon, ToSKRect(card.Icon));
		}
		DrawCardTitle(canvas, content.Title, card.Title, rightToLeft);
		DrawCloseButton(canvas, ToSKRect(card.Close), hover?.OnClose ?? false, pressed);
		DrawPreviewContent(canvas, card, content);
	}

	private void DrawCloseButton(SKCanvas canvas, SKRect bounds, bool hovered, bool pressed)
	{
		if (hovered)
		{
			using var fill = new SKPaint
			{
				Color = pressed ? CloseButtonColor.WithAlpha(200) : CloseButtonColor,
				IsAntialias = true
			};
			canvas.DrawRoundRect(bounds, CloseButtonCornerRadius, CloseButtonCornerRadius, fill);
		}
		IconPainter.DrawCenteredIcon(canvas, GlimbarIcon.X, bounds.MidX, bounds.MidY, CloseGlyphSize,
			hovered ? SKColors.White : GetCloseGlyphColor());
	}

	private void DrawPreviewContent(SKCanvas canvas, PreviewCard card, PreviewContent content)
	{
		SKRect room = ToSKRect(card.PictureRoom);
		using var background = new SKPaint { Color = GetContrastColor().WithAlpha(20), IsAntialias = true };
		canvas.DrawRoundRect(room, PictureCornerRadius, PictureCornerRadius, background);
		if (content.Picture is { } picture)
		{
			SKRect pictureBounds = ToSKRect(card.Picture);
			using var restore = new SKAutoCanvasRestore(canvas);
			using var clip = new SKRoundRect(pictureBounds, PictureCornerRadius);
			canvas.ClipRoundRect(clip, SKClipOperation.Intersect, antialias: true);
			using var paint = new SKPaint { IsAntialias = true };
			canvas.DrawImage(picture, pictureBounds, new SKSamplingOptions(SKCubicResampler.Mitchell), paint);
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
		bool nativeSize = Math.Abs(image.Width - bounds.Width * _renderScale) < 0.5f
			&& Math.Abs(image.Height - bounds.Height * _renderScale) < 0.5f;
		var sampling = nativeSize ? new SKSamplingOptions(SKFilterMode.Nearest) : new SKSamplingOptions(SKCubicResampler.Mitchell);
		using var paint = new SKPaint { IsAntialias = false };
		canvas.DrawImage(image, bounds, sampling, paint);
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
		using var paint = new SKPaint { Color = GetTitleColor(), IsAntialias = true };
		float baseline = bounds.Top + bounds.Height / 2f + _titleFont.Size * 0.36f;
		float x = rightToLeft ? bounds.Right : bounds.Left;
		SKTextAlign alignment = rightToLeft ? SKTextAlign.Right : SKTextAlign.Left;
		_textShaper.DrawText(canvas, GetFittedTitle(title, bounds.Width), x, baseline, alignment, _titleFont, paint);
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

	public void Dispose()
	{
		_titleFont.Dispose();
		_textShaper.Dispose();
	}
}
