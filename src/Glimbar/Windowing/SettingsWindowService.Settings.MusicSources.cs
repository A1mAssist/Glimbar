using System;
using System.Windows;
using System.Windows.Controls;
using Glimbar.App;
using Glimbar.Core.Media.Lyrics;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private bool IsSameAppId(string left, string right)
	{
		return AppDisplayNameMap.NormalizeAppId(left) == AppDisplayNameMap.NormalizeAppId(right);
	}

	private FrameworkElement BuildMusicSourceFilterPage(AppSettings settings, Action<Func<AppSettings, AppSettings>> updateSettings, SettingsContext context)
	{
		string initialMode = AppDisplayNameMap.NormalizeFilterMode(settings.MediaSourceMode);
		var filterEditor = new MusicSourceFilterEditor
		{
			Owner = this,
			Context = context,
			UpdateSettings = updateSettings,
			SavedFilterMode = initialMode,
			SavedAppIds = settings.MediaSourceApps,
			DraftFilterMode = initialMode,
			DraftAppIds = settings.MediaSourceApps,
			AppChipsPanel = new WrapPanel
			{
				Margin = new Thickness(0.0, 10.0, 0.0, 0.0)
			},
			AddAppButton = CreateTextButton("Add app"),
			FilterDescription = CreateTextBlock("", _secondaryTextBrush, 11.5),
			SaveButton = CreateSaveButton("Save"),
			UnsavedChangesLabel = CreateTextBlock("Not saved yet. Press Save to keep this choice.", _accentTextBrush, 11.5)
		};
		filterEditor.AddAppButton.Margin = new Thickness(0.0, 3.0, 0.0, 3.0);
		filterEditor.FilterDescription.Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
		filterEditor.SaveButton.Margin = new Thickness(0.0);
		filterEditor.UnsavedChangesLabel.Margin = new Thickness(12.0, 0.0, 0.0, 0.0);
		filterEditor.UnsavedChangesLabel.VerticalAlignment = VerticalAlignment.Center;
		filterEditor.AddAppButton.Click += filterEditor.OnAddAppClick;
		filterEditor.SaveButton.Click += filterEditor.OnSaveFilterClick;
		RegisterDeferredAction(filterEditor.SaveFilter);
		Border border = BuildOptionButtons(_appRuleScopeOptions, filterEditor.DraftFilterMode, filterEditor.SetFilterMode, 460.0);
		border.HorizontalAlignment = HorizontalAlignment.Left;
		border.Margin = new Thickness(0.0, 10.0, 0.0, 0.0);
		filterEditor.RebuildAppChips();
		filterEditor.RefreshSaveState();
		StackPanel stackPanel = new StackPanel
		{
			Margin = new Thickness(0.0, 14.0, 0.0, 14.0)
		};
		stackPanel.Children.Add(CreateTextBlock(Labels.MusicFrom.Title, _primaryTextBrush, 14.0, FontWeights.SemiBold));
		TextBlock textBlock = CreateTextBlock(Labels.MusicFrom.Description, _secondaryTextBrush, 12.0);
		textBlock.Margin = new Thickness(0.0, 3.0, 0.0, 0.0);
		stackPanel.Children.Add(textBlock);
		stackPanel.Children.Add(border);
		stackPanel.Children.Add(filterEditor.AppChipsPanel);
		stackPanel.Children.Add(filterEditor.FilterDescription);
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
		grid.Children.Add(filterEditor.SaveButton);
		Grid.SetColumn(filterEditor.UnsavedChangesLabel, 1);
		grid.Children.Add(filterEditor.UnsavedChangesLabel);
		stackPanel.Children.Add(grid);
		RegisterSearchableSettingRow(Labels.MusicFrom, stackPanel);
		return stackPanel;
	}
}
