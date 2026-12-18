using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Glimbar.Core.Clipboard;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private sealed class SnippetEditor
	{
		internal required SettingsWindowService Owner;

		public required TextBox SnippetNameBox;

		public required Snippet SavedSnippet;

		public required TextBox SnippetTextBox;

		public required Func<IReadOnlyList<Snippet>> GetSnippets;

		public required Action<IReadOnlyList<Snippet>> SetSnippets;

		public required Button SaveButton;

		public required Grid EditorGrid;

		public required List<Action> PendingSaveActions;

		public required Action OnSnippetRemoved;

		private bool _removed;

		private bool HasSnippetChanges() => SnippetNameBox.Text.Trim() != SavedSnippet.Name || SnippetTextBox.Text != SavedSnippet.Text;

		internal void SaveSnippet()
		{
			if (_removed || !HasSnippetChanges())
			{
				return;
			}
			IReadOnlyList<Snippet> snippets = GetSnippets();
			int snippetIndex = Owner.IndexOfSnippet(snippets, SavedSnippet);
			if (snippetIndex >= 0)
			{
				string name = SnippetNameBox.Text.Trim();
				if (name.Length == 0 && SnippetTextBox.Text.Length > 0)
					name = ClipboardCaptureFilter.BuildSnippetLabel(SnippetTextBox.Text);
				var updated = new Snippet(name, SnippetTextBox.Text);
				SetSnippets(snippets.Select((snippet, index) => index == snippetIndex ? updated : snippet).ToArray());
				SavedSnippet = updated;
				if (updated.Name != SnippetNameBox.Text)
					SnippetNameBox.Text = updated.Name;
				Owner.ShowSaveButtonConfirmation(SaveButton);
			}
		}

		internal void OnSnippetChanged(object sender, TextChangedEventArgs e)
		{
			Owner.SetSaveButtonEnabled(SaveButton, HasSnippetChanges());
		}

		internal void OnNameKeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Return)
			{
				SaveSnippet();
				Keyboard.ClearFocus();
			}
		}

		internal void OnTextPreviewKeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Return && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
			{
				e.Handled = true;
				SaveSnippet();
				Keyboard.ClearFocus();
			}
		}

		internal void OnEditorLostKeyboardFocus(object sender, RoutedEventArgs e)
		{
			EditorGrid.Dispatcher.InvokeAsync(SaveIfFocusLeftEditor);
		}

		private void SaveIfFocusLeftEditor()
		{
			if (!SnippetNameBox.IsKeyboardFocusWithin && !SnippetTextBox.IsKeyboardFocusWithin)
			{
				SaveSnippet();
			}
		}

		internal void OnSaveSnippetClick(object sender, RoutedEventArgs e)
		{
			SaveSnippet();
			Keyboard.ClearFocus();
		}

		internal void RemoveSnippet()
		{
			if (_removed) return;
			_removed = true;
			PendingSaveActions.Remove(SaveSnippet);
			IReadOnlyList<Snippet> snippets = GetSnippets();
			int removeIndex = Owner.IndexOfSnippet(snippets, SavedSnippet);
			if (removeIndex >= 0)
			{
				SetSnippets(snippets.Where((Snippet snippet, int index) => index != removeIndex).ToArray());
			}
			OnSnippetRemoved();
		}
	}
}
