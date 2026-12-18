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
}
