using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Platform.Graphics;
using Glimbar.Widgets;
using Image = System.Windows.Controls.Image;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public static void ShowWelcomeTour(AppSettings settings, SettingsContext context, Action<Func<AppSettings, AppSettings>> applySettings, Func<bool> isTourCompleted, Action<bool> onFinished)
	{
		GetUiDispatcher().BeginInvoke((Action)(() =>
		{
			if (_welcomeTourWindow is { IsVisible: true } current)
			{
				ActivateWindow(current);
			}
			else
			{
				_welcomeTourWindow = CreateWelcomeTourWindow(settings, context, applySettings, isTourCompleted, onFinished);
				ActivateWindow(_welcomeTourWindow);
			}
		}));
	}

	internal static Window CreateWelcomeTourWindow(AppSettings settings, SettingsContext context, Action<Func<AppSettings, AppSettings>> applySettings, Func<bool> isTourCompleted, Action<bool> onFinished)
	{
		_pushedSettings = settings;
		ApplyThemeSettings(settings);
		var welcomeTour = new WelcomeTour
		{
			OnSettingsChanged = applySettings,
			Context = context,
			IsTourCompleted = isTourCompleted,
			OnFinished = onFinished,
			Settings = settings,
			Pages = [CreateWelcomePage(), CreateWelcomePage(), CreateWelcomePage()],
			PageHost = new ContentControl(),
			PageIndicators = new StackPanel
			{
				Orientation = Orientation.Horizontal,
				VerticalAlignment = VerticalAlignment.Center
			},
			BackButton = CreateTourButton("Back", false),
			NextButton = CreateTourButton("Next", true),
			StartupToggle = new ToggleSwitch(true) { VerticalAlignment = VerticalAlignment.Center },
			StartupFeedback = CreateStartupFeedback(),
			WelcomeWindow = new Window
			{
				Title = GlimbarLocalization.Translate("Welcome to Glimbar"),
				FlowDirection = (GlimbarLocalization.CurrentLanguage.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight),
				Width = 596.0,
				Height = 616.0,
				WindowStartupLocation = WindowStartupLocation.CenterScreen,
				ShowInTaskbar = true,
				FontFamily = _bodyFontFamily,
				Icon = GetApplicationIcon()
			},
			ProgressTimer = new DispatcherTimer
			{
				Interval = TimeSpan.FromMilliseconds(250L)
			},
			ProgressLabel = CreateTextBlock("", _accentTextBrush, 13.5, FontWeights.SemiBold)
		};
		welcomeTour.BackButton.Click += welcomeTour.OnBackClick;
		welcomeTour.NextButton.Click += welcomeTour.OnNextClick;
		welcomeTour.ProgressTimer.Tick += welcomeTour.OnTourProgressTick;
		DockPanel dockPanel = new DockPanel
		{
			Margin = new Thickness(32.0, 0.0, 32.0, 24.0),
			LastChildFill = false
		};
		DockPanel.SetDock(welcomeTour.PageIndicators, Dock.Left);
		DockPanel.SetDock(welcomeTour.NextButton, Dock.Right);
		DockPanel.SetDock(welcomeTour.BackButton, Dock.Right);
		dockPanel.Children.Add(welcomeTour.PageIndicators);
		dockPanel.Children.Add(welcomeTour.NextButton);
		dockPanel.Children.Add(welcomeTour.BackButton);
		welcomeTour.BackButton.Margin = new Thickness(0.0, 0.0, 10.0, 0.0);
		DockPanel layout = new DockPanel();
		DockPanel.SetDock(welcomeTour.Header, Dock.Top);
		DockPanel.SetDock(dockPanel, Dock.Bottom);
		DockPanel.SetDock(welcomeTour.StartupFeedback, Dock.Bottom);
		welcomeTour.StartupFeedback.Margin = new Thickness(32, 0, 32, 10);
		layout.Children.Add(welcomeTour.Header);
		layout.Children.Add(dockPanel);
		layout.Children.Add(welcomeTour.StartupFeedback);
		WheelScrollViewer pageScroller = new WheelScrollViewer
		{
			VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
			Content = welcomeTour.PageHost
		};
		layout.Children.Add(AddScrollFade(pageScroller));
		PopulateWelcomePages(welcomeTour);
		ConfigureDialogWindow(welcomeTour.WelcomeWindow, layout, 16.0, false, false, false);
		welcomeTour.WelcomeWindow.SourceInitialized += welcomeTour.OnSourceInitialized;
		welcomeTour.WelcomeWindow.PreviewKeyDown += welcomeTour.OnWelcomeKeyDown;
		welcomeTour.WelcomeWindow.Closed += welcomeTour.OnWelcomeClosed;
		welcomeTour.ProgressTimer.Start();
		return welcomeTour.WelcomeWindow;
	}

	private static void PopulateWelcomePages(WelcomeTour welcomeTour)
	{
		var settings = welcomeTour.Settings;
		var context = welcomeTour.Context;
		var introPage = welcomeTour.Pages[0];
		var startupPage = welcomeTour.Pages[1];
		var extrasPage = welcomeTour.Pages[2];
		welcomeTour.Header.Child = CreateDraggableSettingsRow("Getting started");
		welcomeTour.ProgressLabel.Text = GlimbarLocalization.Translate("Hover over the island to open it. Move away to close it.");
		BitmapImage? bitmapImage = GetWelcomeImage();
		if (bitmapImage != null)
		{
			introPage.Children.Add(new Image
			{
				Source = bitmapImage,
				Width = 88.0,
				Height = 88.0,
				HorizontalAlignment = HorizontalAlignment.Left,
				Margin = new Thickness(-6.0, 0.0, 0.0, 10.0)
			});
		}
		introPage.Children.Add(CreateTourTitle("Welcome to Glimbar"));
		introPage.Children.Add(CreateTourBody("Control music, check notifications and drop files onto the island at the top of your screen."));
		var languages = GlimbarLocalization.GetLanguageOptions();
		var languageRow = BuildComboBoxRow(new("Language", "The island, its notices and its windows."),
			languages, settings.Language, welcomeTour.ChangeLanguage);
		var introSection = BuildSettingsSection(languageRow);
		introSection.Margin = new Thickness(0, 16, 0, 0);
		introPage.Children.Add(introSection);
		welcomeTour.ProgressLabel.Margin = new Thickness(0.0, 18.0, 0.0, 0.0);
		introPage.Children.Add(welcomeTour.ProgressLabel);
		TextBlock textBlock = CreateTourBody("Click the Glimbar icon next to the clock to open Settings.");
		textBlock.Margin = new Thickness(0.0, 18.0, 0.0, 0.0);
		introPage.Children.Add(textBlock);
		startupPage.Children.Add(CreateTourTitle("Start with Windows?"));
		startupPage.Children.Add(CreateTourBody("So the island is there every time you sign in. Without it, Glimbar closes when you restart and stays closed until you open it again."));
		var startupSection = BuildSettingsSection(BuildSettingRow("Start Glimbar when you sign in",
			"You can change this any time in Settings, General.", welcomeTour.StartupToggle, true));
		startupSection.Margin = new Thickness(0.0, 18.0, 0.0, 0.0);
		startupPage.Children.Add(startupSection);
		extrasPage.Children.Add(CreateTourTitle("Optional extras"));
		extrasPage.Children.Add(CreateTourBody("Turn on what you want. Skip the rest; all of it is in Settings later."));
		var extrasSection = BuildSettingsSection(
			BuildWelcomeNotificationsRow(welcomeTour),
			BuildToggleRow(new("Game strip", "In fullscreen games, a slim FPS, CPU, GPU and RAM strip instead of hiding. Set games to borderless or windowed fullscreen."),
				settings.GamerOverlay, welcomeTour.SetGamerOverlay),
			BuildFpsPermissionRow(context),
			BuildToggleRow(new("Volume in the island", "Shows the volume level in the island and hides the Windows volume popup."),
				settings.IslandVolumeEnabled, welcomeTour.SetIslandVolume),
			BuildToggleRow(new("Clipboard history", "Save copied items on this PC for later. Sharing text with your phone is a separate option."),
				settings.ClipboardEnabled, welcomeTour.SetClipboardEnabled));
		extrasSection.Margin = new Thickness(0.0, 16.0, 0.0, 0.0);
		extrasPage.Children.Add(extrasSection);
		welcomeTour.StartupToggle.Toggled += welcomeTour.OnStartupToggled;
		welcomeTour.ShowPage(0);
	}

	private static StackPanel CreateWelcomePage() => new() { Margin = new Thickness(32, 8, 32, 0) };

	private static Grid BuildWelcomeNotificationsRow(WelcomeTour tour)
	{
		const string title = "Notifications in the island";
		if (!tour.Context.IsPackaged)
			return BuildSettingRow(title, NotificationPackageHint, CreateTextBlock("Off", _secondaryTextBrush, 12.0), false);
		if (!tour.Context.NotificationsAllowed)
			return BuildSettingRow(title, "Windows has notification access switched off for Glimbar. Turn it on in Windows, then restart Glimbar.",
				CreateTextButton("Open Windows settings", () => OpenUrl("ms-settings:privacy-notifications")), true);
		return BuildToggleRow(new(title, "New notifications appear in the island and stay in one list. They never leave this PC."),
			tour.Settings.MirrorNotifications, tour.SetMirrorNotifications);
	}

	private static TextBlock CreateTourTitle(string text)
	{
		TextBlock textBlock = CreateTextBlock(text, _primaryTextBrush, 24.0, FontWeights.SemiBold);
		textBlock.Margin = new Thickness(0.0, 0.0, 0.0, 8.0);
		return textBlock;
	}

	private static TextBlock CreateTourBody(string text)
	{
		TextBlock textBlock = CreateTextBlock(text, _secondaryTextBrush, 13.5);
		textBlock.LineHeight = 20.0;
		return textBlock;
	}

	private static Button CreateTourButton(string text, bool isPrimary)
	{
		Button button = CreateTextButton(text);
		button.Padding = new Thickness(22.0, 8.0, 22.0, 8.0);
		button.FontSize = 13.0;
		if (isPrimary)
		{
			button.Background = _accentBrush;
			button.Foreground = _onAccentTextBrush;
			button.FontWeight = FontWeights.SemiBold;
			button.Template = CreateTourButtonTemplate();
		}
		return button;
	}

	private static ControlTemplate CreateTourButtonTemplate()
	{
		FrameworkElementFactory frameworkElementFactory = new FrameworkElementFactory(typeof(Border), "bg");
		frameworkElementFactory.SetValue(Border.CornerRadiusProperty, new CornerRadius(16.0));
		frameworkElementFactory.SetValue(Border.BackgroundProperty, _accentBrush);
		frameworkElementFactory.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
		FrameworkElementFactory contentPresenter = new FrameworkElementFactory(typeof(ContentPresenter), "content");
		contentPresenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
		contentPresenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
		contentPresenter.SetValue(TextElement.ForegroundProperty, _onAccentTextBrush);
		frameworkElementFactory.AppendChild(contentPresenter);
		ControlTemplate controlTemplate = new ControlTemplate(typeof(Button))
		{
			VisualTree = frameworkElementFactory
		};
		Trigger trigger = new Trigger
		{
			Property = UIElement.IsMouseOverProperty,
			Value = true
		};
		trigger.Setters.Add(new Setter(Border.BackgroundProperty, _toggleOnTrackBrush, "bg"));
		trigger.Setters.Add(new Setter(TextElement.ForegroundProperty, _toggleOnTextBrush, "content"));
		controlTemplate.Triggers.Add(trigger);
		return controlTemplate;
	}

	private static void OpenUrl(string url)
	{
		try
		{
			ShellApplicationLauncher.LaunchWithExplorerFallback(new ProcessStartInfo(url)
			{
				UseShellExecute = true
			});
		}
		catch (Exception exception)
		{
			AppLogger.Log("Open " + url + ": " + exception.Message);
		}
	}

	private static BitmapImage? GetWelcomeImage()
	{
		if (_welcomeImage != null)
		{
			return _welcomeImage;
		}
		try
		{
			using Stream? stream = typeof(IslandWindowHost).Assembly.GetManifestResourceStream("Glimbar.Assets.logo-128.png");
			if (stream == null)
			{
				return null;
			}
			BitmapImage bitmapImage = new BitmapImage();
			bitmapImage.BeginInit();
			bitmapImage.CacheOption = BitmapCacheOption.OnLoad;
			bitmapImage.StreamSource = stream;
			bitmapImage.EndInit();
			bitmapImage.Freeze();
			_welcomeImage = bitmapImage;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Logo: " + exception.Message);
		}
		return _welcomeImage;
	}
}
