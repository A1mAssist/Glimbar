using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Scene;

namespace Glimbar.Windowing;

internal interface IAppLauncherServices
{
	IReadOnlyList<InstalledApp>? InstalledApps { get; }
	IReadOnlyList<SettingsPage>? SettingsPages { get; }
	FontFamily BodyFontFamily { get; }
	Brush PrimaryTextBrush { get; }
	Brush SecondaryTextBrush { get; }
	Brush AccentTextBrush { get; }
	Brush RowHoverBackgroundBrush { get; }
	Brush RowSelectedBackgroundBrush { get; }
	Brush ControlBorderBrush { get; }
	ImageSource? GetApplicationIcon();
	ImageSource? GetFolderIcon();
	ImageSource? GetAppIcon(string appPath);
	bool TryGetInstalledAppIcon(string appPath, out ImageSource? icon);
	void PrewarmInstalledAppIcons(IReadOnlyList<InstalledApp> apps);
	void SetInstalledApps(IReadOnlyList<InstalledApp> apps);
	void SetSettingsPages(IReadOnlyList<SettingsPage> pages);
	ControlTemplate CreateStartMenuButtonTemplate();
	FrameworkElement CreateGlimbarIconShape(GlimbarIcon icon, double size, Brush brush, bool filled = false);
	TextBox CreateTextBox(string text, double width);
	ControlTemplate CreateTextBoxTemplate(double cornerRadius);
	Button CreateTextButton(string text, Action onClick);
	ScrollViewer WrapInWheelScrollViewer(FrameworkElement content);
	FrameworkElement BuildStartMenuPage(AppSettings settings, StartActions actions, Action onClose, Action onOpen, Action onNavigate);
	PixelRect ComputeStartMenuBounds(StartAnchor anchor, int width, int height, int margin);
	void ApplyProcessWindowIcons(Window window);
	void SetWindowDarkMode(Window window, bool isDark);
	void ConfigureDialogWindow(Window window, FrameworkElement content, double radius, bool resizable,
		bool useLiquidGlass, bool useCustomCorners, bool transparentSurface);
	void RunAfterFrames(Action action, int frameCount);
	int ReadMouseButtonMask();
	void ReportSlowHover(string operation, long elapsedMs);
	void ResizeAndCenterWindow(Window window, PixelRect bounds, Action onDone);
	void ShowTrayMenu(AppSettings settings, IReadOnlyList<TrayMenuItem> items, Action<int> onCommand, Action? closed = null);
	void RunOnDedicatedThread<T>(Dispatcher dispatcher, Func<T> work, Action<T> onCompleted, string errorPrefix, Action? failed = null);
	string Prepare(AppSettings settings);
}
