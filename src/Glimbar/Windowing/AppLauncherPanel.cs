using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Scene;

namespace Glimbar.Windowing;

internal sealed partial class AppLauncherPanel
{
		public enum AppLauncherView
		{
			Home,
			Folder,
			Search
		}

		public sealed record AppLauncherRow
		{
			public Border? Row { get; set; }

			public Action Open { get; set; }

			public AppEntry? Item { get; set; }

			public int NavigationColumns { get; set; }

			internal HomeListItem? HomeItem { get; set; }

			public AppLauncherRow(Border? row, Action open, AppEntry? item = null, int navigationColumns = 1)
			{
				Row = row;
				Open = open;
				Item = item;
				NavigationColumns = navigationColumns;
			}

			public void Deconstruct(out Border? row, out Action open, out AppEntry? item)
			{
				row = Row;
				open = Open;
				item = Item;
			}
		}

		public sealed record AppEntry
		{
			public string Kind { get; set; }

			public string Name { get; set; }

			public string? Path { get; set; }

			public Action Open { get; set; }

			public IReadOnlyList<(string Label, Action Act)> Acts { get; set; }

			public GlimbarIcon? Glyph { get; set; }

			public AppEntry(string kind, string name, string? path, Action open, IReadOnlyList<(string Label, Action Act)> acts, GlimbarIcon? glyph = null)
			{
				Kind = kind;
				Name = name;
				Path = path;
				Open = open;
				Acts = acts;
				Glyph = glyph;
			}

			public void Deconstruct(out string kind, out string name, out string? path, out Action open,
				out IReadOnlyList<(string Label, Action Act)> acts, out GlimbarIcon? glyph)
			{
				kind = Kind;
				name = Name;
				path = Path;
				open = Open;
				acts = Acts;
				glyph = Glyph;
			}
		}

		private const double LauncherWidth = 660.0;
		private const double LauncherHeight = 720.0;
		private const int OffscreenCoordinate = -16000;
		private static readonly TimeSpan _autoCloseDelay = TimeSpan.FromMinutes(5L);

		public string LayoutKey { get; }

		public bool IsOpen { get; private set; }

		public event Action<AppLauncherPanel>? Closed;

		internal long LastInputTick => _lastLauncherInputTick;

		private readonly IAppLauncherServices _services;

		private readonly AppLauncherCatalog _catalog;

		private bool _launcherDragActive;

		private long _lastLauncherInputTick;

		private readonly Window _window;

		private readonly Border _rootBorder;

		private readonly double _uiScale;

		private readonly bool _usesBackdrop;

		private readonly DispatcherTimer _autoCloseTimer;

		private readonly DispatcherTimer _outsideClickTimer;

		private AppSettings _settings;

		private StartActions? _startActions;

		private StartActions Actions => _startActions ?? throw new InvalidOperationException("Show the launcher before using its actions.");

		private StartAnchor _anchor;

		private nint _previousForegroundWindow;

		private bool _skipForegroundRestore;

		private int _showId;

		private StallWatchdog? _stallWatchdog;

		private int _previousMouseButtons;

		private int _renderEpoch;

		private EventHandler? _renderingHandler;

		private DispatcherTimer? _frameTimeoutTimer;

		private bool _isHiding;

		private bool _hasShown;

		private bool _contentReady;

		private bool _refreshPending;

		private bool _refreshScheduled;

		private bool _catalogWatchersPending;

		private FrameworkElement? _homeView;

		private HomeListBox? _homeList;

		private ObservableCollection<HomeListItem>? _homeEntries;

		private IReadOnlyList<InstalledApp>? _homeBuiltApps;

		private IReadOnlyList<StartFolderShortcut>? _homeBuiltShortcuts;

		private IReadOnlyList<InstalledApp>? _homeBuiltPinnedApps;

		private WindowsStartMenuPinSnapshot? _homeBuiltPins;

		private List<string>? _traceSteps;

		private Stopwatch? _traceStopwatch;

		private int _folderIndex = -1;

		private readonly TextBox _searchBox;

		private readonly TextBlock _statusText;

		private readonly ContentControl _contentHost;

		private readonly List<AppLauncherRow> _rows = new();

		private readonly List<(string AppId, Action<ImageSource?> Apply)> _pendingAppIconApplies = new();

