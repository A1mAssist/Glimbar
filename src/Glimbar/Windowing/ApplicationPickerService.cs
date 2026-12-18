using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Glimbar.App;
using Glimbar.Core.Security;
using Glimbar.Core.Taskbar.Model;

namespace Glimbar.Windowing;

internal sealed class ApplicationPickerService
{
	private readonly UiThreadService _uiThread;
	private readonly ThemeService _theme;
	private readonly WindowChromeService _chrome;
	private readonly WindowIconService _icons;
	private readonly WindowControlFactory _controls;
	private readonly InstalledAppService _installedApps;
	private readonly RunningAppService _runningApps;
	private Window? _pickerWindow;

	internal ApplicationPickerService(UiThreadService uiThread, ThemeService theme, WindowChromeService chrome,
		WindowIconService icons, WindowControlFactory controls, InstalledAppService installedApps, RunningAppService runningApps)
	{
		_uiThread = uiThread;
		_theme = theme;
		_chrome = chrome;
		_icons = icons;
		_controls = controls;
		_installedApps = installedApps;
		_runningApps = runningApps;
	}

	internal void ShowAppSlotPicker(AppSettings settings, string prompt, Action<string> onSelected)
	{
		_uiThread.GetDispatcher().BeginInvoke((Action)(() =>
		{
			_theme.ApplyThemeSettings(settings);
			_pickerWindow?.Close();
			_pickerWindow = CreateAppSlotPickerWindow(prompt, onSelected);
			UiThreadService.ActivateWindow(_pickerWindow);
		}));
	}

