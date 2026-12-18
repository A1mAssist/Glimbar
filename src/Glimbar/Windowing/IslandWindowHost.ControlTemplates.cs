using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Glimbar.Scene;
using Glimbar.Widgets;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private const string OptionBackgroundPart = "bg";
	private const string OptionContentPart = "content";

	private static ControlTemplate CreateOptionButtonTemplate()
	{
		var option = new ControlTemplate(typeof(ToggleButton))
		{
			VisualTree = CreateOptionBorder(14, _secondaryTextBrush, centerContent: true, bindForeground: true)
		};
		return option;
	}

	private static ControlTemplate CreateComboBoxItemTemplate()
	{
		var dropDownItem = new ControlTemplate(typeof(ComboBoxItem))
		{
			VisualTree = CreateOptionBorder(6, _primaryTextBrush, centerContent: false)
		};
		dropDownItem.Triggers.Add(WhenTrue(UIElement.IsMouseOverProperty,
			new Setter(Border.BackgroundProperty, _rowHoverBackgroundBrush, OptionBackgroundPart)));
		dropDownItem.Triggers.Add(WhenTrue(ComboBoxItem.IsHighlightedProperty,
			new Setter(Border.BackgroundProperty, _rowHoverBackgroundBrush, OptionBackgroundPart)));
		AddSelectionTriggers(dropDownItem, ListBoxItem.IsSelectedProperty);
		return dropDownItem;
	}

	private static FrameworkElementFactory CreateOptionBorder(double radius, Brush foreground, bool centerContent, bool bindForeground = false)
	{
		var background = new FrameworkElementFactory(typeof(Border), OptionBackgroundPart);
		background.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
		background.SetValue(Border.BackgroundProperty, Brushes.Transparent);
		background.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

		var content = new FrameworkElementFactory(typeof(ContentPresenter), OptionContentPart);
		content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
		if (bindForeground)
		{
			content.SetBinding(TextElement.ForegroundProperty, new Binding(nameof(Control.Foreground))
			{
				RelativeSource = RelativeSource.TemplatedParent
			});
		}
		else
		{
			content.SetValue(TextElement.ForegroundProperty, foreground);
		}
		if (centerContent)
		{
			content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
		}
		background.AppendChild(content);
		return background;
	}

	private static void AddSelectionTriggers(ControlTemplate template, DependencyProperty selectedProperty)
	{
		template.Triggers.Add(new Trigger
		{
			Property = selectedProperty,
			Value = true,
			Setters =
			{
				new Setter(Border.BackgroundProperty, _accentBrush, OptionBackgroundPart),
				new Setter(TextElement.ForegroundProperty, _onAccentTextBrush, OptionContentPart)
			}
		});
		// The combined state must override both ordinary hover and selection.
		template.Triggers.Add(new MultiTrigger
		{
			Conditions =
			{
				new Condition(selectedProperty, true),
				new Condition(UIElement.IsMouseOverProperty, true)
			},
			Setters =
			{
				new Setter(Border.BackgroundProperty, _toggleOnTrackBrush, OptionBackgroundPart),
				new Setter(TextElement.ForegroundProperty, _toggleOnTextBrush, OptionContentPart)
			}
		});
	}

	private static ControlTemplate CreateComboBoxTemplate()
	{
		var selection = new FrameworkElementFactory(typeof(ContentPresenter));
		selection.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(ComboBox.SelectionBoxItemProperty));
		selection.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

		var field = new FrameworkElementFactory(typeof(Border), "Field");
		field.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
		field.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
		field.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
		field.SetValue(Border.BorderThicknessProperty, new Thickness(1));
		field.SetValue(Border.PaddingProperty, new Thickness(10, 5, 28, 5));
		field.AppendChild(selection);

		var layers = new FrameworkElementFactory(typeof(Grid));
		layers.AppendChild(field);
		layers.AppendChild(CreateComboBoxChevron());
		layers.AppendChild(CreateDropDownToggle());
		layers.AppendChild(CreateDropDownPopup());
		var comboBox = new ControlTemplate(typeof(ComboBox)) { VisualTree = layers };
		comboBox.Triggers.Add(WhenTrue(UIElement.IsMouseOverProperty,
			new Setter(Border.BorderBrushProperty, _mutedTextBrush, "Field")));
		comboBox.Triggers.Add(WhenTrue(UIElement.IsKeyboardFocusWithinProperty,
			new Setter(Border.BorderBrushProperty, _highlightBrush, "Field")));
		comboBox.Triggers.Add(new Trigger
		{
			Property = UIElement.IsEnabledProperty,
			Value = false,
			Setters = { new Setter(UIElement.OpacityProperty, 0.5) }
		});
		return comboBox;
	}

	private static FrameworkElementFactory CreateComboBoxChevron()
	{
		const double size = 13;
		var chevron = new FrameworkElementFactory(typeof(Rectangle));
		chevron.SetValue(FrameworkElement.WidthProperty, size);
		chevron.SetValue(FrameworkElement.HeightProperty, size);
		chevron.SetValue(Shape.FillProperty, _secondaryTextBrush);
		chevron.SetValue(UIElement.OpacityMaskProperty, new ImageBrush(RenderGlimbarIcon(GlimbarIcon.ChevronDown, size)));
		chevron.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
		chevron.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
		chevron.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 10, 0));
		chevron.SetValue(UIElement.IsHitTestVisibleProperty, false);
		return chevron;
	}

	private static FrameworkElementFactory CreateDropDownToggle()
	{
		var hitArea = new FrameworkElementFactory(typeof(Border));
		hitArea.SetValue(Border.BackgroundProperty, Brushes.Transparent);

		var toggle = new FrameworkElementFactory(typeof(ToggleButton));
		toggle.SetValue(Control.BackgroundProperty, Brushes.Transparent);
		toggle.SetValue(Control.BorderThicknessProperty, new Thickness(0));
		toggle.SetValue(FrameworkElement.CursorProperty, Cursors.Hand);
		toggle.SetValue(Control.TemplateProperty, new ControlTemplate(typeof(ToggleButton)) { VisualTree = hitArea });
		toggle.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(ComboBox.IsDropDownOpen))
		{
			RelativeSource = RelativeSource.TemplatedParent,
			Mode = BindingMode.TwoWay
		});
		return toggle;
	}

	private static FrameworkElementFactory CreateDropDownPopup()
	{
		var scroller = new FrameworkElementFactory(typeof(WheelScrollViewer));
		scroller.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
		scroller.SetValue(FrameworkElement.MarginProperty, new Thickness(4));
		scroller.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));

		var panel = new FrameworkElementFactory(typeof(Border));
		panel.SetValue(Border.BackgroundProperty, _windowSurfaceBrush);
		panel.SetValue(Border.BorderBrushProperty, _rowBorderBrush);
		panel.SetValue(Border.BorderThicknessProperty, new Thickness(1));
		panel.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
		panel.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 4, 0, 0));
		panel.SetValue(FrameworkElement.MinWidthProperty, new TemplateBindingExtension(FrameworkElement.ActualWidthProperty));
		panel.SetValue(FrameworkElement.MaxHeightProperty, new TemplateBindingExtension(ComboBox.MaxDropDownHeightProperty));
		panel.AppendChild(scroller);

		var popup = new FrameworkElementFactory(typeof(Popup));
		popup.SetBinding(Popup.IsOpenProperty, new Binding(nameof(ComboBox.IsDropDownOpen))
		{
			RelativeSource = RelativeSource.TemplatedParent
		});
		popup.SetValue(Popup.PlacementProperty, PlacementMode.Bottom);
		popup.SetValue(Popup.AllowsTransparencyProperty, true);
		popup.SetValue(Popup.StaysOpenProperty, false);
		popup.SetValue(Popup.PopupAnimationProperty, PopupAnimation.Fade);
		popup.AppendChild(panel);
		return popup;
	}

	private static ControlTemplate CreateTextBoxTemplate(double cornerRadius)
	{
		var edge = CreateBoundControlBorder(cornerRadius, "Edge");
		edge.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
		var contentHost = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
		contentHost.SetValue(UIElement.FocusableProperty, false);
		contentHost.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty,
			new TemplateBindingExtension(TextBoxBase.HorizontalScrollBarVisibilityProperty));
		contentHost.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty,
			new TemplateBindingExtension(TextBoxBase.VerticalScrollBarVisibilityProperty));
		edge.AppendChild(contentHost);

		var textBox = new ControlTemplate(typeof(TextBox)) { VisualTree = edge };
		textBox.Triggers.Add(WhenTrue(UIElement.IsKeyboardFocusedProperty,
			new Setter(Border.BorderBrushProperty, _highlightBrush, "Edge")));
		return textBox;
	}

	private static ControlTemplate CreatePasswordBoxTemplate(double cornerRadius)
	{
		var edge = CreateBoundControlBorder(cornerRadius, "Edge");
		edge.SetValue(UIElement.SnapsToDevicePixelsProperty, true);
		var contentHost = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
		contentHost.SetValue(UIElement.FocusableProperty, false);
		contentHost.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
		contentHost.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
		edge.AppendChild(contentHost);

		var passwordBox = new ControlTemplate(typeof(PasswordBox)) { VisualTree = edge };
		passwordBox.Triggers.Add(WhenTrue(UIElement.IsKeyboardFocusedProperty,
			new Setter(Border.BorderBrushProperty, _highlightBrush, "Edge")));
		return passwordBox;
	}

	private static FrameworkElementFactory CreateBoundControlBorder(double radius, string? name = null)
	{
		var border = new FrameworkElementFactory(typeof(Border), name);
		border.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
		border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
		border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
		border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
		return border;
	}

	private static ControlTemplate CreateCardButtonTemplate()
	{
		var card = CreateBoundControlBorder(16, "Card");
		card.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
		var content = new FrameworkElementFactory(typeof(ContentPresenter));
		content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
		content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
		card.AppendChild(content);

		var button = new ControlTemplate(typeof(Button)) { VisualTree = card };
		button.Triggers.Add(WhenTrue(UIElement.IsEnabledProperty, new Setter(FrameworkElement.CursorProperty, Cursors.Hand)));
		button.Triggers.Add(WhenTrue(UIElement.IsMouseOverProperty, new Setter(Border.BackgroundProperty, _rowHoverBackgroundBrush, "Card")));
		// Save confirmations explicitly set full opacity while ordinary disabled actions look inactive.
		button.Triggers.Add(new Trigger
		{
			Property = UIElement.IsEnabledProperty,
			Value = false,
			Setters = { new Setter(UIElement.OpacityProperty, 0.5), new Setter(Border.BackgroundProperty, Brushes.Transparent, "Card") }
		});
		return button;
	}

	private static ControlTemplate CreateCompactButtonTemplate()
	{
		var background = new FrameworkElementFactory(typeof(Border), "Background");
		background.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
		background.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
		background.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
		var content = new FrameworkElementFactory(typeof(ContentPresenter));
		content.SetValue(FrameworkElement.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
		content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
		background.AppendChild(content);

		var button = new ControlTemplate(typeof(Button)) { VisualTree = background };
		button.Triggers.Add(WhenTrue(UIElement.IsMouseOverProperty, new Setter(Control.ForegroundProperty, _primaryTextBrush)));
		return button;
	}

	private static ControlTemplate CreateCloseButtonTemplate()
	{
		var background = new FrameworkElementFactory(typeof(Border), "Background");
		background.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
		background.SetValue(Border.BackgroundProperty, Brushes.Transparent);
		background.SetValue(Border.BorderBrushProperty, Brushes.Transparent);
		background.SetValue(Border.BorderThicknessProperty, new Thickness(1));
		var content = new FrameworkElementFactory(typeof(ContentPresenter));
		content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
		content.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
		background.AppendChild(content);

		var button = new ControlTemplate(typeof(Button)) { VisualTree = background };
		button.Triggers.Add(WhenTrue(UIElement.IsMouseOverProperty, new Setter(Border.BackgroundProperty, _rowHoverBackgroundBrush, "Background")));
		button.Triggers.Add(WhenTrue(UIElement.IsKeyboardFocusedProperty, new Setter(Border.BorderBrushProperty, _themeForegroundBrush, "Background")));
		return button;
	}

	private static ControlTemplate CreateColorSwatchTemplate()
	{
		var ring = new FrameworkElementFactory(typeof(Ellipse), "ring");
		ring.SetValue(Shape.StrokeProperty, Brushes.Transparent);
		ring.SetValue(Shape.StrokeThicknessProperty, 1.5);
		ring.SetValue(Shape.FillProperty, Brushes.Transparent);

		var swatch = new FrameworkElementFactory(typeof(Ellipse));
		swatch.SetValue(FrameworkElement.WidthProperty, 20.0);
		swatch.SetValue(FrameworkElement.HeightProperty, 20.0);
		swatch.SetValue(Shape.FillProperty, new TemplateBindingExtension(Control.BackgroundProperty));
		swatch.SetValue(Shape.StrokeProperty, _controlBorderBrush);
		swatch.SetValue(Shape.StrokeThicknessProperty, 1.0);

		var layers = new FrameworkElementFactory(typeof(Grid));
		layers.AppendChild(ring);
		layers.AppendChild(swatch);
		var colorOption = new ControlTemplate(typeof(ToggleButton)) { VisualTree = layers };
		colorOption.Triggers.Add(WhenTrue(UIElement.IsMouseOverProperty, new Setter(Shape.StrokeProperty, _controlBorderBrush, "ring")));
		colorOption.Triggers.Add(WhenTrue(ToggleButton.IsCheckedProperty, new Setter(Shape.StrokeProperty, _themeForegroundBrush, "ring")));
		colorOption.Triggers.Add(WhenTrue(UIElement.IsKeyboardFocusedProperty, new Setter(Shape.StrokeProperty, _themeForegroundBrush, "ring")));
		return colorOption;
	}

	private static Trigger WhenTrue(DependencyProperty property, Setter setter) => new()
	{
		Property = property,
		Value = true,
		Setters = { setter }
	};

	private static ControlTemplate CreateTourButtonTemplate()
	{
		FrameworkElementFactory frameworkElementFactory = new FrameworkElementFactory(typeof(Border), "bg");
		frameworkElementFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(16.0));
		frameworkElementFactory.SetValue(Border.BackgroundProperty, _accentBrush);
		frameworkElementFactory.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
		FrameworkElementFactory contentPresenter = new FrameworkElementFactory(typeof(ContentPresenter), "content");
		contentPresenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
		contentPresenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
		contentPresenter.SetValue(TextElement.ForegroundProperty, _onAccentTextBrush);
		frameworkElementFactory.AppendChild(contentPresenter);
		ControlTemplate controlTemplate = new ControlTemplate(typeof(Button))
		{
			VisualTree = frameworkElementFactory
		};
		Trigger trigger = new Trigger
		{
			Property = UIElement.IsMouseOverProperty,
			Value = true
		};
		trigger.Setters.Add(new Setter(Border.BackgroundProperty, _toggleOnTrackBrush, "bg"));
		trigger.Setters.Add(new Setter(TextElement.ForegroundProperty, _toggleOnTextBrush, "content"));
		controlTemplate.Triggers.Add(trigger);
		return controlTemplate;
	}
}
