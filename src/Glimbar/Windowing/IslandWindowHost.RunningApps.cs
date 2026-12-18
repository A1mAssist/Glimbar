using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glimbar.Core.Security;
using Icon = System.Drawing.Icon;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static IReadOnlyList<RunningApp> GetRunningAppsForPicker()
	{
		IReadOnlyList<RunningApp> readOnlyList = EnumerateRunningApps();
		foreach (RunningApp item in readOnlyList)
		{
			GetProcessIcon(item.Path);
		}
		return readOnlyList;
	}

	private static IReadOnlyList<RunningApp> EnumerateRunningApps()
	{
		int processId = Environment.ProcessId;
		Dictionary<string, RunningApp> dictionary = new Dictionary<string, RunningApp>(StringComparer.OrdinalIgnoreCase);
		Process[] processes = Process.GetProcesses();
		foreach (Process process in processes)
		{
			using (process)
			{
				try
				{
					if (process.Id == processId || process.MainWindowHandle == 0 || string.IsNullOrEmpty(process.MainWindowTitle))
					{
						continue;
					}
					string processName = ProcessNameMatcher.NormalizeProcessName(process.ProcessName);
					if (dictionary.ContainsKey(processName) || _excludedProcessNames.Contains(processName))
					{
						continue;
					}
					string? executablePath = null;
					string displayName = "";
					try
					{
						executablePath = process.MainModule?.FileName;
						if (executablePath != null)
						{
							FileVersionInfo versionInfo = FileVersionInfo.GetVersionInfo(executablePath);
							displayName = (versionInfo.FileDescription ?? "").Trim();
							if (displayName.Length == 0)
							{
								displayName = (versionInfo.ProductName ?? "").Trim();
							}
							if (displayName.StartsWith("Microsoft® Windows®", StringComparison.Ordinal))
							{
								displayName = process.MainWindowTitle.Trim();
							}
						}
					}
					catch (Exception)
					{
						// Some processes deny access to their executable metadata.
						displayName = process.ProcessName;
					}
					dictionary[processName] = new RunningApp(processName, (displayName.Length > 0) ? displayName : process.ProcessName, executablePath);
				}
				catch (InvalidOperationException)
				{
					// The process exited while its window was being inspected.
					continue;
				}
			}
		}
		List<RunningApp> list = new List<RunningApp>();
		list.AddRange(dictionary.Values.OrderBy((RunningApp app) => app.Name, StringComparer.CurrentCultureIgnoreCase));
		return list.AsReadOnly();
	}

	private static (string Name, ImageSource? Icon) ResolveRunningApp(string processName, IReadOnlyList<RunningApp> apps)
	{
		RunningApp? match = apps.FirstOrDefault((RunningApp candidate) => string.Equals(candidate.Process, processName, StringComparison.OrdinalIgnoreCase));
		if (match is null)
		{
			return (Name: (processName.Length == 0) ? GlimbarLocalization.Translate("No app chosen") : processName, Icon: null);
		}
		return (Name: match.Name, Icon: GetProcessIcon(match.Path));
	}

	private static ImageSource? GetProcessIcon(string? processPath)
	{
		if (processPath == null)
		{
			return null;
		}
		lock (_processIconCache)
		{
			if (_processIconCache.TryGetValue(processPath, out ImageSource? value))
			{
				return value;
			}
		}
		ImageSource? imageSource = null;
		try
		{
			using Icon? icon = Icon.ExtractAssociatedIcon(processPath);
			if (icon != null)
			{
				imageSource = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
				imageSource.Freeze();
			}
		}
		catch (Exception)
		{
			imageSource = null;
		}
		lock (_processIconCache)
		{
			_processIconCache[processPath] = imageSource;
			return imageSource;
		}
	}

	private static void ShowRunningAppPicker(Action<string> onSelected)
	{
		_appSlotPickerWindow?.Close();
		var picker = new RunningAppPicker
		{
			OnProcessSelected = onSelected,
			PickerWindow = new Window
			{
				Title = GlimbarLocalization.Translate("Choose an app"),
				Width = 396.0,
				Height = 520.0,
				ShowInTaskbar = false,
				WindowStartupLocation = WindowStartupLocation.CenterScreen,
				Topmost = true,
				Icon = GetApplicationIcon()
			},
			SearchBox = CreateTextBox("", 356.0),
			StatusLabel = CreateTextBlock(GlimbarLocalization.Translate("Looking at what's open…"), _secondaryTextBrush, 11.5),
			AppListBox = new ListBox
			{
				Background = Brushes.Transparent,
				BorderThickness = new Thickness(0.0),
				Foreground = _primaryTextBrush,
				FontFamily = _bodyFontFamily,
				FontSize = 13.0,
				Height = 320.0
			},
			RunningApps = []
		};
		_appSlotPickerWindow = picker.PickerWindow;
		picker.SearchBox.FontSize = 14.0;
		picker.SearchBox.Padding = new Thickness(10.0, 8.0, 10.0, 8.0);
		picker.StatusLabel.Margin = new Thickness(2.0, 8.0, 0.0, 6.0);
		picker.StatusLabel.TextWrapping = TextWrapping.Wrap;
		ScrollViewer.SetHorizontalScrollBarVisibility(picker.AppListBox, ScrollBarVisibility.Disabled);
		Grid appList = PickerScrollOverlay.Wrap(picker.AppListBox, _themeForegroundBrush);
		picker.SearchBox.TextChanged += picker.OnSearchTextChanged;
		picker.SearchBox.KeyDown += picker.OnSearchKeyDown;
		Button element = CreateTextButton("Cancel", picker.ClosePicker);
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
					Foreground = _primaryTextBrush,
					FontFamily = _bodyFontFamily,
					FontSize = 16.0,
					FontWeight = FontWeights.SemiBold,
					Padding = new Thickness(2.0, 0.0, 0.0, 0.0)
				},
				new TextBlock
				{
					Text = GlimbarLocalization.Translate("Pick the app the rule is for."),
					Foreground = _secondaryTextBrush,
					FontFamily = _bodyFontFamily,
					FontSize = 11.5,
					Margin = new Thickness(0.0, 2.0, 0.0, 12.0)
				}
			}
		};
		header.MouseLeftButtonDown += picker.OnTitleMouseDown;
		ConfigureDialogWindow(picker.PickerWindow, new StackPanel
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
		ActivateWindow(picker.PickerWindow);
	}

	internal static string GetRunningAppName(string appId)
	{
		return ResolveRunningApp(appId, _runningAppsCache ?? Array.Empty<RunningApp>()).Name;
	}
}
