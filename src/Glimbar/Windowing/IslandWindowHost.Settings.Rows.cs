using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;
using Brush = System.Windows.Media.Brush;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static Border AddSectionSpacing(Border border)
	{
		border.Margin = new Thickness(0.0, 18.0, 0.0, 0.0);
		return border;
	}

	private static Border BuildSettingsSection(params UIElement[] rows)
	{
		StackPanel stackPanel = new StackPanel();
		for (int rowIndex = 0; rowIndex < rows.Length; rowIndex++)
		{
			if (rowIndex > 0)
			{
				Border border = new Border
				{
					Height = 1.0,
					Background = _rowSelectedBackgroundBrush
				};
				border.SetBinding(UIElement.VisibilityProperty, new Binding("Visibility")
				{
					Source = rows[rowIndex],
					Mode = BindingMode.OneWay
				});
				stackPanel.Children.Add(border);
			}
			stackPanel.Children.Add(rows[rowIndex]);
		}
		return new Border
		{
			BorderBrush = _rowSelectedBackgroundBrush,
			BorderThickness = new Thickness(0.0, 1.0, 0.0, 1.0),
			Child = stackPanel
		};
	}

	private static Grid BuildSettingRow(SettingText setting, UIElement control, bool enabled = true, TextBlock? feedback = null) =>
		BuildSettingRow(setting.Title, setting.Description, control, enabled, feedback);

	private static Grid BuildSettingRow(string title, string description, UIElement control, bool enabled = true, TextBlock? feedback = null)
	{
		Grid grid = new Grid
		{
			Margin = new Thickness(0.0, 14.0, 0.0, 14.0),
			Opacity = (enabled ? 1.0 : 0.5)
		};
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		grid.RowDefinitions.Add(new RowDefinition
		{
			Height = GridLength.Auto
		});
		grid.RowDefinitions.Add(new RowDefinition
		{
			Height = GridLength.Auto
		});
		StackPanel stackPanel = new StackPanel
		{
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(0.0, 0.0, 24.0, 0.0)
		};
		var label = CreateTextBlock(title, _primaryTextBrush, 14.0, FontWeights.SemiBold);
		stackPanel.Children.Add(label);
		LabelSettingControl(control, label);
		if (description.Length > 0)
		{
			TextBlock textBlock = CreateTextBlock(description, _secondaryTextBrush, 12.0);
			textBlock.Margin = new Thickness(0.0, 3.0, 0.0, 0.0);
			stackPanel.Children.Add(textBlock);
		}
		if (feedback != null) stackPanel.Children.Add(feedback);
		grid.Children.Add(stackPanel);
		Grid.SetColumn(control, 1);
		grid.Children.Add(control);
		SettingsRowLayout.Attach(grid, stackPanel, control);
		RegisterSearchableSettingRow(title, description, grid);
		return grid;
	}

	private static void LabelSettingControl(UIElement control, TextBlock label)
	{
		if (control is ToggleSwitch or CompactSlider or TextBox or PasswordBox or ComboBox)
		{
			if (string.IsNullOrEmpty(AutomationProperties.GetName(control)) && AutomationProperties.GetLabeledBy(control) == null)
			{
				AutomationProperties.SetLabeledBy(control, label);
				AutomationProperties.SetName(control, label.Text);
			}
		}
		else if (control is Panel panel)
		{
			foreach (UIElement child in panel.Children) LabelSettingControl(child, label);
		}
		else if (control is Decorator { Child: { } child })
		{
			LabelSettingControl(child, label);
		}
	}

	private static Grid BuildSettingRowLayout(TextBlock label, FrameworkElement control)
	{
		Grid grid = new Grid
		{
			Margin = new Thickness(16.0, 10.0, 16.0, 12.0),
			ColumnDefinitions =
			{
				new ColumnDefinition
				{
					Width = new GridLength(1.0, GridUnitType.Star)
				},
				new ColumnDefinition
				{
					Width = GridLength.Auto
				}
			},
			RowDefinitions =
			{
				new RowDefinition
				{
					Height = GridLength.Auto
				},
				new RowDefinition
				{
					Height = GridLength.Auto
				}
			}
		};
		label.TextWrapping = TextWrapping.Wrap;
		label.VerticalAlignment = VerticalAlignment.Center;
		label.Margin = new Thickness(0.0, 0.0, 12.0, 0.0);
		grid.Children.Add(label);
		grid.Children.Add(control);
		bool? wasStacked = null;
		grid.SizeChanged += (object obj, SizeChangedEventArgs sizeChangedEvent) =>
		{
			bool shouldStack = sizeChangedEvent.NewSize.Width < 440.0;
			if (shouldStack != wasStacked)
			{
				wasStacked = shouldStack;
				Grid.SetColumnSpan(label, (!shouldStack) ? 1 : 2);
				label.Margin = new Thickness(0.0, 0.0, (!shouldStack) ? 12 : 0, 0.0);
				Grid.SetRow(control, shouldStack ? 1 : 0);
				Grid.SetColumn(control, (!shouldStack) ? 1 : 0);
				control.HorizontalAlignment = ((!shouldStack) ? HorizontalAlignment.Stretch : HorizontalAlignment.Left);
				control.Margin = new Thickness(0.0, shouldStack ? 10 : 0, 0.0, 0.0);
			}
		};
		Grid.SetColumn(control, 1);
		return grid;
	}

	private static Border CreateReadOnlyTextBox(params string[] lines)
	{
		TextBox textBox = new TextBox
		{
			Text = string.Join(Environment.NewLine, lines),
			IsReadOnly = true,
			BorderThickness = new Thickness(0.0),
			Background = Brushes.Transparent,
			Foreground = _secondaryTextBrush,
			FontFamily = _monoFontFamily,
			FontSize = 11.5,
			TextWrapping = TextWrapping.Wrap,
			CaretBrush = _primaryTextBrush
		};
		textBox.Resources[SystemColors.HighlightBrushKey] = _highlightBrush;
		return new Border
		{
			Background = _rowSubtleBackgroundBrush,
			BorderBrush = _controlBorderBrush,
			BorderThickness = new Thickness(1.0),
			CornerRadius = new CornerRadius(8.0),
			Padding = new Thickness(10.0, 8.0, 10.0, 8.0),
			Margin = new Thickness(0.0, 10.0, 0.0, 0.0),
			Child = textBox
		};
	}

	private static void SetElementEnabled(FrameworkElement? element, bool enabled)
	{
		if (element != null)
		{
			element.IsEnabled = enabled;
			element.Opacity = (enabled ? 1.0 : 0.45);
		}
	}

	private static Border CreateStatusDotRow(string text, bool isOnline)
	{
		Ellipse element = new Ellipse
		{
			Width = 7.0,
			Height = 7.0,
			Margin = new Thickness(0.0, 0.0, 7.0, 0.0),
			VerticalAlignment = VerticalAlignment.Center,
			Fill = (isOnline ? new SolidColorBrush(Color.FromRgb(48, 209, 88)) : new SolidColorBrush(Color.FromRgb(byte.MaxValue, 184, 46)))
		};
		TextBlock textBlock = CreateTextBlock(text, _primaryTextBrush, 12.0, FontWeights.SemiBold);
		textBlock.VerticalAlignment = VerticalAlignment.Center;
		StackPanel stackPanel = new StackPanel
		{
			Orientation = Orientation.Horizontal
		};
		stackPanel.Children.Add(element);
		stackPanel.Children.Add(textBlock);
		return new Border
		{
			Background = _rowHoverBackgroundBrush,
			BorderBrush = _controlBorderBrush,
			BorderThickness = new Thickness(1.0),
			CornerRadius = new CornerRadius(12.0),
			Padding = new Thickness(10.0, 4.0, 12.0, 4.0),
			VerticalAlignment = VerticalAlignment.Center,
			Child = stackPanel
		};
	}

	private static Grid CreateSettingRowGrid()
	{
		return new Grid
		{
			Margin = new Thickness(16.0, 10.0, 16.0, 12.0),
			ColumnDefinitions =
			{
				new ColumnDefinition
				{
					Width = new GridLength(1.0, GridUnitType.Star)
				},
				new ColumnDefinition
				{
					Width = GridLength.Auto
				}
			},
			RowDefinitions =
			{
				new RowDefinition
				{
					Height = GridLength.Auto
				},
				new RowDefinition
				{
					Height = GridLength.Auto
				}
			}
		};
	}

	private static StackPanel AddRowSeparator(Grid row)
	{
		return new StackPanel
		{
			Children =
			{
				row,
				new Border
				{
					Height = 1.0,
					Background = _rowSelectedBackgroundBrush,
					Margin = new Thickness(16.0, 0.0, 16.0, 0.0)
				}
			}
		};
	}

	private static Button AlignSaveButton(Button button)
	{
		button.Margin = new Thickness(8.0, 0.0, 0.0, 0.0);
		button.VerticalAlignment = VerticalAlignment.Center;
		Grid.SetColumn(button, 1);
		return button;
	}

	private static TextBlock CreateSectionHeading(string text)
	{
		return new TextBlock
		{
			Text = GlimbarLocalization.Translate(text).ToUpperInvariant(),
			Foreground = _mutedTextBrush,
			FontSize = 10.5,
			Margin = new Thickness(0.0, 26.0, 0.0, 6.0),
			FontFamily = _monoFontFamily
		};
	}

	private static TextBlock CreateTextBlock(string text, Brush brush, double fontSize, FontWeight? fontWeight = null)
	{
		return new TextBlock
		{
			Text = GlimbarLocalization.Translate(text),
			Foreground = brush,
			FontSize = fontSize,
			FontWeight = (fontWeight ?? FontWeights.Normal),
			FontFamily = _bodyFontFamily,
			TextWrapping = TextWrapping.Wrap
		};
	}

	private static UIElement CreateSettingsGroupHeader(string text, Button? back = null)
	{
		return new StackPanel
		{
			Margin = new Thickness(0.0, 6.0, 0.0, 4.0),
			Children =
			{
				(UIElement?)back ?? new TextBlock
				{
					Text = GlimbarLocalization.Translate("Settings").ToUpperInvariant(),
					Foreground = _mutedTextBrush,
					FontFamily = _monoFontFamily,
					FontSize = 10.5
				},
				new TextBlock
				{
					Text = GlimbarLocalization.Translate(text),
					Foreground = _themeForegroundBrush,
					FontFamily = _bodyFontFamily,
					FontSize = 30.0,
					FontWeight = FontWeights.Bold,
					Margin = new Thickness(0.0, 2.0, 0.0, 0.0),
					TextWrapping = TextWrapping.Wrap
				}
			}
		};
	}

	private static (UIElement Content, UIElement Pixel) CreateStatusIndicatorRow(string labelKey)
	{
		Grid grid = new Grid
		{
			ColumnDefinitions =
			{
				new ColumnDefinition
				{
					Width = GridLength.Auto
				},
				new ColumnDefinition
				{
					Width = new GridLength(1.0, GridUnitType.Star)
				},
				new ColumnDefinition
				{
					Width = GridLength.Auto
				}
			}
		};
		FrameworkElement frameworkElement = CreateLucideIconMask(labelKey switch
		{
			"Extensions" => Glimbar.Scene.LucideIcon.Puzzle,
			"Advanced" => Glimbar.Scene.LucideIcon.Gear,
			_ => MapIconNameToLucide(labelKey)
		});
		frameworkElement.VerticalAlignment = VerticalAlignment.Center;
		grid.Children.Add(frameworkElement);
		TextBlock element = new TextBlock
		{
			Text = GlimbarLocalization.Translate(labelKey),
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(11.0, 0.0, 8.0, 0.0),
			TextTrimming = TextTrimming.CharacterEllipsis
		};
		Grid.SetColumn(element, 1);
		grid.Children.Add(element);
		Rectangle rectangle = new Rectangle
		{
			Width = 5.0,
			Height = 5.0,
			Fill = _highlightBrush,
			VerticalAlignment = VerticalAlignment.Center,
			Visibility = Visibility.Hidden
		};
		Grid.SetColumn(rectangle, 2);
		grid.Children.Add(rectangle);
		return (Content: grid, Pixel: rectangle);
	}

	private static Border CreateBadge(string text = "Not saved")
	{
		TextBlock textBlock = CreateTextBlock(text, _accentTextBrush, 10.5, FontWeights.SemiBold);
		textBlock.TextWrapping = TextWrapping.NoWrap;
		return new Border
		{
			BorderBrush = _accentTextBrush,
			BorderThickness = new Thickness(1.0),
			CornerRadius = new CornerRadius(8.0),
			Padding = new Thickness(6.0, 1.0, 6.0, 1.0),
			Margin = new Thickness(8.0, 0.0, 0.0, 0.0),
			VerticalAlignment = VerticalAlignment.Center,
			Child = textBlock,
			ToolTip = GlimbarLocalization.Translate("Press Save to keep it.")
		};
	}
}
