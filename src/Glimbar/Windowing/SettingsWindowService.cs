using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Interop;
using Glimbar.Rendering;
using Glimbar.Scene;
using Brush = System.Windows.Media.Brush;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService : IDisposable
{
	private readonly UiThreadService _uiThreadService;
	private readonly ThemeService _themeService;
	private readonly WindowIconService _windowIconService;
	private readonly WindowChromeService _windowChromeService;
	private readonly WindowControlFactory _windowControlFactory;
	private readonly MessageDialogService _messageDialogService;
	private readonly TrayMenuService _trayMenuService;
	private readonly ApplicationPickerService _applicationPickerService;
	private readonly InstalledAppService _installedAppService;
	private readonly RunningAppService _runningAppService;
	private readonly WindowRenderingService _windowRenderingService;
	private readonly IWidgetPlacementService _widgetPlacementService;

	private readonly TimeSpan _buttonTextResetInterval = TimeSpan.FromSeconds(2L);
	private Grid? _lyricStyleRow;
	private Grid? _powerPlanRow;
	private Grid? _lockDesktopWidgetsRow;
	private AppSettings? _pushedSettings;
	private (AppSettings, SettingsContext, Action<Func<AppSettings, AppSettings>>)? _settingsContextSnapshot;
	private Window? _settingsWindow;
	private ContentControl? _settingsContentHost;
	private (double Scale, bool RightToLeft, Color Surface, bool Glass) _settingsAppearanceKey;
	private bool _isRecreatingSettingsWindow;
	private (string Page, double Offset)? _pendingScrollRestore;
	private bool _isRestoringScroll;
	private Window? _previousSettingsWindow;
	private string? _settingsPageId;
	private ScrollViewer? _settingsScrollViewer;
	private int _latestSettingsVersion;
	private int _committedSettingsVersion;
	internal bool SkipSettingsPreload;
	public event Action? WindowReleased;

	private readonly TimeSpan _settingsCloseDelay = TimeSpan.FromSeconds(60L);
	private readonly TimeSpan _settingsPreloadCloseDelay = TimeSpan.FromSeconds(5L);
	private DispatcherTimer? _settingsCloseTimer;
	private Task _settingsTaskQueue = Task.CompletedTask;
	private readonly HttpClient _httpClient = new HttpClient
	{
		Timeout = TimeSpan.FromSeconds(3L)
	};
	private readonly bool _testSettingsHandback = Environment.GetEnvironmentVariable("GLIMBAR_TEST_SETTINGS_HANDBACK") == "always";
	private readonly List<WeakReference<ToggleSwitch>> _screenshotHideToggles = new();
	private readonly List<WeakReference<ToggleSwitch>> _glassCaptureToggles = new();
	private readonly (string Key, string Label)[] _appRuleScopeOptions = new (string, string)[3]
	{
		("all", "Every app"),
		("only", "Only these apps"),
		("except", "All but these apps")
	};
	private readonly (string Key, string Label)[] _appBehaviourOptions;

	private int _renderedSettingsVersion;
	private readonly List<(int Number, Action Done)> _deferredVersionActions = new();
	private readonly List<(string? Page, Action Commit)> _pendingLayoutActions = new();
	private readonly TimeSpan _layoutActionTimerInterval = TimeSpan.FromSeconds(4L);
	private readonly List<(string Page, string Title, string Description, FrameworkElement Row)> _settingsSearchEntries = new();
	private string? _settingsSearchPageId;
	private Action? _currentPageRebuildAction;
	private readonly string[] _tickerPresets = new string[12]
	{
		"AAPL",
		"MSFT",
		"NVDA",
		"TSLA",
		"GOOGL",
		"AMZN",
		"BTC",
		"ETH",
		"SOL",
		"EURUSD",
		"GBPUSD",
		"^GSPC"
	};
	private string _wallpaperStatusText = "";
	private readonly TimeSpan _wallpaperRefreshInterval = TimeSpan.FromSeconds(1L);
	private ToggleSwitch? _liveWallpaperToggle;
	private Action? _widgetPreviewRefreshAction;
	private readonly ChoiceProgressAnimator _choiceProgressAnimator = new();
	internal (string Page, string Section)? PendingSettingsTarget { get; set; }

	internal SettingsWindowService(UiThreadService uiThreadService, ThemeService themeService, WindowIconService windowIconService,
		WindowChromeService windowChromeService, WindowControlFactory windowControlFactory, MessageDialogService messageDialogService,
		TrayMenuService trayMenuService, ApplicationPickerService applicationPickerService, InstalledAppService installedAppService,
		RunningAppService runningAppService, WindowRenderingService windowRenderingService, IWidgetPlacementService widgetPlacementService)
	{
		_uiThreadService = uiThreadService;
		_themeService = themeService;
		_windowIconService = windowIconService;
		_windowChromeService = windowChromeService;
		_windowControlFactory = windowControlFactory;
		_messageDialogService = messageDialogService;
		_trayMenuService = trayMenuService;
		_applicationPickerService = applicationPickerService;
		_installedAppService = installedAppService;
		_runningAppService = runningAppService;
		_windowRenderingService = windowRenderingService;
		_widgetPlacementService = widgetPlacementService;
		_appBehaviourOptions = new (string, string)[4]
		{
			("Normal", GetBehaviourLabel(AppBehaviour.Normal)),
			("Slim", GetBehaviourLabel(AppBehaviour.Slim)),
			("Game", GetBehaviourLabel(AppBehaviour.Game)),
			("Hide", GetBehaviourLabel(AppBehaviour.Hide))
		};
		_windowRenderingService.RecoveryRequested += RecoverSettingsWindowAfterRenderingFailure;
	}

	internal AppSettings? PushedSettings
	{
		get => _pushedSettings;
		set => _pushedSettings = value;
	}

	internal Window? SettingsWindow => _settingsWindow;

	internal AppSettings GetWidgetMenuSettings() => _settingsContextSnapshot?.Item1 ?? _pushedSettings ?? new AppSettings();

	private Brush _windowSurfaceBrush => _themeService.WindowSurfaceBrush;
	private Brush _glassBackgroundBrush => _themeService.GlassBackgroundBrush;
	private bool _glassEnabled => _themeService.GlassEnabled;
	private bool _showGarland => _themeService.ShowGarland;
	private Brush _rowHoverBackgroundBrush => _themeService.RowHoverBackgroundBrush;
	private Brush _controlBorderBrush => _themeService.ControlBorderBrush;
	internal Brush ControlBorderBrush => _themeService.ControlBorderBrush;
	private Brush _rowSelectedBackgroundBrush => _themeService.RowSelectedBackgroundBrush;
	private Brush _rowSubtleBackgroundBrush => _themeService.RowSubtleBackgroundBrush;
	private Brush _rowBorderBrush => _themeService.RowBorderBrush;
	private Brush _primaryTextBrush => _themeService.PrimaryTextBrush;
	private Brush _secondaryTextBrush => _themeService.SecondaryTextBrush;
	private Brush _accentBrush => _themeService.AccentBrush;
	private Brush _onAccentTextBrush => _themeService.OnAccentTextBrush;
	private Brush _toggleOnTrackBrush => _themeService.ToggleOnTrackBrush;
	private Brush _toggleOnTextBrush => _themeService.ToggleOnTextBrush;
	private Brush _accentTextBrush => _themeService.AccentTextBrush;
	private Color _themeForegroundColor => _themeService.ThemeForegroundColor;
	private Color _themeBackgroundColor => _themeService.ThemeBackgroundColor;
	private Brush _themeForegroundBrush => _themeService.ThemeForegroundBrush;
	private Brush _themeBackgroundBrush => _themeService.ThemeBackgroundBrush;
	private Brush _mutedTextBrush => _themeService.MutedTextBrush;
	private Brush _highlightBrush => _themeService.HighlightBrush;
	private FontFamily _bodyFontFamily => _themeService.BodyFontFamily;
	private FontFamily _monoFontFamily => _themeService.MonoFontFamily;
	private bool _lightSurface => _themeService.LightSurface;
	private double _uiScale => _themeService.UiScale;
	private ChromaFinish? _chromaFinish => _themeService.ChromaFinish;

	private void ApplyThemeSettings(AppSettings settings) => _themeService.ApplyThemeSettings(settings);
	private Color GetSurfaceColor() => _themeService.GetSurfaceColor();
	private Color ResolveThemeColor(string theme, string colorKey, string? customAccent = null) =>
		_themeService.ResolveThemeColor(theme, colorKey, customAccent);
	private void ApplyWindowThemeResources(Window window) => _themeService.ApplyWindowThemeResources(window);
	private void ApplyTextContextMenu(TextBox textBox) => _themeService.ApplyTextContextMenu(textBox);
	private void ApplyPasswordContextMenu(PasswordBox passwordBox) => _themeService.ApplyPasswordContextMenu(passwordBox);
	private ControlTemplate CreateTextBoxTemplate(double cornerRadius) => _themeService.CreateTextBoxTemplate(cornerRadius);
	private ControlTemplate CreatePasswordBoxTemplate(double cornerRadius) => _themeService.CreatePasswordBoxTemplate(cornerRadius);
	private ControlTemplate CreateTourButtonTemplate() => _themeService.CreateTourButtonTemplate();
	private ControlTemplate CreateCardButtonTemplate() => _themeService.CreateCardButtonTemplate();
	private ControlTemplate CreateCompactButtonTemplate() => _themeService.CreateCompactButtonTemplate();
	private ControlTemplate CreateCloseButtonTemplate() => _themeService.CreateCloseButtonTemplate();
	private ControlTemplate CreateColorSwatchTemplate() => _themeService.CreateColorSwatchTemplate();
	private ControlTemplate CreateOptionButtonTemplate() => _themeService.CreateOptionButtonTemplate();
	private ControlTemplate CreateComboBoxItemTemplate() => _themeService.CreateComboBoxItemTemplate();
	private ControlTemplate CreateComboBoxTemplate() => _themeService.CreateComboBoxTemplate();
	private Style CreateScrollBarStyle() => _themeService.CreateScrollBarStyle();
	private Style CreateListBoxItemStyle() => _themeService.CreateListBoxItemStyle();

	private Dispatcher GetUiDispatcher() => _uiThreadService.GetDispatcher();
	private void RunOnDispatcherAsync<T>(Dispatcher dispatcher, Func<T> work, Action<T> onCompleted, string errorPrefix, Action? failed = null) =>
		_uiThreadService.RunOnDispatcherAsync(dispatcher, work, onCompleted, errorPrefix, failed);
	private void RunOnDedicatedThread<T>(Dispatcher dispatcher, Func<T> work, Action<T> onCompleted, string errorPrefix, Action? failed = null) =>
		_uiThreadService.RunOnDedicatedThread(dispatcher, work, onCompleted, errorPrefix, failed);
	private void ActivateWindow(Window window) => UiThreadService.ActivateWindow(window);

	private void TryDragWindow(Window window) => _windowChromeService.TryDragWindow(window);
	private bool UseNativeWindowFrame() => _windowChromeService.UseNativeWindowFrame();
	private void ConfigureDialogWindow(Window window, FrameworkElement content, double radius, bool resizable,
		bool useLiquidGlass = false, bool useCustomCorners = false, bool transparentSurface = false) =>
		_windowChromeService.ConfigureDialogWindow(window, content, radius, resizable, useLiquidGlass, useCustomCorners, transparentSurface);
	private FrameworkElement AddScrollFade(ScrollViewer scrollViewer, double fadeHeight = 22.0) =>
		_windowChromeService.AddScrollFade(scrollViewer, fadeHeight);
	private void ApplyProcessWindowIcons(Window window) => _windowIconService.ApplyProcessWindowIcons(window);
	private ImageSource? GetApplicationIcon() => _windowIconService.GetApplicationIcon();
	private FrameworkElement CreateGlimbarIconMask(GlimbarIcon icon, double size = 17.0, bool filled = false) =>
		_windowIconService.CreateGlimbarIconMask(icon, size, filled);
	private ImageSource RenderGlimbarIcon(GlimbarIcon icon, double size, bool filled = false) =>
		_windowIconService.RenderGlimbarIcon(icon, size, filled);
	private GlimbarIcon MapIconNameToGlimbarIcon(string iconName) => _windowIconService.MapIconNameToGlimbarIcon(iconName);

	private Button CreateTextButton(string text, Action onClick) => _windowControlFactory.CreateTextButton(text, onClick);
	private Button CreateTextButton(string text) => _windowControlFactory.CreateTextButton(text);
	private static Trigger WhenTrue(DependencyProperty property, Setter setter) => ThemeService.WhenTrue(property, setter);
	private void ShowTemporaryButtonText(Button button, string originalText, string temporaryText)
	{
		button.Content = temporaryText;
		if (button.Tag is not DispatcherTimer resetTimer)
		{
			resetTimer = new DispatcherTimer { Interval = _buttonTextResetInterval };
			resetTimer.Tick += (_, _) =>
			{
				StopFeedbackTimer(resetTimer);
				button.Content = GlimbarLocalization.Translate(originalText);
			};
			button.Tag = resetTimer;
		}
		resetTimer.Stop();
		StartFeedbackTimer(resetTimer);
	}
	private Border CreateCloseButton(string toolTip, Action onClick, bool visible = false) =>
		_windowControlFactory.CreateCloseButton(toolTip, onClick, visible);
	private Button CreateTagButton(string text, Action onClick) => _windowControlFactory.CreateTagButton(text, onClick);
	private TextBlock CreateTextBlock(string text, Brush brush, double fontSize, FontWeight? fontWeight = null) =>
		_windowControlFactory.CreateTextBlock(text, brush, fontSize, fontWeight);
	private TextBox CreateTextBox(string text, double width = 200.0) => _windowControlFactory.CreateTextBox(text, width);
	private ComboBox CreateOptionComboBox(double width) => _windowControlFactory.CreateOptionComboBox(width);
	private ComboBox CreateOptionComboBox(IReadOnlyList<(string Key, string Label)> options, string selected, double width) =>
		_windowControlFactory.CreateOptionComboBox(options, selected, width);
	private string GetComboBoxValue(ComboBox comboBox) => _windowControlFactory.GetComboBoxValue(comboBox);
	private void SelectComboBoxValue(ComboBox comboBox, string value) => _windowControlFactory.SelectComboBoxValue(comboBox, value);
	private FrameworkElement CreateGlimbarIconShape(GlimbarIcon icon, double size, Brush brush, bool filled = false) =>
		_windowControlFactory.CreateGlimbarIconShape(icon, size, brush, filled);
	private Grid CreateAccountAvatarHost(string userName) => _windowControlFactory.CreateAccountAvatarHost(userName);
	private ImageSource? LoadWindowsAccountPicture() => _windowControlFactory.LoadWindowsAccountPicture();
	private ScrollViewer WrapInWheelScrollViewer(FrameworkElement content) => _windowControlFactory.WrapInWheelScrollViewer(content);

	private bool ShowBlockingMessageDialog(string title, string message, string primaryText, string secondaryText, bool activate = false) =>
		_messageDialogService.ShowBlockingMessageDialog(title, message, primaryText, secondaryText, activate);
	private void ShowInformationDialog(AppSettings settings, string title, string message) =>
		_messageDialogService.ShowInformationDialog(settings, title, message);

	private void ShowSettingsMenu(FrameworkElement opener, IReadOnlyList<TrayMenuItem> items, Action<int> onCommand) =>
		_trayMenuService.ShowSettingsMenu(_settingsContextSnapshot?.Item1 ?? _pushedSettings ?? new AppSettings(), opener, items, onCommand);

	private void RecoverSettingsWindowAfterRenderingFailure()
	{
		Window? failedWindow = _settingsWindow;
		// Rendering errors can arrive after Close or from another window on this dispatcher.
		bool reopen = failedWindow is { IsVisible: true };
		if (failedWindow != null)
		{
			_settingsWindow = null;
			_settingsContentHost = null;
			_settingsAppearanceKey = default;
			_previousSettingsWindow = null;
			try
			{
				CloseSettingsWindowShell(failedWindow);
			}
			catch (InvalidOperationException exception)
			{
				AppLogger.Log("Settings: the window that did not draw would not close: " + exception.Message);
			}
			if (!reopen)
				ReleaseSettingsContent();
		}
		if (reopen && _settingsContextSnapshot is { } snapshot)
		{
			var (settings, context, update) = snapshot;
			BuildAndShowSettingsWindow(settings, context, update);
		}
	}

	public void Dispose()
	{
		_windowRenderingService.RecoveryRequested -= RecoverSettingsWindowAfterRenderingFailure;
		DispatcherTimer? closeTimer = _settingsCloseTimer;
		_settingsCloseTimer = null;
		if (closeTimer is not null)
		{
			if (closeTimer.Dispatcher.CheckAccess())
			{
				closeTimer.Stop();
			}
			else
			{
				try
				{
					closeTimer.Dispatcher.BeginInvoke(DispatcherPriority.Send, (Action)closeTimer.Stop);
				}
				catch (InvalidOperationException)
				{
					// The settings dispatcher is already shutting down.
				}
			}
		}
		_httpClient.Dispose();
	}
}
