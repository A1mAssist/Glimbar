using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Configuration;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Scene;
using Glimbar.Windowing;

namespace Glimbar.Windowing;

internal sealed class StartMenuService : IDisposable
{
	private readonly UiThreadService _uiThread;
	private readonly ThemeService _theme;
	private readonly WindowIconService _icons;
	private readonly WindowChromeService _chrome;
	private readonly PopupService _popup;
	private readonly WindowControlFactory _controls;
	private readonly TrayMenuService _trayMenu;
	private readonly InstalledAppService _installedApps;
	private readonly Action<string, long> _reportSlowHover;
	private readonly AppLauncherService _launcher;
	private readonly LaunchpadCatalog _launchpadCatalog;
	private LaunchpadWindow? _launchpad;

	internal StartMenuService(UiThreadService uiThread, ThemeService theme, WindowIconService icons,
		WindowChromeService chrome, PopupService popup, WindowControlFactory controls, TrayMenuService trayMenu,
		InstalledAppService installedApps, Action<string, long> reportSlowHover)
	{
		_uiThread = uiThread;
		_theme = theme;
		_icons = icons;
		_chrome = chrome;
		_popup = popup;
		_controls = controls;
		_trayMenu = trayMenu;
		_installedApps = installedApps;
		_reportSlowHover = reportSlowHover;
		_launcher = new AppLauncherService(new Services(this));
		_launchpadCatalog = new LaunchpadCatalog(_launcher.Catalog);
	}

	internal bool IsOpen => _launcher.IsOpen;

	internal AppLauncherService AppLauncher => _launcher;

	internal void Prewarm(AppSettings settings) => _launcher.Prewarm(settings);

	internal void Toggle(AppSettings settings, StartAnchor anchor, StartActions actions, OpenTiming openTiming)
	{
		_launchpad?.CloseNow("start-menu");
		_launcher.Toggle(settings, anchor, actions, openTiming);
	}

	internal void ToggleLaunchpad(AppSettings settings, Action<string> launch, Action<IReadOnlyList<string>> save)
	{
		if (_launchpad is { Dismissing: false } visible)
		{
			visible.Dismiss("toggle");
			return;
		}
		_launchpad?.CloseNow("reopen");
		_launcher.Hide();
		var previousWindow = Win32NativeApi.GetForegroundWindow();
		_theme.ApplyThemeSettings(settings);
		var window = new LaunchpadWindow(settings, _launchpadCatalog, _icons, _controls, _trayMenu, launch, save);
		window.Closed += (_, _) => _launchpad = null;
		_launchpad = window;
		window.Present(previousWindow);
	}

	public void Dispose()
	{
		_launcher.Dispose();
		if (_launchpad is { } window)
			window.Dispatcher.InvokeAsync(() => window.CloseNow("shutdown"), DispatcherPriority.Send);
	}

	private sealed class Services : IAppLauncherServices
	{
		private readonly StartMenuService _owner;
		private IReadOnlyList<SettingsPage>? _settingsPages;

		internal Services(StartMenuService owner)
		{
			_owner = owner;
		}

