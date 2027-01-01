using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Glimbar.App;
using Glimbar.Core.Agents.Activity;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Scene;
using SkiaSharp;
using Brush = System.Windows.Media.Brush;

namespace Glimbar.Windowing;

internal sealed partial class ThemeService
{
	private readonly WindowIconService _iconService;
	private Brush _windowSurfaceBrush = CreateRgbBrush(28, 28, 30);
	private Brush _glassBackgroundBrush = CreateArgbBrush(20, 20, 24, 153);
	private bool _glassEnabled;
	private Brush _rowHoverBackgroundBrush = CreateArgbBrush(239, 237, 232, 18);
	private Brush _controlBorderBrush = CreateArgbBrush(239, 237, 232, 38);
	private Brush _rowSelectedBackgroundBrush = CreateArgbBrush(239, 237, 232, 26);
	private Brush _rowSubtleBackgroundBrush = CreateArgbBrush(239, 237, 232, 8);
	private Brush _rowBorderBrush = CreateArgbBrush(239, 237, 232, 38);
	private Brush _primaryTextBrush = CreateRgbBrush(239, 237, 232);
	private Brush _secondaryTextBrush = CreateRgbBrush(185, 182, 174);
	private Brush _accentBrush = CreateRgbBrush(10, 132, byte.MaxValue);
	private Brush _onAccentTextBrush = Brushes.White;
	private Brush _toggleOnTrackBrush = CreateRgbBrush(59, 157, byte.MaxValue);
	private Brush _toggleOnTextBrush = Brushes.Black;
	private Brush _accentTextBrush = CreateRgbBrush(10, 132, byte.MaxValue);
	private Color _themeForegroundColor = Color.FromRgb(239, 237, 232);
	private Color _themeBackgroundColor = Color.FromRgb(12, 12, 14);
	private Brush _themeForegroundBrush = CreateRgbBrush(239, 237, 232);
	private Brush _themeBackgroundBrush = CreateRgbBrush(12, 12, 14);
	private Brush _mutedTextBrush = CreateRgbBrush(125, 123, 118);
	private Brush _highlightBrush = CreateRgbBrush(10, 132, byte.MaxValue);
	private static readonly ThreadLocal<FontFamily> BodyFont = new(() => CreateFontFamily("Sora", "Segoe UI Variable Text, Segoe UI"));
	private static readonly ThreadLocal<FontFamily> MonoFont = new(() => CreateFontFamily("IBM Plex Mono", "Consolas"));
	private readonly FontFamily _bodyFontFamily = BodyFont.Value!;
	private readonly FontFamily _monoFontFamily = MonoFont.Value!;
	private bool _lightSurface;
	private double _uiScale = 1.0;
	private ChromaFinish? _chromaFinish;
	private ToggleTheme _toggleTheme = ToggleTheme.CreateDefault();
	private CompactSliderTheme _compactSliderTheme = CompactSliderTheme.CreateDefault();

	internal ThemeService(WindowIconService iconService)
	{
		_iconService = iconService;
	}

	internal Brush WindowSurfaceBrush => _windowSurfaceBrush;
	internal Brush GlassBackgroundBrush => _glassBackgroundBrush;
	internal bool GlassEnabled => _glassEnabled;
	internal bool ShowGarland { get; private set; }
	internal Brush RowHoverBackgroundBrush => _rowHoverBackgroundBrush;
	internal Brush ControlBorderBrush => _controlBorderBrush;
	internal Brush RowSelectedBackgroundBrush => _rowSelectedBackgroundBrush;
	internal Brush RowSubtleBackgroundBrush => _rowSubtleBackgroundBrush;
	internal Brush RowBorderBrush => _rowBorderBrush;
	internal Brush PrimaryTextBrush => _primaryTextBrush;
	internal Brush SecondaryTextBrush => _secondaryTextBrush;
	internal Brush AccentBrush => _accentBrush;
	internal Brush OnAccentTextBrush => _onAccentTextBrush;
	internal Brush ToggleOnTrackBrush => _toggleOnTrackBrush;
	internal Brush ToggleOnTextBrush => _toggleOnTextBrush;
	internal Brush AccentTextBrush => _accentTextBrush;
	internal Color ThemeForegroundColor => _themeForegroundColor;
	internal Color ThemeBackgroundColor => _themeBackgroundColor;
	internal Brush ThemeForegroundBrush => _themeForegroundBrush;
	internal Brush ThemeBackgroundBrush => _themeBackgroundBrush;
	internal Brush MutedTextBrush => _mutedTextBrush;
	internal Brush HighlightBrush => _highlightBrush;
	internal FontFamily BodyFontFamily => _bodyFontFamily;
	internal FontFamily MonoFontFamily => _monoFontFamily;
	internal bool LightSurface => _lightSurface;
	internal double UiScale => _uiScale;
	internal ChromaFinish? ChromaFinish => _chromaFinish;
	internal ToggleTheme ToggleTheme => _toggleTheme;
	internal CompactSliderTheme CompactSliderTheme => _compactSliderTheme;

