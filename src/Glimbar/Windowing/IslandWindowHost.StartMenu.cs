using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Scene;
using Glimbar.Widgets;
using Brush = System.Windows.Media.Brush;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static readonly AppLauncherService _appLauncherService = new AppLauncherService(new HostAppLauncherServices());

	internal static bool IsStartMenuOpen => _appLauncherService.IsOpen;

	internal static AppLauncherService AppLauncher => _appLauncherService;

	internal static void PrewarmStartMenu(AppSettings settings) => _appLauncherService.Prewarm(settings);

	internal static void ToggleStartMenu(AppSettings settings, StartAnchor anchor, StartActions actions, OpenTiming openTiming) =>
		_appLauncherService.Toggle(settings, anchor, actions, openTiming);

	private sealed class HostAppLauncherServices : IAppLauncherServices
	{
		public IReadOnlyList<InstalledApp>? InstalledApps => _installedAppService.InstalledApps;
		public IReadOnlyList<SettingsPage>? SettingsPages => _settingsPages;
		public FontFamily BodyFontFamily => _bodyFontFamily;
		public Brush PrimaryTextBrush => _primaryTextBrush;
		public Brush SecondaryTextBrush => _secondaryTextBrush;
		public Brush AccentTextBrush => _accentTextBrush;
		public Brush RowHoverBackgroundBrush => _rowHoverBackgroundBrush;
		public Brush RowSelectedBackgroundBrush => _rowSelectedBackgroundBrush;
		public Brush ControlBorderBrush => IslandWindowHost.ControlBorderBrush;
		public ImageSource? GetApplicationIcon() => IslandWindowHost.GetApplicationIcon();
		public ImageSource? GetFolderIcon() => IslandWindowHost.GetFolderIcon();
		public ImageSource? GetAppIcon(string appPath) => IslandWindowHost.GetAppIcon(appPath);
		public bool TryGetInstalledAppIcon(string appPath, out ImageSource? icon) => IslandWindowHost.TryGetInstalledAppIcon(appPath, out icon);
		public void PrewarmInstalledAppIcons(IReadOnlyList<InstalledApp> apps) => IslandWindowHost.PrewarmInstalledAppIcons(apps);
		public void SetInstalledApps(IReadOnlyList<InstalledApp> apps) => _installedAppService.SetInstalledApps(apps);
		public void SetSettingsPages(IReadOnlyList<SettingsPage> pages) => _settingsPages = pages;
		public ControlTemplate CreateStartMenuButtonTemplate() => IslandWindowHost.CreateStartMenuButtonTemplate();
		public FrameworkElement CreateGlimbarIconShape(GlimbarIcon icon, double size, Brush brush, bool filled = false) =>
			IslandWindowHost.CreateGlimbarIconShape(icon, size, brush, filled);
		public TextBox CreateTextBox(string text, double width) => IslandWindowHost.CreateTextBox(text, width);
		public ControlTemplate CreateTextBoxTemplate(double cornerRadius) => IslandWindowHost.CreateTextBoxTemplate(cornerRadius);
		public Button CreateTextButton(string text, Action onClick) => IslandWindowHost.CreateTextButton(text, onClick);
		public ScrollViewer WrapInWheelScrollViewer(FrameworkElement content) => IslandWindowHost.WrapInWheelScrollViewer(content);
		public FrameworkElement BuildStartMenuPage(AppSettings settings, StartActions actions, Action onClose, Action onOpen, Action onNavigate) =>
			IslandWindowHost.BuildStartMenuPage(settings, actions, onClose, onOpen, onNavigate);
		public PixelRect ComputeStartMenuBounds(StartAnchor anchor, int width, int height, int margin) =>
			IslandWindowHost.ComputeStartMenuBounds(anchor, width, height, margin);
		public void ApplyProcessWindowIcons(Window window) => IslandWindowHost.ApplyProcessWindowIcons(window);
		public void SetWindowDarkMode(Window window, bool isDark) => _popupService.SetWindowDarkMode(window, isDark);
		public void ConfigureDialogWindow(Window window, FrameworkElement content, double radius, bool resizable,
			bool useLiquidGlass, bool useCustomCorners, bool transparentSurface) =>
			IslandWindowHost.ConfigureDialogWindow(window, content, radius, resizable, useLiquidGlass, useCustomCorners, transparentSurface);
		public void RunAfterFrames(Action action, int frameCount) => _popupService.RunAfterFrames(action, frameCount);
		public int ReadMouseButtonMask() => _popupService.ReadMouseButtonMask();
		public void ReportSlowHover(string operation, long elapsedMs) => IslandWindowHost.ReportSlowHover(operation, elapsedMs);
		public void ResizeAndCenterWindow(Window window, PixelRect bounds, Action onDone) =>
			_popupService.ResizeAndCenterWindow(window, bounds, onDone);
		public void ShowTrayMenu(AppSettings settings, IReadOnlyList<TrayMenuItem> items, Action<int> onCommand, Action? closed = null) =>
			IslandWindowHost.ShowTrayMenu(settings, items, onCommand, closed);
		public void RunOnDedicatedThread<T>(Dispatcher dispatcher, Func<T> work, Action<T> onCompleted, string errorPrefix, Action? failed = null) =>
			IslandWindowHost.RunOnDedicatedThread(dispatcher, work, onCompleted, errorPrefix, failed);
		public string Prepare(AppSettings settings)
		{
			ApplyThemeSettings(settings);
			return BuildStartMenuCacheKey(settings);
		}
	}

	private static string BuildStartMenuCacheKey(AppSettings settings) =>
		string.Join('|', settings.Surface, settings.Accent, settings.AccentCustom,
			GlimbarLocalization.CurrentLanguage.Code, _uiScale.ToString("0.###"),
			SettingValueCoercion.CoerceBool(settings.HigherContrast, AccessibilitySettings.IsHighContrastEnabled()),
			SettingValueCoercion.CoerceBool(settings.ReduceMotion, AccessibilitySettings.AreAnimationsDisabled()),
			UseNativeWindowFrame(), _glassEnabled);

	private static FrameworkElement BuildStartMenuPage(AppSettings settings, StartActions actions, Action onClose, Action onOpen, Action onNavigate)
	{
		var startPage = new StartMenuPage
		{
			SuspendLauncherDismissal = onClose,
			Settings = settings,
			ReactivateLauncher = onOpen,
			Actions = actions,
			HideLauncherWithoutRestoringFocus = onNavigate
		};
		Border separator = new Border
		{
			Height = 1.0,
			Background = _rowSelectedBackgroundBrush,
			Margin = new Thickness(-24.0, 0.0, -24.0, 0.0)
		};
		string userName = Environment.UserName;
		Grid avatar = CreateAccountAvatarHost(userName);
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
			Foreground = _primaryTextBrush,
			FontFamily = _bodyFontFamily,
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
			Template = CreateStartMenuButtonTemplate()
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

	private static FrameworkElement CreateGlimbarIconShape(GlimbarIcon icon, double size, Brush brush, bool filled = false)
	{
		return new Rectangle
		{
			Width = size,
			Height = size,
			OpacityMask = new ImageBrush(RenderGlimbarIcon(icon, size, filled)),
			SnapsToDevicePixels = true,
			Fill = brush,
			HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center
		};
	}

	internal static Grid CreateAccountAvatarHost(string userName)
	{
		Grid avatar = new Grid
		{
			Width = 28.0,
			Height = 28.0,
			ClipToBounds = true
		};
		avatar.Children.Add(CreateAccountAvatar(userName));
		avatar.Children.Add(new Border
		{
			CornerRadius = new CornerRadius(14.0),
			BorderBrush = _controlBorderBrush,
			BorderThickness = new Thickness(1.0),
			IsHitTestVisible = false
		});
		return avatar;
	}

	private static FrameworkElement CreateAccountAvatar(string userName)
	{
		ImageSource? accountPicture = LoadWindowsAccountPicture();
		if (accountPicture is not null)
		{
			var pictureBrush = new ImageBrush(accountPicture)
			{
				Stretch = Stretch.UniformToFill,
				AlignmentX = AlignmentX.Center,
				AlignmentY = AlignmentY.Center
			};
			RenderOptions.SetBitmapScalingMode(pictureBrush, BitmapScalingMode.HighQuality);
			return new Border
			{
				CornerRadius = new CornerRadius(14.0),
				Background = pictureBrush
			};
		}

		return new Border
		{
			CornerRadius = new CornerRadius(14.0),
			Background = _rowHoverBackgroundBrush,
			Child = new TextBlock
			{
				Text = userName.Length > 0 ? userName.Substring(0, 1).ToUpperInvariant() : "?",
				Foreground = _primaryTextBrush,
				FontFamily = _bodyFontFamily,
				FontSize = 13.0,
				FontWeight = FontWeights.SemiBold,
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center
			}
		};
	}

	internal static ImageSource? LoadWindowsAccountPicture()
	{
		try
		{
			string? path = WindowsAccountPictureReader.GetCurrentUserPicturePath();
			if (path is null)
				return null;

			BitmapImage image = new();
			image.BeginInit();
			image.CacheOption = BitmapCacheOption.OnLoad;
			image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
			image.DecodePixelWidth = 96;
			image.UriSource = new Uri(path, UriKind.Absolute);
			image.EndInit();
			image.Freeze();
			return image;
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException
			or ArgumentException or NotSupportedException or FormatException or System.Runtime.InteropServices.COMException)
		{
			AppLogger.Log("Start: Windows account picture is unavailable: " + exception.Message);
		}
		return null;
	}

	private static ControlTemplate CreateStartMenuButtonTemplate()
	{
		ControlTemplate controlTemplate = new ControlTemplate(typeof(Button));
		FrameworkElementFactory frameworkElementFactory = new FrameworkElementFactory(typeof(Border), "Back");
		frameworkElementFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(8.0));
		frameworkElementFactory.SetValue(Border.BackgroundProperty, Brushes.Transparent);
		FrameworkElementFactory contentPresenter = new FrameworkElementFactory(typeof(ContentPresenter));
		contentPresenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
		contentPresenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
		frameworkElementFactory.AppendChild(contentPresenter);
		controlTemplate.VisualTree = frameworkElementFactory;
		Trigger trigger = new Trigger
		{
			Property = UIElement.IsMouseOverProperty,
			Value = true
		};
		trigger.Setters.Add(new Setter(Border.BackgroundProperty, _rowHoverBackgroundBrush, "Back"));
		controlTemplate.Triggers.Add(trigger);
		return controlTemplate;
	}

	private static ScrollViewer WrapInWheelScrollViewer(FrameworkElement content)
	{
		return new WheelScrollViewer
		{
			Content = content,
			VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
			HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
			PanningMode = PanningMode.VerticalOnly,
			Focusable = false
		};
	}

	internal static PixelRect ComputeStartMenuBounds(StartAnchor anchor, int width, int height, int margin)
	{
		int minTop = anchor.ScreenTop + margin;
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

	internal static Button CreateStartMenuActionButton(GlimbarIcon icon, string tooltip, Action onClick)
	{
		Button button = new Button();
		button.Content = CreateGlimbarIconShape(icon, 17.0, _primaryTextBrush);
		button.Width = 36.0;
		button.Height = 36.0;
		button.Margin = new Thickness(4.0, 0.0, 0.0, 0.0);
		button.Cursor = Cursors.Hand;
		button.ToolTip = GlimbarLocalization.Translate(tooltip);
		button.Background = Brushes.Transparent;
		button.BorderThickness = new Thickness(0.0);
		button.Focusable = false;
		button.Template = CreateStartMenuButtonTemplate();
		button.Click += delegate
		{
			onClick();
		};
		return button;
	}
}
