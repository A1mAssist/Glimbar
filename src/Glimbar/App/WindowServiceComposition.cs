using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.Configuration;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Scene;
using Glimbar.Windowing;

namespace Glimbar.App;

// Owns the lifetime of the window services; individual services keep their narrow dependencies.
internal sealed class WindowServiceComposition : IDisposable
{
	private readonly WindowRenderingService _rendering;
	private readonly UiThreadService _uiThread;
	private readonly WindowIconService _icons;
	private readonly ThemeService _theme;
	private readonly WindowChromeService _chrome;
	private readonly WindowControlFactory _controls;
	private readonly TextEditorService _textEditor;
	private readonly TodoEditorService _todoEditor;
	private readonly ReminderDialogService _reminderDialog;
	private readonly InstalledAppService _installedApps;
	private readonly RunningAppService _runningApps;
	private readonly ApplicationPickerService _applicationPicker;
	private readonly MessageDialogService _dialogs;
	private readonly PopupService _popups;
	private readonly TrayMenuService _trayMenu;
	private readonly WidgetWindowManager _widgets;
	private readonly SettingsWindowService _settings;
	private readonly StartMenuService _startMenu;
	private readonly CalculatorService _calculator;
	private readonly WelcomeTourService _welcomeTour;
	private readonly WindowDragWatch _dragWatch;

	internal WindowServiceComposition()
	{
		_rendering = new WindowRenderingService();
		_uiThread = new UiThreadService(WindowRenderingService.IsWpfRenderingError, _rendering.FallbackToSoftwareRendering);
		_icons = new WindowIconService();
		_theme = new ThemeService(_icons);
		WidgetWindowManager? widgets = null;
		_chrome = new WindowChromeService(_theme, hwnd => widgets?.IsWindowHitTestable(hwnd) ?? false);
		_controls = new WindowControlFactory(_theme, _icons);
		_textEditor = new TextEditorService(_uiThread, _theme, _chrome, _icons, _controls);
		_todoEditor = new TodoEditorService(_uiThread, _theme, _chrome, _icons, _controls);
		_reminderDialog = new ReminderDialogService(_uiThread, _theme, _chrome, _icons, _controls);
		_installedApps = new InstalledAppService();
		_runningApps = new RunningAppService();
		_applicationPicker = new ApplicationPickerService(_uiThread, _theme, _chrome, _icons, _controls, _installedApps, _runningApps);
		_popups = new PopupService(new PopupServicesAdapter(_theme, _chrome, _rendering));
		_trayMenu = new TrayMenuService(_theme, _chrome, _popups, _controls);
		SettingsWindowService? settings = null;
		_dialogs = new MessageDialogService(_uiThread, _theme, _chrome, _icons, _controls, () => settings?.SettingsWindow);
		WidgetWindowServicesAdapter widgetServices = new(_uiThread, _theme, _chrome, _trayMenu,
			() => settings?.GetWidgetMenuSettings() ?? new AppSettings(),
			() => widgets?.DayClockStyle ?? "classic", () => widgets?.DayClockColor ?? "white");
		widgets = new WidgetWindowManager(widgetServices);
		_widgets = widgets;
		_settings = new SettingsWindowService(_uiThread, _theme, _icons, _chrome, _controls, _dialogs, _trayMenu,
			_applicationPicker, _installedApps, _runningApps, _rendering, _widgets);
		settings = _settings;
		_startMenu = new StartMenuService(_uiThread, _theme, _icons, _chrome, _popups, _controls, _trayMenu,
			_installedApps, _rendering.ReportSlowHover);
		_calculator = new CalculatorService(new CalculatorServicesAdapter(_uiThread, _theme, _chrome, _icons, _controls));
		_welcomeTour = new WelcomeTourService(new WelcomeTourServicesAdapter(_uiThread, _theme, _chrome, _icons, _controls, _settings));
		_dragWatch = new WindowDragWatch();
	}

	internal WindowRenderingService Rendering => _rendering;
	internal UiThreadService UiThread => _uiThread;
	internal WindowIconService Icons => _icons;
	internal ThemeService Theme => _theme;
	internal WindowChromeService Chrome => _chrome;
	internal PopupService Popups => _popups;
	internal TrayMenuService TrayMenu => _trayMenu;
	internal WidgetWindowManager Widgets => _widgets;
	internal SettingsWindowService Settings => _settings;
	internal StartMenuService StartMenu => _startMenu;
	internal CalculatorService Calculator => _calculator;
	internal TextEditorService TextEditor => _textEditor;
	internal TodoEditorService TodoEditor => _todoEditor;
	internal ReminderDialogService ReminderDialog => _reminderDialog;
	internal ApplicationPickerService ApplicationPicker => _applicationPicker;
	internal MessageDialogService Dialogs => _dialogs;
	internal WelcomeTourService WelcomeTour => _welcomeTour;
	internal WindowDragWatch DragWatch => _dragWatch;

