using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal interface IWelcomeTourServices
{
	Dispatcher UiDispatcher { get; }
	AppSettings? PushedSettings { get; set; }
	FontFamily BodyFontFamily { get; }
	ImageSource? GetApplicationIcon();
	Brush AccentBrush { get; }
	Brush OnAccentTextBrush { get; }
	Brush ToggleOnTrackBrush { get; }
	Brush ToggleOnTextBrush { get; }
	Brush AccentTextBrush { get; }
	Brush PrimaryTextBrush { get; }
	Brush SecondaryTextBrush { get; }
	Brush RowBorderBrush { get; }
	ToggleTheme ToggleTheme { get; }
	void ApplyThemeSettings(AppSettings settings);
	void ActivateWindow(Window window);
	UIElement CreateDraggableSettingsRow(string title);
	TextBlock CreateTextBlock(string text, Brush brush, double fontSize, FontWeight? fontWeight = null);
	Button CreateTextButton(string text);
	ControlTemplate CreateTourButtonTemplate();
	Border BuildSettingsSection(params UIElement[] rows);
	Grid CreateComboBoxRow(string title, string description, IReadOnlyList<(string Key, string Label)> options, string selectedKey, Action<string> onChanged);
	Grid CreateSettingRow(string title, string description, UIElement control, bool enabled = true, TextBlock? feedback = null, TextBlock? optionHelp = null);
	Grid CreateToggleRow(string title, string description, bool initialValue, Func<bool, bool> onToggle, bool enabled = true);
	Grid BuildFpsPermissionRow(SettingsContext context);
	FrameworkElement AddScrollFade(ScrollViewer scrollViewer, double fadeHeight = 22.0);
	void ConfigureDialogWindow(Window window, FrameworkElement content, double radius, bool resizable,
		bool useLiquidGlass = false, bool useCustomCorners = false, bool transparentSurface = false);
	void ApplyProcessWindowIcons(Window window);
	void QueueStartupChange(SettingsContext context, bool enabled, Action<StartupChangeResult> completed);
	void ShowStartupFailure(TextBlock status);
}
