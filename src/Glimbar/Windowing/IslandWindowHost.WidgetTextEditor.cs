using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private sealed class WidgetTextEditor
	{
		private readonly DispatcherTimer _saveTimer;
		private readonly Action<string> _onSave;
		private string _lastSavedText;

		public Window EditorWindow { get; }
		public TextBox InputBox { get; }

		public WidgetTextEditor(string title, double width, string text, Action<string> onSave, bool multiline)
		{
			_onSave = onSave;
			InputBox = CreateTextBox(text, double.NaN);
			InputBox.HorizontalAlignment = HorizontalAlignment.Stretch;
			InputBox.AcceptsReturn = multiline;
			_lastSavedText = InputBox.Text;
			_saveTimer = new DispatcherTimer
			{
				Interval = multiline ? _textEditorDebounceInterval : _singleLineEditorDebounceInterval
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
				Icon = GetApplicationIcon()
			};
			EditorWindow.KeyDown += (_, e) =>
			{
				if (e.Key == Key.Escape || (!multiline && e.Key == Key.Return)) EditorWindow.Close();
			};
			EditorWindow.Closed += (_, _) =>
			{
				SaveChanges();
				if (_multilineEditorWindow == EditorWindow) _multilineEditorWindow = null;
				if (_singleLineEditorWindow == EditorWindow) _singleLineEditorWindow = null;
			};
		}

		public void SetContent(StackPanel content)
		{
			ConfigureDialogWindow(EditorWindow, content, 20.0, false, true);
			EditorWindow.SourceInitialized += (_, _) => ApplyProcessWindowIcons(EditorWindow);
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
