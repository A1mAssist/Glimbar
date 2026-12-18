using System.Windows;
using System.Windows.Media;
using Glimbar.App;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static Brush _windowSurfaceBrush => _themeService.WindowSurfaceBrush;
	private static Brush _glassBackgroundBrush => _themeService.GlassBackgroundBrush;
	private static bool _glassEnabled => _themeService.GlassEnabled;
	internal static bool ShowGarland => _themeService.ShowGarland;
	private static Brush _rowHoverBackgroundBrush => _themeService.RowHoverBackgroundBrush;
	internal static Brush ControlBorderBrush => _themeService.ControlBorderBrush;
	private static Brush _controlBorderBrush => _themeService.ControlBorderBrush;
	private static Brush _rowSelectedBackgroundBrush => _themeService.RowSelectedBackgroundBrush;
	private static Brush _rowSubtleBackgroundBrush => _themeService.RowSubtleBackgroundBrush;
	private static Brush _rowBorderBrush => _themeService.RowBorderBrush;
	private static Brush _primaryTextBrush => _themeService.PrimaryTextBrush;
	private static Brush _secondaryTextBrush => _themeService.SecondaryTextBrush;
	internal static Brush _accentBrush => _themeService.AccentBrush;
	private static Brush _onAccentTextBrush => _themeService.OnAccentTextBrush;
	private static Brush _toggleOnTrackBrush => _themeService.ToggleOnTrackBrush;
	private static Brush _toggleOnTextBrush => _themeService.ToggleOnTextBrush;
	private static Brush _accentTextBrush => _themeService.AccentTextBrush;
	private static Color _themeForegroundColor => _themeService.ThemeForegroundColor;
	private static Color _themeBackgroundColor => _themeService.ThemeBackgroundColor;
	private static Brush _themeForegroundBrush => _themeService.ThemeForegroundBrush;
	private static Brush _themeBackgroundBrush => _themeService.ThemeBackgroundBrush;
	private static Brush _mutedTextBrush => _themeService.MutedTextBrush;
	private static Brush _highlightBrush => _themeService.HighlightBrush;
	private static FontFamily _bodyFontFamily => _themeService.BodyFontFamily;
	private static FontFamily _monoFontFamily => _themeService.MonoFontFamily;
	private static bool _lightSurface => _themeService.LightSurface;
	private static double _uiScale => _themeService.UiScale;
	private static ChromaFinish? _chromaFinish => _themeService.ChromaFinish;

	private static Brush CreateRgbBrush(byte red, byte green, byte blue) => ThemeService.CreateRgbBrush(red, green, blue);
	private static Brush CreateArgbBrush(byte red, byte green, byte blue, byte alpha) => ThemeService.CreateArgbBrush(red, green, blue, alpha);
	private static Style CreateScrollBarStyle() => _themeService.CreateScrollBarStyle();
	private static Style CreateListBoxItemStyle() => _themeService.CreateListBoxItemStyle();
	private static void ApplyThemeSettings(AppSettings settings) => _themeService.ApplyThemeSettings(settings);
	private static Color GetSurfaceColor() => _themeService.GetSurfaceColor();
	private static Color ResolveThemeColor(string theme, string colorKey, string? customAccent = null) =>
		_themeService.ResolveThemeColor(theme, colorKey, customAccent);
}
