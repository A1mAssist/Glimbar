using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static ControlTemplate CreateOptionButtonTemplate() => _themeService.CreateOptionButtonTemplate();
	private static ControlTemplate CreateComboBoxItemTemplate() => _themeService.CreateComboBoxItemTemplate();
	private static ControlTemplate CreateComboBoxTemplate() => _themeService.CreateComboBoxTemplate();
	private static ControlTemplate CreateCardButtonTemplate() => _themeService.CreateCardButtonTemplate();
	private static ControlTemplate CreateCompactButtonTemplate() => _themeService.CreateCompactButtonTemplate();
	private static ControlTemplate CreateCloseButtonTemplate() => _themeService.CreateCloseButtonTemplate();
	private static ControlTemplate CreateColorSwatchTemplate() => _themeService.CreateColorSwatchTemplate();
	private static ControlTemplate CreateTourButtonTemplate() => _themeService.CreateTourButtonTemplate();
	private static Trigger WhenTrue(DependencyProperty property, Setter setter) => ThemeService.WhenTrue(property, setter);
}
