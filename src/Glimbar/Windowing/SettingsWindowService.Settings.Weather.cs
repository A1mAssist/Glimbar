using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Glimbar.Rendering;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private Grid BuildWeatherLocationRow(SettingText setting, string initialLocation, Action<WeatherPlace?> apply)
	{
		var searchBox = CreateTextBox(initialLocation, 220.0);
		var suggestions = new ListBox
		{
			Background = _windowSurfaceBrush,
			Foreground = _primaryTextBrush,
			BorderThickness = new Thickness(0.0),
			FontFamily = _bodyFontFamily,
			FontSize = 12.0,
			MaxHeight = 240.0,
			MinWidth = 280.0
		};
		var locationPicker = new WeatherLocationPicker
		{
			Owner = this,
			OnLocationChanged = apply,
			SearchBox = searchBox,
			SaveButton = CreateSaveButton("Save"),
			StatusLabel = CreateTextBlock(string.IsNullOrWhiteSpace(initialLocation)
				? GlimbarLocalization.Translate("Automatic, using Windows location") : "", _secondaryTextBrush, 11.0),
			ResultsListBox = suggestions,
			ResultsPopup = new Popup
			{
				PlacementTarget = searchBox,
				Placement = PlacementMode.Bottom,
				StaysOpen = false,
				AllowsTransparency = true,
				Child = new Border
				{
					Background = _windowSurfaceBrush,
					BorderBrush = _controlBorderBrush,
					BorderThickness = new Thickness(1.0),
					CornerRadius = new CornerRadius(8.0),
					Padding = new Thickness(4.0),
					Margin = new Thickness(0.0, 4.0, 0.0, 0.0),
					Child = suggestions
				}
			},
			SavedLocationLabel = initialLocation,
			SearchResults = [],
			LastSearchQuery = "",
			SearchTimer = new DispatcherTimer
			{
				Interval = TimeSpan.FromMilliseconds(350L)
			},
			LocateButton = CreateTextButton("Use my location")
		};
		locationPicker.StatusLabel.Margin = new Thickness(0.0, 6.0, 0.0, 0.0);
		locationPicker.StatusLabel.TextWrapping = TextWrapping.Wrap;
		locationPicker.StatusLabel.MaxWidth = 300.0;
		suggestions.ItemContainerStyle = CreateListBoxItemStyle();
		suggestions.Resources[typeof(ScrollBar)] = CreateScrollBarStyle();
		ScrollViewer.SetHorizontalScrollBarVisibility(locationPicker.ResultsListBox, ScrollBarVisibility.Disabled);
		locationPicker.SearchTimer.Tick += locationPicker.OnSearchTimerTick;
		searchBox.TextChanged += locationPicker.OnLocationTextChanged;
		searchBox.KeyDown += locationPicker.OnLocationKeyDown;
		suggestions.PreviewMouseLeftButtonUp += locationPicker.OnResultMouseUp;
		suggestions.KeyDown += locationPicker.OnResultKeyDown;
		locationPicker.SaveButton.Click += locationPicker.OnSaveLocationClick;
		RegisterDeferredAction(locationPicker.SaveLocation);
		searchBox.Unloaded += (_, _) => locationPicker.CancelLookup();
		locationPicker.LocateButton.Margin = new Thickness(0.0, 8.0, 0.0, 0.0);
		locationPicker.LocateButton.HorizontalAlignment = HorizontalAlignment.Left;
		locationPicker.LocateButton.Click += locationPicker.OnLocateClick;
		StackPanel stackPanel = new StackPanel
		{
			VerticalAlignment = VerticalAlignment.Center
		};
		stackPanel.Children.Add(BuildInlineEditorWithSave(locationPicker.SearchBox, locationPicker.SaveButton));
		StackPanel locationActions = new StackPanel
		{
			Orientation = Orientation.Horizontal
		};
		locationActions.Children.Add(locationPicker.LocateButton);
		stackPanel.Children.Add(locationActions);
		stackPanel.Children.Add(locationPicker.StatusLabel);
		return BuildSettingRow(setting, stackPanel, true);
	}
}