	internal void ApplyThemeSettings(AppSettings settings) =>
		ApplyThemePalette(ThemePalette.Resolve(settings.Surface, settings.Accent, settings.AccentCustom), settings);

	internal void ApplyThemePalette(ThemePalette palette, AppSettings? settings = null)
	{
		ApplyThemePalette(palette.LightSurface);
		_windowSurfaceBrush = CreateArgbBrush(palette.Pill.Red, palette.Pill.Green, palette.Pill.Blue, byte.MaxValue);
		_glassBackgroundBrush = CreateArgbBrush(palette.Pill.Red, palette.Pill.Green, palette.Pill.Blue, 242);
		_glassEnabled = palette.Glass;
		ShowGarland = LightGarlandPainter.IsChristmasTheme(palette);
		_chromaFinish = palette.Chroma;
		_accentBrush = CreateArgbBrush(palette.Accent.Red, palette.Accent.Green, palette.Accent.Blue, byte.MaxValue);
		AccentPalette accentPalette = palette.Palette;
		_onAccentTextBrush = CreateRgbBrush(accentPalette.Text.R, accentPalette.Text.G, accentPalette.Text.B);
		_toggleOnTrackBrush = CreateRgbBrush(accentPalette.HoverFill.R, accentPalette.HoverFill.G, accentPalette.HoverFill.B);
		_toggleOnTextBrush = CreateRgbBrush(accentPalette.HoverText.R, accentPalette.HoverText.G, accentPalette.HoverText.B);
		_accentTextBrush = CreateRgbBrush(accentPalette.AsText.R, accentPalette.AsText.G, accentPalette.AsText.B);
		ApplyAccentColor(Color.FromRgb(palette.Accent.Red, palette.Accent.Green, palette.Accent.Blue));
		_uiScale = SettingValueCoercion.CoerceSpeed(settings?.WindowTextSize ?? 0, AccessibilitySettings.GetTextScalePercent());
		bool highContrast = SettingValueCoercion.CoerceBool(settings?.HigherContrast, AccessibilitySettings.IsHighContrastEnabled());
		_mutedTextBrush = palette.LightSurface
			? (highContrast ? CreateRgbBrush(62, 61, 58) : CreateRgbBrush(95, 93, 88))
			: (highContrast ? CreateRgbBrush(210, 208, 201) : CreateRgbBrush(153, 150, 143));
		_secondaryTextBrush = palette.LightSurface
			? (highContrast ? CreateRgbBrush(46, 45, 42) : CreateRgbBrush(94, 92, 88))
			: (highContrast ? CreateRgbBrush(222, 219, 211) : CreateRgbBrush(185, 182, 174));
	}

	internal void ApplyMenuPalette(ThemePalette palette)
	{
		ApplyThemePalette(palette);
		// Allow for the opposite extreme of backdrop brightness showing through the tint.
		var ink = LightSurface ? AccentPalette.Black : AccentPalette.White;
		Brush Wash(byte alpha) => CreateArgbBrush(ink.R, ink.G, ink.B, alpha);
		_rowSubtleBackgroundBrush = Wash(15);
		_rowHoverBackgroundBrush = Wash(27);
		_rowSelectedBackgroundBrush = CreateArgbBrush(palette.Accent.Red, palette.Accent.Green, palette.Accent.Blue, 38);
		_secondaryTextBrush = LightSurface ? CreateRgbBrush(47, 47, 53) : CreateRgbBrush(228, 228, 233);
		_mutedTextBrush = LightSurface ? CreateRgbBrush(62, 62, 67) : CreateRgbBrush(207, 207, 214);
		var background = ColorMath.Blend(ThemePalette.ToRgb(palette.Pill), ink, .38);
		var accent = AccentPalette.FromColors(ThemePalette.ToRgb(palette.Accent), background).AsText;
		_accentTextBrush = CreateRgbBrush(accent.R, accent.G, accent.B);
	}

	internal Color GetSurfaceColor() =>
		_windowSurfaceBrush is SolidColorBrush surface ? surface.Color : Colors.Black;

