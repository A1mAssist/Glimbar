using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Core.Security;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public sealed class RunningAppPicker
	{
		public required Window PickerWindow;
		public required Action<string> OnProcessSelected;
		public required TextBox SearchBox;
		public required ListBox AppListBox;
		public required IReadOnlyList<RunningApp> RunningApps;
		public required TextBlock StatusLabel;

		internal void SelectProcess(string process)
		{
			PickerWindow.Close();
			if (process.Length > 0)
				OnProcessSelected(process);
		}

		internal void RefreshProcessList()
		{
			string query = SearchBox.Text.Trim();
			AppListBox.Items.Clear();
			foreach (var app in RunningApps)
			{
				if (query.Length == 0 || AppNameMatcher.ContainsIgnoreCase(app.Name, query) ||
					app.Process.Contains(query, StringComparison.OrdinalIgnoreCase))
					AppListBox.Items.Add(CreateProcessListItem(app));
			}

			if (AppListBox.Items.Count > 0)
				StatusLabel.Text = GlimbarLocalization.Translate("The apps open right now. Click one to make a rule for it.");
			else if (query.Length > 0)
				StatusLabel.Text = GlimbarLocalization.TranslateFormat("Nothing open by that name. Press Enter to add \"{0}\" anyway.", ProcessNameMatcher.NormalizeProcessName(query));
			else
				StatusLabel.Text = GlimbarLocalization.Translate("Open the app, then come back here.");
		}

		internal ListBoxItem CreateProcessListItem(RunningApp app)
		{
			var icon = new Image
			{
				Width = 24.0,
				Height = 24.0,
				Margin = new Thickness(0.0, 0.0, 10.0, 0.0),
				Source = GetProcessIcon(app.Path)
			};
			var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
			labels.Children.Add(new TextBlock
			{
				Text = app.Name,
				Foreground = _primaryTextBrush,
				TextTrimming = TextTrimming.CharacterEllipsis
			});
			labels.Children.Add(new TextBlock
			{
				Text = app.Process,
				Foreground = _secondaryTextBrush,
				FontSize = 11.0
			});
			var row = new ListBoxItem
			{
				Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, labels } },
				Padding = new Thickness(8.0, 5.0, 8.0, 5.0),
				Cursor = Cursors.Hand,
				Tag = app.Process
			};
			AutomationProperties.SetName(row, app.Name + " (" + app.Process + ")");
			row.MouseLeftButtonUp += (_, _) => SelectProcess(app.Process);
			row.KeyDown += (_, e) =>
			{
				if (e.Key == Key.Return)
					SelectProcess(app.Process);
			};
			return row;
		}

		internal void OnSearchTextChanged(object sender, TextChangedEventArgs e) => RefreshProcessList();

		internal void OnSearchKeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Return)
			{
				SelectProcess(AppListBox.Items.Count > 0 ? (string)((ListBoxItem)AppListBox.Items[0]).Tag : ProcessNameMatcher.NormalizeProcessName(SearchBox.Text));
			}
			else if (e.Key == Key.Down && AppListBox.Items.Count > 0)
			{
				AppListBox.SelectedIndex = 0;
				((ListBoxItem)AppListBox.Items[0]).Focus();
			}
		}

		internal void ClosePicker() => PickerWindow.Close();

		internal void OnTitleMouseDown(object sender, MouseButtonEventArgs e) => TryDragWindow(PickerWindow);

		internal void OnWindowKeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Escape)
				PickerWindow.Close();
		}

		internal void OnPickerClosed(object? sender, EventArgs e)
		{
			if (_appSlotPickerWindow == PickerWindow)
				_appSlotPickerWindow = null;
		}

		internal void OnSourceInitialized(object? sender, EventArgs e) => ApplyProcessWindowIcons(PickerWindow);

		internal void OnPickerLoaded(object sender, RoutedEventArgs e)
		{
			SearchBox.Focus();
			RunOnDispatcherAsync(PickerWindow.Dispatcher, GetRunningAppsForPicker, OnRunningAppsLoaded, "Running apps", RefreshProcessList);
		}

		internal void OnRunningAppsLoaded(IReadOnlyList<RunningApp> runningApps)
		{
			RunningApps = runningApps;
			_runningAppsCache = runningApps;
			RefreshProcessList();
		}
	}
}
