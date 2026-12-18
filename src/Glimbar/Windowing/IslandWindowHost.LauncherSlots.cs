using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glimbar.App;
using Glimbar.Platform.Interop;
using Glimbar.Services.Integrations;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public static void ShowAppSlotPicker(AppSettings settings, string prompt, Action<string> onSelected)
	{
		GetUiDispatcher().BeginInvoke((Action)(() =>
		{
			ApplyThemeSettings(settings);
			_appSlotPickerWindow?.Close();
			_appSlotPickerWindow = CreateAppSlotPickerWindow(prompt, onSelected);
			ActivateWindow(_appSlotPickerWindow);
		}));
	}

	private static Window CreateAppSlotPickerWindow(string prompt, Action<string> onSelected)
	{
		var picker = new AppSlotPicker
		{
			OnAppSelected = onSelected,
			PickerWindow = new Window
			{
				Title = GlimbarLocalization.Translate("Choose an app"),
				Width = 396.0,
				Height = 536.0,
				ShowInTaskbar = false,
				WindowStartupLocation = WindowStartupLocation.CenterScreen,
				Topmost = true,
				Icon = GetApplicationIcon()
			},
			SearchBox = CreateTextBox("", 356.0),
			StatusLabel = CreateTextBlock(GlimbarLocalization.Translate("Loading your apps…"), _secondaryTextBrush, 11.5),
			AppListBox = new ListBox
			{
				Background = Brushes.Transparent,
				BorderThickness = new Thickness(0.0),
				Foreground = _primaryTextBrush,
				FontFamily = _bodyFontFamily,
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
		Grid appList = PickerScrollOverlay.Wrap(picker.AppListBox, _themeForegroundBrush);
		picker.SearchBox.TextChanged += picker.OnSearchTextChanged;
		picker.SearchBox.KeyDown += picker.OnSearchKeyDown;
		Button element = CreateTextButton("Choose a file instead…", picker.BrowseForFile);
		Button button = CreateTextButton("Cancel", picker.ClosePicker);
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
					Foreground = _primaryTextBrush,
					FontFamily = _bodyFontFamily,
					FontSize = 16.0,
					FontWeight = FontWeights.SemiBold,
					Padding = new Thickness(2.0, 0.0, 0.0, 0.0)
				},
				new TextBlock
				{
					Text = GlimbarLocalization.Translate("Every app in your Start menu, Store apps too."),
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
		return picker.PickerWindow;
	}

	private static Grid BuildLauncherSlotRow(int slotIndex, string text, AppSettings settings, Action<string> onChanged)
	{
		var slotRow = new LauncherSlotRow
		{
			OnPathChanged = onChanged,
			PickerSettings = settings,
			SlotIndex = slotIndex,
			SlotCaption = CreateTextBlock(GetLauncherSlotCaption(text), (text.Length == 0) ? _secondaryTextBrush : _primaryTextBrush, 12.5),
			ClearButton = CreateTextButton("Clear")
		};
		slotRow.SlotCaption.VerticalAlignment = VerticalAlignment.Center;
		slotRow.SlotCaption.Margin = new Thickness(0.0, 0.0, 10.0, 0.0);
		slotRow.SlotCaption.MaxWidth = 170.0;
		slotRow.SlotCaption.TextWrapping = TextWrapping.NoWrap;
		slotRow.SlotCaption.TextTrimming = TextTrimming.CharacterEllipsis;
		slotRow.SlotCaption.ToolTip = text;
		slotRow.ClearButton.Margin = new Thickness(6.0, 0.0, 0.0, 0.0);
		slotRow.ClearButton.Visibility = ((text.Length == 0) ? Visibility.Collapsed : Visibility.Visible);
		slotRow.ClearButton.Click += slotRow.OnClearSlotClick;
		Button choose = CreateTextButton("Choose app", slotRow.ChooseSlotApp);
		DockPanel.SetDock(slotRow.ClearButton, Dock.Right);
		DockPanel.SetDock(choose, Dock.Right);
		var controls = new DockPanel
		{
			VerticalAlignment = VerticalAlignment.Center,
			Children = { slotRow.ClearButton, choose, slotRow.SlotCaption }
		};
		return BuildSettingRow(GlimbarLocalization.TranslateFormat("Slot {0}", slotRow.SlotIndex + 1), "", controls, true);
	}

	private static ImageSource? GetAppIcon(string appPath)
	{
		if (TryGetInstalledAppIcon(appPath, out ImageSource? value))
		{
			return value;
		}
		ImageSource? imageSource = null;
		nint iconHandle = InstalledAppCatalog.LoadIconHandle(appPath);
		if (iconHandle != 0)
		{
			try
			{
				imageSource = Imaging.CreateBitmapSourceFromHIcon(iconHandle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
				imageSource.Freeze();
			}
			catch (Exception)
			{
				imageSource = null;
			}
			finally
			{
				DestroyIcon(iconHandle);
			}
		}
		lock (_installedAppIconCache)
		{
			if (_installedAppIconCache.TryGetValue(appPath, out ImageSource? existing))
			{
				return existing;
			}
			_installedAppIconCache[appPath] = imageSource;
			return imageSource;
		}
	}

	internal static bool TryGetInstalledAppIcon(string appPath, out ImageSource? value)
	{
		lock (_installedAppIconCache)
		{
			return _installedAppIconCache.TryGetValue(appPath, out value);
		}
	}

	internal static ImageSource? GetFolderIcon()
	{
		lock (_installedAppIconCache)
		{
			if (_installedAppIconCache.TryGetValue(FolderIconKey, out ImageSource? cached))
			{
				return cached;
			}
		}
		ImageSource? imageSource = null;
		nint iconHandle = InstalledAppCatalog.LoadFolderIconHandle(32);
		if (iconHandle != 0)
		{
			try
			{
				imageSource = Imaging.CreateBitmapSourceFromHIcon(iconHandle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
				imageSource.Freeze();
			}
			catch
			{
				imageSource = null;
			}
			finally
			{
				DestroyIcon(iconHandle);
			}
		}
		lock (_installedAppIconCache)
		{
			if (_installedAppIconCache.TryGetValue(FolderIconKey, out ImageSource? existing))
			{
				return existing;
			}
			_installedAppIconCache[FolderIconKey] = imageSource;
		}
		return imageSource;
	}

	private const string FolderIconKey = "::folder";

	[DllImport("user32.dll", EntryPoint = "DestroyIcon")]
	private static extern bool DestroyIcon(nint iconHandle);

	private static IReadOnlyList<string> ReplaceListItem(IReadOnlyList<string> items, int index, string value)
	{
		string[] slots = new string[6];
		for (int slotIndex = 0; slotIndex < slots.Length; slotIndex++)
		{
			slots[slotIndex] = ((slotIndex < items.Count) ? items[slotIndex] : "");
		}
		slots[index] = value;
		return slots;
	}

	internal static string GetLauncherSlotCaption(string appPath)
	{
		if (appPath.Length != 0)
		{
			return PinnedAppLauncher.GetAppLabel(appPath);
		}
		return GlimbarLocalization.Translate("Empty");
	}
}