	private static FontFamily CreateFontFamily(string fontName, string fallbackName)
	{
		// Use the bundled Latin face first, then Windows' native Simplified Chinese UI face.
		// System families stay unprefixed because ./# looks only inside the bundled font directory.
		string systemChinese = string.Join(", ", FontCatalog.SimplifiedChineseFamilies);
		string familyList = "./#" + fontName + ", " + systemChinese + ", " + fallbackName;
		try
		{
			if (Directory.Exists(FontCatalog.FontsDirectory))
			{
				return new FontFamily(new Uri(FontCatalog.FontsDirectory.TrimEnd('\\') + "\\"), familyList);
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Settings font " + fontName + ": " + exception.Message);
		}
		return new FontFamily(string.Join(", ", FontCatalog.SimplifiedChineseFamilies) + ", " + fallbackName);
	}

	private void ApplyThemePalette(bool lightSurface)
	{
		_themeForegroundColor = (lightSurface ? Color.FromRgb(28, 28, 30) : Color.FromRgb(239, 237, 232));
		_themeBackgroundColor = (lightSurface ? Color.FromRgb(239, 237, 232) : Color.FromRgb(12, 12, 14));
		_themeForegroundBrush = CreateRgbBrush(_themeForegroundColor.R, _themeForegroundColor.G, _themeForegroundColor.B);
		_themeBackgroundBrush = CreateRgbBrush(_themeBackgroundColor.R, _themeBackgroundColor.G, _themeBackgroundColor.B);
		_primaryTextBrush = _themeForegroundBrush;
		Color overlay = lightSurface ? Colors.Black : Color.FromRgb(239, 237, 232);
		Brush OverlayBrush(byte alpha) => CreateArgbBrush(overlay.R, overlay.G, overlay.B, alpha);
		_rowHoverBackgroundBrush = OverlayBrush((byte)(lightSurface ? 13 : 18));
		_controlBorderBrush = OverlayBrush((byte)(lightSurface ? 31 : 38));
		_rowSelectedBackgroundBrush = OverlayBrush((byte)(lightSurface ? 20 : 26));
		_rowSubtleBackgroundBrush = OverlayBrush(8);
		_rowBorderBrush = OverlayBrush((byte)(lightSurface ? 31 : 38));
		_toggleTheme = _toggleTheme with
		{
			UncheckedBorder = ToggleTheme.CreateBrush((byte)(lightSurface ? 199 : 58), (byte)(lightSurface ? 198 : 58), (byte)(lightSurface ? 194 : 64)),
			UncheckedThumb = ToggleTheme.CreateBrush((byte)(lightSurface ? 142 : 125), (byte)(lightSurface ? 140 : 123), (byte)(lightSurface ? 136 : 118))
		};
		Color sliderOverlay = lightSurface ? Colors.Black : Color.FromRgb(239, 237, 232);
		Brush sliderTrack = CreateArgbBrush(sliderOverlay.R, sliderOverlay.G, sliderOverlay.B, 36);
		Pen sliderThumb = new(CreateRgbBrush((byte)(lightSurface ? 255 : 12), (byte)(lightSurface ? 255 : 12), (byte)(lightSurface ? 255 : 14)), 3.0);
		sliderThumb.Freeze();
		_compactSliderTheme = _compactSliderTheme with { Track = sliderTrack, ThumbPen = sliderThumb };
		_lightSurface = lightSurface;
	}

	private void ApplyAccentColor(Color accentColor)
	{
		_highlightBrush = CreateArgbBrush(accentColor.R, accentColor.G, accentColor.B, byte.MaxValue);
		_accentBrush = _themeForegroundBrush;
		_onAccentTextBrush = _themeBackgroundBrush;
		_toggleOnTrackBrush = (_lightSurface ? CreateRgbBrush(58, 58, 60) : CreateRgbBrush(220, 217, 210));
		_toggleOnTextBrush = _themeBackgroundBrush;
		bool lightAccentThumb = 0.299 * _themeForegroundColor.R + 0.587 * _themeForegroundColor.G + 0.114 * _themeForegroundColor.B > 150.0;
		_toggleTheme = _toggleTheme with
		{
			CheckedTrack = CreateRgbBrush(_themeForegroundColor.R, _themeForegroundColor.G, _themeForegroundColor.B),
			CheckedThumb = lightAccentThumb
				? CreateRgbBrush(_themeBackgroundColor.R, _themeBackgroundColor.G, _themeBackgroundColor.B)
				: Brushes.White
		};
		_compactSliderTheme = _compactSliderTheme with
		{
			Accent = CreateRgbBrush(_themeForegroundColor.R, _themeForegroundColor.G, _themeForegroundColor.B)
		};
	}

	internal Color ResolveThemeColor(string theme, string colorKey, string? customAccent = null)
	{
		SKColor sKColor = ThemePalette.Resolve(theme, colorKey, customAccent).Accent;
		return Color.FromRgb(sKColor.Red, sKColor.Green, sKColor.Blue);
	}

	internal static Brush CreateArgbBrush(byte red, byte green, byte blue, byte alpha)
	{
		SolidColorBrush solidColorBrush = new SolidColorBrush(Color.FromArgb(alpha, red, green, blue));
		solidColorBrush.Freeze();
		return solidColorBrush;
	}

	internal static Brush CreateRgbBrush(byte red, byte green, byte blue)
	{
		SolidColorBrush solidColorBrush = new SolidColorBrush(Color.FromRgb(red, green, blue));
		solidColorBrush.Freeze();
		return solidColorBrush;
	}

	private ImageSource RenderGlimbarIcon(GlimbarIcon icon, double size, bool filled = false) =>
		_iconService.RenderGlimbarIcon(icon, size, filled);
}