	internal void ShowRunningAppPicker(Action<string> onSelected)
	{
		_pickerWindow?.Close();
		var picker = new RunningAppPicker
		{
			Owner = this,
			OnProcessSelected = onSelected,
			PickerWindow = new Window
			{
				Title = GlimbarLocalization.Translate("Choose an app"),
				Width = 396.0,
				Height = 520.0,
				ShowInTaskbar = false,
				WindowStartupLocation = WindowStartupLocation.CenterScreen,
				Topmost = true,
				Icon = _icons.GetApplicationIcon()
			},
			SearchBox = _controls.CreateTextBox("", 356.0),
			StatusLabel = _controls.CreateTextBlock(GlimbarLocalization.Translate("Looking at what's open…"), _theme.SecondaryTextBrush, 11.5),
			AppListBox = new ListBox
			{
				Background = Brushes.Transparent,
				BorderThickness = new Thickness(0.0),
				Foreground = _theme.PrimaryTextBrush,
				FontFamily = _theme.BodyFontFamily,
				FontSize = 13.0,
				Height = 320.0
			},
			RunningApps = []
		};
		_pickerWindow = picker.PickerWindow;
		picker.SearchBox.FontSize = 14.0;
		picker.SearchBox.Padding = new Thickness(10.0, 8.0, 10.0, 8.0);
		picker.StatusLabel.Margin = new Thickness(2.0, 8.0, 0.0, 6.0);
		picker.StatusLabel.TextWrapping = TextWrapping.Wrap;
		ScrollViewer.SetHorizontalScrollBarVisibility(picker.AppListBox, ScrollBarVisibility.Disabled);
		Grid appList = PickerScrollOverlay.Wrap(picker.AppListBox, _theme.ThemeForegroundBrush);
		picker.SearchBox.TextChanged += picker.OnSearchTextChanged;
		picker.SearchBox.KeyDown += picker.OnSearchKeyDown;
		Button element = _controls.CreateTextButton("Cancel", picker.ClosePicker);
		StackPanel stackPanel = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			HorizontalAlignment = HorizontalAlignment.Right,
			Margin = new Thickness(0.0, 14.0, 0.0, 0.0)
		};
		stackPanel.Children.Add(element);
		StackPanel header = new StackPanel
		{
			Background = Brushes.Transparent,
			Children =
			{
				new TextBlock
				{
					Text = GlimbarLocalization.Translate("Add a per-app rule"),
					Foreground = _theme.PrimaryTextBrush,
					FontFamily = _theme.BodyFontFamily,
					FontSize = 16.0,
					FontWeight = FontWeights.SemiBold,
					Padding = new Thickness(2.0, 0.0, 0.0, 0.0)
				},
				new TextBlock
				{
					Text = GlimbarLocalization.Translate("Pick the app the rule is for."),
					Foreground = _theme.SecondaryTextBrush,
					FontFamily = _theme.BodyFontFamily,
					FontSize = 11.5,
					Margin = new Thickness(0.0, 2.0, 0.0, 12.0)
				}
			}
		};
		header.MouseLeftButtonDown += picker.OnTitleMouseDown;
		_chrome.ConfigureDialogWindow(picker.PickerWindow, new StackPanel
		{
			Margin = new Thickness(20.0),
			Children =
			{
				header,
				picker.SearchBox,
				picker.StatusLabel,
				appList,
				stackPanel
			}
		}, 18.0, false, false, false);
		picker.PickerWindow.KeyDown += picker.OnWindowKeyDown;
		picker.PickerWindow.Closed += picker.OnPickerClosed;
		picker.PickerWindow.SourceInitialized += picker.OnSourceInitialized;
		picker.PickerWindow.Loaded += picker.OnPickerLoaded;
		UiThreadService.ActivateWindow(picker.PickerWindow);
	}

	private Window CreateAppSlotPickerWindow(string prompt, Action<string> onSelected)
	{
		var picker = new AppSlotPicker
		{
			Owner = this,
			OnAppSelected = onSelected,
			PickerWindow = new Window
			{
				Title = GlimbarLocalization.Translate("Choose an app"),
				Width = 396.0,
				Height = 536.0,
				ShowInTaskbar = false,
				WindowStartupLocation = WindowStartupLocation.CenterScreen,
				Topmost = true,
				Icon = _icons.GetApplicationIcon()
			},
			SearchBox = _controls.CreateTextBox("", 356.0),
			StatusLabel = _controls.CreateTextBlock(GlimbarLocalization.Translate("Loading your apps…"), _theme.SecondaryTextBrush, 11.5),
			AppListBox = new ListBox
			{
				Background = Brushes.Transparent,
				BorderThickness = new Thickness(0.0),
				Foreground = _theme.PrimaryTextBrush,
				FontFamily = _theme.BodyFontFamily,
				FontSize = 13.0,
				Height = 340.0
			},
			InstalledApps = []
		};
		picker.SearchBox.FontSize = 14.0;
		picker.SearchBox.Padding = new Thickness(10.0, 8.0, 10.0, 8.0);
		picker.StatusLabel.Margin = new Thickness(2.0, 8.0, 0.0, 6.0);
		ScrollViewer.SetHorizontalScrollBarVisibility(picker.AppListBox, ScrollBarVisibility.Disabled);
		VirtualizingPanel.SetIsVirtualizing(picker.AppListBox, value: true);
		Grid appList = PickerScrollOverlay.Wrap(picker.AppListBox, _theme.ThemeForegroundBrush);
		picker.SearchBox.TextChanged += picker.OnSearchTextChanged;
		picker.SearchBox.KeyDown += picker.OnSearchKeyDown;
		Button element = _controls.CreateTextButton("Choose a file instead…", picker.BrowseForFile);
		Button button = _controls.CreateTextButton("Cancel", picker.ClosePicker);
		button.Margin = new Thickness(8.0, 0.0, 0.0, 0.0);
		StackPanel stackPanel = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			HorizontalAlignment = HorizontalAlignment.Right,
			Margin = new Thickness(0.0, 14.0, 0.0, 0.0)
		};
		stackPanel.Children.Add(element);
		stackPanel.Children.Add(button);
		StackPanel header = new StackPanel
		{
			Background = Brushes.Transparent,
			Children =
			{
				new TextBlock
				{
					Text = GlimbarLocalization.Translate(prompt),
					Foreground = _theme.PrimaryTextBrush,
					FontFamily = _theme.BodyFontFamily,
					FontSize = 16.0,
					FontWeight = FontWeights.SemiBold,
					Padding = new Thickness(2.0, 0.0, 0.0, 0.0)
				},
				new TextBlock
				{
					Text = GlimbarLocalization.Translate("Every app in your Start menu, Store apps too."),
					Foreground = _theme.SecondaryTextBrush,
					FontFamily = _theme.BodyFontFamily,
					FontSize = 11.5,
					Margin = new Thickness(0.0, 2.0, 0.0, 12.0)
				}
			}
		};
		header.MouseLeftButtonDown += picker.OnTitleMouseDown;
		_chrome.ConfigureDialogWindow(picker.PickerWindow, new StackPanel
		{
			Margin = new Thickness(20.0),
			Children =
			{
				header,
				picker.SearchBox,
				picker.StatusLabel,
				appList,
				stackPanel
			}
		}, 18.0, false, false, false);
		picker.PickerWindow.KeyDown += picker.OnWindowKeyDown;
		picker.PickerWindow.Closed += picker.OnPickerClosed;
		picker.PickerWindow.SourceInitialized += picker.OnSourceInitialized;
		picker.PickerWindow.Loaded += picker.OnPickerLoaded;
		return picker.PickerWindow;
	}

	private sealed class AppSlotPicker
	{
		internal required ApplicationPickerService Owner;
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
			if (Owner._icons.TryGetInstalledAppIcon(app.ShellPath, out ImageSource? value))
			{
				appIcon.Source = value;
			}
			else
			{
				PickerWindow.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => { appIcon.Source = Owner._icons.GetAppIcon(app.ShellPath); });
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
				Foreground = Owner._theme.PrimaryTextBrush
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

		internal void OnSearchTextChanged(object sender, TextChangedEventArgs e) => RefreshAppList();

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

		internal void ClosePicker() => PickerWindow.Close();

		internal void OnTitleMouseDown(object sender, MouseButtonEventArgs e) => Owner._chrome.TryDragWindow(PickerWindow);

		internal void OnWindowKeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Escape)
				PickerWindow.Close();
		}

		internal void OnPickerClosed(object? _, EventArgs e)
		{
			if (ReferenceEquals(Owner._pickerWindow, PickerWindow))
				Owner._pickerWindow = null;
		}

		internal void OnSourceInitialized(object? _, EventArgs e) => Owner._icons.ApplyProcessWindowIcons(PickerWindow);

		internal void OnPickerLoaded(object sender, RoutedEventArgs e)
		{
			SearchBox.Focus();
			IReadOnlyList<InstalledApp>? cachedApps = Owner._installedApps.InstalledApps;
			if (cachedApps != null && cachedApps.Count > 0)
			{
				InstalledApps = cachedApps.ToList();
				RefreshAppList();
			}
			Owner._uiThread.RunOnDedicatedThread(PickerWindow.Dispatcher, InstalledAppCatalog.GetInstalledApps,
				OnInstalledAppsLoaded, "Installed apps", RefreshAppList);
		}

		internal void OnInstalledAppsLoaded(IReadOnlyList<InstalledApp> installedApps)
		{
			if (installedApps.Count > 0)
			{
				Owner._installedApps.SetInstalledApps(installedApps);
			}
			InstalledApps = (Owner._installedApps.InstalledApps ?? Array.Empty<InstalledApp>()).ToList();
			RefreshAppList();
		}
	}

	private sealed class RunningAppPicker
	{
		internal required ApplicationPickerService Owner;
		public required Window PickerWindow;
		public required Action<string> OnProcessSelected;
		public required TextBox SearchBox;
		public required ListBox AppListBox;
		public required IReadOnlyList<ProcessRunningApp> RunningApps;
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

		internal ListBoxItem CreateProcessListItem(ProcessRunningApp app)
		{
			var icon = new Image
			{
				Width = 24.0,
				Height = 24.0,
				Margin = new Thickness(0.0, 0.0, 10.0, 0.0),
				Source = Owner._runningApps.GetProcessIcon(app.Path)
			};
			var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
			labels.Children.Add(new TextBlock
			{
				Text = app.Name,
				Foreground = Owner._theme.PrimaryTextBrush,
				TextTrimming = TextTrimming.CharacterEllipsis
			});
			labels.Children.Add(new TextBlock
			{
				Text = app.Process,
				Foreground = Owner._theme.SecondaryTextBrush,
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

		internal void OnTitleMouseDown(object sender, MouseButtonEventArgs e) => Owner._chrome.TryDragWindow(PickerWindow);

		internal void OnWindowKeyDown(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Escape)
				PickerWindow.Close();
		}

		internal void OnPickerClosed(object? sender, EventArgs e)
		{
			if (ReferenceEquals(Owner._pickerWindow, PickerWindow))
				Owner._pickerWindow = null;
		}

		internal void OnSourceInitialized(object? sender, EventArgs e) => Owner._icons.ApplyProcessWindowIcons(PickerWindow);

		internal void OnPickerLoaded(object sender, RoutedEventArgs e)
		{
			SearchBox.Focus();
			Owner._uiThread.RunOnDispatcherAsync(PickerWindow.Dispatcher, Owner._runningApps.GetRunningAppsForPicker, OnRunningAppsLoaded, "Running apps", RefreshProcessList);
		}

		internal void OnRunningAppsLoaded(IReadOnlyList<ProcessRunningApp> runningApps)
		{
			RunningApps = runningApps;
			Owner._runningApps.SetRunningApps(runningApps);
			RefreshProcessList();
		}
	}
}
