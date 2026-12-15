using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.Core.Taskbar.Model;
using Microsoft.Win32;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public sealed class AppSlotPicker
	{
		public required Window PickerWindow;

		public required Action<string> OnAppSelected;

		public required TextBox SearchBox;

		public required ListBox AppListBox;

		public required List<InstalledApp> InstalledApps;

		public required TextBlock StatusLabel;

		internal void SelectApp(string shellPath)
		{
			PickerWindow.Close();
			OnAppSelected(shellPath);
		}

		internal void RefreshAppList()
		{
			string searchText = SearchBox.Text.Trim();
			AppListBox.Items.Clear();
			foreach (InstalledApp item in InstalledApps.Where((InstalledApp app) => searchText.Length == 0 || AppNameMatcher.ContainsIgnoreCase(app.Name, searchText)))
			{
				AppListBox.Items.Add(CreateAppListItem(item));
			}
			StatusLabel.Text = ((AppListBox.Items.Count == 0) ? GlimbarLocalization.Translate("No app by that name. Choose a file instead.") : GlimbarLocalization.Translate("Click an app to put it in the slot."));
		}

		internal ListBoxItem CreateAppListItem(InstalledApp app)
		{
			System.Windows.Controls.Image appIcon = new System.Windows.Controls.Image
			{
				Width = 24.0,
				Height = 24.0,
				Margin = new Thickness(0.0, 0.0, 10.0, 0.0)
			};
			if (_installedAppIconCache.TryGetValue(app.ShellPath, out ImageSource? value))
			{
				appIcon.Source = value;
			}
			else
			{
				PickerWindow.Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { appIcon.Source = GetAppIcon(app.ShellPath); });
			}
			StackPanel stackPanel = new StackPanel
			{
				Orientation = Orientation.Horizontal
			};
			stackPanel.Children.Add(appIcon);
			stackPanel.Children.Add(new TextBlock
			{
				Text = app.Name,
				VerticalAlignment = VerticalAlignment.Center,
				Foreground = _primaryTextBrush
			});
			ListBoxItem listBoxItem = new ListBoxItem();
			listBoxItem.Content = stackPanel;
			listBoxItem.Padding = new Thickness(8.0, 6.0, 8.0, 6.0);
			listBoxItem.Cursor = Cursors.Hand;
			listBoxItem.Tag = app.ShellPath;
			listBoxItem.MouseLeftButtonUp += delegate
			{
				SelectApp(app.ShellPath);
			};
			listBoxItem.KeyDown += (object obj, KeyEventArgs keyEvent) =>
			{
				if (keyEvent.Key == Key.Return)
				{
					SelectApp(app.ShellPath);
				}
			};
			return listBoxItem;
		}

		internal void OnSearchTextChanged(object sender, TextChangedEventArgs e)
		{
			RefreshAppList();
		}

		internal void OnSearchKeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Return && AppListBox.Items.Count > 0)
			{
				SelectApp((string)((ListBoxItem)AppListBox.Items[0]).Tag);
			}
			else if (e.Key == Key.Down && AppListBox.Items.Count > 0)
			{
				AppListBox.SelectedIndex = 0;
				((ListBoxItem)AppListBox.Items[0]).Focus();
			}
		}

		internal void BrowseForFile()
		{
			OpenFileDialog openFileDialog = new OpenFileDialog
			{
				Title = GlimbarLocalization.Translate("Choose an app, folder shortcut or file for this slot"),
				Filter = GlimbarLocalization.Translate("Apps and shortcuts") + "|*.exe;*.lnk;*.url|" + GlimbarLocalization.Translate("Everything") + "|*.*",
				CheckFileExists = true
			};
			if (openFileDialog.ShowDialog(PickerWindow) == true)
			{
				SelectApp(openFileDialog.FileName);
			}
		}

		internal void ClosePicker()
		{
			PickerWindow.Close();
		}

		internal void OnTitleMouseDown(object sender, MouseButtonEventArgs e)
		{
			TryDragWindow(PickerWindow);
		}

		internal void OnWindowKeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Escape)
			{
				PickerWindow.Close();
			}
		}

		internal void OnPickerClosed(object? _, EventArgs e)
		{
			if (_appSlotPickerWindow == PickerWindow)
			{
				_appSlotPickerWindow = null;
			}
		}

		internal void OnSourceInitialized(object? _, EventArgs e)
		{
			ApplyProcessWindowIcons(PickerWindow);
		}

		internal void OnPickerLoaded(object sender, RoutedEventArgs e)
		{
			SearchBox.Focus();
			IReadOnlyList<InstalledApp>? cachedApps = _installedApps;
			if (cachedApps != null && cachedApps.Count > 0)
			{
				InstalledApps = cachedApps.ToList();
				RefreshAppList();
			}
			RunOnDedicatedThread(PickerWindow.Dispatcher, InstalledAppCatalog.GetInstalledApps,
				OnInstalledAppsLoaded, "Installed apps", RefreshAppList);
		}

		internal void OnInstalledAppsLoaded(IReadOnlyList<InstalledApp> installedApps)
		{
			if (installedApps.Count > 0)
			{
				_installedApps = installedApps;
			}
			InstalledApps = (_installedApps ?? Array.Empty<InstalledApp>()).ToList();
			RefreshAppList();
		}
	}
}
