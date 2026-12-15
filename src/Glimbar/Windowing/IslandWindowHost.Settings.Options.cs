using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static Grid BuildToggleRow(SettingText setting, bool initialValue, Func<bool, bool> onToggle, bool enabled = true)
	{
		ToggleSwitch toggleSwitch = new ToggleSwitch(initialValue)
		{
			VerticalAlignment = VerticalAlignment.Center,
			IsEnabled = enabled
		};
		toggleSwitch.Toggled += (bool requestedState) =>
		{
			bool appliedState = onToggle(requestedState);
			if (appliedState != requestedState)
			{
				toggleSwitch.SetChecked(appliedState, true);
			}
		};
		return BuildSettingRow(setting, toggleSwitch, enabled);
	}

	private static void SetToggleChecked(DependencyObject root, bool isChecked)
	{
		foreach (DependencyObject item in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
		{
			if (item is ToggleSwitch toggle)
			{
				toggle.SetChecked(isChecked, true);
				break;
			}
			SetToggleChecked(item, isChecked);
		}
	}

	private static bool SelectToggleByTag(DependencyObject root, string tag)
	{
		foreach (DependencyObject item in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
		{
			if (item is ToggleButton { Tag: string toggleTag } toggleButton && toggleTag == tag)
			{
				toggleButton.IsChecked = true;
				return true;
			}
			if (SelectToggleByTag(item, tag))
			{
				return true;
			}
		}
		return false;
	}

	private static bool SetColorSwatch(DependencyObject root, string tag, Color color)
	{
		foreach (DependencyObject item in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
		{
			if (item is ToggleButton { Tag: string toggleTag } toggleButton && toggleTag == tag)
			{
				toggleButton.Background = new SolidColorBrush(color);
				return true;
			}
			if (SetColorSwatch(item, tag, color))
			{
				return true;
			}
		}
		return false;
	}

	private static Grid BuildOptionRow(SettingText setting, IReadOnlyList<(string Key, string Label)> options, string selected, Action<string> onSelected, double maxWidth = 300.0)
	{
		return BuildSettingRow(setting, BuildOptionButtons(options, selected, onSelected, maxWidth), true);
	}

	private static Border BuildOptionButtons(IReadOnlyList<(string Key, string Label)> options, string selected, Action<string> onSelected, double maxWidth = 300.0)
	{
		WrapPanel buttonPanel = new WrapPanel
		{
			Orientation = Orientation.Horizontal,
			VerticalAlignment = VerticalAlignment.Center,
			MaxWidth = maxWidth
		};
		List<ToggleButton> optionButtons = new List<ToggleButton>();
		var template = CreateOptionButtonTemplate();
		foreach (var option in options)
		{
			string key = option.Key;
			string label = option.Label;
			ToggleButton toggleButton = new ToggleButton
			{
				Content = GlimbarLocalization.Translate(label),
				IsChecked = (key == selected),
				Tag = key,
				Padding = new Thickness(12.0, 5.0, 12.0, 5.0),
				Margin = new Thickness(1.0),
				FontFamily = _bodyFontFamily,
				FontSize = 12.5,
				FontWeight = FontWeights.SemiBold,
				Cursor = Cursors.Hand,
				Template = template
			};
			toggleButton.Checked += (object obj, RoutedEventArgs routedEvent) =>
			{
				ToggleButton selectedButton = (ToggleButton)obj;
				foreach (ToggleButton otherButton in optionButtons)
				{
					if (otherButton != selectedButton)
					{
						otherButton.IsChecked = false;
					}
				}
				onSelected((string)selectedButton.Tag);
			};
			toggleButton.Unchecked += (object obj, RoutedEventArgs routedEvent) =>
			{
				if (optionButtons.All((ToggleButton candidate) => candidate.IsChecked != true))
				{
					((ToggleButton)obj).IsChecked = true;
				}
			};
			optionButtons.Add(toggleButton);
			buttonPanel.Children.Add(toggleButton);
		}
		Border buttonGroup = new Border
		{
			BorderBrush = _controlBorderBrush,
			BorderThickness = new Thickness(1.0),
			CornerRadius = new CornerRadius(17.0),
			Padding = new Thickness(2.0),
			Child = buttonPanel,
			VerticalAlignment = VerticalAlignment.Center
		};
		buttonPanel.SizeChanged += delegate
		{
			double rowHeight = ((optionButtons.Count > 0) ? (optionButtons[0].ActualHeight + 2.0) : 0.0);
			buttonGroup.CornerRadius = new CornerRadius((rowHeight > 0.0 && buttonPanel.ActualHeight > rowHeight * 1.5) ? 14 : 17);
		};
		return buttonGroup;
	}

	private static ComboBox CreateOptionComboBox(double width) => new()
	{
		Width = width,
		FontFamily = _bodyFontFamily,
		FontSize = 12.0,
		Foreground = _primaryTextBrush,
		Background = _rowSubtleBackgroundBrush,
		BorderBrush = _controlBorderBrush,
		VerticalAlignment = VerticalAlignment.Center,
		Template = CreateComboBoxTemplate(),
		MaxDropDownHeight = 320.0,
		ItemContainerStyle = new Style(typeof(ComboBoxItem))
		{
			Setters =
			{
				new Setter(Control.FontFamilyProperty, _bodyFontFamily),
				new Setter(Control.BackgroundProperty, Brushes.Transparent),
				new Setter(Control.PaddingProperty, new Thickness(10, 5, 10, 5)),
				new Setter(Control.TemplateProperty, CreateComboBoxItemTemplate())
			}
		}
	};

	private static ComboBox CreateOptionComboBox(IReadOnlyList<(string Key, string Label)> options, string selected, double width)
	{
		var comboBox = CreateOptionComboBox(width);
		foreach (var (tag, content) in options)
			comboBox.Items.Add(new ComboBoxItem { Content = content, Tag = tag });
		SelectComboBoxValue(comboBox, selected);
		return comboBox;
	}

	private static string GetComboBoxValue(ComboBox comboBox)
	{
		if (!(comboBox.SelectedItem is ComboBoxItem { Tag: string tag }))
		{
			return "";
		}
		return tag;
	}

	private static void SelectComboBoxValue(ComboBox comboBox, string value)
	{
		for (int itemIndex = 0; itemIndex < comboBox.Items.Count; itemIndex++)
		{
			if (comboBox.Items[itemIndex] is ComboBoxItem { Tag: string tag } && tag == value)
			{
				comboBox.SelectedIndex = itemIndex;
				return;
			}
		}
		if (comboBox.SelectedIndex < 0 && comboBox.Items.Count > 0)
		{
			comboBox.SelectedIndex = 0;
		}
	}

	private static Grid BuildComboBoxRow(SettingText setting, IReadOnlyList<(string Key, string Label)> options, string selectedKey, Action<string> onChanged)
	{
		var comboBox = CreateOptionComboBox(options, selectedKey, 200);
		comboBox.SelectionChanged += delegate
		{
			if (comboBox.SelectedItem is ComboBoxItem { Tag: string newKey } && newKey != selectedKey)
			{
				selectedKey = newKey;
				onChanged(newKey);
			}
		};
		return BuildSettingRow(setting, comboBox, true);
	}

	private static Grid BuildColorOptionRow(SettingText setting, IReadOnlyList<(string Key, string Label)> options, string selected, Func<string, Color> resolveColor, Action<string> onSelected)
	{
		WrapPanel wrapPanel = new WrapPanel
		{
			Orientation = Orientation.Horizontal,
			VerticalAlignment = VerticalAlignment.Center,
			MaxWidth = 300.0
		};
		List<ToggleButton> colorButtons = new List<ToggleButton>();
		var template = CreateColorSwatchTemplate();
		string selectedColor = selected;
		foreach (var option in options)
		{
			string key = option.Key;
			string label = option.Label;
			ToggleButton toggleButton = new ToggleButton
			{
				IsChecked = (key == selected),
				Tag = key,
				Width = 30.0,
				Height = 30.0,
				Margin = new Thickness(0.0, 0.0, 6.0, 0.0),
				Cursor = Cursors.Hand,
				ToolTip = GlimbarLocalization.Translate(label),
				Background = new SolidColorBrush(resolveColor(key)),
				Template = template
			};
			AutomationProperties.SetName(toggleButton, GlimbarLocalization.Translate(label));
			toggleButton.Checked += (object obj, RoutedEventArgs routedEvent) =>
			{
				ToggleButton selectedButton = (ToggleButton)obj;
				foreach (ToggleButton otherButton in colorButtons)
				{
					if (otherButton != selectedButton)
					{
						otherButton.IsChecked = false;
					}
				}
				if (!((string)selectedButton.Tag == selectedColor))
				{
					selectedColor = (string)selectedButton.Tag;
					onSelected(selectedColor);
				}
			};
			toggleButton.Unchecked += (object obj, RoutedEventArgs routedEvent) =>
			{
				if (colorButtons.All((ToggleButton candidate) => candidate.IsChecked != true))
				{
					((ToggleButton)obj).IsChecked = true;
				}
			};
			colorButtons.Add(toggleButton);
			wrapPanel.Children.Add(toggleButton);
		}
		return BuildSettingRow(setting, wrapPanel, true);
	}
}
