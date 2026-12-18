using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Windowing;

internal sealed class TextEditorService
{
	private static readonly TimeSpan TextEditorDebounceInterval = TimeSpan.FromMilliseconds(600L);
	private static readonly TimeSpan SingleLineEditorDebounceInterval = TimeSpan.FromMilliseconds(600L);
	private readonly UiThreadService _uiThread;
	private readonly ThemeService _theme;
	private readonly WindowChromeService _chrome;
	private readonly WindowIconService _icons;
	private readonly WindowControlFactory _controls;
	private Window? _textInputDialog;
	private Window? _multilineEditorWindow;
	private Window? _singleLineEditorWindow;

	internal TextEditorService(UiThreadService uiThread, ThemeService theme, WindowChromeService chrome,
		WindowIconService icons, WindowControlFactory controls)
	{
		_uiThread = uiThread;
		_theme = theme;
		_chrome = chrome;
		_icons = icons;
		_controls = controls;
	}

	internal void ShowTextInputDialog(AppSettings settings, string title, string description, Action<string> onSubmit)
	{
		_uiThread.GetDispatcher().BeginInvoke((Action)(() =>
		{
			_theme.ApplyThemeSettings(settings);
			_textInputDialog?.Close();
			_textInputDialog = CreateTextInputDialog(title, description, onSubmit);
			UiThreadService.ActivateWindow(_textInputDialog);
		}));
	}

