using System.Windows;
using System.Windows.Controls;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static void ApplyWindowThemeResources(Window window) => _themeService.ApplyWindowThemeResources(window);
	private static void ApplyTextContextMenu(TextBox textBox) => _themeService.ApplyTextContextMenu(textBox);
	private static void ApplyPasswordContextMenu(PasswordBox passwordBox) => _themeService.ApplyPasswordContextMenu(passwordBox);
	private static ControlTemplate CreateTextBoxTemplate(double cornerRadius) => _themeService.CreateTextBoxTemplate(cornerRadius);
	private static ControlTemplate CreatePasswordBoxTemplate(double cornerRadius) => _themeService.CreatePasswordBoxTemplate(cornerRadius);
}
