using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Glimbar.Rendering;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	public sealed class WeatherLocationPicker
	{
		internal required SettingsWindowService Owner;

		public CancellationTokenSource? SearchCancellation;

		public required DispatcherTimer SearchTimer;

		public required Popup ResultsPopup;

		public bool IsApplyingLocation;

		public required TextBox SearchBox;

		public required string SavedLocationLabel;

		public required Action<WeatherPlace?> OnLocationChanged;

		public required TextBlock StatusLabel;

		public required Button SaveButton;

		public required List<WeatherPlace> SearchResults;

		public required string LastSearchQuery;

		public required ListBox ResultsListBox;

		public required Button LocateButton;

		private void InvalidateLookup()
		{
			SearchCancellation?.Cancel();
			SearchTimer.Stop();
			ResultsPopup.IsOpen = false;
			ResultsListBox.Items.Clear();
			SearchResults.Clear();
			LastSearchQuery = "";
			StatusLabel.Text = "";
		}

		internal void ApplyLocation(WeatherPlace? place)
		{
			InvalidateLookup();
			IsApplyingLocation = true;
			SearchBox.Text = place?.Label ?? "";
			IsApplyingLocation = false;
			SavedLocationLabel = SearchBox.Text;
			StatusLabel.Text = place is null ? GlimbarLocalization.Translate("Automatic, using Windows location") : "";
			OnLocationChanged(place);
			Owner.ShowSaveButtonConfirmation(SaveButton, "Saved");
		}

		internal void CancelLookup()
		{
			InvalidateLookup();
		}

		internal async void OnSearchTimerTick(object? _, EventArgs e)
		{
			SearchTimer.Stop();
			string text = SearchBox.Text.Trim();
			if (text.Length < 2 || !await SearchAsync(text)) return;
			ResultsPopup.IsOpen = SearchResults.Count > 0 && SearchBox.IsKeyboardFocusWithin;
			StatusLabel.Text = GlimbarLocalization.Translate(SearchResults.Count > 0 ? "Pick your place from the list." : "No place by that name. Try the city on its own.");
		}

		private async Task<bool> SearchAsync(string text)
		{
			InvalidateLookup();
			using var request = SearchCancellation = new CancellationTokenSource();
			StatusLabel.Text = GlimbarLocalization.Translate("Searching…");
			IReadOnlyList<WeatherPlace> source;
			try
			{
				source = await WeatherService.SearchLocationsAsync(text, request.Token);
			}
			catch (OperationCanceledException)
			{
				return false;
			}
			finally
			{
				if (SearchCancellation == request) SearchCancellation = null;
			}
			if (request.IsCancellationRequested || SearchBox.Text.Trim() != text) return false;
			SearchResults = source.ToList();
			LastSearchQuery = text;
			ResultsListBox.Items.Clear();
			foreach (WeatherPlace item in SearchResults)
			{
				ResultsListBox.Items.Add(new ListBoxItem
				{
					Content = item.Label,
					Foreground = Owner._primaryTextBrush,
					Padding = new Thickness(8.0, 6.0, 8.0, 6.0),
					Cursor = Cursors.Hand
				});
			}
			return true;
		}

		internal void OnLocationTextChanged(object sender, TextChangedEventArgs e)
		{
			if (!IsApplyingLocation)
			{
				InvalidateLookup();
				string text = SearchBox.Text.Trim();
				Owner.SetSaveButtonEnabled(SaveButton, text != SavedLocationLabel);
				if (text != SavedLocationLabel && text.Length >= 2) SearchTimer.Start();
			}
		}

		internal void OnLocationKeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Down && ResultsPopup.IsOpen && ResultsListBox.Items.Count > 0)
			{
				ResultsListBox.SelectedIndex = 0;
				((ListBoxItem)ResultsListBox.Items[0]).Focus();
				e.Handled = true;
			}
			else if (e.Key == Key.Return)
			{
				SaveLocation();
				e.Handled = true;
			}
			else if (e.Key == Key.Escape)
			{
				ResultsPopup.IsOpen = false;
			}
		}

		internal void OnResultMouseUp(object sender, MouseButtonEventArgs e)
		{
			if (ResultsListBox.SelectedIndex >= 0)
			{
				ApplyLocation(SearchResults[ResultsListBox.SelectedIndex]);
			}
		}

		internal void OnResultKeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Return && ResultsListBox.SelectedIndex >= 0)
			{
				ApplyLocation(SearchResults[ResultsListBox.SelectedIndex]);
				e.Handled = true;
			}
		}

		internal async void SaveLocation()
		{
			string text = SearchBox.Text.Trim();
			if (text == SavedLocationLabel)
			{
				return;
			}
			if (text.Length == 0)
			{
				ApplyLocation(null);
				return;
			}
			if (LastSearchQuery != text && !await SearchAsync(text)) return;
			if (SearchResults.Count > 0)
			{
				ApplyLocation(SearchResults[0]);
			}
			else
			{
				StatusLabel.Text = GlimbarLocalization.Translate("No place by that name. Try the city on its own.");
			}
		}

		internal void OnSaveLocationClick(object sender, RoutedEventArgs e)
		{
			SaveLocation();
		}

		internal async void OnLocateClick(object sender, RoutedEventArgs e)
		{
			InvalidateLookup();
			using var request = new CancellationTokenSource();
			SearchCancellation = request;
			LocateButton.IsEnabled = false;
			StatusLabel.Text = GlimbarLocalization.Translate("Finding this PC…");
			WeatherPlace? location;
			string errorMessage;
			try
			{
				(location, errorMessage) = await WeatherService.LocateAsync(request.Token);
			}
			catch (OperationCanceledException)
			{
				if (SearchCancellation == request) SearchCancellation = null;
				LocateButton.IsEnabled = true;
				return;
			}
			LocateButton.IsEnabled = true;
			if (SearchCancellation == request) SearchCancellation = null;
			if (request.IsCancellationRequested) return;
			if (location is null)
			{
				StatusLabel.Text = GlimbarLocalization.Translate(errorMessage) + " " + GlimbarLocalization.Translate("Search for your city instead.");
				return;
			}
			ApplyLocation(location);
			await RefineLocatedPlaceAsync(location);
		}

		private async Task RefineLocatedPlaceAsync(WeatherPlace located)
		{
			using var refine = new CancellationTokenSource();
			SearchCancellation = refine;
			try
			{
				WeatherPlace? named = await WeatherService.ResolvePlaceNameAsync(located, refine.Token);
				if (named is null || refine.IsCancellationRequested || SearchCancellation != refine || SearchBox.Text != located.Label)
				{
					return;
				}
				IsApplyingLocation = true;
				SearchBox.Text = named.Label;
				IsApplyingLocation = false;
				SavedLocationLabel = named.Label;
				Owner.SetSaveButtonEnabled(SaveButton, false);
				OnLocationChanged(named);
			}
			catch (OperationCanceledException)
			{
			}
			finally
			{
				if (SearchCancellation == refine)
				{
					SearchCancellation = null;
				}
			}
		}
	}
}
