using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	// WPF draws tooltips in their own popup, so they never inherit the window's brushes or font and
	// fall back to the stock white box. Every window that shows one registers this style instead.
	internal static Style CreateToolTipStyle()
	{
		Color color = GetSurfaceColor();
		FrameworkElementFactory borderTemplate = new FrameworkElementFactory(typeof(Border));
		borderTemplate.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B)));
		borderTemplate.SetValue(Border.BorderBrushProperty, ControlBorderBrush);
		borderTemplate.SetValue(Border.BorderThicknessProperty, new Thickness(1.0));
		borderTemplate.SetValue(Border.CornerRadiusProperty, new CornerRadius(8.0));
		borderTemplate.SetValue(Border.PaddingProperty, new Thickness(9.0, 5.0, 9.0, 6.0));
		borderTemplate.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
		return new Style(typeof(ToolTip))
		{
			Setters =
			{
				(SetterBase)new Setter(Control.TemplateProperty, new ControlTemplate(typeof(ToolTip))
				{
					VisualTree = borderTemplate
				}),
				(SetterBase)new Setter(Control.ForegroundProperty, _primaryTextBrush),
				(SetterBase)new Setter(Control.FontFamilyProperty, _bodyFontFamily),
				(SetterBase)new Setter(Control.FontSizeProperty, 12.0),
				(SetterBase)new Setter(FrameworkElement.MaxWidthProperty, 420.0),
				(SetterBase)new Setter(ToolTip.HasDropShadowProperty, false)
			}
		};
	}
}
