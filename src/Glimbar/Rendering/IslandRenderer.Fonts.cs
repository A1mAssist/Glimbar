using System;
using System.Diagnostics.CodeAnalysis;
using Glimbar.Rendering.Painters;
using Glimbar.Windowing;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace Glimbar.Rendering;

public sealed partial class IslandRenderer
{
	[MemberNotNull(nameof(_titleFont), nameof(_bodyFont), nameof(_captionFont), nameof(_largeTitleFont),
		nameof(_monoCaptionFont), nameof(_monoTitleFont), nameof(_monoBodyFont))]
	public void ReloadFonts()
	{
		_painters.ResetCaches(false);
		_titleShaper?.Dispose();
		_titleShaper = null;
		ClearTextShapeCache();
		ClearGlyphAtlasCache();
		ClearFontAndLayoutCaches();
		DisposePanelFonts();
		ResetDayClockResources(false);
		ResetTileCaches(false);

		_titleFont = CreateFont(SKFontStyleWeight.SemiBold, _metrics.TitleSize);
		_bodyFont = CreateFont(SKFontStyleWeight.Normal, _metrics.SubtitleSize);
		_captionFont = CreateFont(SKFontStyleWeight.Medium, _metrics.ClockSize);
		_largeTitleFont = CreateFont(SKFontStyleWeight.SemiBold, 26f);
		_requiresShaping = GlimbarLocalization.CurrentLanguage.Shaped;
		if (_requiresShaping) _titleShaper = new SKShaper(_titleFont.Typeface);

		// Scripts that need shaping use the same typeface as the surrounding text.
		var mono = _requiresShaping ? null : FontCatalog.GetMonospacedTypeface(SKFontStyleWeight.Medium);
		_monoCaptionFont = CreateMonospacedFont(mono, _captionFont);
		_monoTitleFont = CreateMonospacedFont(mono, _largeTitleFont);
		_monoBodyFont = CreateMonospacedFont(mono, _bodyFont);
	}

	private static SKFont CreateMonospacedFont(SKTypeface? face, SKFont fallback) =>
		face == null ? fallback : new SKFont(face, fallback.Size)
		{
			Subpixel = true,
			Edging = SKFontEdging.SubpixelAntialias,
			Hinting = SKFontHinting.None
		};

	private void ClearFontAndLayoutCaches()
	{
		foreach (SKShaper value in _shaperCache.Values)
		{
			value.Dispose();
		}
		_shaperCache.Clear();
		foreach (SKFont value2 in _fontCache.Values)
		{
			value2.Dispose();
		}
		_fontCache.Clear();
		_typefaceCache.Clear();
		_textGlyphFitCache.Clear();
		_measuredTrackTitle = "";
		_measuredTrackWidth = 0;
		_overlayLayout = null;
		_ellipsizedTextCache.Clear();
		_previewTextCache.Clear();
		_wrappedTextCache.Clear();
		_spacedTextLayoutCache.Clear();
	}

	private void DisposePanelFonts()
	{
		_mediaTitleFont?.Dispose();
		_mediaCaptionFont?.Dispose();
		_mediaTitleFont = _mediaCaptionFont = null;
		if (_titleFont != null)
		{
			if (_monoCaptionFont != _captionFont)
			{
				_monoCaptionFont.Dispose();
			}
			if (_monoTitleFont != _largeTitleFont)
			{
				_monoTitleFont.Dispose();
			}
			if (_monoBodyFont != _bodyFont)
			{
				_monoBodyFont.Dispose();
			}
			_titleFont.Dispose();
			_bodyFont.Dispose();
			_captionFont.Dispose();
			_largeTitleFont.Dispose();
		}
	}

	private static SKFont CreateFont(SKFontStyleWeight weight, float size)
	{
		var face = FontCatalog.GetTypefaceForCurrentLanguage(weight) ?? FontCatalog.GetSelectedTypeface(SKFontStyleWeight.Normal)
			?? SKTypeface.FromFamilyName(FindInstalledFontFamily("Segoe UI Variable Text", "Segoe UI"),
				weight, SKFontStyleWidth.Normal, SKFontStyleSlant.Upright);
		return new SKFont(face, size)
		{
			Subpixel = true,
			Edging = SKFontEdging.SubpixelAntialias,
			Hinting = FontCatalog.GetHintingMode(face)
		};
	}

	private static string FindInstalledFontFamily(params string[] candidates)
	{
		using SKFontManager manager = SKFontManager.Default;
		foreach (string family in candidates)
		{
			using SKTypeface face = manager.MatchFamily(family);
			if (face != null && string.Equals(face.FamilyName, family, StringComparison.OrdinalIgnoreCase))
			{
				return family;
			}
		}
		return candidates[^1];
	}
}