		private bool _appIconLoadQueued;

		private int _rowIndex = -1;

		private AppLauncherView _view;

		private bool _showingLetterPicker;

		private List<string> _pinnedFolders = new();

		private List<InstalledApp> _apps = new();

		private WindowsStartMenuPinSnapshot? _windowsStartPins;

		private IReadOnlyList<InstalledApp> _windowsStartPinnedApps = Array.Empty<InstalledApp>();

		private bool _readingWindowsStartPins;

		private bool _windowsStartPinsRefreshPending;

		private IReadOnlyList<RecentFile> _recentFiles = Array.Empty<RecentFile>();

		private IReadOnlyList<EverythingFileResult> _everythingFiles = Array.Empty<EverythingFileResult>();

		private string _everythingFilesQuery = "";

		private string _everythingRequestedQuery = "";

		private CancellationTokenSource? _everythingSearchCancellation;

		private readonly IEverythingFileSearchProvider _everythingFileSearch;

		private IReadOnlyList<StartFolderShortcut> _folderShortcuts = Array.Empty<StartFolderShortcut>();

		private IReadOnlyList<StartMenuCatalogItem> _startMenuItems = Array.Empty<StartMenuCatalogItem>();

		private StartMenuCatalogItem? _openedStartFolder;

		private Action? _dismissAction;

		private Border? _pressedRow;

		private string? _catalogSummary;

		private Border? _detailsPanel;

		private IReadOnlyList<InstalledApp>? _installedApps => _services.InstalledApps;
		private IReadOnlyList<SettingsPage>? _settingsPages => _services.SettingsPages;
		private FontFamily _bodyFontFamily => _services.BodyFontFamily;
		private Brush _primaryTextBrush => _services.PrimaryTextBrush;
		private Brush _secondaryTextBrush => _services.SecondaryTextBrush;
		private Brush _accentTextBrush => _services.AccentTextBrush;
		private Brush _rowHoverBackgroundBrush => _services.RowHoverBackgroundBrush;
		private Brush _rowSelectedBackgroundBrush => _services.RowSelectedBackgroundBrush;
		private Brush ControlBorderBrush => _services.ControlBorderBrush;
		private ImageSource? GetApplicationIcon() => _services.GetApplicationIcon();
		private ImageSource? GetFolderIcon() => _services.GetFolderIcon();
		private void GetAppIcon(string appPath) => _services.GetAppIcon(appPath);
		private bool TryGetInstalledAppIcon(string appPath, out ImageSource? icon) => _services.TryGetInstalledAppIcon(appPath, out icon);
		private ControlTemplate CreateStartMenuButtonTemplate() => _services.CreateStartMenuButtonTemplate();
		private FrameworkElement CreateGlimbarIconShape(GlimbarIcon icon, double size, Brush brush, bool filled = false) =>
			_services.CreateGlimbarIconShape(icon, size, brush, filled);
		private TextBox CreateTextBox(string text, double width) => _services.CreateTextBox(text, width);
		private ControlTemplate CreateTextBoxTemplate(double cornerRadius) => _services.CreateTextBoxTemplate(cornerRadius);
		private Button CreateTextButton(string text, Action onClick) => _services.CreateTextButton(text, onClick);
		private ScrollViewer WrapInWheelScrollViewer(FrameworkElement content) => _services.WrapInWheelScrollViewer(content);
		private FrameworkElement BuildStartMenuPage(AppSettings settings, StartActions actions, Action onClose, Action onOpen, Action onNavigate) =>
			_services.BuildStartMenuPage(settings, actions, onClose, onOpen, onNavigate);
		private PixelRect ComputeStartMenuBounds(StartAnchor anchor, int width, int height, int margin) =>
			_services.ComputeStartMenuBounds(anchor, width, height, margin);
		private void ApplyProcessWindowIcons(Window window) => _services.ApplyProcessWindowIcons(window);
		private void SetWindowDarkMode(Window window, bool isDark) => _services.SetWindowDarkMode(window, isDark);
		private void ConfigureDialogWindow(Window window, FrameworkElement content, double radius, bool resizable,
			bool useLiquidGlass = false, bool useCustomCorners = false, bool transparentSurface = false) =>
			_services.ConfigureDialogWindow(window, content, radius, resizable, useLiquidGlass, useCustomCorners, transparentSurface);
		private void RunAfterFrames(Action action, int frameCount = 2) => _services.RunAfterFrames(action, frameCount);
		private int ReadMouseButtonMask() => _services.ReadMouseButtonMask();
		private void ReportSlowHover(string operation, long elapsedMs) => _services.ReportSlowHover(operation, elapsedMs);
		private void ResizeAndCenterWindow(Window window, PixelRect bounds, Action onDone) => _services.ResizeAndCenterWindow(window, bounds, onDone);
		private void RunOnDedicatedThread<T>(Dispatcher dispatcher, Func<T> work, Action<T> onCompleted, string errorPrefix, Action? failed = null) =>
			_services.RunOnDedicatedThread(dispatcher, work, onCompleted, errorPrefix, failed);

