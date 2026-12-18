using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.App;

namespace Glimbar.Windowing;

internal interface ICalculatorServices
{
	Dispatcher GetUiDispatcher();
	void ApplyThemeSettings(AppSettings settings);
	Brush PrimaryTextBrush { get; }
	Brush SecondaryTextBrush { get; }
	FontFamily BodyFontFamily { get; }
	ImageSource? GetApplicationIcon();
	TextBox CreateTextBox(string text, double width);
	void ConfigureDialogWindow(Window window, FrameworkElement content, double radius, bool resizable, bool useLiquidGlass);
	void ActivateWindow(Window window);
	void TryDragWindow(Window window);
	void ApplyProcessWindowIcons(Window window);
}
