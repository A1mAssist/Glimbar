using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Scene;
using Glimbar.Widgets;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	// Stable IDs are shared with tray, demo and widget links. Only the display text is localized.
	private string SettingsPageTitleKey(string id) => id switch
	{
		"MenuBar" => "Menu Bar",
		"MenuBarIcons" => "Status icons",
		"MenuBarClock" => "Date & time",
		"Taskbar" => "Taskbar & Dock",
		"Windowing" => "Windows & gestures",
		"Activities" => "Live activities",
		"Panels" => "Card & tabs",
		"Gaming" => "Performance monitoring",
		"Wallpaper" => "Wallpaper & desktop",
		_ => id
	};

	private string SettingsPageNavigationKey(string id) =>
		id == "Gaming" ? "Performance" : SettingsPageTitleKey(id);

	// The former Extensions drawer is now represented by its pages in the Features group.
	private string NormalizeSettingsPage(string id) => id == "Extensions" ? "General" : id;

	private static string SidebarPage(string page) => page switch
	{
		"Online widgets" => "Widgets",
		"MenuBarIcons" or "MenuBarClock" => "MenuBar",
		_ => page
	};

	private bool IsSettingsPage(string id) => PageOrder.Contains(SidebarPage(NormalizeSettingsPage(id)));

		private static readonly (string Label, string[] Pages)[] NavigationGroups =
		[
			("Basics", ["General", "Appearance"]),
			("Desktop & interaction", ["Island", "MenuBar", "Taskbar", "Launchpad", "Windowing", "Widgets", "Wallpaper"]),
			("Features", ["Activities", "Panels", "Notifications", "Capture center", "AI agents", "Gaming", "Tools"]),
			("System", ["Keys", "Accessibility", "Advanced", "About"])
		];
		private static readonly string[] PageOrder = NavigationGroups.SelectMany(group => group.Pages).ToArray();

		private const double NavigationRowHeight = 30.0;
		private const double NavigationGroupHeight = 24.0;
		private const double NavigationHighlightDurationMs = 220.0;
		private const double PageTransitionDurationMs = 190.0;
		private const double PageTransitionOffset = 14.0;
		private readonly List<(string Name, Button Button)> _navigation = [];
		private StackPanel? _navigationRows;
		private (string Language, Color Foreground, Color Secondary, double Scale) _navigationStyle;
		private TranslateTransform _navigationHighlightTransform = new();
		private Border? _navigationHighlight;
		private int _navigationHighlightIndex = -1;
		private WheelScrollViewer _content = new();
		private Border _previewFrame = new();
		private Grid _previewHosts = new();
		private TextBox? _searchBox;
		private StackPanel? _pageBeforeSearch;
		private double _offsetBeforeSearch;
		private double _parentOffset;
		private string? _selectedPage;
		// Reuse the last two rendered lists for backspace and returning to a recent query.
		// Keep them with this view so a refresh releases the controls and their event handlers.
		private sealed record ResultPage(string Query, SearchEntry[] Rows, int Total, StackPanel Panel, SearchResultRenderState Render);
		private ResultPage? _lastResults;
		private ResultPage? _previousResults;
		private Action? _clearHighlight;
		private AppSettings? _indexedSettings;
		private SearchEntry[]? _searchIndex;
		private SearchEntry[]? _combinedIndex;
		private string? _openFirstMatch;

		private void ResetSettingsNavigationState()
		{
			// Only reuse the static buttons from a hidden shell or idle preload. An on-screen
			// theme/locale swap needs its previous tree intact until the replacement draws.
			var style = (GlimbarLocalization.CurrentLanguage.Code, _themeForegroundColor,
				((SolidColorBrush)_secondaryTextBrush).Color, _uiScale);
			if (_navigationRows is { Parent: Grid owner } && _settingsWindow is not { IsVisible: true } && _navigationStyle == style)
			{
				UpdateSelection(null);
				owner.Children.Remove(_navigationRows);
			}
			else
			{
				_navigation.Clear();
				_navigationRows = null;
				_navigationStyle = style;
			}
			_navigationHighlightTransform = new TranslateTransform();
			_navigationHighlight = null;
			_navigationHighlightIndex = -1;
			_content = new WheelScrollViewer
			{
				VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
				PanningMode = PanningMode.VerticalOnly
			};
			_previewFrame = new Border
			{
				Margin = new Thickness(36, 10, 36, 4),
				Visibility = Visibility.Collapsed
			};
			_previewHosts = new Grid();
			_previewFrame.Child = _previewHosts;
			_searchBox = null;
			_pageBeforeSearch = null;
			_offsetBeforeSearch = 0.0;
			_parentOffset = 0;
			_selectedPage = null;
			_lastResults = null;
			_previousResults = null;
			_clearHighlight = null;
			_indexedSettings = null;
			_searchIndex = null;
			_combinedIndex = null;
			_registeredLabels = null;
			_openFirstMatch = null;
		}

		public FrameworkElement BuildNavigation()
		{
			_settingsScrollViewer = _content;
			var body = new DockPanel();
			DockPanel.SetDock(_previewFrame, Dock.Top);
			body.Children.Add(_previewFrame);
			body.Children.Add(AddScrollFade(_content));

			var root = new DockPanel();
			var title = CreateDraggableSettingsRow("Settings", includeWindowControls: true);
			var sidebar = CreateSidebar();
			DockPanel.SetDock(title, Dock.Top);
			DockPanel.SetDock(sidebar, Dock.Left);
			root.Children.Add(title);
			root.Children.Add(sidebar);
			root.Children.Add(body);
			root.KeyDown += (_, key) =>
			{
				if (key.SystemKey == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt && _pageBeforeSearch == null &&
					_settingsPageId is { } detail && SidebarPage(detail) != detail)
				{
					ReturnToParent(detail);
					key.Handled = true;
					return;
				}
				if (key.Key != Key.F || Keyboard.Modifiers != ModifierKeys.Control || _searchBox == null) return;
				_searchBox.Focus();
				_searchBox.SelectAll();
				key.Handled = true;
			};
			RestoreNavigation();
			return root;
		}

		private Border CreateSidebar()
		{
			var (box, input) = CreateSettingsSearchBox();
			_searchBox = input;
			input.TextChanged += (_, _) => Search(input.Text.Trim());
			input.PreviewKeyDown += (_, key) =>
			{
				if (key.Key == Key.Escape)
				{
					if (input.Text.Length > 0) input.Clear();
					else Window.GetWindow(input)?.Close();
					key.Handled = true;
				}
				else if (key.Key == Key.Enter && _pendingSettingsSearch != null)
				{
					_openFirstMatch = input.Text.Trim();
					key.Handled = true;
				}
				else if (key.Key == Key.Enter && _lastResults is { Rows.Length: > 0 } results && IsCurrent(results))
				{
					GoToResult(results.Rows[0]);
					key.Handled = true;
				}
			};

			var buttons = new Grid { Margin = new Thickness(12, 0, 12, 8) };
			_navigationHighlight = new Border
			{
				Height = NavigationRowHeight,
				CornerRadius = new CornerRadius(9),
				Background = _rowHoverBackgroundBrush,
				HorizontalAlignment = HorizontalAlignment.Stretch,
				VerticalAlignment = VerticalAlignment.Top,
				IsHitTestVisible = false,
				Visibility = Visibility.Collapsed,
				RenderTransform = _navigationHighlightTransform
			};
			buttons.Children.Add(_navigationHighlight);
			buttons.Children.Add(_navigationRows ??= CreateNavigationRows());

			var sidebar = new DockPanel();
			var search = new Border { Margin = new Thickness(12, 4, 12, 0), Child = box };
			DockPanel.SetDock(search, Dock.Top);
			sidebar.Children.Add(search);
			sidebar.Children.Add(AddScrollFade(new WheelScrollViewer
			{
				VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
				PanningMode = PanningMode.VerticalOnly,
				Content = buttons,
				Focusable = false
			}));
			return new Border
			{
				Width = 248,
				BorderBrush = _rowSelectedBackgroundBrush,
				BorderThickness = new Thickness(0, 0, 1, 0),
				Child = sidebar
			};
		}

		private StackPanel CreateNavigationRows()
		{
			var rows = new StackPanel();
			// Use the arranged position: rounding each row at fractional DPI adds up down the sidebar.
			rows.SizeChanged += (_, _) =>
			{
				if (_navigationHighlightIndex >= 0) UpdateNavigationHighlight(_navigationHighlightIndex, animate: false);
			};
			var template = CreateCompactButtonTemplate();
			foreach (var (groupLabel, pages) in NavigationGroups)
			{
				rows.Children.Add(CreateNavigationGroupLabel(groupLabel));
				foreach (string name in pages)
				{
					var label = CreateNavigationRow(name);
					var button = new Button
					{
						Content = label,
						HorizontalContentAlignment = HorizontalAlignment.Stretch,
						Height = NavigationRowHeight,
						Padding = new Thickness(12, 0, 12, 0),
						Background = Brushes.Transparent,
						Foreground = _secondaryTextBrush,
						BorderThickness = new Thickness(0),
						FontFamily = _bodyFontFamily,
						FontSize = 13.5,
						Cursor = Cursors.Hand,
						Template = template
					};
					AutomationProperties.SetName(button, GlimbarLocalization.Translate(SettingsPageNavigationKey(name)));
					button.Click += (_, _) => SelectPage(name);
					_navigation.Add((name, button));
					rows.Children.Add(button);
				}
			}
			return rows;
		}

		private void ReturnToParent(string detail)
		{
			SelectPage(SidebarPage(detail));
			_content.ScrollToVerticalOffset(_parentOffset);
		}

		private void SelectPage(string name)
		{
			if (_settingsScrollViewer != _content) return;
			name = NormalizeSettingsPage(name);
			string? previousPage = _settingsPageId;
			if (SidebarPage(name) != name && previousPage != name)
				_parentOffset = previousPage == SidebarPage(name)
					? (_pageBeforeSearch == null ? _content.VerticalOffset : _offsetBeforeSearch) : 0;
			CancelSettingsSearch();
			_clearHighlight?.Invoke();
			if (_settingsPageId is { } previous)
				RunDeferredActions(previous);
			var panel = EnsurePage(name);
			if (name == "Taskbar") _refreshTaskbarRows?.Invoke();
			if (SidebarPage(name) == "MenuBar") _refreshMenuRows?.Invoke();
			if (name is "Gaming" or "Online widgets") _refreshWidgetToggles?.Invoke();
			_settingsPageId = name;
			_pageBeforeSearch = null;
			if (_searchBox is { Text.Length: > 0 })
				_searchBox.Clear();
			UpdateSelection(name);
			_content.Content = panel;
			_content.ScrollToTop();
			AnimatePageEntry(panel, GetPageTransitionDirection(previousPage, name));
		}

		private void GoToSetting(string page, FrameworkElement row)
		{
			SelectPage(page);
			ScrollToSetting(row);
		}

		private void GoToResult(SearchEntry match)
		{
			bool coexistence = match.Page == "MenuBar" && match.Title == GlimbarLocalization.Translate(Labels.MenuCoexistence.Title);
			if (!coexistence && SidebarPage(match.Page) == "MenuBar" && !Latest.MacMenuBar)
			{
				GoToSetting("MenuBar", GlimbarLocalization.Translate(Labels.MacMenuBar.Title));
				return;
			}
			if (Latest.CompactMenuBar && match.Page is "MenuBarIcons" or "MenuBarClock")
			{
				GoToSetting("MenuBar", GlimbarLocalization.Translate(Labels.MenuCoexistence.Title));
				return;
			}
			if (coexistence && (Latest.CustomTaskbar || Latest.HideTaskbar))
			{
				GoToSetting("Taskbar", GlimbarLocalization.Translate(Latest.CustomTaskbar
					? Labels.GlimbarTaskbar.Title : Labels.HideTheTaskbar.Title));
				return;
			}
			GoToSetting(match.Page, match.Title, match.Description, match.FallbackTitle);
		}

		private void GoToSetting(string page, string title, string? description = null, string? fallbackTitle = null)
		{
			SelectPage(page);
			// Titles can repeat on one page. A just-committed draft can also change an agent's URL.
			FrameworkElement? target = null;
			FrameworkElement? fallback = null;
			foreach (var entry in _settingsSearchEntries)
			{
				if (entry.Page != page || !IsRowShown(entry.Row)) continue;
				string rowTitle = GlimbarLocalization.Translate(entry.Text.Title);
				if (rowTitle == fallbackTitle) fallback = entry.Row;
				if (rowTitle != title) continue;
				target ??= entry.Row;
				if (description != null && LocalizedDescription(entry.Text) != description) continue;
				target = entry.Row;
				break;
			}
			// A hidden option leads to its controlling row, never to a silent setting change.
			target ??= fallback ?? _panels[page].Children.OfType<TextBlock>().FirstOrDefault(heading =>
				heading.Text.Equals(title, StringComparison.OrdinalIgnoreCase));
			if (target != null) ScrollToSetting(target);

			static bool IsRowShown(FrameworkElement row)
			{
				for (FrameworkElement? item = row; item != null; item = item.Parent as FrameworkElement)
					if (item.Visibility != Visibility.Visible) return false;
				return true;
			}
		}

		private void UpdateSelection(string? page)
		{
			if (page != null) page = SidebarPage(NormalizeSettingsPage(page));
			if (page == _selectedPage) return;
			bool showIslandPreview = page is "Appearance" or "Island" or "Accessibility";
			bool showTaskbarPreview = page == "Taskbar";
			bool showMenuPreview = page == "MenuBar";
			bool showLaunchpadPreview = page == "Launchpad";
			if (showIslandPreview && _preview == null)
			{
				_preview = new IslandSurfaceHost(Latest, _controlBorderBrush);
				_previewHosts.Children.Add(_preview);
			}
			if (showTaskbarPreview && _taskbarPreview == null)
			{
				_taskbarPreview = new TaskbarSurfaceHost(Latest, _controlBorderBrush);
				_previewHosts.Children.Add(_taskbarPreview);
			}
			if (showMenuPreview && _menuPreview == null)
			{
				_menuPreview = new TaskbarSurfaceHost(Latest, _controlBorderBrush, menuOnly: true);
				_previewHosts.Children.Add(_menuPreview);
			}
			if (showLaunchpadPreview && _launchpadPreview == null)
			{
				_launchpadPreview = new LaunchpadSurfaceHost(Latest, _controlBorderBrush);
				_previewHosts.Children.Add(_launchpadPreview);
			}
			if (_preview != null) _preview.Visibility = showIslandPreview ? Visibility.Visible : Visibility.Collapsed;
			if (_taskbarPreview != null) _taskbarPreview.Visibility = showTaskbarPreview ? Visibility.Visible : Visibility.Collapsed;
			if (_menuPreview != null) _menuPreview.Visibility = showMenuPreview ? Visibility.Visible : Visibility.Collapsed;
			if (_launchpadPreview != null) _launchpadPreview.Visibility = showLaunchpadPreview ? Visibility.Visible : Visibility.Collapsed;
			_previewFrame.Visibility = showIslandPreview || showTaskbarPreview || showMenuPreview || showLaunchpadPreview
				? Visibility.Visible : Visibility.Collapsed;
			int selectedIndex = -1;
			for (int index = 0; index < _navigation.Count; index++)
			{
				var (name, button) = _navigation[index];
				if (name != page && name != _selectedPage) continue;
				bool selected = name == page;
				button.Foreground = selected ? _primaryTextBrush : _secondaryTextBrush;
				button.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
				if (button.Content is Grid { Tag: (ImageBrush mask, GlimbarIcon icon) })
					mask.ImageSource = RenderGlimbarIcon(icon, 17.0, selected);
				if (selected)
				{
					selectedIndex = index;
					button.BringIntoView();
				}
			}
			UpdateNavigationHighlight(selectedIndex);
			_selectedPage = page;
		}

		private void UpdateNavigationHighlight(int index, bool animate = true)
		{
			if (_navigationHighlight is not { } highlight) return;
			if (index < 0)
			{
				_navigationHighlightIndex = -1;
				_navigationHighlightTransform.BeginAnimation(TranslateTransform.YProperty, null);
				highlight.Visibility = Visibility.Collapsed;
				return;
			}
			double target = VisualTreeHelper.GetOffset(_navigation[index].Button).Y;
			highlight.Visibility = Visibility.Visible;
			double duration = animate && _navigationHighlightIndex >= 0 && Math.Abs(_navigationHighlightTransform.Y - target) > 0.5
				? GetSettingsAnimationDurationMs(NavigationHighlightDurationMs) : 0.0;
			if (duration > 0.0)
			{
				double from = _navigationHighlightTransform.Y;
				_navigationHighlightTransform.BeginAnimation(TranslateTransform.YProperty,
					new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(duration))
					{
						EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
					});
			}
			else
			{
				_navigationHighlightTransform.BeginAnimation(TranslateTransform.YProperty, null);
				_navigationHighlightTransform.Y = target;
			}
			_navigationHighlightIndex = index;
		}

		private double GetSettingsAnimationDurationMs(double baseMilliseconds)
		{
			if (SettingValueCoercion.CoerceBool(Latest.ReduceMotion, AccessibilitySettings.AreAnimationsDisabled()))
				return 0.0;
			double speed = Math.Clamp((double)AnimationSpeed.GetMultiplier(Latest.AnimationSpeed), 0.5, 2.0);
			return baseMilliseconds / speed;
		}

		private static int GetPageTransitionDirection(string? from, string? to)
		{
			if (from == null || to == null || from == to) return 0;
			if (from == SidebarPage(to)) return 1;
			if (to == SidebarPage(from)) return -1;
			int fromIndex = Array.IndexOf(PageOrder, SidebarPage(from));
			int toIndex = Array.IndexOf(PageOrder, SidebarPage(to));
			return fromIndex < 0 || toIndex < 0 ? 0 : Math.Sign(toIndex - fromIndex);
		}

		private FrameworkElement CreateNavigationGroupLabel(string key) => new Border
		{
			Height = NavigationGroupHeight,
			Padding = new Thickness(12, 8, 12, 2),
			Child = new TextBlock
			{
				Text = GlimbarLocalization.Translate(key).ToUpperInvariant(),
				Foreground = _mutedTextBrush,
				FontFamily = _monoFontFamily,
				FontSize = 10.0,
				VerticalAlignment = VerticalAlignment.Bottom
			}
		};

		private void AnimatePageEntry(FrameworkElement panel, int direction)
		{
			panel.BeginAnimation(UIElement.OpacityProperty, null);
			if (panel.RenderTransform is TranslateTransform previous)
			{
				previous.BeginAnimation(TranslateTransform.YProperty, null);
				panel.RenderTransform = Transform.Identity;
			}
			panel.Opacity = 1.0;
			double duration = direction == 0 ? 0.0 : GetSettingsAnimationDurationMs(PageTransitionDurationMs);
			if (duration <= 0.0) return;
			double offset = direction > 0 ? PageTransitionOffset : -PageTransitionOffset;
			var transform = new TranslateTransform(0.0, offset);
			panel.RenderTransform = transform;
			var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
			panel.BeginAnimation(UIElement.OpacityProperty,
				new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(duration)) { EasingFunction = ease });
			transform.BeginAnimation(TranslateTransform.YProperty,
				new DoubleAnimation(offset, 0.0, TimeSpan.FromMilliseconds(duration)) { EasingFunction = ease });
		}

		// Widget and playback updates can publish a new snapshot while a query is running.
		// Only retry when a field that contributes to the index changed.
		private static bool SameSearchSettings(AppSettings? indexed, AppSettings current) =>
			ReferenceEquals(indexed, current) || indexed != null
			&& indexed.Language == current.Language && indexed.Hotkeys == current.Hotkeys
			&& indexed.MacMenuBar == current.MacMenuBar
			&& indexed.CompactTaskbar == current.CompactTaskbar
			&& indexed.ReplaceVolumeFlyout == current.ReplaceVolumeFlyout && indexed.NotifyPort == current.NotifyPort
			&& indexed.CustomAgents == current.CustomAgents
			&& (indexed.TaskbarMonitorLayouts.Count == 0) == (current.TaskbarMonitorLayouts.Count == 0);

		private async void Search(string query)
		{
			if (_settingsScrollViewer != _content) return;
			_openFirstMatch = null;
			if (query.Length == 0)
			{
				CancelSettingsSearch();
				if (_pageBeforeSearch != null)
				{
					_content.Content = _pageBeforeSearch;
					_pageBeforeSearch = null;
					UpdateSelection(_settingsPageId);
					_content.ScrollToVerticalOffset(_offsetBeforeSearch);
				}
				return;
			}

			if (_pageBeforeSearch == null)
			{
				_pageBeforeSearch = _content.Content as StackPanel;
				_offsetBeforeSearch = _content.VerticalOffset;
				UpdateSelection(null);
				if (_searchIndex == null)
					_content.Content = CreateSearchPanel(GlimbarLocalization.Translate("Searching…"));
			}
			// Keystrokes share a single index build. Only the latest complete result is published.
			if (_pendingSettingsSearch != null) return;
			using var request = _pendingSettingsSearch = new CancellationTokenSource();
			try
			{
				while (!request.IsCancellationRequested)
				{
					var settings = Latest;
					query = _searchBox!.Text.Trim();
					var context = Context;
					var index = SameSearchSettings(_indexedSettings, settings) ? _searchIndex : null;
					// Copy labels, not WPF objects. Reuse the catalog when an editor discovers new rows.
					if (index == null || _registeredLabels == null) _combinedIndex = null;
					var combined = _combinedIndex;
					var labels = _registeredLabels ??= _settingsSearchEntries.Select(row => (row.Page, row.Text)).ToArray();
					var result = await Task.Run(() =>
					{
						var entries = index ?? BuildSettingsIndex(settings, context);
						var all = combined ?? IncludeRegisteredLabels(entries, labels);
						return (Index: entries, Combined: all, Matches: FindSettings(all, query, request.Token));
					});
					if (request.IsCancellationRequested) return;
					_indexedSettings = settings;
					_searchIndex = result.Index;
					if (_registeredLabels != labels) continue;
					_combinedIndex = result.Combined;
					if (query != _searchBox.Text.Trim() || !SameSearchSettings(settings, Latest)) continue;
					if (_openFirstMatch == query && result.Matches.Rows.Length > 0)
					{
						GoToResult(result.Matches.Rows[0]);
						return;
					}
					ShowResults(query, result.Matches.Rows, result.Matches.Total);
					return;
				}
			}
			finally
			{
				if (_pendingSettingsSearch == request) _pendingSettingsSearch = null;
			}
		}

		private bool IsCurrent(ResultPage results) => _settingsScrollViewer == _content
			&& _pendingSettingsSearch == null && _content.Content == results.Panel && _searchBox?.Text.Trim() == results.Query;

		private void ShowResults(string query, SearchEntry[] rows, int total)
		{
			bool SameData(ResultPage? page) => page != null && page.Query == query && page.Total == total
				&& page.Rows.AsSpan().SequenceEqual(rows);
			bool Reusable(ResultPage? page) => SameData(page) && page!.Render.Complete;

			if (_lastResults is { } current && SameData(current) && _content.Content == current.Panel)
				return;
			ResultPage next;
			if (Reusable(_lastResults))
				next = _lastResults!;
			else if (Reusable(_previousResults))
				next = _previousResults!;
			else
			{
				var render = new SearchResultRenderState();
				var panel = BuildSettingsSearchResults(query, rows, total, Navigate, render);
				next = new ResultPage(query, rows, total, panel, render);
			}
			if (!ReferenceEquals(next, _lastResults))
			{
				_previousResults = _lastResults;
				_lastResults = next;
			}
			_content.Content = _lastResults!.Panel;
			_content.ScrollToTop();
		}

		private void Navigate(StackPanel panel, SearchEntry entry)
		{
			if (_lastResults is { } results && results.Panel == panel && IsCurrent(results)) GoToResult(entry);
		}

		private void RestoreNavigation()
		{
			if (PendingSettingsTarget == null && _pendingScrollRestore is { } restore && IsSettingsPage(restore.Page))
			{
				string restorePage = NormalizeSettingsPage(restore.Page);
				SelectPage(restorePage);
				AfterLayout(restorePage, DispatcherPriority.Loaded, () => _content.ScrollToVerticalOffset(restore.Offset));
				return;
			}

			var pending = PendingSettingsTarget;
			PendingSettingsTarget = null;
			if (pending is not { } target || !IsSettingsPage(target.Page))
			{
				SelectPage(PageOrder[0]);
				return;
			}
			// Keep section links from older settings@Page@Section shortcuts working.
			target = target switch
			{
				("Appearance", "Shape and size") => ("Island", "Shape and size"),
				("Appearance", "Motion and visualizer") => ("Appearance", "Motion"),
				("Island", "Hover & motion") => ("Island", "Hover and scrolling"),
				("Island", "Live activities") => ("Activities", "Activity alerts"),
				("Island", "Battery") => ("Activities", "Devices and power"),
				("Island", "Screen feedback" or "Now playing") => ("Activities", target.Section),
				("Taskbar", "Alt+Tab" or "Task view & gestures") => ("Windowing", target.Section),
				("Taskbar", "System tray" or "Status items") when Latest.MacMenuBar =>
					(Latest.CompactMenuBar ? "MenuBar" : "MenuBarIcons", ""),
				("Taskbar", "System tray") => ("Taskbar", "Status items"),
				_ => target
			};
			string targetPage = NormalizeSettingsPage(target.Page);
			SelectPage(targetPage);
			var panel = _panels[targetPage];
			string heading = GlimbarLocalization.Translate(target.Section).ToUpperInvariant();
			AfterLayout(targetPage, DispatcherPriority.Background, () =>
			{
				var section = panel.Children.OfType<TextBlock>().Concat(panel.Children.OfType<DockPanel>()
					.SelectMany(row => row.Children.OfType<TextBlock>())).FirstOrDefault(item => item.Text == heading);
				if (section == null)
					return;
				double top = section.TransformToAncestor(panel).Transform(new Point()).Y;
				_content.ScrollToVerticalOffset(Math.Max(0, top - 8));
			});
		}

		private void AfterLayout(string page, DispatcherPriority priority, Action restore)
		{
			_content.Loaded += OnLoaded;
			void OnLoaded(object sender, RoutedEventArgs args)
			{
				_content.Loaded -= OnLoaded;
				_content.Dispatcher.BeginInvoke(priority, new Action(() =>
				{
					if (_settingsScrollViewer == _content && _panels.TryGetValue(page, out var panel) && _content.Content == panel)
						restore();
				}));
			}
		}
}
