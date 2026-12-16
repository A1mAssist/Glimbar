using System;
using System.IO;
using System.Linq;
using System.Windows.Media;
using Glimbar.App;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using SkiaSharp;
using Brush = System.Windows.Media.Brush;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	internal static Brush ControlBorderBrush => _controlBorderBrush;

	private static void ApplyThemeSettings(AppSettings settings)
	{
		ThemePalette palette = ThemePalette.Resolve(settings.Surface, settings.Accent, settings.AccentCustom);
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
		_uiScale = SettingValueCoercion.CoerceSpeed(settings.WindowTextSize, AccessibilitySettings.GetTextScalePercent());
		bool highContrast = SettingValueCoercion.CoerceBool(settings.HigherContrast, AccessibilitySettings.IsHighContrastEnabled());
		_mutedTextBrush = palette.LightSurface
			? (highContrast ? CreateRgbBrush(62, 61, 58) : CreateRgbBrush(95, 93, 88))
			: (highContrast ? CreateRgbBrush(210, 208, 201) : CreateRgbBrush(153, 150, 143));
		_secondaryTextBrush = palette.LightSurface
			? (highContrast ? CreateRgbBrush(46, 45, 42) : CreateRgbBrush(94, 92, 88))
			: (highContrast ? CreateRgbBrush(222, 219, 211) : CreateRgbBrush(185, 182, 174));
	}

	private static Color GetSurfaceColor() =>
		_windowSurfaceBrush is SolidColorBrush surface ? surface.Color : Colors.Black;

	private static FontFamily CreateFontFamily(string fontName, string fallbackName)
	{
		// WPF's default en-US fallback can alternate Japanese and Traditional Chinese faces within a word.
		// Prefix the bundled Chinese family with ./# so a system-installed copy cannot win the match.
		string chineseBundled = "./#" + string.Join(", ./#", FontCatalog.SimplifiedChineseFamilies.Take(1));
		string systemChinese = string.Join(", ", FontCatalog.SimplifiedChineseFamilies.Skip(1));
		string familyList = "./#" + fontName + ", " + chineseBundled + ", " + systemChinese + ", " + fallbackName;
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

	private static void ApplyThemePalette(bool lightSurface)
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
		ToggleSwitch.ApplyTheme(lightSurface);
		CompactSlider.SetDarkTheme(lightSurface);
		_lightSurface = lightSurface;
	}

	private static void ApplyAccentColor(Color accentColor)
	{
		_highlightBrush = CreateArgbBrush(accentColor.R, accentColor.G, accentColor.B, byte.MaxValue);
		_accentBrush = _themeForegroundBrush;
		_onAccentTextBrush = _themeBackgroundBrush;
		_toggleOnTrackBrush = (_lightSurface ? CreateRgbBrush(58, 58, 60) : CreateRgbBrush(220, 217, 210));
		_toggleOnTextBrush = _themeBackgroundBrush;
		ToggleSwitch.ApplyAccentColors(_themeForegroundColor, _themeBackgroundColor);
		CompactSlider.SetAccentColor(_themeForegroundColor);
	}

	private static Color ResolveThemeColor(string theme, string colorKey, string? customAccent = null)
	{
		SKColor sKColor = ThemePalette.Resolve(theme, colorKey, customAccent).Accent;
		return Color.FromRgb(sKColor.Red, sKColor.Green, sKColor.Blue);
	}

	private static Brush CreateArgbBrush(byte red, byte green, byte blue, byte alpha)
	{
		SolidColorBrush solidColorBrush = new SolidColorBrush(Color.FromArgb(alpha, red, green, blue));
		solidColorBrush.Freeze();
		return solidColorBrush;
	}

	private static Brush CreateRgbBrush(byte red, byte green, byte blue)
	{
		SolidColorBrush solidColorBrush = new SolidColorBrush(Color.FromRgb(red, green, blue));
		solidColorBrush.Freeze();
		return solidColorBrush;
	}
}