		public AppLauncherPanel(string layoutKey, AppSettings settings, IAppLauncherServices services, AppLauncherCatalog catalog,
			IEverythingFileSearchProvider? everythingFileSearch = null)
		{
			_services = services;
			_catalog = catalog;
			LayoutKey = layoutKey;
			_settings = settings;
			if (WindowsStartPinsStore.Read() is { } kept)
			{
				_windowsStartPins = kept.Layout;
				_windowsStartPinnedApps = kept.Apps;
			}
			_everythingFileSearch = everythingFileSearch ?? EverythingFileSearchProvider.Instance;
			_window = new Window
			{
				Title = GlimbarLocalization.Translate("Start"),
				Width = LauncherWidth,
				Height = LauncherHeight,
				ShowInTaskbar = false,
				ShowActivated = false,
				Topmost = true,
				WindowStartupLocation = WindowStartupLocation.Manual,
				Left = OffscreenCoordinate,
				Top = OffscreenCoordinate,
				FlowDirection = (GlimbarLocalization.CurrentLanguage.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight),
				FontFamily = _bodyFontFamily,
				Icon = GetApplicationIcon()
			};
			_searchBox = CreateTextBox("", 612.0);
			_statusText = new TextBlock();
			_contentHost = new ContentControl
			{
				Margin = new Thickness(0.0, 16.0, 0.0, 0.0),
				Focusable = false
			};
			_rootBorder = new Border
			{
				Child = BuildSearchHeader()
			};
			ConfigureDialogWindow(_window, (FrameworkElement)_rootBorder, 18.0, false, false, true);
			_uiScale = ((_rootBorder.LayoutTransform is ScaleTransform scaleTransform) ? scaleTransform.ScaleX : 1.0);
			_usesBackdrop = !SettingValueCoercion.CoerceBool(settings.ReduceMotion, AccessibilitySettings.AreAnimationsDisabled());
			_window.SourceInitialized += OnSourceInitialized;
			_window.Deactivated += OnDeactivated;
			_window.PreviewKeyDown += HandleEscapeKey;
			_window.PreviewTextInput += RedirectTextToSearchBox;
			_window.DpiChanged += OnDpiChanged;
			_autoCloseTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = _autoCloseDelay };
			_autoCloseTimer.Tick += OnAutoCloseTick;
			_outsideClickTimer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(30) };
			_outsideClickTimer.Tick += (_, _) => DismissOnOutsideClick();
			_window.Closed += OnWindowClosed;
		}

		private void EnsureWindowShown()
		{
			if (_window.IsVisible)
				return;
			_window.Show();
			WindowBackdrop.Detach(_window);
		}

		private void OnSourceInitialized(object? sender, EventArgs e)
		{
			ApplyProcessWindowIcons(_window);
			nint handle = GetWindowHandle();
			long extendedStyle = Win32NativeApi.GetWindowLongPtr(handle, -20);
			Win32NativeApi.SetWindowLongPtr(handle, -20, (nint)(extendedStyle | 0x80));
			SetWindowDarkMode(_window, false);
			WindowBackdrop.Reattach(_window);
		}

		private void OnDeactivated(object? sender, EventArgs e)
		{
			_window.Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
			{
				if (IsOpen && !_launcherDragActive && !_window.IsActive)
					Hide();
			});
		}

		private void OnDpiChanged(object sender, DpiChangedEventArgs e)
		{
			if (e.OriginalSource != _window)
				return;

			_window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
			{
				if (IsOpen && _contentReady && _renderingHandler is null)
					MoveWindowToRect(ComputeWindowRect());
			});
		}

		private void OnAutoCloseTick(object? sender, EventArgs e)
		{
			_autoCloseTimer.Stop();
			if (!IsOpen)
				Close();
		}

		private void OnWindowClosed(object? sender, EventArgs e)
		{
			DetachRendering();
			CancelEverythingSearch();
			_everythingRequestedQuery = "";
			_everythingFilesQuery = "";
			_everythingFiles = Array.Empty<EverythingFileResult>();
			_autoCloseTimer.Stop();
			_outsideClickTimer.Stop();
			Closed?.Invoke(this);
		}

		private void RedirectTextToSearchBox(object sender, TextCompositionEventArgs textCompositionEvent)
		{
			if (Keyboard.FocusedElement is not TextBox && !string.IsNullOrEmpty(textCompositionEvent.Text) && !char.IsControl(textCompositionEvent.Text[0]) && (_searchBox.Text.Length != 0 || !char.IsWhiteSpace(textCompositionEvent.Text[0])))
			{
				textCompositionEvent.Handled = true;
				_searchBox.Focus();
				Keyboard.Focus(_searchBox);
				_searchBox.Text += textCompositionEvent.Text;
				_searchBox.CaretIndex = _searchBox.Text.Length;
			}
		}

		private void HandleEscapeKey(object sender, KeyEventArgs keyEvent)
		{
			if (keyEvent.Key != Key.Escape)
			{
				return;
			}
			keyEvent.Handled = true;
			if (_launcherDragActive)
			{
				return;
			}
			if (_dismissAction is { } dismiss)
			{
				dismiss();
				return;
			}
			if (_searchBox.Text.Length > 0)
			{
				_searchBox.Text = "";
				return;
			}
			if (_showingLetterPicker || _view == AppLauncherView.Folder)
			{
				BuildHomeView();
			}
			else
			{
				Hide();
			}
		}

		private FrameworkElement BuildSearchHeader()
		{
			_searchBox.FontSize = 15.0;
			_searchBox.Padding = new Thickness(40.0, 11.0, 14.0, 11.0);
			_searchBox.BorderThickness = new Thickness(0.0);
			_searchBox.Template = CreateTextBoxTemplate(21.0);
			FrameworkElement searchIcon = CreateGlimbarIconShape(GlimbarIcon.Search, 17.0, _secondaryTextBrush);
			searchIcon.HorizontalAlignment = HorizontalAlignment.Left;
			searchIcon.Margin = new Thickness(15.0, 0.0, 0.0, 0.0);
			searchIcon.IsHitTestVisible = false;
			_statusText.Text = GlimbarLocalization.Translate("Search apps, settings and files");
			_statusText.Foreground = _secondaryTextBrush;
			_statusText.FontFamily = _bodyFontFamily;
			_statusText.FontSize = 15.0;
			_statusText.Margin = new Thickness(46.0, 0.0, 0.0, 0.0);
			_statusText.VerticalAlignment = VerticalAlignment.Center;
			_statusText.IsHitTestVisible = false;
			var searchHeader = new Grid
			{
				Children =
				{
					(UIElement)_searchBox,
					(UIElement)searchIcon,
					(UIElement)_statusText
				}
			};
			_searchBox.TextChanged += delegate
			{
				UpdateSearchFlowDirection();
				BuildSearchResults();
			};
			_searchBox.PreviewKeyDown += HandleGridKeyDown;
			// The window is reused. Resolve the actions supplied by the current Show call at click time.
			var footer = BuildStartMenuPage(_settings, new StartActions(
				target => Actions.Launch(target),
				target => Actions.LaunchAsAdmin(target),
				(path, label) => Actions.PinToTaskbar(path, label),
				pins => Actions.SavePins(pins),
				power => Actions.Power(power),
				(path, name) => Actions.OpenFileLocation(path, name),
				command => Actions.Uninstall(command)),
				() => _launcherDragActive = true, ReactivateWindow, HideWithoutForegroundRestore);
			Grid grid = new Grid
			{
				Margin = new Thickness(24.0, 22.0, 24.0, 0.0),
				RowDefinitions =
				{
					new RowDefinition
					{
						Height = GridLength.Auto
					},
					new RowDefinition
					{
						Height = new GridLength(1.0, GridUnitType.Star)
					},
					new RowDefinition
					{
						Height = GridLength.Auto
					}
				}
			};
			Grid.SetRow(searchHeader, 0);
			Grid.SetRow(_contentHost, 1);
			Grid.SetRow(footer, 2);
			grid.Children.Add(searchHeader);
			grid.Children.Add(_contentHost);
			grid.Children.Add(footer);
			return grid;
		}

		private void ReactivateWindow()
		{
			_launcherDragActive = false;
			if (IsOpen && !_window.IsActive)
			{
				_window.Activate();
			}
		}

		private void SelectRow(int index, bool bringIntoView = true)
		{
			if (_rows.Count != 0)
			{
				if (_rowIndex >= 0 && _rowIndex < _rows.Count && _rows[_rowIndex].Row is { } previous)
					previous.Background = System.Windows.Media.Brushes.Transparent;
				_rowIndex = Math.Clamp(index, 0, _rows.Count - 1);
				AppLauncherRow selected = _rows[_rowIndex];
				if (selected.Row is { } border)
				{
					border.Background = _rowHoverBackgroundBrush;
					if (bringIntoView)
						border.BringIntoView();
				}
				else if (bringIntoView && selected.HomeItem is { } homeItem &&
					ReferenceEquals(_homeList?.ItemsSource, _homeEntries) && _homeList != null)
				{
					_homeList.ScrollIntoView(homeItem);
				}
				if (_view == AppLauncherView.Search)
				{
					ShowDetailsPanel(selected.Item);
				}
			}
		}

		private void HandleGridKeyDown(object sender, KeyEventArgs keyEvent)
		{
			if (_rows.Count == 0)
			{
				if (keyEvent.Key is Key.Up or Key.Down)
					keyEvent.Handled = true;
				return;
			}
			if (keyEvent.Key == Key.Return && _rowIndex >= 0 && _rowIndex < _rows.Count)
			{
				_rows[_rowIndex].Open();
				keyEvent.Handled = true;
				return;
			}

			if (keyEvent.Key is not (Key.Up or Key.Down or Key.Left or Key.Right))
				return;
			if (keyEvent.Key is Key.Left or Key.Right)
			{
				int horizontalColumns = _rowIndex >= 0 && _rowIndex < _rows.Count
					? _rows[_rowIndex].NavigationColumns
					: _rows[0].NavigationColumns;
				if (_searchBox.Text.Length != 0 || horizontalColumns <= 1)
					return;
			}
			if (_rowIndex < 0 || _rowIndex >= _rows.Count)
			{
				if (_view == AppLauncherView.Search)
					_searchSelectionUserMoved = true;
				SelectRow(0);
				keyEvent.Handled = true;
				return;
			}

			int current = _rowIndex;
			int columns = Math.Max(1, _rows[current].NavigationColumns);
			int groupStart = current;
			while (groupStart > 0 && _rows[groupStart - 1].NavigationColumns == columns)
				groupStart--;
			int groupEnd = current;
			while (groupEnd + 1 < _rows.Count && _rows[groupEnd + 1].NavigationColumns == columns)
				groupEnd++;

			int? target = keyEvent.Key switch
			{
				Key.Down => current + columns <= groupEnd ? current + columns : (groupEnd + 1 < _rows.Count ? groupEnd + 1 : null),
				Key.Up => current - columns >= groupStart ? current - columns : (groupStart > 0 ? groupStart - 1 : null),
				_ when columns > 1 && _searchBox.Text.Length == 0 => MoveHorizontally(current, columns, groupStart, groupEnd),
				_ => null
			};
			keyEvent.Handled = true;
			if (target is not { } next)
				return;
			if (_view == AppLauncherView.Search)
				_searchSelectionUserMoved = true;
			SelectRow(next);

			int? MoveHorizontally(int index, int groupColumns, int start, int end)
			{
				bool rightToLeft = _window.FlowDirection == FlowDirection.RightToLeft;
				int step = keyEvent.Key == Key.Right ? (rightToLeft ? -1 : 1) : (rightToLeft ? 1 : -1);
				int candidate = index + step;
				return candidate >= start && candidate <= end ? candidate : null;
			}
		}
}
