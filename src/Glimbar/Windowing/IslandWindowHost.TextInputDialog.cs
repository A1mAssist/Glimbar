using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public sealed class TextInputDialog
	{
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

		internal void SubmitCurrentText()
		{
			SubmitText(InputBox.Text);
		}

		internal void CloseDialog()
		{
			Dialog.Close();
		}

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
			if (_textInputDialog == Dialog)
			{
				_textInputDialog = null;
			}
		}

		internal void OnTitleMouseDown(object sender, MouseButtonEventArgs e)
		{
			TryDragWindow(Dialog);
		}

		internal void OnSourceInitialized(object? _, EventArgs e)
		{
			ApplyProcessWindowIcons(Dialog);
		}

		internal void OnDialogLoaded(object sender, RoutedEventArgs e)
		{
			InputBox.Focus();
		}
	}
}
