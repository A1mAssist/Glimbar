using System.Windows;
using System.Windows.Media;
using Glimbar.App;

namespace Glimbar.Windowing;

internal interface IPopupServices
{
	FontFamily BodyFontFamily { get; }
	Brush PrimaryTextBrush { get; }
	Brush SecondaryTextBrush { get; }
	Brush RowHoverBackgroundBrush { get; }
	Brush AccentBrush { get; }
	void ApplyThemeSettings(AppSettings settings);
	void ConfigureDialogWindow(Window window, FrameworkElement content, double radius, bool resizable,
		bool useLiquidGlass, bool useCustomCorners, bool transparentSurface);
	bool UseNativeWindowFrame();
	void ReportSlowHover(string operation, long elapsedMs);
}