		public IReadOnlyList<InstalledApp>? InstalledApps => _owner._installedApps.InstalledApps;
		public IReadOnlyList<SettingsPage>? SettingsPages => _settingsPages;
		public FontFamily BodyFontFamily => _owner._theme.BodyFontFamily;
		public Brush PrimaryTextBrush => _owner._theme.PrimaryTextBrush;
		public Brush SecondaryTextBrush => _owner._theme.SecondaryTextBrush;
		public Brush AccentTextBrush => _owner._theme.AccentTextBrush;
		public Brush RowHoverBackgroundBrush => _owner._theme.RowHoverBackgroundBrush;
		public Brush RowSelectedBackgroundBrush => _owner._theme.RowSelectedBackgroundBrush;
		public Brush ControlBorderBrush => _owner._theme.ControlBorderBrush;
		public ImageSource? GetApplicationIcon() => _owner._icons.GetApplicationIcon();
		public ImageSource? GetFolderIcon() => _owner._icons.GetFolderIcon();
		public ImageSource? GetAppIcon(string appPath) => _owner._icons.GetAppIcon(appPath);
		public bool TryGetInstalledAppIcon(string appPath, out ImageSource? icon) => _owner._icons.TryGetInstalledAppIcon(appPath, out icon);
		public void PrewarmInstalledAppIcons(IReadOnlyList<InstalledApp> apps) => _owner._icons.PrewarmInstalledAppIcons(apps);
		public void SetInstalledApps(IReadOnlyList<InstalledApp> apps) => _owner._installedApps.SetInstalledApps(apps);
		public void SetSettingsPages(IReadOnlyList<SettingsPage> pages) => _settingsPages = pages;
		public ControlTemplate CreateStartMenuButtonTemplate() => _owner._controls.CreateStartMenuButtonTemplate();
		public FrameworkElement CreateGlimbarIconShape(GlimbarIcon icon, double size, Brush brush, bool filled = false) =>
			_owner._controls.CreateGlimbarIconShape(icon, size, brush, filled);
		public TextBox CreateTextBox(string text, double width) => _owner._controls.CreateTextBox(text, width);
		public ControlTemplate CreateTextBoxTemplate(double cornerRadius) => _owner._theme.CreateTextBoxTemplate(cornerRadius);
		public Button CreateTextButton(string text, Action onClick) => _owner._controls.CreateTextButton(text, onClick);
		public ScrollViewer WrapInWheelScrollViewer(FrameworkElement content) => _owner._controls.WrapInWheelScrollViewer(content);
		public FrameworkElement BuildStartMenuPage(AppSettings settings, StartActions actions, Action onClose, Action onOpen, Action onNavigate) =>
			_owner.BuildStartMenuPage(settings, actions, onClose, onOpen, onNavigate);
		public PixelRect ComputeStartMenuBounds(StartAnchor anchor, int width, int height, int margin) =>
			StartMenuService.ComputeStartMenuBounds(anchor, width, height, margin);
		public void ApplyProcessWindowIcons(Window window) => _owner._icons.ApplyProcessWindowIcons(window);
		public void SetWindowDarkMode(Window window, bool isDark) => _owner._popup.SetWindowDarkMode(window, isDark);
		public void ConfigureDialogWindow(Window window, FrameworkElement content, double radius, bool resizable,
			bool useLiquidGlass, bool useCustomCorners, bool transparentSurface) =>
			_owner._chrome.ConfigureDialogWindow(window, content, radius, resizable, useLiquidGlass, useCustomCorners, transparentSurface);
		public void RunAfterFrames(Action action, int frameCount) => _owner._popup.RunAfterFrames(action, frameCount);
		public int ReadMouseButtonMask() => _owner._popup.ReadMouseButtonMask();
		public void ReportSlowHover(string operation, long elapsedMs) => _owner._reportSlowHover(operation, elapsedMs);
		public void ResizeAndCenterWindow(Window window, PixelRect bounds, Action onDone) =>
			_owner._popup.ResizeAndCenterWindow(window, bounds, onDone);
		public void ShowTrayMenu(AppSettings settings, IReadOnlyList<TrayMenuItem> items, Action<int> onCommand, Action? closed = null) =>
			_owner._trayMenu.ShowTrayMenu(settings, items, onCommand, closed);
		public void RunOnDedicatedThread<T>(Dispatcher dispatcher, Func<T> work, Action<T> onCompleted, string errorPrefix, Action? failed = null) =>
			_owner._uiThread.RunOnDedicatedThread(dispatcher, work, onCompleted, errorPrefix, failed);

		public string Prepare(AppSettings settings)
		{
			_owner._theme.ApplyThemeSettings(settings);
			return _owner.BuildStartMenuCacheKey(settings);
		}
	}