	internal Window CreateTextInputDialog(string title, string description, Action<string> onSubmit)
	{
		var dialog = new TextInputDialog
		{
			Owner = this,
			OnSubmit = onSubmit,
			InputBox = _controls.CreateTextBox("", 396.0),
			Dialog = new Window
			{
				Title = GlimbarLocalization.TranslateFormat("Reply to {0}", title),
				Width = 436.0,
				SizeToContent = SizeToContent.Height,
				ShowInTaskbar = false,
				WindowStartupLocation = WindowStartupLocation.CenterScreen,
				Topmost = true,
				Icon = _icons.GetApplicationIcon()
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
			Button button = _controls.CreateTextButton(preset, () => dialog.SubmitText(preset));
			button.Margin = new Thickness(0.0, 0.0, 6.0, 6.0);
			wrapPanel.Children.Add(button);
		}
		Button sendButton = _controls.CreateTextButton("Send", dialog.SubmitCurrentText);
		sendButton.Background = _theme.AccentBrush;
		sendButton.Foreground = _theme.OnAccentTextBrush;
		sendButton.FontWeight = FontWeights.SemiBold;
		sendButton.Template = _theme.CreateTourButtonTemplate();
		sendButton.Padding = new Thickness(16.0, 6.0, 16.0, 6.0);
		Button cancelButton = _controls.CreateTextButton("Cancel", dialog.CloseDialog);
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
			Foreground = _theme.PrimaryTextBrush,
			FontFamily = _theme.BodyFontFamily,
			FontSize = 16.0,
			FontWeight = FontWeights.SemiBold,
			Padding = new Thickness(2.0, 0.0, 0.0, 0.0)
		});
		header.Children.Add(new TextBlock
		{
			Text = ((description.Length > 0) ? description : GlimbarLocalization.Translate("It is typed into its terminal, as if at its keyboard.")),
			Foreground = _theme.SecondaryTextBrush,
			FontFamily = _theme.BodyFontFamily,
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
		_chrome.ConfigureDialogWindow(dialog.Dialog, new StackPanel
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

	internal void ShowMultilineTextEditor(AppSettings settings, Func<string> getInitialText, Action<string> onSave)
	{
		_uiThread.GetDispatcher().BeginInvoke((Action)(() =>
		{
			_theme.ApplyThemeSettings(settings);
			if (_multilineEditorWindow is { IsVisible: true } current)
			{
				UiThreadService.ActivateWindow(current);
			}
			else
			{
				_multilineEditorWindow = CreateMultilineTextEditor(getInitialText, onSave);
				UiThreadService.ActivateWindow(_multilineEditorWindow);
			}
		}));
	}

	internal Window CreateMultilineTextEditor(Func<string> getInitialText, Action<string> onSave)
	{
		var multiline = new WidgetTextEditor(this, "Note", 440, getInitialText(), onSave, multiline: true);
		multiline.InputBox.TextWrapping = TextWrapping.Wrap;
		multiline.InputBox.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
		multiline.InputBox.FontSize = 15.0;
		multiline.InputBox.Height = 220.0;
		multiline.InputBox.VerticalContentAlignment = VerticalAlignment.Top;
		multiline.InputBox.Padding = new Thickness(12.0, 10.0, 12.0, 10.0);
		TextBlock element = new TextBlock
		{
			Foreground = _theme.SecondaryTextBrush,
			FontFamily = _theme.BodyFontFamily,
			FontSize = 11.5,
			Margin = new Thickness(2.0, 8.0, 0.0, 0.0),
			Text = GlimbarLocalization.Translate("Kept as you type. The widget shows the first lines.")
		};
		Button clearButton = _controls.CreateTextButton("Clear", () =>
		{
			multiline.InputBox.Clear();
			multiline.InputBox.Focus();
		});
		clearButton.Padding = new Thickness(14.0, 7.0, 14.0, 7.0);
		Button doneButton = _controls.CreateTextButton("Done", multiline.EditorWindow.Close);
		doneButton.Background = _theme.AccentBrush;
		doneButton.Foreground = _theme.OnAccentTextBrush;
		doneButton.FontWeight = FontWeights.SemiBold;
		doneButton.Template = _theme.CreateTourButtonTemplate();
		doneButton.Padding = new Thickness(18.0, 7.0, 18.0, 7.0);
		TextBlock textBlock = new TextBlock
		{
			Text = GlimbarLocalization.Translate("Note"),
			Foreground = _theme.PrimaryTextBrush,
			FontFamily = _theme.BodyFontFamily,
			FontSize = 17.0,
			FontWeight = FontWeights.SemiBold,
			Margin = new Thickness(1.0, 0.0, 0.0, 14.0)
		};
		textBlock.MouseLeftButtonDown += delegate
		{
			_chrome.TryDragWindow(multiline.EditorWindow);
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

	internal void ShowSingleLineTextEditor(AppSettings settings, Func<string> getInitialText, Action<string> onSave)
	{
		_uiThread.GetDispatcher().BeginInvoke((Action)(() =>
		{
			_theme.ApplyThemeSettings(settings);
			_singleLineEditorWindow?.Close();
			_singleLineEditorWindow = CreateSingleLineTextEditor(getInitialText, onSave);
			UiThreadService.ActivateWindow(_singleLineEditorWindow);
		}));
	}

	internal Window CreateSingleLineTextEditor(Func<string> getInitialText, Action<string> onSave)
	{
		var singleLine = new WidgetTextEditor(this, "Text widget", 420, getInitialText(), onSave, multiline: false);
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
			Foreground = _theme.SecondaryTextBrush,
			FontFamily = _theme.BodyFontFamily,
			FontSize = 11.5,
			Margin = new Thickness(2.0, 8.0, 0.0, 0.0),
			TextWrapping = TextWrapping.Wrap,
			Text = GlimbarLocalization.TranslateFormat("One line, up to {0} characters. The widget changes as you type.", LabelTextNormalizer.MaxLength)
		};
		Button button = _controls.CreateTextButton("Done", singleLine.EditorWindow.Close);
		button.Background = _theme.AccentBrush;
		button.Foreground = _theme.OnAccentTextBrush;
		button.FontWeight = FontWeights.SemiBold;
		button.Template = _theme.CreateTourButtonTemplate();
		button.Padding = new Thickness(18.0, 7.0, 18.0, 7.0);
		TextBlock textBlock = new TextBlock
		{
			Text = GlimbarLocalization.Translate("Text widget"),
			Foreground = _theme.PrimaryTextBrush,
			FontFamily = _theme.BodyFontFamily,
			FontSize = 17.0,
			FontWeight = FontWeights.SemiBold,
			Margin = new Thickness(1.0, 0.0, 0.0, 14.0)
		};
		textBlock.MouseLeftButtonDown += delegate
		{
			_chrome.TryDragWindow(singleLine.EditorWindow);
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

	private sealed class TextInputDialog
	{
		internal required TextEditorService Owner;
		public required TextBox InputBox;
		public required Action<string> OnSubmit;
		public required Window Dialog;

		internal void SubmitText(string text)
		{
			if (text.Trim().Length == 0)
			{
				InputBox.Focus();
				return;
			}
			OnSubmit(text);
			Dialog.Close();
		}

		internal void SubmitCurrentText() => SubmitText(InputBox.Text);

		internal void CloseDialog() => Dialog.Close();

		internal void OnTextKeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Return && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
			{
				e.Handled = true;
				SubmitText(InputBox.Text);
			}
		}

		internal void OnDialogKeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Escape)
			{
				Dialog.Close();
			}
		}

		internal void OnDialogClosed(object? _, EventArgs e)
		{
			if (ReferenceEquals(Owner._textInputDialog, Dialog))
			{
				Owner._textInputDialog = null;
			}
		}

		internal void OnTitleMouseDown(object sender, MouseButtonEventArgs e)
		{
			Owner._chrome.TryDragWindow(Dialog);
		}

		internal void OnSourceInitialized(object? _, EventArgs e)
		{
			Owner._icons.ApplyProcessWindowIcons(Dialog);
		}

		internal void OnDialogLoaded(object sender, RoutedEventArgs e)
		{
			InputBox.Focus();
		}
	}

	private sealed class WidgetTextEditor
	{
		private readonly TextEditorService _owner;
		private readonly DispatcherTimer _saveTimer;
		private readonly Action<string> _onSave;
		private string _lastSavedText;

		public Window EditorWindow { get; }
		public TextBox InputBox { get; }

		public WidgetTextEditor(TextEditorService owner, string title, double width, string text, Action<string> onSave, bool multiline)
		{
			_owner = owner;
			_onSave = onSave;
			InputBox = owner._controls.CreateTextBox(text, double.NaN);
			InputBox.HorizontalAlignment = HorizontalAlignment.Stretch;
			InputBox.AcceptsReturn = multiline;
			_lastSavedText = InputBox.Text;
			_saveTimer = new DispatcherTimer
			{
				Interval = multiline ? TextEditorDebounceInterval : SingleLineEditorDebounceInterval
			};
			_saveTimer.Tick += (_, _) => SaveChanges();
			InputBox.TextChanged += (_, _) =>
			{
				_saveTimer.Stop();
				_saveTimer.Start();
			};

			EditorWindow = new Window
			{
				Title = GlimbarLocalization.Translate(title),
				Width = width,
				SizeToContent = SizeToContent.Height,
				ShowInTaskbar = false,
				WindowStartupLocation = WindowStartupLocation.CenterScreen,
				Topmost = true,
				Icon = owner._icons.GetApplicationIcon()
			};
			EditorWindow.KeyDown += (_, e) =>
			{
				if (e.Key == Key.Escape || (!multiline && e.Key == Key.Return)) EditorWindow.Close();
			};
			EditorWindow.Closed += (_, _) =>
			{
				SaveChanges();
				if (ReferenceEquals(owner._multilineEditorWindow, EditorWindow)) owner._multilineEditorWindow = null;
				if (ReferenceEquals(owner._singleLineEditorWindow, EditorWindow)) owner._singleLineEditorWindow = null;
			};
		}

		public void SetContent(StackPanel content)
		{
			_owner._chrome.ConfigureDialogWindow(EditorWindow, content, 20.0, false, true);
			EditorWindow.SourceInitialized += (_, _) => _owner._icons.ApplyProcessWindowIcons(EditorWindow);
			EditorWindow.Loaded += (_, _) =>
			{
				InputBox.Focus();
				if (InputBox.AcceptsReturn) InputBox.CaretIndex = InputBox.Text.Length;
				else InputBox.SelectAll();
			};
		}

		private void SaveChanges()
		{
			_saveTimer.Stop();
			if (InputBox.Text == _lastSavedText) return;
			_lastSavedText = InputBox.Text;
			_onSave(_lastSavedText);
		}
	}
}
