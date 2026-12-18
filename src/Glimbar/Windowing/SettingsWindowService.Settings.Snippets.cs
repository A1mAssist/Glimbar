using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using Glimbar.Core.Clipboard;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private sealed class ClipboardSnippetSettings
	{
		internal required SettingsWindowService Owner;

		public required List<Action> PendingSaveActions;

		public required StackPanel SnippetRowsPanel;

		public required Func<IReadOnlyList<Snippet>> GetSnippets;

		public required Action<IReadOnlyList<Snippet>> SaveSnippets;

		internal void SavePendingSnippets()
		{
			foreach (var save in PendingSaveActions.ToArray()) save();
		}

		internal void RebuildSnippetRows()
		{
			SnippetRowsPanel.Children.Clear();
			PendingSaveActions.Clear();
			IReadOnlyList<Snippet> snippets = GetSnippets();
			foreach (var snippet in snippets)
			{
				SnippetRowsPanel.Children.Add(Owner.BuildSnippetEditorRow(snippet, GetSnippets, SaveSnippets, SaveAndRefreshSnippets, PendingSaveActions));
				SnippetRowsPanel.Children.Add(new Border
				{
					Height = 1.0,
					Background = Owner._rowSelectedBackgroundBrush,
					Margin = new Thickness(16.0, 0.0, 16.0, 0.0)
				});
			}
			TextBlock textBlock = Owner.CreateTextBlock((snippets.Count == 0) ? "Texts you paste again and again: an address, a sign-off, a meeting link. The bookmark on a text card in the Clipboard tab saves one here too." : "In the island, open Clipboard and pick Snippets. A click copies one.", Owner._secondaryTextBrush, 11.5, (FontWeight?)null);
			Button button = Owner.CreateTextButton("Add snippet", AddBlankSnippet);
			SnippetRowsPanel.Children.Add(Owner.BuildSettingRowLayout(textBlock, (FrameworkElement)button));
		}

		internal void AddBlankSnippet()
		{
			SavePendingSnippets();
			SaveSnippets(Array.AsReadOnly<Snippet>([.. GetSnippets(), new Snippet("", "")]));
			RebuildSnippetRows();
		}

		internal void SaveAndRefreshSnippets()
		{
			SavePendingSnippets();
			RebuildSnippetRows();
		}
	}

	private UIElement BuildSnippetsEditor(Func<IReadOnlyList<Snippet>> getSnippets, Action<IReadOnlyList<Snippet>> saveSnippets)
	{
		var snippetsEditor = new ClipboardSnippetSettings
		{
			Owner = this,
			GetSnippets = getSnippets,
			SaveSnippets = saveSnippets,
			SnippetRowsPanel = new StackPanel(),
			PendingSaveActions = []
		};
		RegisterDeferredAction(snippetsEditor.SavePendingSnippets);
		snippetsEditor.RebuildSnippetRows();
		_currentPageRebuildAction = snippetsEditor.SaveAndRefreshSnippets;
		return new Border
		{
			Background = _rowHoverBackgroundBrush,
			CornerRadius = new CornerRadius(10.0),
			Child = snippetsEditor.SnippetRowsPanel
		};
	}

	internal Grid BuildSnippetEditorRow(Snippet snippet, Func<IReadOnlyList<Snippet>> getSnippets, Action<IReadOnlyList<Snippet>> setSnippets, Action onChanged, List<Action> deferredActions)
	{
		var snippetEditor = new SnippetEditor
		{
			Owner = this,
			GetSnippets = getSnippets,
			SetSnippets = setSnippets,
			PendingSaveActions = deferredActions,
			OnSnippetRemoved = onChanged,
			SavedSnippet = snippet,
			EditorGrid = new Grid
			{
				Margin = new Thickness(16.0, 10.0, 16.0, 10.0)
			},
			SnippetNameBox = CreateTextBox(snippet.Name, double.NaN),
			SnippetTextBox = CreateTextBox(snippet.Text, double.NaN),
			SaveButton = CreateSaveButton("Save")
		};
		snippetEditor.EditorGrid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		snippetEditor.EditorGrid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		snippetEditor.SnippetNameBox.HorizontalAlignment = HorizontalAlignment.Stretch;
		snippetEditor.SnippetNameBox.ToolTip = GlimbarLocalization.Translate("Its name on the card");
		snippetEditor.SnippetTextBox.HorizontalAlignment = HorizontalAlignment.Stretch;
		snippetEditor.SnippetTextBox.AcceptsReturn = true;
		snippetEditor.SnippetTextBox.TextWrapping = TextWrapping.Wrap;
		snippetEditor.SnippetTextBox.MinHeight = 52.0;
		snippetEditor.SnippetTextBox.MaxHeight = 140.0;
		snippetEditor.SnippetTextBox.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
		snippetEditor.SnippetTextBox.Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
		snippetEditor.SnippetTextBox.ToolTip = GlimbarLocalization.Translate("Ctrl+Enter saves");
		snippetEditor.EditorGrid.Children.Add(new StackPanel
		{
			Children =
			{
				snippetEditor.SnippetNameBox,
				snippetEditor.SnippetTextBox
			}
		});
		deferredActions.Add(snippetEditor.SaveSnippet);
		snippetEditor.SnippetNameBox.TextChanged += snippetEditor.OnSnippetChanged;
		snippetEditor.SnippetTextBox.TextChanged += snippetEditor.OnSnippetChanged;
		snippetEditor.SnippetNameBox.KeyDown += snippetEditor.OnNameKeyDown;
		snippetEditor.SnippetTextBox.PreviewKeyDown += snippetEditor.OnTextPreviewKeyDown;
		snippetEditor.SnippetNameBox.LostKeyboardFocus += snippetEditor.OnEditorLostKeyboardFocus;
		snippetEditor.SnippetTextBox.LostKeyboardFocus += snippetEditor.OnEditorLostKeyboardFocus;
		snippetEditor.SaveButton.Click += snippetEditor.OnSaveSnippetClick;
		Button button = CreateTextButton("✕", snippetEditor.RemoveSnippet);
		button.ToolTip = GlimbarLocalization.Translate("Remove this snippet");
		button.Margin = new Thickness(8.0, 6.0, 0.0, 0.0);
		button.HorizontalAlignment = HorizontalAlignment.Stretch;
		snippetEditor.SaveButton.HorizontalAlignment = HorizontalAlignment.Stretch;
		StackPanel element = new StackPanel
		{
			VerticalAlignment = VerticalAlignment.Top,
			Children =
			{
				snippetEditor.SaveButton,
				button
			}
		};
		Grid.SetColumn(element, 1);
		snippetEditor.EditorGrid.Children.Add(element);
		return snippetEditor.EditorGrid;
	}

	private int IndexOfSnippet(IReadOnlyList<Snippet> snippets, Snippet snippet)
	{
		// Prefer the actual row. A settings refresh can replace it with an equal record.
		int match = -1;
		bool ambiguous = false;
		for (int index = 0; index < snippets.Count; index++)
		{
			if (ReferenceEquals(snippets[index], snippet)) return index;
			if (snippets[index] != snippet) continue;
			if (match >= 0) ambiguous = true;
			match = index;
		}
		return ambiguous ? -1 : match;
	}
}
