using System;
using System.Windows;
using System.Windows.Controls;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private FrameworkElement BuildTickerRow(SettingText setting, string initialSymbols, Action<string> onChanged)
	{
		var tickerEditor = new SymbolListEditor
		{
			Owner = this,
			OnSymbolsChanged = onChanged,
			SavedSymbols = initialSymbols,
			DraftSymbols = initialSymbols,
			SymbolChipsPanel = new WrapPanel
			{
				Margin = new Thickness(0.0, 10.0, 0.0, 0.0)
			},
			PresetsPanel = new WrapPanel
			{
				Margin = new Thickness(0.0, 6.0, 0.0, 0.0)
			},
			SymbolInput = CreateTextBox("", 150.0),
			AddSymbolButton = CreateTextButton(GlimbarLocalization.Translate("Add")),
			SaveButton = CreateSaveButton("Save"),
			UnsavedChangesLabel = CreateTextBlock("Not saved yet. Press Save to keep these symbols.", _accentTextBrush, 11.5),
			PresetsHeading = CreateTextBlock("Popular", _secondaryTextBrush, 11.5)
		};
		tickerEditor.SymbolInput.Margin = new Thickness(0.0, 3.0, 6.0, 3.0);
		tickerEditor.SymbolInput.ToolTip = GlimbarLocalization.Translate("A symbol, then Enter");
		tickerEditor.AddSymbolButton.Margin = new Thickness(0.0, 3.0, 0.0, 3.0);
		tickerEditor.SaveButton.Margin = new Thickness(0.0);
		tickerEditor.UnsavedChangesLabel.Margin = new Thickness(12.0, 0.0, 0.0, 0.0);
		tickerEditor.UnsavedChangesLabel.VerticalAlignment = VerticalAlignment.Center;
		tickerEditor.SymbolInput.KeyDown += tickerEditor.OnSymbolKeyDown;
		tickerEditor.SymbolInput.PreviewTextInput += tickerEditor.OnSymbolPreviewTextInput;
		tickerEditor.AddSymbolButton.Click += tickerEditor.OnAddSymbolClick;
		tickerEditor.SaveButton.Click += tickerEditor.OnSaveSymbolsClick;
		RegisterDeferredAction(tickerEditor.SaveSymbols);
		tickerEditor.RebuildSymbolChips();
		tickerEditor.RefreshSaveState();
		StackPanel stackPanel = new StackPanel
		{
			Margin = new Thickness(0.0, 14.0, 0.0, 14.0)
		};
		stackPanel.Children.Add(CreateTextBlock(setting.Title, _primaryTextBrush, 14.0, FontWeights.SemiBold));
		TextBlock textBlock = CreateTextBlock(setting.Description, _secondaryTextBrush, 12.0);
		textBlock.Margin = new Thickness(0.0, 3.0, 0.0, 0.0);
		stackPanel.Children.Add(textBlock);
		stackPanel.Children.Add(tickerEditor.SymbolChipsPanel);
		tickerEditor.PresetsHeading.Margin = new Thickness(0.0, 10.0, 0.0, 0.0);
		tickerEditor.PresetsPanel.IsVisibleChanged += tickerEditor.OnPresetVisibilityChanged;
		tickerEditor.PresetsHeading.Visibility = tickerEditor.PresetsPanel.Visibility;
		stackPanel.Children.Add(tickerEditor.PresetsHeading);
		stackPanel.Children.Add(tickerEditor.PresetsPanel);
		Grid grid = new Grid
		{
			Margin = new Thickness(0.0, 14.0, 0.0, 0.0)
		};
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = GridLength.Auto
		});
		grid.ColumnDefinitions.Add(new ColumnDefinition
		{
			Width = new GridLength(1.0, GridUnitType.Star)
		});
		grid.Children.Add(tickerEditor.SaveButton);
		Grid.SetColumn(tickerEditor.UnsavedChangesLabel, 1);
		grid.Children.Add(tickerEditor.UnsavedChangesLabel);
		stackPanel.Children.Add(grid);
		RegisterSearchableSettingRow(setting, stackPanel);
		return stackPanel;
	}
}
