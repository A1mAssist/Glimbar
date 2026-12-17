using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Glimbar.Scene;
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

	private static Grid BuildSettingRow(SettingText setting, UIElement control, bool enabled = true, TextBlock? feedback = null, TextBlock? optionHelp = null) =>
		BuildSettingRow(setting.Title, setting.Description, setting.Note, control, enabled, feedback, optionHelp);

	private static Grid BuildSettingRow(string title, string description, UIElement control, bool enabled = true, TextBlock? feedback = null, TextBlock? optionHelp = null) =>
		BuildSettingRow(title, description, "", control, enabled, feedback, optionHelp);

	private static Grid BuildSettingRow(string title, string description, string note, UIElement control, bool enabled = true, TextBlock? feedback = null, TextBlock? optionHelp = null)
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
		if (note.Length > 0) stackPanel.Children.Add(CreateSettingNote(note));
		if (feedback != null) stackPanel.Children.Add(feedback);
		grid.Children.Add(stackPanel);
		Grid.SetColumn(control, 1);
		grid.Children.Add(control);
		if (optionHelp != null)
		{
			grid.RowDefinitions.Add(new RowDefinition
			{
				Height = GridLength.Auto
			});
			optionHelp.Margin = new Thickness(0.0, 10.0, 0.0, 0.0);
			Grid.SetRow(optionHelp, 2);
			Grid.SetColumnSpan(optionHelp, 2);
			grid.Children.Add(optionHelp);
		}
		SettingsRowLayout.Attach(grid, stackPanel, control);
		RegisterSearchableSettingRow(title, CombineSettingDescription(description, note), grid);
		return grid;
	}

	private static string CombineSettingDescription(string description, string note) =>
		description.Length > 0 && note.Length > 0
			? description + "\n" + note
			: note.Length > 0 ? note : description;

	private static Border CreateSettingNote(string note)
	{
		TextBlock text = CreateTextBlock(note, _secondaryTextBrush, 11.5);
		text.LineHeight = 17.0;
		text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
		return new Border
		{
			BorderBrush = _accentTextBrush,
			BorderThickness = new Thickness(2.0, 0.0, 0.0, 0.0),
			Padding = new Thickness(8.0, 0.0, 0.0, 0.0),
			Margin = new Thickness(0.0, 6.0, 0.0, 0.0),
			Tag = "setting-note",
			Child = text
		};
	}

	private static void SetSettingNoteVisible(Grid row, bool visible)
	{
		if (row.Children.Count == 0 || row.Children[0] is not StackPanel labels) return;
		foreach (UIElement child in labels.Children)
		{
			if (child is Border { Tag: "setting-note" } note)
				note.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
		}
	}

	private static StackPanel CreateGuidanceList(Thickness margin, params string[] lines)
	{
		StackPanel list = new()
		{
			Margin = margin
		};
		foreach (string line in lines)
		{
			TextBlock text = CreateTextBlock(line, _secondaryTextBrush, 11.5);
			text.LineHeight = 17.0;
			text.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
			TextBlock bullet = CreateTextBlock("•", _accentTextBrush, 11.5, FontWeights.SemiBold);
			bullet.LineHeight = 17.0;
			bullet.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
			bullet.Margin = new Thickness(0.0, 0.0, 8.0, 0.0);
			Grid row = new()
			{
				Margin = new Thickness(0.0, 0.0, 0.0, 4.0),
				ColumnDefinitions =
				{
					new ColumnDefinition { Width = GridLength.Auto },
					new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) }
				}
			};
			row.Children.Add(bullet);
			Grid.SetColumn(text, 1);
			row.Children.Add(text);
			list.Children.Add(row);
		}
		return list;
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
			CaretBrush = _primaryTextBrush,
			SelectionBrush = _highlightBrush,
			SelectionTextBrush = _onAccentTextBrush,
			FocusVisualStyle = null
		};
		ApplyTextContextMenu(textBox);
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
			element.Opacity = (enabled ? 1.0 : 0.55);
		}
	}

	private static TextBlock AddRowNote(Grid row, string text, bool visible = false)
	{
		TextBlock note = CreateTextBlock(text, _secondaryTextBrush, 11.5);
		note.Margin = new Thickness(0.0, 5.0, 0.0, 0.0);
		note.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
		if (row.Children.Count > 0 && row.Children[0] is StackPanel labels)
			labels.Children.Add(note);
		return note;
	}

	private static void SetSettingHelp(FrameworkElement? element, string? help)
	{
		if (element == null) return;
		ToolTipService.SetShowOnDisabled(element, help != null);
		if (help == null)
		{
			element.ClearValue(FrameworkElement.ToolTipProperty);
			AutomationProperties.SetHelpText(element, "");
			return;
		}
		string text = GlimbarLocalization.Translate(help);
		element.ToolTip = text;
		AutomationProperties.SetHelpText(element, text);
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

	private static UIElement CreateNavigationRow(string labelKey)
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
				}
			}
		};
		GlimbarIcon icon = labelKey switch
		{
			"Extensions" => Glimbar.Scene.GlimbarIcon.Puzzle,
			"Advanced" => Glimbar.Scene.GlimbarIcon.Gear,
			_ => MapIconNameToGlimbarIcon(labelKey)
		};
		FrameworkElement lineIcon = CreateGlimbarIconMask(icon, 17.0, false);
		FrameworkElement filledIcon = CreateGlimbarIconMask(icon, 17.0, true);
		lineIcon.VerticalAlignment = VerticalAlignment.Center;
		filledIcon.VerticalAlignment = VerticalAlignment.Center;
		filledIcon.Visibility = Visibility.Collapsed;
		grid.Children.Add(lineIcon);
		grid.Children.Add(filledIcon);
		grid.Tag = (lineIcon, filledIcon);
		TextBlock element = new TextBlock
		{
			Text = GlimbarLocalization.Translate(SettingsPageNavigationKey(labelKey)),
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(11.0, 0.0, 8.0, 0.0),
			TextTrimming = TextTrimming.CharacterEllipsis
		};
		Grid.SetColumn(element, 1);
		grid.Children.Add(element);
		return grid;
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
