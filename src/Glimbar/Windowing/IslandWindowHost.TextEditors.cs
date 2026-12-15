using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Glimbar.App;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public static void ShowTextInputDialog(AppSettings settings, string title, string description, Action<string> onSubmit)
	{
		GetUiDispatcher().BeginInvoke((Action)(() =>
		{
			ApplyThemeSettings(settings);
			_textInputDialog?.Close();
			_textInputDialog = CreateTextInputDialog(title, description, onSubmit);
			ActivateWindow(_textInputDialog);
		}));
	}

	internal static Window CreateTextInputDialog(string title, string description, Action<string> onSubmit)
	{
		var dialog = new TextInputDialog
		{
			OnSubmit = onSubmit,
			InputBox = CreateTextBox("", 396.0),
			Dialog = new Window
			{
				Title = GlimbarLocalization.TranslateFormat("Reply to {0}", title),
				Width = 436.0,
				SizeToContent = SizeToContent.Height,
				ShowInTaskbar = false,
				WindowStartupLocation = WindowStartupLocation.CenterScreen,
				Topmost = true,
				Icon = GetApplicationIcon()
			}
		};
		dialog.InputBox.FontSize = 14.0;
		dialog.InputBox.Padding = new Thickness(10.0, 8.0, 10.0, 8.0);
		dialog.InputBox.TextWrapping = TextWrapping.Wrap;
		dialog.InputBox.MinHeight = 64.0;
		dialog.InputBox.MaxHeight = 160.0;
		dialog.InputBox.VerticalContentAlignment = VerticalAlignment.Top;
		dialog.InputBox.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
		WrapPanel wrapPanel = new WrapPanel
		{
			Margin = new Thickness(0.0, 10.0, 0.0, 0.0)
		};
		string[] presets = new string[3]
		{
			GlimbarLocalization.Translate("Continue"),
			GlimbarLocalization.Translate("Yes, go ahead"),
			GlimbarLocalization.Translate("No, stop there")
		};
		foreach (string preset in presets)
		{
			Button button = CreateTextButton(preset, () => dialog.SubmitText(preset));
			button.Margin = new Thickness(0.0, 0.0, 6.0, 6.0);
			wrapPanel.Children.Add(button);
		}
		Button sendButton = CreateTextButton("Send", dialog.SubmitCurrentText);
		sendButton.Background = _accentBrush;
		sendButton.Foreground = _onAccentTextBrush;
		sendButton.FontWeight = FontWeights.SemiBold;
		sendButton.Template = CreateTourButtonTemplate();
		sendButton.Padding = new Thickness(16.0, 6.0, 16.0, 6.0);
		Button cancelButton = CreateTextButton("Cancel", dialog.CloseDialog);
		cancelButton.Margin = new Thickness(8.0, 0.0, 0.0, 0.0);
		dialog.InputBox.PreviewKeyDown += dialog.OnTextKeyDown;
		dialog.InputBox.AcceptsReturn = true;
		dialog.Dialog.KeyDown += dialog.OnDialogKeyDown;
		dialog.Dialog.Closed += dialog.OnDialogClosed;
		StackPanel header = new StackPanel();
		header.Background = Brushes.Transparent;
		header.Children.Add(new TextBlock
		{
			Text = GlimbarLocalization.TranslateFormat("Reply to {0}", title),
			Foreground = _primaryTextBrush,
			FontFamily = _bodyFontFamily,
			FontSize = 16.0,
			FontWeight = FontWeights.SemiBold,
			Padding = new Thickness(2.0, 0.0, 0.0, 0.0)
		});
		header.Children.Add(new TextBlock
		{
			Text = ((description.Length > 0) ? description : GlimbarLocalization.Translate("It is typed into its terminal, as if at its keyboard.")),
			Foreground = _secondaryTextBrush,
			FontFamily = _bodyFontFamily,
			FontSize = 11.5,
			Margin = new Thickness(0.0, 2.0, 0.0, 12.0),
			TextWrapping = TextWrapping.Wrap,
			MaxHeight = 48.0,
			TextTrimming = TextTrimming.CharacterEllipsis
		});
		header.MouseLeftButtonDown += dialog.OnTitleMouseDown;
		StackPanel actionPanel = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			HorizontalAlignment = HorizontalAlignment.Right,
			Margin = new Thickness(0.0, 10.0, 0.0, 0.0)
		};
		actionPanel.Children.Add(sendButton);
		actionPanel.Children.Add(cancelButton);
		ConfigureDialogWindow(dialog.Dialog, new StackPanel
		{
			Margin = new Thickness(20.0),
			Children =
			{
				header,
				dialog.InputBox,
				wrapPanel,
				actionPanel
			}
		}, 18.0, false, false, false);
		dialog.Dialog.SourceInitialized += dialog.OnSourceInitialized;
		dialog.Dialog.Loaded += dialog.OnDialogLoaded;
		return dialog.Dialog;
	}

	public static void ShowMultilineTextEditor(AppSettings settings, Func<string> getInitialText, Action<string> onSave)
	{
		GetUiDispatcher().BeginInvoke((Action)(() =>
		{
			ApplyThemeSettings(settings);
			if (_multilineEditorWindow is { IsVisible: true } current)
			{
				ActivateWindow(current);
			}
			else
			{
				_multilineEditorWindow = CreateMultilineTextEditor(getInitialText, onSave);
				ActivateWindow(_multilineEditorWindow);
			}
		}));
	}

	internal static Window CreateMultilineTextEditor(Func<string> getInitialText, Action<string> onSave)
	{
		var multiline = new WidgetTextEditor("Note", 440, getInitialText(), onSave, multiline: true);
		multiline.InputBox.TextWrapping = TextWrapping.Wrap;
		multiline.InputBox.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
		multiline.InputBox.FontSize = 15.0;
		multiline.InputBox.Height = 220.0;
		multiline.InputBox.VerticalContentAlignment = VerticalAlignment.Top;
		multiline.InputBox.Padding = new Thickness(12.0, 10.0, 12.0, 10.0);
		TextBlock element = new TextBlock
		{
			Foreground = _secondaryTextBrush,
			FontFamily = _bodyFontFamily,
			FontSize = 11.5,
			Margin = new Thickness(2.0, 8.0, 0.0, 0.0),
			Text = GlimbarLocalization.Translate("Kept as you type. The widget shows the first lines.")
		};
		Button clearButton = CreateTextButton("Clear", () =>
		{
			multiline.InputBox.Clear();
			multiline.InputBox.Focus();
		});
		clearButton.Padding = new Thickness(14.0, 7.0, 14.0, 7.0);
		Button doneButton = CreateTextButton("Done", multiline.EditorWindow.Close);
		doneButton.Background = _accentBrush;
		doneButton.Foreground = _onAccentTextBrush;
		doneButton.FontWeight = FontWeights.SemiBold;
		doneButton.Template = CreateTourButtonTemplate();
		doneButton.Padding = new Thickness(18.0, 7.0, 18.0, 7.0);
		TextBlock textBlock = new TextBlock
		{
			Text = GlimbarLocalization.Translate("Note"),
			Foreground = _primaryTextBrush,
			FontFamily = _bodyFontFamily,
			FontSize = 17.0,
			FontWeight = FontWeights.SemiBold,
			Margin = new Thickness(1.0, 0.0, 0.0, 14.0)
		};
		textBlock.MouseLeftButtonDown += delegate
		{
			TryDragWindow(multiline.EditorWindow);
		};
		DockPanel dockPanel = new DockPanel
		{
			Margin = new Thickness(0.0, 16.0, 0.0, 0.0),
			LastChildFill = false
		};
		DockPanel.SetDock(clearButton, Dock.Left);
		DockPanel.SetDock(doneButton, Dock.Right);
		dockPanel.Children.Add(clearButton);
		dockPanel.Children.Add(doneButton);
		StackPanel stackPanel = new StackPanel
		{
			Margin = new Thickness(24.0, 22.0, 24.0, 20.0),
			Children =
			{
				textBlock,
				multiline.InputBox,
				element,
				dockPanel
			}
		};
		multiline.SetContent(stackPanel);
		return multiline.EditorWindow;
	}

	public static void ShowSingleLineTextEditor(AppSettings settings, Func<string> getInitialText, Action<string> onSave)
	{
		GetUiDispatcher().BeginInvoke((Action)(() =>
		{
			ApplyThemeSettings(settings);
			_singleLineEditorWindow?.Close();
			_singleLineEditorWindow = CreateSingleLineTextEditor(getInitialText, onSave);
			ActivateWindow(_singleLineEditorWindow);
		}));
	}

	internal static Window CreateSingleLineTextEditor(Func<string> getInitialText, Action<string> onSave)
	{
		var singleLine = new WidgetTextEditor("Text widget", 420, getInitialText(), onSave, multiline: false);
		singleLine.InputBox.FontSize = 17.0;
		singleLine.InputBox.Padding = new Thickness(12.0, 9.0, 12.0, 9.0);
		singleLine.InputBox.TextChanged += (_, args) =>
		{
			var input = singleLine.InputBox;
			string text = input.Text;
			if (text.Length <= LabelTextNormalizer.MaxLength) return;
			int[] starts = StringInfo.ParseCombiningCharacters(text);
			int overflow = starts.Length - LabelTextNormalizer.MaxLength;
			if (overflow <= 0) return;

			// Trim the insertion, keeping complete graphemes and the text after the selection.
			var insertion = args.Changes.FirstOrDefault(change => change.AddedLength > 0);
			int end = insertion == null ? text.Length : insertion.Offset + insertion.AddedLength;
			int suffix = Array.FindIndex(starts, offset => offset >= end);
			if (suffix < overflow) suffix = starts.Length;
			int cut = starts[suffix - overflow];
			int resume = suffix == starts.Length ? text.Length : starts[suffix];
			input.Text = text.Remove(cut, resume - cut);
			input.CaretIndex = cut;
		};
		TextBlock element = new TextBlock
		{
			Foreground = _secondaryTextBrush,
			FontFamily = _bodyFontFamily,
			FontSize = 11.5,
			Margin = new Thickness(2.0, 8.0, 0.0, 0.0),
			TextWrapping = TextWrapping.Wrap,
			Text = GlimbarLocalization.TranslateFormat("One line, up to {0} characters. The widget changes as you type.", LabelTextNormalizer.MaxLength)
		};
		Button button = CreateTextButton("Done", singleLine.EditorWindow.Close);
		button.Background = _accentBrush;
		button.Foreground = _onAccentTextBrush;
		button.FontWeight = FontWeights.SemiBold;
		button.Template = CreateTourButtonTemplate();
		button.Padding = new Thickness(18.0, 7.0, 18.0, 7.0);
		TextBlock textBlock = new TextBlock
		{
			Text = GlimbarLocalization.Translate("Text widget"),
			Foreground = _primaryTextBrush,
			FontFamily = _bodyFontFamily,
			FontSize = 17.0,
			FontWeight = FontWeights.SemiBold,
			Margin = new Thickness(1.0, 0.0, 0.0, 14.0)
		};
		textBlock.MouseLeftButtonDown += delegate
		{
			TryDragWindow(singleLine.EditorWindow);
		};
		DockPanel dockPanel = new DockPanel
		{
			Margin = new Thickness(0.0, 16.0, 0.0, 0.0),
			LastChildFill = false
		};
		DockPanel.SetDock(button, Dock.Right);
		dockPanel.Children.Add(button);
		StackPanel stackPanel = new StackPanel
		{
			Margin = new Thickness(24.0, 22.0, 24.0, 20.0),
			Children =
			{
				textBlock,
				singleLine.InputBox,
				element,
				dockPanel
			}
		};
		singleLine.SetContent(stackPanel);
		return singleLine.EditorWindow;
	}
}