	public void Dispose()
	{
		_startMenu.Dispose();
		_settings.Dispose();
		_chrome.Dispose();
	}

	private sealed class PopupServicesAdapter : IPopupServices
	{
		private readonly ThemeService _theme;
		private readonly WindowChromeService _chrome;
		private readonly WindowRenderingService _rendering;

		internal PopupServicesAdapter(ThemeService theme, WindowChromeService chrome, WindowRenderingService rendering)
		{
			_theme = theme;
			_chrome = chrome;
			_rendering = rendering;
		}

		public FontFamily BodyFontFamily => _theme.BodyFontFamily;
		public Brush PrimaryTextBrush => _theme.PrimaryTextBrush;
		public Brush SecondaryTextBrush => _theme.SecondaryTextBrush;
		public Brush RowHoverBackgroundBrush => _theme.RowHoverBackgroundBrush;
		public Brush AccentBrush => _theme.AccentBrush;
		public void ApplyThemeSettings(AppSettings settings) => _theme.ApplyThemeSettings(settings);
		public void ConfigureDialogWindow(Window window, FrameworkElement content, double radius, bool resizable,
			bool useLiquidGlass, bool useCustomCorners, bool transparentSurface) =>
			_chrome.ConfigureDialogWindow(window, content, radius, resizable, useLiquidGlass, useCustomCorners, transparentSurface);
		public bool UseNativeWindowFrame() => _chrome.UseNativeWindowFrame();
		public void ReportSlowHover(string operation, long elapsedMs) => _rendering.ReportSlowHover(operation, elapsedMs);
	}

	private sealed class CalculatorServicesAdapter : ICalculatorServices
	{
		private readonly UiThreadService _uiThread;
		private readonly ThemeService _theme;
		private readonly WindowChromeService _chrome;
		private readonly WindowIconService _icons;
		private readonly WindowControlFactory _controls;

		internal CalculatorServicesAdapter(UiThreadService uiThread, ThemeService theme, WindowChromeService chrome,
			WindowIconService icons, WindowControlFactory controls)
		{
			_uiThread = uiThread;
			_theme = theme;
			_chrome = chrome;
			_icons = icons;
			_controls = controls;
		}

		public Dispatcher GetUiDispatcher() => _uiThread.GetDispatcher();
		public void ApplyThemeSettings(AppSettings settings) => _theme.ApplyThemeSettings(settings);
		public Brush PrimaryTextBrush => _theme.PrimaryTextBrush;
		public Brush SecondaryTextBrush => _theme.SecondaryTextBrush;
		public FontFamily BodyFontFamily => _theme.BodyFontFamily;
		public ImageSource? GetApplicationIcon() => _icons.GetApplicationIcon();
		public TextBox CreateTextBox(string text, double width) => _controls.CreateTextBox(text, width);
		public void ConfigureDialogWindow(Window window, FrameworkElement content, double radius, bool resizable, bool useLiquidGlass) =>
			_chrome.ConfigureDialogWindow(window, content, radius, resizable, useLiquidGlass);
		public void ActivateWindow(Window window) => UiThreadService.ActivateWindow(window);
		public void TryDragWindow(Window window) => _chrome.TryDragWindow(window);
		public void ApplyProcessWindowIcons(Window window) => _icons.ApplyProcessWindowIcons(window);
	}

	private sealed class WelcomeTourServicesAdapter : IWelcomeTourServices
	{
		private readonly UiThreadService _uiThread;
		private readonly ThemeService _theme;
		private readonly WindowChromeService _chrome;
		private readonly WindowIconService _icons;
		private readonly WindowControlFactory _controls;
		private readonly SettingsWindowService _settings;

		internal WelcomeTourServicesAdapter(UiThreadService uiThread, ThemeService theme, WindowChromeService chrome,
			WindowIconService icons, WindowControlFactory controls, SettingsWindowService settings)
		{
			_uiThread = uiThread;
			_theme = theme;
			_chrome = chrome;
			_icons = icons;
			_controls = controls;
			_settings = settings;
		}

