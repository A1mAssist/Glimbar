using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Glimbar.Core.Widgets.Data;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	public sealed class SymbolListEditor
	{
		internal required SettingsWindowService Owner;

		public required string DraftSymbols;

		public required string SavedSymbols;

		public required Button SaveButton;

		public required TextBlock UnsavedChangesLabel;

		public required TextBox SymbolInput;

		public required Action<string> OnSymbolsChanged;

		public required WrapPanel SymbolChipsPanel;

		public required Button AddSymbolButton;

		public required WrapPanel PresetsPanel;

		public required TextBlock PresetsHeading;

		internal bool HasSymbolChanges()
		{
			return DraftSymbols != SavedSymbols;
		}

		internal void RefreshSaveState()
		{
			Owner.SetSaveButtonEnabled(SaveButton, HasSymbolChanges());
			UnsavedChangesLabel.Visibility = ((!HasSymbolChanges()) ? Visibility.Collapsed : Visibility.Visible);
		}

		internal void SetSymbols(string symbols)
		{
			if (!(symbols == DraftSymbols))
			{
				DraftSymbols = symbols;
				RebuildSymbolChips();
				RefreshSaveState();
			}
		}

		internal void AddPendingSymbol()
		{
			string text = SymbolInput.Text.Trim();
			if (text.Length != 0)
			{
				string updatedSymbols = TickerListParser.Add(DraftSymbols, text);
				SymbolInput.Text = ((updatedSymbols == DraftSymbols && !TickerListParser.Parse(DraftSymbols).Contains(text.ToUpperInvariant())) ? text : "");
				SetSymbols(updatedSymbols);
			}
		}

		internal void SaveSymbols()
		{
			AddPendingSymbol();
			if (HasSymbolChanges())
			{
				string symbolsToSave = DraftSymbols;
				Owner.RunButtonActionWithTimeout(SaveButton, (Action)(() =>
				{
					OnSymbolsChanged(symbolsToSave);
				}), (Action)(() =>
				{
					SavedSymbols = symbolsToSave;
					RebuildSymbolChips();
					UnsavedChangesLabel.Visibility = ((!HasSymbolChanges()) ? Visibility.Collapsed : Visibility.Visible);
				}), (Func<bool>)(() => DraftSymbols != SavedSymbols));
			}
		}

		internal void RebuildSymbolChips()
		{
			SymbolChipsPanel.Children.Clear();
			IReadOnlyList<string> source = TickerListParser.Parse(SavedSymbols);
			foreach (string symbol in TickerListParser.Parse(DraftSymbols))
			{
				SymbolChipsPanel.Children.Add(Owner.CreateCloseButton(symbol, (Action)(() =>
				{
					SetSymbols(TickerListParser.Remove(DraftSymbols, symbol));
				}), !source.Contains(symbol)));
			}
			bool atLimit = TickerListParser.Parse(DraftSymbols).Count >= 20;
			TextBox textBox = SymbolInput;
			bool isEnabled = (AddSymbolButton.IsEnabled = !atLimit);
			textBox.IsEnabled = isEnabled;
			SymbolChipsPanel.Children.Add(SymbolInput);
			SymbolChipsPanel.Children.Add(AddSymbolButton);
			PresetsPanel.Children.Clear();
			string[] unusedPresets = Owner._tickerPresets.Where((string symbolPrefix) => !TickerListParser.Parse(DraftSymbols).Any((string text) => text.StartsWith(symbolPrefix, StringComparison.OrdinalIgnoreCase))).ToArray();
			PresetsPanel.Visibility = (((unusedPresets.Length == 0) | atLimit) ? Visibility.Collapsed : Visibility.Visible);
			if (unusedPresets.Length == 0)
			{
				return;
			}
			foreach (string preset in unusedPresets)
			{
				PresetsPanel.Children.Add(Owner.CreateTagButton(preset, (Action)(() =>
				{
					SetSymbols(TickerListParser.Add(DraftSymbols, preset));
				})));
			}
		}

		internal void OnSymbolKeyDown(object sender, KeyEventArgs e)
		{
			bool commitsSymbol = e.Key is Key.Tab or Key.Return or Key.Space or Key.OemComma;
			if (commitsSymbol && SymbolInput.Text.Trim().Length > 0)
			{
				AddPendingSymbol();
				e.Handled = e.Key != Key.Tab || SymbolInput.Text.Length == 0;
			}
			else if (e.Key == Key.Back && SymbolInput.Text.Length == 0)
			{
				IReadOnlyList<string> readOnlyList = TickerListParser.Parse(DraftSymbols);
				if (readOnlyList != null && readOnlyList.Count > 0)
				{
					SetSymbols(TickerListParser.Remove(DraftSymbols, readOnlyList[readOnlyList.Count - 1]));
				}
			}
		}

		internal void OnSymbolPreviewTextInput(object sender, TextCompositionEventArgs e)
		{
			string text = e.Text;
			if (text is "," or ";")
			{
				AddPendingSymbol();
				e.Handled = true;
			}
		}

		internal void OnAddSymbolClick(object sender, RoutedEventArgs e)
		{
			AddPendingSymbol();
			SymbolInput.Focus();
		}

		internal void OnSaveSymbolsClick(object sender, RoutedEventArgs e)
		{
			SaveSymbols();
		}

		internal void OnPresetVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
		{
			PresetsHeading.Visibility = PresetsPanel.Visibility;
		}
	}
}
