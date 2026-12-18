using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Widgets;
using Image = System.Windows.Controls.Image;

namespace Glimbar.Windowing;

internal sealed class WelcomeTourWindow
{
	private const string StartupFailureMessage = "Couldn't change the startup setting. Try again.";
	// Frozen logo shared with the settings header; lazily loaded read-only cache.
	private static readonly Lazy<BitmapImage?> WelcomeImage = new(LoadWelcomeImage);

	private readonly IWelcomeTourServices _services;
	private readonly SettingsContext _context;
	private readonly Action<Func<AppSettings, AppSettings>> _onSettingsChanged;
	private readonly Func<bool> _isTourCompleted;
	private readonly DispatcherTimer _progressTimer;
	private readonly Border _header = new();
	private readonly ContentControl _pageHost = new();
	private readonly StackPanel _pageIndicators;
	private readonly StackPanel[] _pages;
	private readonly Button _backButton;
	private readonly Button _nextButton;
	private readonly TextBlock _startupFeedback;
	private readonly TextBlock _progressLabel;
	private AppSettings _settings;
	private ToggleSwitch _startupToggle;
	private int _currentPageIndex;
	private bool _startupChoiceSubmitted;
	private int _startupRevision;
	private bool _completed;
	private bool _cleanedUp;

	internal WelcomeTourWindow(IWelcomeTourServices services, AppSettings settings, SettingsContext context,
		Action<Func<AppSettings, AppSettings>> onSettingsChanged, Func<bool> isTourCompleted)
	{
		_services = services;
		_settings = settings;
		_context = context;
		_onSettingsChanged = onSettingsChanged;
		_isTourCompleted = isTourCompleted;
		_backButton = CreateTourButton("Back", false);
		_nextButton = CreateTourButton("Next", true);
		_startupToggle = new ToggleSwitch(true, _services.ToggleTheme) { VerticalAlignment = VerticalAlignment.Center };
		_startupFeedback = CreateStartupFeedback();
		_pageIndicators = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			VerticalAlignment = VerticalAlignment.Center
		};
		_pages = [CreateWelcomePage(), CreateWelcomePage(), CreateWelcomePage()];
		WelcomeWindow = new Window
		{
			Title = GlimbarLocalization.Translate("Welcome to Glimbar"),
			FlowDirection = (GlimbarLocalization.CurrentLanguage.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight),
			Width = 596.0,
			Height = 616.0,
			WindowStartupLocation = WindowStartupLocation.CenterScreen,
			ShowInTaskbar = true,
			FontFamily = services.BodyFontFamily,
			Icon = services.GetApplicationIcon()
		};
		_progressTimer = new DispatcherTimer
		{
			Interval = TimeSpan.FromMilliseconds(250L)
		};
		_progressLabel = services.CreateTextBlock("", services.AccentTextBrush, 13.5, FontWeights.SemiBold);
		_backButton.Click += OnBackClick;
		_nextButton.Click += OnNextClick;
		_progressTimer.Tick += OnTourProgressTick;
		DockPanel dockPanel = new DockPanel
		{
			Margin = new Thickness(32.0, 0.0, 32.0, 24.0),
			LastChildFill = false
		};
		DockPanel.SetDock(_pageIndicators, Dock.Left);
		DockPanel.SetDock(_nextButton, Dock.Right);
		DockPanel.SetDock(_backButton, Dock.Right);
		dockPanel.Children.Add(_pageIndicators);
		dockPanel.Children.Add(_nextButton);
		dockPanel.Children.Add(_backButton);
		_backButton.Margin = new Thickness(0.0, 0.0, 10.0, 0.0);
		DockPanel layout = new DockPanel();
		DockPanel.SetDock(_header, Dock.Top);
		DockPanel.SetDock(dockPanel, Dock.Bottom);
		DockPanel.SetDock(_startupFeedback, Dock.Bottom);
		_startupFeedback.Margin = new Thickness(32, 0, 32, 10);
		layout.Children.Add(_header);
		layout.Children.Add(dockPanel);
		layout.Children.Add(_startupFeedback);
		WheelScrollViewer pageScroller = new WheelScrollViewer
		{
			VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
			Content = _pageHost
		};
		layout.Children.Add(AddScrollFade(pageScroller));
		PopulateWelcomePages();
		_services.ConfigureDialogWindow(WelcomeWindow, layout, 16.0, false);
		WelcomeWindow.SourceInitialized += OnSourceInitialized;
		WelcomeWindow.PreviewKeyDown += OnWelcomeKeyDown;
		WelcomeWindow.Closed += OnWelcomeClosed;
		_progressTimer.Start();
	}

	internal Window WelcomeWindow { get; }

	internal bool IsVisible => WelcomeWindow.IsVisible;

	internal event Action<bool>? Closed;

	internal static BitmapImage? GetWelcomeImage() => WelcomeImage.Value;

	private static BitmapImage? LoadWelcomeImage()
	{
		try
		{
			using Stream? stream = typeof(WelcomeTourWindow).Assembly.GetManifestResourceStream("Glimbar.Assets.logo-128.png");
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
			return bitmapImage;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Logo: " + exception.Message);
			return null;
		}
	}

	private FrameworkElement AddScrollFade(ScrollViewer scrollViewer) => _services.AddScrollFade(scrollViewer);

	private void ApplySettings(Func<AppSettings, AppSettings> updateSettings)
	{
		_settings = updateSettings(_services.PushedSettings ?? _settings);
		_services.PushedSettings = _settings;
		_onSettingsChanged(updateSettings);
	}

	private void ChangeLanguage(string language)
	{
		ApplySettings(current => current with { Language = language });
		GlimbarLocalization.SetLanguage(language);
		// Keep the same tour and any pending startup request while replacing the translated controls.
		foreach (var page in _pages) page.Children.Clear();
		WelcomeWindow.Title = GlimbarLocalization.Translate("Welcome to Glimbar");
		WelcomeWindow.FlowDirection = GlimbarLocalization.CurrentLanguage.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
		_backButton.Content = GlimbarLocalization.Translate("Back");
		_startupFeedback.Text = GlimbarLocalization.Translate(StartupFailureMessage);
		_startupToggle.Toggled -= OnStartupToggled;
		_startupToggle = new ToggleSwitch(_startupToggle.IsOn, _services.ToggleTheme) { VerticalAlignment = VerticalAlignment.Center };
		PopulateWelcomePages();
		OnTourProgressTick(null, EventArgs.Empty);
	}

	private bool SetGamerOverlay(bool gamerOverlay)
	{
		ApplySettings(current => current with { GamerOverlay = gamerOverlay });
		return gamerOverlay;
	}

	private bool SetIslandVolume(bool enabled)
	{
		ApplySettings(current => current.WithIslandVolume(enabled));
		return enabled;
	}

	private bool SetClipboardEnabled(bool clipboardEnabled)
	{
		ApplySettings(current => current with { ClipboardEnabled = clipboardEnabled });
		return clipboardEnabled;
	}

	private void ShowPage(int pageIndex)
	{
		_currentPageIndex = pageIndex;
		_pageHost.Content = _pages[pageIndex];
		_pageIndicators.Children.Clear();
		for (int dotIndex = 0; dotIndex < _pages.Length; dotIndex++)
		{
			_pageIndicators.Children.Add(new Border
			{
				Width = ((dotIndex == pageIndex) ? 18 : 6),
				Height = 6.0,
				CornerRadius = new CornerRadius(3.0),
				Margin = new Thickness(0.0, 0.0, 6.0, 0.0),
				Background = ((dotIndex == pageIndex) ? _services.AccentBrush : _services.RowBorderBrush)
			});
		}
		_backButton.Visibility = ((pageIndex == 0) ? Visibility.Hidden : Visibility.Visible);
		_nextButton.Content = GlimbarLocalization.Translate((pageIndex == _pages.Length - 1) ? "Done" : "Next");
	}

	private void OnBackClick(object sender, RoutedEventArgs e)
	{
		ShowPage(Math.Max(0, _currentPageIndex - 1));
	}

	private void OnNextClick(object sender, RoutedEventArgs e)
	{
		if (_currentPageIndex == 1 && !_startupChoiceSubmitted)
		{
			_startupChoiceSubmitted = true;
			bool startWithWindows = _startupToggle.IsOn;
			int revision = ++_startupRevision;
			_startupFeedback.Visibility = Visibility.Collapsed;
			_services.QueueStartupChange(_context, startWithWindows, result =>
			{
				if (revision != _startupRevision || (result.Succeeded && result.Enabled == startWithWindows)) return;
				if (result.Enabled is bool actual) _startupToggle.SetChecked(actual, true);
				_startupChoiceSubmitted = result.Enabled.HasValue;
				_services.ShowStartupFailure(_startupFeedback);
			});
		}
		if (_currentPageIndex == _pages.Length - 1)
		{
			_completed = true;
			WelcomeWindow.Close();
		}
		else
		{
			ShowPage(_currentPageIndex + 1);
		}
	}

	private void OnStartupToggled(bool _)
	{
		_startupRevision++;
		_startupChoiceSubmitted = false;
		_startupFeedback.Visibility = Visibility.Collapsed;
	}

	private void OnTourProgressTick(object? _, EventArgs e)
	{
		if (_isTourCompleted())
		{
			_progressTimer.Stop();
			_progressLabel.Text = "✓ " + GlimbarLocalization.Translate("That's it. Move away and it tucks itself back in.");
		}
	}

	private void OnSourceInitialized(object? _, EventArgs e)
	{
		_services.ApplyProcessWindowIcons(WelcomeWindow);
	}

	private void OnWelcomeKeyDown(object sender, KeyEventArgs e)
	{
		if (e.Key == Key.Escape)
		{
			e.Handled = true;
			WelcomeWindow.Close();
		}
	}

	private void OnWelcomeClosed(object? _, EventArgs e)
	{
		Cleanup();
		Action<bool>? closed = Closed;
		Closed = null;
		closed?.Invoke(_completed);
	}

	private void Cleanup()
	{
		if (_cleanedUp)
		{
			return;
		}
		_cleanedUp = true;
		_progressTimer.Stop();
		_startupRevision++;
		_backButton.Click -= OnBackClick;
		_nextButton.Click -= OnNextClick;
		_progressTimer.Tick -= OnTourProgressTick;
		_startupToggle.Toggled -= OnStartupToggled;
		WelcomeWindow.SourceInitialized -= OnSourceInitialized;
		WelcomeWindow.PreviewKeyDown -= OnWelcomeKeyDown;
		WelcomeWindow.Closed -= OnWelcomeClosed;
	}

	private TextBlock CreateStartupFeedback()
	{
		var status = _services.CreateTextBlock(StartupFailureMessage, _services.AccentTextBrush, 12, FontWeights.SemiBold);
		status.Margin = new Thickness(0, 3, 0, 0);
		status.Visibility = Visibility.Collapsed;
		AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
		return status;
	}

	private void PopulateWelcomePages()
	{
		var settings = _settings;
		var context = _context;
		var introPage = _pages[0];
		var startupPage = _pages[1];
		var extrasPage = _pages[2];
		_header.Child = _services.CreateDraggableSettingsRow("Getting started");
		_progressLabel.Text = GlimbarLocalization.Translate("Hover over the island to open it. Move away to close it.");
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
		var languageRow = _services.CreateComboBoxRow("Language", "The island, its notices and its windows.",
			languages, settings.Language, ChangeLanguage);
		var introSection = _services.BuildSettingsSection(languageRow);
		introSection.Margin = new Thickness(0, 16, 0, 0);
		introPage.Children.Add(introSection);
		_progressLabel.Margin = new Thickness(0.0, 18.0, 0.0, 0.0);
		introPage.Children.Add(_progressLabel);
		TextBlock textBlock = CreateTourBody("Click the Glimbar icon next to the clock to open Settings.");
		textBlock.Margin = new Thickness(0.0, 18.0, 0.0, 0.0);
		introPage.Children.Add(textBlock);
		startupPage.Children.Add(CreateTourTitle("Start with Windows?"));
		startupPage.Children.Add(CreateTourBody("So the island is there every time you sign in. Without it, Glimbar closes when you restart and stays closed until you open it again."));
		var startupSection = _services.BuildSettingsSection(_services.CreateSettingRow("Start Glimbar when you sign in",
			"You can change this any time in Settings, General.", _startupToggle, true));
		startupSection.Margin = new Thickness(0.0, 18.0, 0.0, 0.0);
		startupPage.Children.Add(startupSection);
		extrasPage.Children.Add(CreateTourTitle("Optional extras"));
		extrasPage.Children.Add(CreateTourBody("Turn on what you want. Skip the rest; all of it is in Settings later."));
		var extrasSection = _services.BuildSettingsSection(
			_services.CreateToggleRow("Game strip", "In fullscreen games, a slim FPS, CPU, GPU and RAM strip instead of hiding. Set games to borderless or windowed fullscreen.",
				settings.GamerOverlay, SetGamerOverlay),
			_services.BuildFpsPermissionRow(context),
			_services.CreateToggleRow("Volume in the island", "Shows the volume level in the island and hides the Windows volume popup.",
				settings.IslandVolumeEnabled, SetIslandVolume),
			_services.CreateToggleRow("Clipboard history", "Save copied items on this PC for later. Sharing text with your phone is a separate option.",
				settings.ClipboardEnabled, SetClipboardEnabled));
		extrasSection.Margin = new Thickness(0.0, 16.0, 0.0, 0.0);
		extrasPage.Children.Add(extrasSection);
		_startupToggle.Toggled += OnStartupToggled;
		ShowPage(0);
	}

	private static StackPanel CreateWelcomePage() => new() { Margin = new Thickness(32, 8, 32, 0) };

	private TextBlock CreateTourTitle(string text)
	{
		TextBlock textBlock = _services.CreateTextBlock(text, _services.PrimaryTextBrush, 24.0, FontWeights.SemiBold);
		textBlock.Margin = new Thickness(0.0, 0.0, 0.0, 8.0);
		return textBlock;
	}

	private TextBlock CreateTourBody(string text)
	{
		TextBlock textBlock = _services.CreateTextBlock(text, _services.SecondaryTextBrush, 13.5);
		textBlock.LineHeight = 20.0;
		return textBlock;
	}

	private Button CreateTourButton(string text, bool isPrimary)
	{
		Button button = _services.CreateTextButton(text);
		button.Padding = new Thickness(22.0, 8.0, 22.0, 8.0);
		button.FontSize = 13.0;
		if (isPrimary)
		{
			button.Background = _services.AccentBrush;
			button.Foreground = _services.OnAccentTextBrush;
			button.FontWeight = FontWeights.SemiBold;
			button.Template = _services.CreateTourButtonTemplate();
		}
		return button;
	}
}