		public Dispatcher UiDispatcher => _uiThread.GetDispatcher();
		public AppSettings? PushedSettings { get => _settings.PushedSettings; set => _settings.PushedSettings = value; }
		public FontFamily BodyFontFamily => _theme.BodyFontFamily;
		public ImageSource? GetApplicationIcon() => _icons.GetApplicationIcon();
		public Brush AccentBrush => _theme.AccentBrush;
		public Brush OnAccentTextBrush => _theme.OnAccentTextBrush;
		public Brush ToggleOnTrackBrush => _theme.ToggleOnTrackBrush;
		public Brush ToggleOnTextBrush => _theme.ToggleOnTextBrush;
		public Brush AccentTextBrush => _theme.AccentTextBrush;
		public Brush PrimaryTextBrush => _theme.PrimaryTextBrush;
		public Brush SecondaryTextBrush => _theme.SecondaryTextBrush;
		public Brush RowBorderBrush => _theme.RowBorderBrush;
		public ToggleTheme ToggleTheme => _theme.ToggleTheme;
		public void ApplyThemeSettings(AppSettings settings) => _theme.ApplyThemeSettings(settings);
		public void ActivateWindow(Window window) => UiThreadService.ActivateWindow(window);
		public UIElement CreateDraggableSettingsRow(string title) => _settings.CreateDraggableSettingsRow(title);
		public TextBlock CreateTextBlock(string text, Brush brush, double fontSize, FontWeight? fontWeight = null) =>
			_controls.CreateTextBlock(text, brush, fontSize, fontWeight);
		public Button CreateTextButton(string text) => _controls.CreateTextButton(text);
		public ControlTemplate CreateTourButtonTemplate() => _theme.CreateTourButtonTemplate();
		public Border BuildSettingsSection(params UIElement[] rows) => _settings.BuildSettingsSection(rows);
		public Grid CreateComboBoxRow(string title, string description, IReadOnlyList<(string Key, string Label)> options, string selectedKey, Action<string> onChanged) =>
			_settings.BuildComboBoxRow(new SettingsWindowService.SettingText(title, description), options, selectedKey, onChanged);
		public Grid CreateSettingRow(string title, string description, UIElement control, bool enabled = true, TextBlock? feedback = null, TextBlock? optionHelp = null) =>
			_settings.BuildSettingRow(title, description, control, enabled, feedback, optionHelp);
		public Grid CreateToggleRow(string title, string description, bool initialValue, Func<bool, bool> onToggle, bool enabled = true) =>
			_settings.BuildToggleRow(new SettingsWindowService.SettingText(title, description), initialValue, onToggle, enabled);
		public Grid BuildFpsPermissionRow(SettingsContext context) => _settings.BuildFpsPermissionRow(context);
		public FrameworkElement AddScrollFade(ScrollViewer scrollViewer, double fadeHeight = 22.0) => _chrome.AddScrollFade(scrollViewer, fadeHeight);
		public void ConfigureDialogWindow(Window window, FrameworkElement content, double radius, bool resizable,
			bool useLiquidGlass = false, bool useCustomCorners = false, bool transparentSurface = false) =>
			_chrome.ConfigureDialogWindow(window, content, radius, resizable, useLiquidGlass, useCustomCorners, transparentSurface);
		public void ApplyProcessWindowIcons(Window window) => _icons.ApplyProcessWindowIcons(window);
		public void QueueStartupChange(SettingsContext context, bool enabled, Action<StartupChangeResult> completed) =>
			_settings.QueueStartupChange(context, enabled, completed);
		public void ShowStartupFailure(TextBlock status) => _settings.ShowStartupFailure(status);
	}

	private sealed class WidgetWindowServicesAdapter : IWidgetWindowServices
	{
		private readonly UiThreadService _uiThread;
		private readonly ThemeService _theme;
		private readonly WindowChromeService _chrome;
		private readonly TrayMenuService _trayMenu;
		private readonly Func<AppSettings> _getWidgetMenuSettings;
		private readonly Func<string> _getDayClockStyle;
		private readonly Func<string> _getDayClockColor;

		internal WidgetWindowServicesAdapter(UiThreadService uiThread, ThemeService theme, WindowChromeService chrome,
			TrayMenuService trayMenu, Func<AppSettings> getWidgetMenuSettings,
			Func<string> getDayClockStyle, Func<string> getDayClockColor)
		{
			_uiThread = uiThread;
			_theme = theme;
			_chrome = chrome;
			_trayMenu = trayMenu;
			_getWidgetMenuSettings = getWidgetMenuSettings;
			_getDayClockStyle = getDayClockStyle;
			_getDayClockColor = getDayClockColor;
		}

		public Dispatcher GetUiDispatcher() => _uiThread.GetDispatcher();
		public AppSettings GetWidgetMenuSettings() => _getWidgetMenuSettings();
		public string DayClockStyle => _getDayClockStyle();
		public string DayClockColor => _getDayClockColor();
		public Brush WindowSurfaceBrush => _theme.WindowSurfaceBrush;
		public Brush ControlBorderBrush => _theme.ControlBorderBrush;
		public Brush PrimaryTextBrush => _theme.PrimaryTextBrush;
		public FontFamily BodyFontFamily => _theme.BodyFontFamily;
		public void ApplyWindowThemeResources(Window window) => _theme.ApplyWindowThemeResources(window);
		public void ShowTrayMenu(AppSettings settings, IReadOnlyList<TrayMenuItem> items, Action<int> onCommand,
			Action<int, PixelRect>? onCommandAtItem = null, PixelRect? submenuOf = null) =>
			_trayMenu.ShowTrayMenu(settings, items, onCommand, onCommandAtItem: onCommandAtItem, submenuOf: submenuOf);
	}
}
