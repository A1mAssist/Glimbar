using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Configuration;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Interop;
using Glimbar.Rendering;
using Glimbar.Scene;
using Brush = System.Windows.Media.Brush;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	internal static bool IsCalculatorOpen => _calculatorService.IsOpen;

	internal static void ShowCalculatorEditor(AppSettings settings, string expression,
		Func<string, string, double?> convertCurrency, Action<string, string> onSave) =>
		_calculatorService.Show(settings, expression, convertCurrency, onSave);

	private static Window? _textInputDialog;
	private static Window? _appSlotPickerWindow;
	private static IReadOnlyList<InstalledApp>? _installedApps;
	private static readonly Dictionary<string, ImageSource?> _installedAppIconCache = new(StringComparer.OrdinalIgnoreCase);
	private static Window? _messageDialogWindow;
	private static readonly CalculatorService _calculatorService = new(new HostCalculatorServices());
	private static readonly WidgetWindowManager _widgetWindowManager = new(new HostWidgetWindowServices());
	internal static Action<string, (double X, double Y)?>? WidgetPositionChanged
	{
		get => _widgetWindowManager.WidgetPositionChanged;
		set => _widgetWindowManager.WidgetPositionChanged = value;
	}
	internal static Action? WidgetVisibilityChanged
	{
		get => _widgetWindowManager.WidgetVisibilityChanged;
		set => _widgetWindowManager.WidgetVisibilityChanged = value;
	}
	public static bool UseWpfTopmostForWidgets
	{
		get => _widgetWindowManager.UseWpfTopmostForWidgets;
		set => _widgetWindowManager.UseWpfTopmostForWidgets = value;
	}
	internal static bool WidgetsLocked
	{
		get => _widgetWindowManager.WidgetsLocked;
		set => _widgetWindowManager.WidgetsLocked = value;
	}
	internal static string ClockStyle
	{
		get => _widgetWindowManager.ClockStyle;
		set => _widgetWindowManager.ClockStyle = value;
	}
	public static string DayClockColor { get; set; } = "white";
	public static string DayClockStyle { get; set; } = "classic";

	private static readonly PopupService _popupService = new(new HostPopupServices());
	private static readonly Duration _hoverFadeInDuration = TimeSpan.FromMilliseconds(110L);
	private static readonly Duration _hoverFadeOutDuration = TimeSpan.FromMilliseconds(170L);

	private static Window? _multilineEditorWindow;
	private static readonly TimeSpan _textEditorDebounceInterval = TimeSpan.FromMilliseconds(600L);
	private static Window? _reminderEditorWindow;

	private static readonly Dictionary<string, ImageSource?> _processIconCache = new(StringComparer.OrdinalIgnoreCase);
	private static IReadOnlyList<RunningApp>? _runningAppsCache;
	private static readonly HashSet<string> _excludedProcessNames = new(StringComparer.OrdinalIgnoreCase)
	{
		"applicationframehost",
		"textinputhost",
		"shellexperiencehost",
		"startmenuexperiencehost",
		"searchhost",
		"searchapp",
		"lockapp",
		"shellhost"
	};
	private static readonly TimeSpan _buttonTextResetInterval = TimeSpan.FromSeconds(2L);

	private static Brush _windowSurfaceBrush = CreateRgbBrush(28, 28, 30);
	private static Brush _glassBackgroundBrush = CreateArgbBrush(20, 20, 24, 153);
	private static bool _glassEnabled;
	internal static bool ShowGarland { get; private set; }
	private static Brush _rowHoverBackgroundBrush = CreateArgbBrush(239, 237, 232, 18);
	private static Brush _controlBorderBrush = CreateArgbBrush(239, 237, 232, 38);
	private static Grid? _lyricStyleRow;
	private static Grid? _powerPlanRow;
	private static Grid? _lockDesktopWidgetsRow;
	private static Brush _rowSelectedBackgroundBrush = CreateArgbBrush(239, 237, 232, 26);
	private static Brush _rowSubtleBackgroundBrush = CreateArgbBrush(239, 237, 232, 8);
	private static Brush _rowBorderBrush = CreateArgbBrush(239, 237, 232, 38);
	private static Brush _primaryTextBrush = CreateRgbBrush(239, 237, 232);
	private static Brush _secondaryTextBrush = CreateRgbBrush(185, 182, 174);
	internal static Brush _accentBrush = CreateRgbBrush(10, 132, byte.MaxValue);
	private static Brush _onAccentTextBrush = Brushes.White;
	private static Brush _toggleOnTrackBrush = CreateRgbBrush(59, 157, byte.MaxValue);
	private static Brush _toggleOnTextBrush = Brushes.Black;
	private static Brush _accentTextBrush = CreateRgbBrush(10, 132, byte.MaxValue);
	private static ImageSource? _appIcon;

	private static AppSettings? _pushedSettings;
	private static readonly UiThreadService _uiThreadService = new(IsWpfRenderingError, FallbackToSoftwareRendering);
	private static (AppSettings, SettingsContext, Action<Func<AppSettings, AppSettings>>)? _settingsContextSnapshot;
	private static Window? _settingsWindow;
	private static ContentControl? _settingsContentHost;
	private static (double Scale, bool RightToLeft, Color Surface, bool Glass) _settingsAppearanceKey;
	private static bool _isRecreatingSettingsWindow;
	private static (string Page, double Offset)? _pendingScrollRestore;
	private static bool _isRestoringScroll;
	private static Window? _previousSettingsWindow;
	private static string? _settingsPageId;
	private static ScrollViewer? _settingsScrollViewer;
	private static int _latestSettingsVersion;
	private static int _committedSettingsVersion;
	internal static volatile bool SkipSettingsPreload;
	public static event Action? WindowReleased;

	private static readonly TimeSpan _settingsCloseDelay = TimeSpan.FromSeconds(60L);
	private static readonly TimeSpan _settingsPreloadCloseDelay = TimeSpan.FromSeconds(5L);
	private static DispatcherTimer? _settingsCloseTimer;
	private static Task _settingsTaskQueue = Task.CompletedTask;
	private static readonly HttpClient _httpClient = new HttpClient
	{
		Timeout = TimeSpan.FromSeconds(3L)
	};
	private static bool _softwareRenderingFallback;
	private static readonly bool _testSettingsNotDrawn = Environment.GetEnvironmentVariable("GLIMBAR_TEST_SETTINGS_NOT_DRAWN") == "1";

	private static Color _themeForegroundColor = Color.FromRgb(239, 237, 232);
	private static Color _themeBackgroundColor = Color.FromRgb(12, 12, 14);
	private static Brush _themeForegroundBrush = CreateRgbBrush(239, 237, 232);
	private static Brush _themeBackgroundBrush = CreateRgbBrush(12, 12, 14);
	private static Brush _mutedTextBrush = CreateRgbBrush(125, 123, 118);
	private static Brush _highlightBrush = CreateRgbBrush(10, 132, byte.MaxValue);
	private static readonly FontFamily _bodyFontFamily = CreateFontFamily("Sora", "Segoe UI Variable Text, Segoe UI");
	private static readonly FontFamily _monoFontFamily = CreateFontFamily("IBM Plex Mono", "Consolas");
	private static bool _lightSurface;
	private static readonly Dictionary<(GlimbarIcon, bool, int), ImageSource> _iconImageCache = new();

	private static readonly (string Key, string Label)[] _appRuleScopeOptions = new (string, string)[3]
	{
		("all", "Every app"),
		("only", "Only these apps"),
		("except", "All but these apps")
	};
	private static readonly bool _testSettingsHandback = Environment.GetEnvironmentVariable("GLIMBAR_TEST_SETTINGS_HANDBACK") == "always";
	private static readonly List<WeakReference<ToggleSwitch>> _screenshotHideToggles = new();
	private static readonly List<WeakReference<ToggleSwitch>> _glassCaptureToggles = new();
	private static readonly (string Key, string Label)[] _appBehaviourOptions = new (string, string)[4]
	{
		("Normal", GetBehaviourLabel(AppBehaviour.Normal)),
		("Slim", GetBehaviourLabel(AppBehaviour.Slim)),
		("Game", GetBehaviourLabel(AppBehaviour.Game)),
		("Hide", GetBehaviourLabel(AppBehaviour.Hide))
	};

	private static int _renderedSettingsVersion;
	private static readonly List<(int Number, Action Done)> _deferredVersionActions = new();
	private static readonly List<(string? Page, Action Commit)> _pendingLayoutActions = new();
	private static readonly TimeSpan _layoutActionTimerInterval = TimeSpan.FromSeconds(4L);

	private static readonly List<(string Page, string Title, string Description, FrameworkElement Row)> _settingsSearchEntries = new();
	private static string? _settingsSearchPageId;
	private static readonly bool _testSlowDrawing = Environment.GetEnvironmentVariable("GLIMBAR_TEST_SLOW_DRAWING") == "1";
	private static int _hoverStreak;
	private static Action? _currentPageRebuildAction;

	private static readonly string[] _tickerPresets = new string[12]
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

	private static string _wallpaperStatusText = "";
	private static readonly TimeSpan _wallpaperRefreshInterval = TimeSpan.FromSeconds(1L);
	private static ToggleSwitch? _liveWallpaperToggle;
	private static Action? _widgetPreviewRefreshAction;

	private static IReadOnlyList<SettingsPage>? _settingsPages;
	private static Window? _singleLineEditorWindow;
	private static readonly TimeSpan _singleLineEditorDebounceInterval = TimeSpan.FromMilliseconds(600L);
	private static Window? _todoEditorWindow;
	private static readonly WelcomeTourService _welcomeTourService = new(new HostWelcomeTourServices());

	private static double _uiScale = 1.0;
	private static ChromaFinish? _chromaFinish;
	private static bool _loadedClassHandlerRegistered;

	public static (string Page, string Section)? PendingSettingsTarget { get; set; }

	private sealed class HostCalculatorServices : ICalculatorServices
	{
		public Dispatcher GetUiDispatcher() => IslandWindowHost.GetUiDispatcher();
		public void ApplyThemeSettings(AppSettings settings) => IslandWindowHost.ApplyThemeSettings(settings);
		public Brush PrimaryTextBrush => _primaryTextBrush;
		public Brush SecondaryTextBrush => _secondaryTextBrush;
		public FontFamily BodyFontFamily => _bodyFontFamily;
		public ImageSource? GetApplicationIcon() => IslandWindowHost.GetApplicationIcon();
		public TextBox CreateTextBox(string text, double width) => IslandWindowHost.CreateTextBox(text, width);
		public void ConfigureDialogWindow(Window window, FrameworkElement content, double radius, bool resizable, bool useLiquidGlass) =>
			IslandWindowHost.ConfigureDialogWindow(window, content, radius, resizable, useLiquidGlass);
		public void ActivateWindow(Window window) => IslandWindowHost.ActivateWindow(window);
		public void TryDragWindow(Window window) => IslandWindowHost.TryDragWindow(window);
		public void ApplyProcessWindowIcons(Window window) => IslandWindowHost.ApplyProcessWindowIcons(window);
	}

	public static void ShowTourOverlay(AppSettings settings, IReadOnlyList<TourStep> steps, Glimbar.Shell.Taskbar.TaskbarScene? taskbarScene, Action onFinished) => _welcomeTourService.ShowTourOverlay(settings, steps, taskbarScene, onFinished);

	public static void ShowWelcomeTour(AppSettings settings, SettingsContext context, Action<Func<AppSettings, AppSettings>> applySettings, Func<bool> isTourCompleted, Action<bool> onFinished) => _welcomeTourService.ShowWelcomeTour(settings, context, applySettings, isTourCompleted, onFinished);

	private sealed class HostWelcomeTourServices : IWelcomeTourServices
	{
		public Dispatcher UiDispatcher => GetUiDispatcher();
		public AppSettings? PushedSettings { get => _pushedSettings; set => _pushedSettings = value; }
		public FontFamily BodyFontFamily => _bodyFontFamily;
		public ImageSource? GetApplicationIcon() => IslandWindowHost.GetApplicationIcon();
		public Brush AccentBrush => _accentBrush;
		public Brush OnAccentTextBrush => _onAccentTextBrush;
		public Brush ToggleOnTrackBrush => _toggleOnTrackBrush;
		public Brush ToggleOnTextBrush => _toggleOnTextBrush;
		public Brush AccentTextBrush => _accentTextBrush;
		public Brush PrimaryTextBrush => _primaryTextBrush;
		public Brush SecondaryTextBrush => _secondaryTextBrush;
		public Brush RowBorderBrush => _rowBorderBrush;
		public void ApplyThemeSettings(AppSettings settings) => IslandWindowHost.ApplyThemeSettings(settings);
		public void ActivateWindow(Window window) => IslandWindowHost.ActivateWindow(window);
		public UIElement CreateDraggableSettingsRow(string title) => IslandWindowHost.CreateDraggableSettingsRow(title);
		public TextBlock CreateTextBlock(string text, Brush brush, double fontSize, FontWeight? fontWeight = null) =>
			IslandWindowHost.CreateTextBlock(text, brush, fontSize, fontWeight);
		public Button CreateTextButton(string text) => IslandWindowHost.CreateTextButton(text);
		public ControlTemplate CreateTourButtonTemplate() => IslandWindowHost.CreateTourButtonTemplate();
		public Border BuildSettingsSection(params UIElement[] rows) => IslandWindowHost.BuildSettingsSection(rows);
		public Grid CreateComboBoxRow(string title, string description, IReadOnlyList<(string Key, string Label)> options, string selectedKey, Action<string> onChanged) =>
			IslandWindowHost.BuildComboBoxRow(new SettingText(title, description), options, selectedKey, onChanged);
		public Grid CreateSettingRow(string title, string description, UIElement control, bool enabled = true, TextBlock? feedback = null, TextBlock? optionHelp = null) =>
			IslandWindowHost.BuildSettingRow(title, description, control, enabled, feedback, optionHelp);
		public Grid CreateToggleRow(string title, string description, bool initialValue, Func<bool, bool> onToggle, bool enabled = true) =>
			IslandWindowHost.BuildToggleRow(new SettingText(title, description), initialValue, onToggle, enabled);
		public Grid BuildFpsPermissionRow(SettingsContext context) => IslandWindowHost.BuildFpsPermissionRow(context);
		public FrameworkElement AddScrollFade(ScrollViewer scrollViewer, double fadeHeight = 22.0) => IslandWindowHost.AddScrollFade(scrollViewer, fadeHeight);
		public void ConfigureDialogWindow(Window window, FrameworkElement content, double radius, bool resizable,
			bool useLiquidGlass = false, bool useCustomCorners = false, bool transparentSurface = false) =>
			IslandWindowHost.ConfigureDialogWindow(window, content, radius, resizable, useLiquidGlass, useCustomCorners, transparentSurface);
		public void ApplyProcessWindowIcons(Window window) => IslandWindowHost.ApplyProcessWindowIcons(window);
		public void QueueStartupChange(SettingsContext context, bool enabled, Action<StartupChangeResult> completed) =>
			IslandWindowHost.QueueStartupChange(context, enabled, completed);
		public void ShowStartupFailure(TextBlock status) => IslandWindowHost.ShowStartupFailure(status);
	}

	internal static PopupService PopupWindows => _popupService;

	internal static void ShowIconFlyout(AppSettings settings, IconFlyoutKind kind, IReadOnlyList<FlyoutIcon> icons, double scale, (int Left, int Top, int Right, int Bottom) bar, (int Left, int Top, int Right, int Bottom) opener, nint ownerHwnd, OpenTiming openTiming, Action<FlyoutPress> onPress, Action onClosed, Action<FlyoutDragEvent>? onDrag = null, Action<FlyoutHover>? onHover = null) =>
		_popupService.ShowIconFlyout(settings, kind, icons, scale, bar, opener, ownerHwnd, openTiming, onPress, onClosed, onDrag, onHover);

	internal static void UpdateIconFlyout(IconFlyoutKind kind, IReadOnlyList<FlyoutIcon> icons) =>
		_popupService.UpdateIconFlyout(kind, icons);

	internal static void ArmTrayIconMenuGuard(int processId) => _popupService.ArmTrayIconMenuGuard(processId);

	internal static void DisarmTrayIconMenuGuard() => _popupService.DisarmTrayIconMenuGuard();

	internal static void CloseIconFlyout() => _popupService.CloseIconFlyout();

	public static void SyncDesktopWidgets(IReadOnlyList<DesktopWidget> widgets,
		Action<DesktopWidget> onMenuAction, Action<string> onMenuOpen, Action<string, Hit> onHit,
		Action<string, int> onScroll, Action<string, int> onCtrlScroll, Action<string, ResizeDrag> onResize,
		Action<string> onRemove, Action<string> onSettings, Action<bool> onLockChanged,
		Action<string> onResetSize, Action<string> onArrange) =>
		_widgetWindowManager.SyncDesktopWidgets(widgets, onMenuAction, onMenuOpen, onHit, onScroll,
			onCtrlScroll, onResize, onRemove, onSettings, onLockChanged, onResetSize, onArrange);

	public static bool TryGetTileOrigin(string tile, out (int X, int Y) origin) =>
		_widgetWindowManager.TryGetTileOrigin(tile, out origin);

	internal static bool IsTileVisible(string tile, ReadOnlySpan<NativeRect> fullscreenScreens) =>
		_widgetWindowManager.IsTileVisible(tile, fullscreenScreens);

	public static bool TryGetTileBounds(string tile, out NativeRect bounds) =>
		_widgetWindowManager.TryGetTileBounds(tile, out bounds);

	public static bool IsOwnedTileWindow(nint hWnd) => _widgetWindowManager.IsOwnedTileWindow(hWnd);

	public static List<(string Tile, nint Window, NativeRect Rect)> GetVisibleTileWindows() =>
		_widgetWindowManager.GetVisibleTileWindows();

	public static void PublishTilePicture(string tile, TilePicture picture) =>
		_widgetWindowManager.PublishTilePicture(tile, picture);

	public static void BeginWidgetDrag(string tile, TilePicture picture, NativeRect startBounds, Action<double, double> onDrop) =>
		_widgetWindowManager.BeginWidgetDrag(tile, picture, startBounds, onDrop);

	public static void SetWidgetsHidden(bool hidden) => _widgetWindowManager.SetWidgetsHidden(hidden);

	public static void RefreshWidgetTopmost() => _widgetWindowManager.RefreshWidgetTopmost();

	internal static bool IsWindowHitTestable(nint hWnd) => _widgetWindowManager.IsWindowHitTestable(hWnd);

	internal static double GetSystemDpiScaleValue() => _widgetWindowManager.GetSystemDpiScaleValue();

	internal static double GetMonitorDpiScale(nint monitor) => _widgetWindowManager.GetMonitorDpiScale(monitor);

	public static double GetDpiScaleInverse() => _widgetWindowManager.GetDpiScaleInverse();

	public static nint GetMonitorHandleAt(double x, double y) => _widgetWindowManager.GetMonitorHandleAt(x, y);

	internal static nint GetPrimaryMonitorHandle() => _widgetWindowManager.GetPrimaryMonitorHandle();

	internal static bool TryGetMonitorWorkAreaDip(nint monitor, out WidgetRect area) =>
		_widgetWindowManager.TryGetMonitorWorkAreaDip(monitor, out area);

	internal static bool TryGetPrimaryWorkAreaDip(out WidgetRect area) =>
		_widgetWindowManager.TryGetPrimaryWorkAreaDip(out area);

	internal static bool TryGetTileRectDip(string tile, out WidgetRect rect) =>
		_widgetWindowManager.TryGetTileRectDip(tile, out rect);

	internal static bool TryGetWidgetWorkAreaDip(string tile, out WidgetRect area) =>
		_widgetWindowManager.TryGetWidgetWorkAreaDip(tile, out area);

	internal static (double Width, double Height) GetNominalWidgetSize(WidgetTiles tile, string? clockStyle = null,
		int? sizePercent = null, int dayClockSize = WidgetSizeRules.DefaultTileSize) =>
		_widgetWindowManager.GetNominalWidgetSize(tile, clockStyle, sizePercent, dayClockSize);

	public static nint GetWidgetMonitor(DesktopWidget widget) => _widgetWindowManager.GetWidgetMonitor(widget);

	private sealed class HostPopupServices : IPopupServices
	{
		public FontFamily BodyFontFamily => _bodyFontFamily;
		public Brush PrimaryTextBrush => _primaryTextBrush;
		public Brush SecondaryTextBrush => _secondaryTextBrush;
		public Brush RowHoverBackgroundBrush => _rowHoverBackgroundBrush;
		public Brush AccentBrush => _accentBrush;
		public void ApplyThemeSettings(AppSettings settings) => IslandWindowHost.ApplyThemeSettings(settings);
		public void ConfigureDialogWindow(Window window, FrameworkElement content, double radius, bool resizable,
			bool useLiquidGlass, bool useCustomCorners, bool transparentSurface) =>
			IslandWindowHost.ConfigureDialogWindow(window, content, radius, resizable, useLiquidGlass, useCustomCorners, transparentSurface);
		public bool UseNativeWindowFrame() => IslandWindowHost.UseNativeWindowFrame();
		public void ReportSlowHover(string operation, long elapsedMs) => IslandWindowHost.ReportSlowHover(operation, elapsedMs);
	}

	private sealed class HostWidgetWindowServices : IWidgetWindowServices
	{
		public Dispatcher GetUiDispatcher() => IslandWindowHost.GetUiDispatcher();
		public AppSettings GetWidgetMenuSettings() => _settingsContextSnapshot?.Item1 ?? _pushedSettings ?? new AppSettings();
		public string DayClockStyle => IslandWindowHost.DayClockStyle;
		public string DayClockColor => IslandWindowHost.DayClockColor;
		public Brush WindowSurfaceBrush => _windowSurfaceBrush;
		public Brush ControlBorderBrush => _controlBorderBrush;
		public Brush PrimaryTextBrush => _primaryTextBrush;
		public FontFamily BodyFontFamily => _bodyFontFamily;
		public void ApplyWindowThemeResources(Window window) => IslandWindowHost.ApplyWindowThemeResources(window);
		public void ShowTrayMenu(AppSettings settings, IReadOnlyList<TrayMenuItem> items, Action<int> onCommand,
			Action<int, PixelRect>? onCommandAtItem = null, PixelRect? submenuOf = null) =>
			IslandWindowHost.ShowTrayMenu(settings, items, onCommand, onCommandAtItem: onCommandAtItem, submenuOf: submenuOf);
	}
}
