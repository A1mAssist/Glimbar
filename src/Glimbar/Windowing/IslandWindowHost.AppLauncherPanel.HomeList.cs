using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Widgets;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public sealed partial class AppLauncherPanel
	{
		internal enum HomeItemKind
		{
			Pinned,
			Loading,
			Letter,
			App,
			Folder,
			FolderChild
		}

		internal sealed record PinnedHomeTile(InstalledApp App, AppLauncherRow Navigation);

		internal sealed class HomeListItem
		{
			public HomeItemKind Kind { get; }

			public string Letter { get; init; } = "";

			public bool IsFirstLetter { get; init; }

			public StartMenuCatalogItem? CatalogItem { get; init; }

			public InstalledApp? App { get; init; }

			public StartMenuCatalogItem? ParentFolder { get; init; }

			public IReadOnlyList<PinnedHomeTile> PinnedTiles { get; init; } = Array.Empty<PinnedHomeTile>();

			public WindowsStartMenuPinSnapshot? Pins { get; init; }

			public AppLauncherRow? Navigation { get; set; }

			public HomeListItem(HomeItemKind kind)
			{
				Kind = kind;
			}
		}

		/// <summary>
		/// The home list can hold hundreds of apps. A recycling virtualizing panel only keeps
		/// the visible rows (plus a small cache) alive, instead of building every row on open.
		/// </summary>
		private sealed class HomeListBox : ListBox
		{
			private readonly AppLauncherPanel _owner;

			public HomeListBox(AppLauncherPanel owner)
			{
				_owner = owner;
				Background = Brushes.Transparent;
				BorderThickness = new Thickness(0.0);
				Padding = new Thickness(0.0);
				Focusable = false;
				IsTabStop = false;
				SelectionMode = SelectionMode.Single;
				ScrollViewer.SetHorizontalScrollBarVisibility(this, ScrollBarVisibility.Disabled);
				ScrollViewer.SetVerticalScrollBarVisibility(this, ScrollBarVisibility.Hidden);
				VirtualizingPanel.SetIsVirtualizing(this, true);
				VirtualizingPanel.SetVirtualizationMode(this, VirtualizationMode.Recycling);
				VirtualizingPanel.SetCacheLength(this, new VirtualizationCacheLength(0.5));
				VirtualizingPanel.SetCacheLengthUnit(this, VirtualizationCacheLengthUnit.Page);

				var panel = new FrameworkElementFactory(typeof(VirtualizingStackPanel));
				panel.SetValue(VirtualizingStackPanel.IsVirtualizingProperty, true);
				panel.SetValue(VirtualizingStackPanel.VirtualizationModeProperty, VirtualizationMode.Recycling);
				panel.SetValue(VirtualizingStackPanel.ScrollUnitProperty, ScrollUnit.Pixel);
				panel.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
				ItemsPanel = new ItemsPanelTemplate(panel);

				var scroll = new FrameworkElementFactory(typeof(WheelScrollViewer), "PART_ScrollViewer");
				scroll.SetValue(ScrollViewer.CanContentScrollProperty, true);
				scroll.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
				scroll.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
				scroll.SetValue(UIElement.FocusableProperty, false);
				scroll.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
				Template = new ControlTemplate(typeof(ListBox))
				{
					VisualTree = scroll
				};

				var content = new FrameworkElementFactory(typeof(ContentPresenter));
				content.SetValue(ContentPresenter.ContentSourceProperty, "Content");
				content.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
				var itemStyle = new Style(typeof(ListBoxItem));
				itemStyle.Setters.Add(new Setter(UIElement.FocusableProperty, false));
				itemStyle.Setters.Add(new Setter(Control.IsTabStopProperty, false));
				itemStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0.0)));
				itemStyle.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0.0)));
				itemStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
				itemStyle.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
				itemStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0.0)));
				itemStyle.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(ListBoxItem))
				{
					VisualTree = content
				}));
				ItemContainerStyle = itemStyle;
			}

			protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
			{
				base.PrepareContainerForItemOverride(element, item);
				if (element is not ListBoxItem container || item is not HomeListItem entry)
					return;

				if (container.Tag is HomeListItem previous)
					_owner.ReleaseHomeItemVisual(previous);
				container.Content = _owner.CreateHomeItemVisual(entry);
				container.Tag = entry;
			}

			protected override void ClearContainerForItemOverride(DependencyObject element, object item)
			{
				if (element is ListBoxItem container && container.Tag is HomeListItem previous)
				{
					_owner.ReleaseHomeItemVisual(previous);
					container.Content = null;
					container.Tag = null;
				}
				base.ClearContainerForItemOverride(element, item);
			}
		}

		private void BuildHomeView(string? initialLetter = null, bool resetScroll = true)
		{
			double? savedOffset = (resetScroll || _view != AppLauncherView.Home) ? null : GetHomeScrollOffset();
			bool reuseHome = _view == AppLauncherView.Home && ReferenceEquals(_contentHost.Content, _homeView) &&
				_openedStartFolder == null && !_showingLetterPicker;
			if (HomeCatalogMatchesBuilt())
			{
				if (_openedStartFolder != null)
					CollapseExpandedStartFolder(restoreSelection: false);
				_openedStartFolder = null;
				ClearSelectedRowVisual();
				if (!reuseHome)
				{
					RebuildHomeNavigationRowsCore();
					_contentHost.Content = _homeView;
				}
				_rowIndex = -1;
			}
			else
			{
				BuildHomeViewCore();
			}
			_view = AppLauncherView.Home;
			_showingLetterPicker = false;
			_detailsPanel = null;
			_pressedRow = null;
			if (initialLetter != null)
				ScrollHomeToLetter(initialLetter);
			else if (savedOffset is double offset && offset > 0.0)
				RestoreHomeScroll(offset);
			else if (resetScroll)
				ResetHomeScroll();
		}

		private void BuildHomeViewCore()
		{
			_startMenuItems = WindowsStartMenuCatalog.Build(_apps, _folderShortcuts);
			_homeEntries = new ObservableCollection<HomeListItem>();
			BuildHomeEntriesInto(_homeEntries);
			RebuildHomeNavigationRowsCore();
			_rowIndex = -1;
			_openedStartFolder = null;
			_homeList = new HomeListBox(this)
			{
				ItemsSource = _homeEntries
			};
			var home = new DockPanel();
			var header = CreateSectionHeader(GlimbarLocalization.Translate("Pinned"));
			DockPanel.SetDock(header, Dock.Top);
			home.Children.Add(header);
			home.Children.Add(_homeList);
			_homeView = home;
			_homeBuiltApps = _apps;
			_homeBuiltShortcuts = _folderShortcuts;
			_homeBuiltPinnedApps = _windowsStartPinnedApps;
			_homeBuiltPins = _windowsStartPins;
			_contentHost.Content = home;
		}

		private void BuildHomeEntriesInto(ObservableCollection<HomeListItem> entries)
		{
			entries.Clear();
			var pinnedTiles = new List<PinnedHomeTile>(_windowsStartPinnedApps.Count);
			var pinned = new HomeListItem(HomeItemKind.Pinned)
			{
				Pins = _windowsStartPins
			};
			foreach (InstalledApp app in _windowsStartPinnedApps)
			{
				string path = app.ShellPath;
				var navigation = new AppLauncherRow(null, () => LaunchApp(path), null, TileColumns)
				{
					HomeItem = pinned
				};
				pinnedTiles.Add(new PinnedHomeTile(app, navigation));
			}
			pinned = new HomeListItem(HomeItemKind.Pinned)
			{
				Pins = _windowsStartPins,
				PinnedTiles = pinnedTiles
			};
			foreach (PinnedHomeTile tile in pinnedTiles)
				tile.Navigation.HomeItem = pinned;
			entries.Add(pinned);

			if (_apps.Count > 0)
			{
				bool firstLetter = true;
				var sortedItems = StartMenuAppAlphabet.Sort(_startMenuItems, item => item.Name);
				foreach (var group in sortedItems.GroupBy(item => StartMenuAppAlphabet.GetInitial(item.Name)))
				{
					entries.Add(new HomeListItem(HomeItemKind.Letter)
					{
						Letter = group.Key,
						IsFirstLetter = firstLetter
					});
					firstLetter = false;
					foreach (StartMenuCatalogItem item in group)
					{
						if (item.IsFolder && item.Apps is not null)
						{
							StartMenuCatalogItem folder = item;
							var entry = new HomeListItem(HomeItemKind.Folder)
							{
								CatalogItem = item
							};
							entry.Navigation = new AppLauncherRow(null, () => OpenStartMenuFolder(folder))
							{
								HomeItem = entry
							};
							entries.Add(entry);
						}
						else if (item.App is { } app)
						{
							string path = app.ShellPath;
							var entry = new HomeListItem(HomeItemKind.App)
							{
								CatalogItem = item,
								App = app
							};
							entry.Navigation = new AppLauncherRow(null, () => LaunchApp(path))
							{
								HomeItem = entry
							};
							entries.Add(entry);
						}
					}
				}
			}
			else
			{
				entries.Add(new HomeListItem(HomeItemKind.Loading));
			}
		}

		private FrameworkElement CreateHomeItemVisual(HomeListItem entry)
		{
			switch (entry.Kind)
			{
				case HomeItemKind.Pinned:
				{
					var panel = new StackPanel();
					if (entry.PinnedTiles.Count == 0)
					{
						string message = entry.Pins switch
						{
							null => "Loading…",
							{ IsAvailable: false } => "Windows Start pins are unavailable. Your apps are listed below.",
							_ => "Nothing pinned"
						};
						panel.Children.Add(CreateDescriptionText(GlimbarLocalization.Translate(message)));
					}
					else
					{
						panel.Children.Add(BuildWindowsPinnedTiles(entry));
					}
					return panel;
				}
				case HomeItemKind.Loading:
					return CreateDescriptionText(GlimbarLocalization.Translate("Loading your apps…"));
				case HomeItemKind.Letter:
				{
					Button button = new Button
					{
						Content = new TextBlock
						{
							Text = entry.Letter,
							Foreground = _accentTextBrush,
							FontFamily = _bodyFontFamily,
							FontSize = 13.0,
							FontWeight = FontWeights.SemiBold,
							Margin = new Thickness(10.0, 4.0, 10.0, 4.0)
						},
						HorizontalAlignment = HorizontalAlignment.Left,
						Margin = new Thickness(0.0, entry.IsFirstLetter ? 18.0 : 10.0, 0.0, 2.0),
						Cursor = Cursors.Hand,
						Focusable = false,
						Background = Brushes.Transparent,
						BorderThickness = new Thickness(0.0),
						Template = CreateStartMenuButtonTemplate(),
						ToolTip = GlimbarLocalization.Translate("Jump to a letter")
					};
					button.Click += delegate
					{
						BuildAllAppsLetterPicker();
					};
					return button;
				}
				case HomeItemKind.Folder:
				{
					StartMenuCatalogItem item = entry.CatalogItem!;
					var content = new StackPanel
					{
						Orientation = Orientation.Horizontal
					};
					FrameworkElement folderGlyph = CreateStartFolderGlyph();
					folderGlyph.Margin = new Thickness(0.0, 0.0, 12.0, 0.0);
					folderGlyph.VerticalAlignment = VerticalAlignment.Center;
					content.Children.Add(folderGlyph);
					content.Children.Add(new TextBlock
					{
						Text = item.Name,
						Foreground = _primaryTextBrush,
						FontFamily = _bodyFontFamily,
						FontSize = 13.0,
						VerticalAlignment = VerticalAlignment.Center,
						TextTrimming = TextTrimming.CharacterEllipsis,
						FontWeight = FontWeights.SemiBold
					});
					StartMenuCatalogItem folder = item;
					Action openFolder = () => OpenStartMenuFolder(folder);
					Border row = CreateInteractiveRow(content, new Thickness(10.0, 7.0, 10.0, 7.0), folder.Name, openFolder, null);
					return AttachHomeRowVisual(entry, row);
				}
				case HomeItemKind.App:
				{
					InstalledApp app = entry.App ?? entry.CatalogItem!.App!;
					string path = app.ShellPath;
					string name = app.Name;
					var content = new StackPanel
					{
						Orientation = Orientation.Horizontal
					};
					FrameworkElement icon = CreateAppTile(path, 24.0);
					icon.Margin = new Thickness(0.0, 0.0, 12.0, 0.0);
					content.Children.Add(icon);
					content.Children.Add(new TextBlock
					{
						Text = name,
						Foreground = _primaryTextBrush,
						FontFamily = _bodyFontFamily,
						FontSize = 13.0,
						VerticalAlignment = VerticalAlignment.Center,
						TextTrimming = TextTrimming.CharacterEllipsis
					});
					Action open = () => LaunchApp(path);
					Border row = CreateInteractiveRow(content, new Thickness(10.0, 7.0, 10.0, 7.0), name, open,
						() => ShowFolderItemMenu(path, name));
					return AttachHomeRowVisual(entry, row);
				}
				case HomeItemKind.FolderChild:
				{
					InstalledApp app = entry.App!;
					string path = app.ShellPath;
					string name = app.Name;
					var content = new StackPanel
					{
						Orientation = Orientation.Horizontal
					};
					FrameworkElement icon = CreateAppTile(path, 24.0);
					icon.Margin = new Thickness(14.0, 0.0, 12.0, 0.0);
					icon.VerticalAlignment = VerticalAlignment.Center;
					content.Children.Add(icon);
					content.Children.Add(new TextBlock
					{
						Text = name,
						Foreground = _primaryTextBrush,
						FontFamily = _bodyFontFamily,
						FontSize = 13.0,
						VerticalAlignment = VerticalAlignment.Center,
						TextTrimming = TextTrimming.CharacterEllipsis
					});
					Action open = () => LaunchApp(path);
					Border row = CreateInteractiveRow(content, new Thickness(6.0, 7.0, 10.0, 7.0), name, open,
						() => ShowFolderItemMenu(path, name));
					return AttachHomeRowVisual(entry, row);
				}
				default:
					throw new InvalidOperationException("Unknown home list item.");
			}
		}

		private Border AttachHomeRowVisual(HomeListItem entry, Border row)
		{
			if (entry.Navigation is { } navigation)
			{
				navigation.Row = row;
				if (IsSelectedNavigation(navigation))
					row.Background = _rowHoverBackgroundBrush;
			}
			return row;
		}

		private UniformGrid BuildWindowsPinnedTiles(HomeListItem pinnedEntry)
		{
			var grid = new UniformGrid
			{
				Columns = TileColumns,
				VerticalAlignment = VerticalAlignment.Top,
				Background = Brushes.Transparent
			};
			foreach (PinnedHomeTile tileItem in pinnedEntry.PinnedTiles)
			{
				InstalledApp app = tileItem.App;
				string path = app.ShellPath;
				string name = app.Name;
				Action open = () => LaunchApp(path);
				Border tile = CreateFolderTile(CreateAppTile(path, 34.0), name, open, () => ShowFolderItemMenu(path, name));
				tileItem.Navigation.Row = tile;
				if (IsSelectedNavigation(tileItem.Navigation))
					tile.Background = _rowHoverBackgroundBrush;
				grid.Children.Add(tile);
			}
			return grid;
		}

		private void ReleaseHomeItemVisual(HomeListItem entry)
		{
			if (entry.Kind == HomeItemKind.Pinned)
			{
				foreach (PinnedHomeTile tile in entry.PinnedTiles)
					tile.Navigation.Row = null;
			}
			else if (entry.Navigation is { } navigation)
			{
				navigation.Row = null;
			}
		}

		private bool IsSelectedNavigation(AppLauncherRow navigation) =>
			_rowIndex >= 0 && _rowIndex < _rows.Count && ReferenceEquals(_rows[_rowIndex], navigation);

		private void ClearSelectedRowVisual()
		{
			if (_rowIndex >= 0 && _rowIndex < _rows.Count && _rows[_rowIndex].Row is { } border)
				border.Background = Brushes.Transparent;
		}

		private AppLauncherRow? CurrentNavigationRow() =>
			_rowIndex >= 0 && _rowIndex < _rows.Count ? _rows[_rowIndex] : null;

		private bool HomeCatalogMatchesBuilt() =>
			_homeView != null && _homeList != null && _homeEntries != null &&
			ReferenceEquals(_homeBuiltApps, _apps) &&
			ReferenceEquals(_homeBuiltShortcuts, _folderShortcuts) &&
			ReferenceEquals(_homeBuiltPinnedApps, _windowsStartPinnedApps) &&
			ReferenceEquals(_homeBuiltPins, _windowsStartPins);

		private void RebuildHomeNavigationRowsCore()
		{
			_rows.Clear();
			if (_homeEntries == null)
				return;
			foreach (HomeListItem entry in _homeEntries)
			{
				if (entry.Kind == HomeItemKind.Pinned)
				{
					foreach (PinnedHomeTile tile in entry.PinnedTiles)
						_rows.Add(tile.Navigation);
				}
				else if (entry.Navigation is { } navigation)
				{
					_rows.Add(navigation);
				}
			}
		}

		private HomeListItem? FindFolderEntry(StartMenuCatalogItem folder) =>
			_homeEntries?.FirstOrDefault(entry => entry.Kind == HomeItemKind.Folder && entry.CatalogItem is { } item &&
				(ReferenceEquals(item, folder) || string.Equals(item.Name, folder.Name, StringComparison.CurrentCultureIgnoreCase)));

		private void OpenStartMenuFolder(StartMenuCatalogItem folder)
		{
			if (!folder.IsFolder || folder.Apps is null)
				return;
			bool same = _openedStartFolder is { } opened &&
				string.Equals(opened.Name, folder.Name, StringComparison.CurrentCultureIgnoreCase);
			CollapseExpandedStartFolder();
			if (same || _homeEntries == null)
				return;
			HomeListItem? folderEntry = FindFolderEntry(folder);
			if (folderEntry?.Navigation is null)
				return;
			int entryIndex = _homeEntries.IndexOf(folderEntry);
			if (entryIndex < 0)
				return;
			AppLauncherRow? selected = CurrentNavigationRow();
			int insertAt = entryIndex + 1;
			foreach (InstalledApp app in StartMenuAppAlphabet.Sort(folder.Apps, item => item.Name))
			{
				string path = app.ShellPath;
				var child = new HomeListItem(HomeItemKind.FolderChild)
				{
					App = app,
					ParentFolder = folder
				};
				child.Navigation = new AppLauncherRow(null, () => LaunchApp(path))
				{
					HomeItem = child
				};
				_homeEntries.Insert(insertAt++, child);
			}
			_openedStartFolder = folder;
			RebuildHomeNavigationRowsCore();
			_rowIndex = selected != null ? _rows.IndexOf(selected) : -1;
		}

		private void CollapseExpandedStartFolder(bool restoreSelection = true)
		{
			if (_openedStartFolder is not { } folder)
				return;
			_openedStartFolder = null;
			if (_homeEntries == null)
				return;
			HomeListItem? folderEntry = FindFolderEntry(folder);
			AppLauncherRow? selected = restoreSelection ? CurrentNavigationRow() : null;
			if (folderEntry == null)
				return;
			int index = _homeEntries.IndexOf(folderEntry);
			while (index + 1 < _homeEntries.Count)
			{
				HomeListItem next = _homeEntries[index + 1];
				if (next.Kind != HomeItemKind.FolderChild || !ReferenceEquals(next.ParentFolder, folder))
					break;
				_homeEntries.RemoveAt(index + 1);
			}
			RebuildHomeNavigationRowsCore();
			int selectedIndex = -1;
			if (restoreSelection)
			{
				selectedIndex = selected != null ? _rows.IndexOf(selected) : -1;
				if (selectedIndex < 0 && selected != null && folderEntry.Navigation != null)
					selectedIndex = _rows.IndexOf(folderEntry.Navigation);
			}
			_rowIndex = selectedIndex;
			if (restoreSelection && selectedIndex >= 0 && _rows[selectedIndex].Row is { } border)
				border.Background = _rowHoverBackgroundBrush;
		}

		private double? GetHomeScrollOffset()
		{
			return _homeList != null ? FindScrollViewer(_homeList)?.VerticalOffset : null;
		}

		private void ResetHomeScroll()
		{
			if (_homeList == null)
				return;
			if (FindScrollViewer(_homeList) is { } scroll)
			{
				scroll.ScrollToVerticalOffset(0.0);
				return;
			}
			_window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
			{
				if (_view == AppLauncherView.Home && ReferenceEquals(_contentHost.Content, _homeView) && _homeList != null)
					FindScrollViewer(_homeList)?.ScrollToVerticalOffset(0.0);
			});
		}

		private void RestoreHomeScroll(double offset)
		{
			if (_homeList == null)
				return;
			void Restore()
			{
				if (_view == AppLauncherView.Home && ReferenceEquals(_contentHost.Content, _homeView) && _homeList != null)
					FindScrollViewer(_homeList)?.ScrollToVerticalOffset(Math.Max(0.0, offset));
			}
			Restore();
			_window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Restore);
		}

		private void ScrollHomeToLetter(string letter)
		{
			if (_homeList == null || _homeEntries == null)
				return;
			HomeListItem? target = _homeEntries.FirstOrDefault(entry => entry.Kind == HomeItemKind.Letter && entry.Letter == letter);
			if (target == null)
				return;
			_homeList.ScrollIntoView(target);
			_window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
			{
				if (!IsOpen || _view != AppLauncherView.Home || _homeList == null || _homeEntries == null || !_homeEntries.Contains(target))
					return;
				_homeList.UpdateLayout();
				if (_homeList.ItemContainerGenerator.ContainerFromItem(target) is FrameworkElement container &&
					FindScrollViewer(_homeList) is { } scroll)
				{
					GeneralTransform transform = container.TransformToAncestor(scroll);
					double offset = transform.Transform(default).Y;
					if (Math.Abs(offset) > 0.5)
						scroll.ScrollToVerticalOffset(scroll.VerticalOffset + offset);
				}
			});
		}

		private static ScrollViewer? FindScrollViewer(DependencyObject root)
		{
			if (root is ScrollViewer scroll)
				return scroll;
			int count = VisualTreeHelper.GetChildrenCount(root);
			for (int index = 0; index < count; index++)
			{
				if (FindScrollViewer(VisualTreeHelper.GetChild(root, index)) is { } found)
					return found;
			}
			return null;
		}

		internal void PrewarmContent()
		{
			if (_homeView != null)
				return;
			_pinnedFolders = _settings.StartPins?.ToList() ?? [];
			IReadOnlyList<InstalledApp> apps = _startAppCatalog ?? _installedApps ?? Array.Empty<InstalledApp>();
			if (apps.Count == 0)
			{
				EnsureWindowShown();
				_autoCloseTimer.Start();
				return;
			}
			if (!_apps.SequenceEqual(apps))
				_apps = apps.ToList();
			if (_startFolderShortcuts.Count > 0 && !_folderShortcuts.SequenceEqual(_startFolderShortcuts))
				_folderShortcuts = _startFolderShortcuts;
			_appsLoaded = true;
			_shortcutsLoaded = _startFolderShortcuts.Count > 0;
			_view = AppLauncherView.Home;
			BuildHomeView();
			EnsureWindowShown();
			_autoCloseTimer.Start();
		}
	}
}
