using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static TextBox CreateTextBox(string text, double width = 200.0)
	{
		var textBox = new TextBox
		{
			Text = text,
			Width = width,
			Background = _rowSubtleBackgroundBrush,
			Foreground = _primaryTextBrush,
			BorderBrush = _controlBorderBrush,
			BorderThickness = new Thickness(1.0),
			Padding = new Thickness(8.0, 5.0, 8.0, 5.0),
			FontFamily = _bodyFontFamily,
			FontSize = 12.0,
			CaretBrush = _primaryTextBrush,
			SelectionBrush = _highlightBrush,
			SelectionTextBrush = _onAccentTextBrush,
			FocusVisualStyle = null,
			VerticalAlignment = VerticalAlignment.Center,
			Template = CreateTextBoxTemplate(8.0)
		};
		ApplyTextContextMenu(textBox);
		return textBox;
	}

	private static Grid BuildTextFieldRow(SettingText setting, string initialText, Action<string> onChanged,
		double width = 220, string actionLabel = "Save", Func<string, string?>? normalize = null)
	{
		var editor = CreateTextBox(initialText, width);
		var save = CreateSaveButton(actionLabel);
		var feedback = normalize == null ? null : CreateTextBlock("Not saved", _accentTextBrush, 11.5);
		if (feedback != null) feedback.Visibility = Visibility.Collapsed;
		string saved = initialText;
		editor.TextChanged += (_, _) =>
		{
			if (feedback != null) feedback.Visibility = Visibility.Collapsed;
			SetSaveButtonEnabled(save, editor.Text != saved);
		};

		void Commit()
		{
			if (editor.Text == saved) return;
			string? text = editor.Text.Trim();
			if (normalize != null) text = normalize(text);
			if (text == null)
			{
				feedback!.Visibility = Visibility.Visible;
				return;
			}
			if (text != saved) onChanged(text);
			saved = text;
			editor.Text = text;
			ShowSaveButtonConfirmation(save);
		}

		return BuildEditableRow(setting, editor, save, Commit, feedback);
	}

	private static Grid BuildPasswordRow(SettingText setting, string initialValue, Action<string> onChanged)
	{
		var editor = new PasswordBox
		{
			Password = initialValue,
			Width = 200,
			Background = _rowSubtleBackgroundBrush,
			Foreground = _primaryTextBrush,
			CaretBrush = _primaryTextBrush,
			BorderBrush = _controlBorderBrush,
			Padding = new Thickness(8, 5, 8, 5),
			FontFamily = _bodyFontFamily,
			FontSize = 12.0,
			SelectionBrush = _highlightBrush,
			SelectionTextBrush = _onAccentTextBrush,
			FocusVisualStyle = null,
			Template = CreatePasswordBoxTemplate(8.0),
			VerticalAlignment = VerticalAlignment.Center
		};
		ApplyPasswordContextMenu(editor);
		var save = CreateSaveButton();
		bool changed = false;
		editor.PasswordChanged += (_, _) =>
		{
			changed = true;
			SetSaveButtonEnabled(save, true);
		};
		return BuildEditableRow(setting, editor, save, () =>
		{
			if (!changed) return;
			onChanged(editor.Password);
			changed = false;
			ShowSaveButtonConfirmation(save);
		});
	}

	private static Grid BuildNumberFieldRow(SettingText setting, int value, int minimum, int maximum, Action<int> onChanged)
	{
		var editor = CreateTextBox(value.ToString(), 64);
		editor.TextAlignment = TextAlignment.Center;
		var save = CreateSaveButton("Save");
		int saved = value;
		editor.TextChanged += (_, _) => SetSaveButtonEnabled(save, editor.Text != saved.ToString());

		void Commit()
		{
			if (!int.TryParse(editor.Text.Trim(), out int number))
			{
				editor.Text = saved.ToString();
				return;
			}
			number = Math.Clamp(number, minimum, maximum);
			editor.Text = number.ToString();
			if (number == saved)
			{
				SetSaveButtonEnabled(save, false);
				return;
			}
			saved = number;
			onChanged(number);
			ShowSaveButtonConfirmation(save, "Saved");
		}

		return BuildEditableRow(setting, editor, save, Commit);
	}

	private static Grid BuildEditableRow(SettingText setting, Control editor, Button save,
		Action commit, TextBlock? feedback = null)
	{
		void Submit()
		{
			commit();
			Keyboard.ClearFocus();
		}

		save.Click += (_, _) => Submit();
		editor.LostFocus += (_, _) => commit();
		editor.LostKeyboardFocus += (_, _) => commit();
		editor.KeyDown += (_, e) =>
		{
			if (e.Key != Key.Return) return;
			e.Handled = true;
			Submit();
		};
		RegisterDeferredAction(commit);
		return BuildSettingRow(setting, BuildInlineEditorWithSave(editor, save), true, feedback);
	}

	private static Button CreateSaveButton(string text = "Save")
	{
		var button = CreateTextButton(text);
		button.Margin = new Thickness(8.0, 0.0, 0.0, 0.0);
		button.MinWidth = 64.0;
		button.Uid = text;
		SetSaveButtonEnabled(button, false);
		return button;
	}

	private static Grid BuildInlineEditorWithSave(FrameworkElement editor, Button saveButton)
	{
		double preferredWidth = (double.IsNaN(editor.Width) ? 220.0 : editor.Width);
		editor.MinWidth = Math.Min(preferredWidth, 90.0);
		bool compact = preferredWidth == editor.MinWidth;
		if (!compact) editor.Width = double.NaN;
		editor.HorizontalAlignment = HorizontalAlignment.Stretch;
		saveButton.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
		Grid grid = new Grid
		{
			VerticalAlignment = VerticalAlignment.Center,
			// Compact numeric inputs have no room to shrink when the button changes to “✓ Saved”.
			Width = compact ? double.NaN : preferredWidth + saveButton.DesiredSize.Width + saveButton.Margin.Left,
			Tag = "shrink-when-stacked",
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
			Children = { editor }
		};
		Grid.SetColumn(saveButton, 1);
		grid.Children.Add(saveButton);
		return grid;
	}

	private static void SetSaveButtonEnabled(Button button, bool enabled)
	{
		if (button.Tag is DispatcherTimer { IsEnabled: true } confirmation)
		{
			// A new edit owns the button. The previous confirmation must not disable it later.
			if (!enabled) return;
			StopFeedbackTimer(confirmation);
		}
		button.Content = GlimbarLocalization.Translate(string.IsNullOrEmpty(button.Uid) ? "Save" : button.Uid);
		button.IsEnabled = enabled;
		button.Opacity = enabled ? 1.0 : 0.45;
	}

	private static void ShowSaveButtonConfirmation(Button button, string message = "Saved")
	{
		button.Content = "✓ " + GlimbarLocalization.Translate(message);
		button.IsEnabled = false;
		button.Opacity = 1.0;
		if (button.Tag is not DispatcherTimer resetTimer)
		{
			resetTimer = new DispatcherTimer
			{
				Interval = TimeSpan.FromSeconds(2L)
			};
			resetTimer.Tick += delegate
			{
				StopFeedbackTimer(resetTimer);
				SetSaveButtonEnabled(button, false);
			};
			button.Tag = resetTimer;
		}
		resetTimer.Stop();
		StartFeedbackTimer(resetTimer);
	}

	private static Grid BuildSliderRow(SettingText setting, int value, int minimum, int maximum, Action<int> onChanged, string suffix = "")
		=> BuildSliderRow(setting, value, minimum, maximum, onChanged, out _, suffix);

	private static Grid BuildSliderRow(SettingText setting, int value, int minimum, int maximum, Action<int> onChanged,
		out Action<int> displayValue, string suffix = "", bool commitBeforeRefresh = false)
	{
		CompactSlider slider = new CompactSlider(value, minimum, maximum)
		{
			VerticalAlignment = VerticalAlignment.Center
		};
		TextBlock valueLabel = CreateTextBlock(slider.Value + suffix, _primaryTextBrush, 12.0);
		AutomationProperties.SetItemStatus(slider, valueLabel.Text);
		valueLabel.FontFamily = _monoFontFamily;
		valueLabel.Width = 56.0;
		valueLabel.TextAlignment = TextAlignment.Right;
		valueLabel.Margin = new Thickness(10.0, 0.0, 0.0, 0.0);
		valueLabel.VerticalAlignment = VerticalAlignment.Center;
		DispatcherTimer saveTimer = new DispatcherTimer
		{
			Interval = TimeSpan.FromMilliseconds(120L)
		};
		void Commit()
		{
			if (!saveTimer.IsEnabled) return;
			saveTimer.Stop();
			onChanged(slider.Value);
		}
		saveTimer.Tick += (_, _) => Commit();
		RegisterDeferredAction(Commit);
		displayValue = newValue =>
		{
			// A temporary override keeps the drag. An explicit reset supersedes it.
			if (commitBeforeRefresh) Commit();
			slider.Value = newValue;
			saveTimer.Stop();
		};
		slider.ValueChanged += (int newValue) =>
		{
			valueLabel.Text = newValue + suffix;
			AutomationProperties.SetItemStatus(slider, valueLabel.Text);
			saveTimer.Stop();
			saveTimer.Start();
		};
		StackPanel editor = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			VerticalAlignment = VerticalAlignment.Center
		};
		editor.Children.Add(slider);
		editor.Children.Add(valueLabel);
		return BuildSettingRow(setting, editor, true);
	}
}