	private string BuildStartMenuCacheKey(AppSettings settings) =>
		string.Join('|', settings.Surface, settings.Accent, settings.AccentCustom,
			GlimbarLocalization.CurrentLanguage.Code, _theme.UiScale.ToString("0.###"),
			SettingValueCoercion.CoerceBool(settings.HigherContrast, AccessibilitySettings.IsHighContrastEnabled()),
			SettingValueCoercion.CoerceBool(settings.ReduceMotion, AccessibilitySettings.AreAnimationsDisabled()),
			_chrome.UseNativeWindowFrame(), _theme.GlassEnabled);

	private FrameworkElement BuildStartMenuPage(AppSettings settings, StartActions actions, Action onClose, Action onOpen, Action onNavigate)
	{
		var startPage = new StartMenuPage
		{
			Owner = this,
			SuspendLauncherDismissal = onClose,
			Settings = settings,
			ReactivateLauncher = onOpen,
			Actions = actions,
			HideLauncherWithoutRestoringFocus = onNavigate
		};
		Border separator = new Border
		{
			Height = 1.0,
			Background = _theme.RowSelectedBackgroundBrush,
			Margin = new Thickness(-24.0, 0.0, -24.0, 0.0)
		};
		string userName = Environment.UserName;
		Grid avatar = _controls.CreateAccountAvatarHost(userName);
		StackPanel account = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(6.0, 4.0, 12.0, 4.0)
		};
		account.Children.Add(avatar);
		account.Children.Add(new TextBlock
		{
			Text = userName,
			Foreground = _theme.PrimaryTextBrush,
			FontFamily = _theme.BodyFontFamily,
			FontSize = 13.0,
			Margin = new Thickness(10.0, 0.0, 0.0, 0.0),
			VerticalAlignment = VerticalAlignment.Center
		});
		StackPanel shortcuts = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			HorizontalAlignment = HorizontalAlignment.Right,
			VerticalAlignment = VerticalAlignment.Center
		};
		shortcuts.Children.Add(CreateStartMenuActionButton(GlimbarIcon.Folder, "Files", startPage.OpenFileExplorer));
		shortcuts.Children.Add(CreateStartMenuActionButton(GlimbarIcon.Settings, "Windows Settings", startPage.OpenWindowsSettings));
		shortcuts.Children.Add(CreateStartMenuActionButton(GlimbarIcon.Power, "Power", startPage.ShowPowerMenu));
		Button accountButton = new Button
		{
			Content = account,
			HorizontalAlignment = HorizontalAlignment.Left,
			VerticalAlignment = VerticalAlignment.Center,
			Cursor = Cursors.Hand,
			Background = Brushes.Transparent,
			BorderThickness = new Thickness(0.0),
			Focusable = false,
			ToolTip = userName,
			Template = _controls.CreateStartMenuButtonTemplate()
		};
		accountButton.Click += startPage.OnAccountClick;
		Grid footer = new Grid
		{
			Height = 60.0
		};
		footer.Children.Add(accountButton);
		footer.Children.Add(shortcuts);
		return new StackPanel
		{
			Margin = new Thickness(0.0, 12.0, 0.0, 0.0),
			Children =
			{
				separator,
				footer
			}
		};
	}

	internal static PixelRect ComputeStartMenuBounds(StartAnchor anchor, int width, int height, int margin)
	{
		int minTop = (anchor.MenuBottom ?? anchor.ScreenTop) + margin;
		if (anchor.Edge == IslandSide.Top && anchor.MenuBottom.HasValue)
		{
			int left = Math.Clamp((anchor.ButtonLeft + anchor.ButtonRight - width) / 2,
				anchor.ScreenLeft + margin, Math.Max(anchor.ScreenLeft + margin, anchor.ScreenRight - width - margin));
			return new PixelRect(left, minTop, width, height);
		}
		if (anchor.Edge is IslandSide.Left or IslandSide.Right)
		{
			int left = anchor.Edge == IslandSide.Left ? anchor.BarRight + margin : anchor.BarLeft - width - margin;
			int top = Math.Clamp(anchor.ButtonTop, minTop, Math.Max(minTop, anchor.ScreenBottom - height - margin));
			return new PixelRect(left, top, width, height);
		}

		int minLeft = anchor.ScreenLeft + margin;
		int centered = (anchor.ScreenLeft + anchor.ScreenRight) / 2 - width / 2;
		int x = Math.Clamp(centered, minLeft, Math.Max(minLeft, anchor.ScreenRight - width - margin));
		int y = Math.Max(minTop, anchor.BarTop - height - margin);
		return new PixelRect(x, y, width, height);
	}

	private Button CreateStartMenuActionButton(GlimbarIcon icon, string tooltip, Action onClick)
	{
		Button button = new Button();
		button.Content = _controls.CreateGlimbarIconShape(icon, 17.0, _theme.PrimaryTextBrush);
		button.Width = 36.0;
		button.Height = 36.0;
		button.Margin = new Thickness(4.0, 0.0, 0.0, 0.0);
		button.Cursor = Cursors.Hand;
		button.ToolTip = GlimbarLocalization.Translate(tooltip);
		button.Background = Brushes.Transparent;
		button.BorderThickness = new Thickness(0.0);
		button.Focusable = false;
		button.Template = _controls.CreateStartMenuButtonTemplate();
		button.Click += delegate
		{
			onClick();
		};
		return button;
	}

	private sealed class StartMenuPage
	{
		internal required StartMenuService Owner;
		public required Action SuspendLauncherDismissal;
		public required AppSettings Settings;
		public required Action ReactivateLauncher;
		public required StartActions Actions;
		public required Action HideLauncherWithoutRestoringFocus;

		internal void ShowCommandMenu(IReadOnlyList<TrayMenuItem> items, Action<int> onSelected)
		{
			SuspendLauncherDismissal();
			Owner._trayMenu.ShowTrayMenu(Settings, items, onSelected, ReactivateLauncher);
		}

		internal void OpenFileExplorer()
		{
			Actions.Launch("explorer.exe");
			HideLauncherWithoutRestoringFocus();
		}

		internal void OpenWindowsSettings()
		{
			Actions.Launch("ms-settings:");
			HideLauncherWithoutRestoringFocus();
		}

		internal void ShowPowerMenu()
		{
			ShowCommandMenu(Array.AsReadOnly<TrayMenuItem>(new TrayMenuItem[6]
			{
					new TrayMenuItem(1, GlimbarLocalization.Translate("Lock")),
					new TrayMenuItem(2, GlimbarLocalization.Translate("Sign out")),
					TrayMenuItem.Separator,
					new TrayMenuItem(3, GlimbarLocalization.Translate("Sleep")),
					new TrayMenuItem(4, GlimbarLocalization.Translate("Restart")),
					new TrayMenuItem(5, GlimbarLocalization.Translate("Shut down"))
			}), (int selectedIndex) =>
			{
				HideLauncherWithoutRestoringFocus();
				Actions.Power((StartPower)(selectedIndex - 1));
			});
		}

		internal void OnAccountClick(object sender, RoutedEventArgs e)
		{
			ShowCommandMenu(Array.AsReadOnly<TrayMenuItem>(new TrayMenuItem[4]
			{
					new TrayMenuItem(100, GlimbarLocalization.Translate("Change account settings")),
					TrayMenuItem.Separator,
					new TrayMenuItem(1, GlimbarLocalization.Translate("Lock")),
					new TrayMenuItem(2, GlimbarLocalization.Translate("Sign out"))
			}), (int commandId) =>
			{
				HideLauncherWithoutRestoringFocus();
				if (commandId == 100)
				{
					Actions.Launch("ms-settings:yourinfo");
				}
				else
				{
					Actions.Power((StartPower)(commandId - 1));
				}
			});
		}
	}
}
