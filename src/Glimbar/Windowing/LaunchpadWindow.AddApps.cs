using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Glimbar.App;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Scene;
using Microsoft.Win32;
using static Glimbar.Windowing.GlimbarLocalization;

namespace Glimbar.Windowing;

internal sealed partial class LaunchpadWindow
{
	private AddPanel? _addPanel;

	private Button BuildAddButton()
	{
		var button = _controls.CreateTextButton("Add app", ShowAddPanel);
		button.HorizontalAlignment = HorizontalAlignment.Right;
		button.VerticalAlignment = VerticalAlignment.Bottom;
		button.IsEnabled = false;
		button.Height = 36;
		button.Background = _panelFill;
		button.BorderBrush = _edge;
		button.Foreground = Foreground;
		var label = new TextBlock { Text = Translate("Add app"), Margin = new Thickness(6, 0, 0, 0), FontSize = 13 };
		button.Content = new DockPanel { Children = { _controls.CreateGlimbarIconShape(GlimbarIcon.Plus, 17, Foreground), label } };
		_content.SizeChanged += (_, e) => label.Visibility = e.NewSize.Width < 490 ? Visibility.Collapsed : Visibility.Visible;
		button.ToolTip = label.Text + "    Ctrl+N";
		AutomationProperties.SetName(button, label.Text);
		AutomationProperties.SetAcceleratorKey(button, "Ctrl+N");
		return button;
	}

	private void ShowAddPanel()
	{
		if (_addPanel != null || Dismissing) return;
		_addPanel = new AddPanel(this) { LayoutTransform = _content.LayoutTransform };
		_surface.Children.Add(_addPanel);
		_content.IsEnabled = false;
		_header.Visibility = Visibility.Hidden;
		if (_animate) _addPanel.BeginAnimation(OpacityProperty, Tween(0, 1, 120));
		_ = _addPanel.LoadRunningAppsAsync();
	}

	private void CloseAddPanel()
	{
		if (_addPanel == null) return;
		_surface.Children.Remove(_addPanel);
		_addPanel = null;
		_content.IsEnabled = true;
		_header.Visibility = Visibility.Visible;
		_search.Focus();
	}

	private string? ListedPath(string path)
	{
		if (_names.ContainsKey(path)) return path;
		string shell = InstalledAppCatalog.AppsFolderPrefix + path;
		if (_names.ContainsKey(shell)) return shell;
		// An installed app can have an opaque AppsFolder ID. Match its Start shortcut, not just a similar file name.
		if (_catalog.FindShortcut(path) is not { } link) return null;
		if (_names.ContainsKey(link.Path)) return link.Path;
		return _names.FirstOrDefault(app => InstalledAppCatalog.IsAppsFolderPath(app.Key) &&
			app.Value.Equals(link.Name, StringComparison.CurrentCultureIgnoreCase)).Key;
	}

	private void PickApps()
	{
		var picker = new OpenFileDialog
		{
			Title = Translate("Add app"), Filter = Translate("Apps and shortcuts") + "|*.exe;*.lnk",
			Multiselect = true, CheckFileExists = true, DereferenceLinks = false
		};
		_picking = true;
		_focusGrace.Stop();
		try
		{
			if (picker.ShowDialog(this) == true) AddApps(picker.FileNames);
		}
		finally
		{
			_picking = false;
			FocusInputIfActive();
		}
	}

	internal void AddApps(IReadOnlyList<string> paths)
	{
		string? existing = null;
		var added = new List<string>();
		foreach (string path in paths.Where(IsLocalApp).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase))
		{
			if (ListedPath(path) is { } listed) existing ??= listed;
			else added.Add(path);
		}
		if (added.Count == 0 && existing == null)
		{
			ShowAddPanel();
			_addPanel?.ShowInvalidPath();
			return;
		}
		CloseAddPanel();
		_folder = -1;
		_beforeSearch = null;
		_search.Clear();
		if (added.Count > 0)
		{
			foreach (string path in added) AddManual(path);
			Save([.. added, .. _items], 0);
			return;
		}

		// Selecting an existing app reveals it in place without changing its folder or order.
		for (int i = 0; i < _items.Count; i++)
		{
			if (_items[i].Equals(existing, StringComparison.OrdinalIgnoreCase)) { Refresh(i); return; }
			if (StartFolder.ParseEntry(_items[i]) is not { } folder) continue;
			for (int j = 0; j < folder.Apps.Count; j++)
			{
				if (!folder.Apps[j].Equals(existing, StringComparison.OrdinalIgnoreCase)) continue;
				_folder = i;
				Refresh(j);
				return;
			}
		}
	}

	private sealed class AddPanel : Grid
	{
		private readonly LaunchpadWindow _owner;
		private readonly ListBox _apps;
		private readonly TextBlock _message;
		private IReadOnlyDictionary<string, string>? _running;
		private bool _waiting = true;
		internal TextBox Input { get; }

		internal AddPanel(LaunchpadWindow owner)
		{
			_owner = owner;
			var controls = owner._controls;
			var theme = controls.Theme;
			Background = ThemeService.CreateArgbBrush(0, 0, 0, theme.LightSurface ? (byte)108 : (byte)184);
			KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
			MouseLeftButtonDown += (_, e) => { if (e.OriginalSource == this) owner.CloseAddPanel(); };
			var title = controls.CreateTextBlock("Add app", owner.Foreground, 21, FontWeights.SemiBold);
			title.VerticalAlignment = VerticalAlignment.Center;
			var close = owner.IconButton(GlimbarIcon.X, "Close", owner.CloseAddPanel);
			close.HorizontalAlignment = HorizontalAlignment.Right;
			var heading = new Grid { Margin = new Thickness(6, 0, 0, 14), Children = { title, close } };
			Input = owner.CreateInput(14);
			Input.MaxLength = 32767;
			Loaded += (_, _) => Input.Focus();
			var field = owner.BuildSearchField(Input, "Search running apps or paste a path");
			field.Height = 42;
			field.Margin = new Thickness(0, 0, 0, 10);
			var browse = BuildBrowseButton();
			_apps = new ListBox
			{
				Background = Brushes.Transparent, BorderThickness = new Thickness(0),
				ItemContainerStyle = theme.CreateListBoxItemStyle(), FocusVisualStyle = null
			};
			ScrollViewer.SetHorizontalScrollBarVisibility(_apps, ScrollBarVisibility.Disabled);
			_apps.Resources[typeof(ScrollBar)] = theme.CreateScrollBarStyle();
			_message = controls.CreateTextBlock("Looking at what's open…", theme.SecondaryTextBrush, 14);
			_message.VerticalAlignment = VerticalAlignment.Center;
			_message.TextAlignment = TextAlignment.Center;
			AutomationProperties.SetLiveSetting(_message, AutomationLiveSetting.Polite);
			DockPanel.SetDock(heading, Dock.Top);
			DockPanel.SetDock(field, Dock.Top);
			DockPanel.SetDock(browse, Dock.Top);
			var results = new Grid { Children = { _apps, _message } };
			_message.Margin = new Thickness(4, 18, 4, 18);
			var card = new Border
			{
				VerticalAlignment = VerticalAlignment.Top, Padding = new Thickness(18, 16, 18, 14),
				Background = owner._contrast ? (theme.LightSurface ? Brushes.White : Brushes.Black) : theme.WindowSurfaceBrush,
				CornerRadius = new CornerRadius(26), BorderThickness = new Thickness(1), BorderBrush = owner._edge,
				Child = new DockPanel { Children = { heading, field, browse, results } }
			};
			// Keep the input in place as the result list shrinks.
			Children.Add(new Grid { MaxWidth = 470, MaxHeight = 434, Margin = new Thickness(16), Children = { card } });
			Input.TextChanged += (_, _) => Filter();
			Input.PreviewKeyDown += OnListKey;
			_apps.PreviewKeyDown += OnListKey;
		}

		private Border BuildBrowseButton()
		{
			var controls = _owner._controls;
			var folder = new Border
			{
				Width = 36, Height = 36, CornerRadius = new CornerRadius(10), Background = _owner._selectionFill,
				Child = controls.CreateGlimbarIconShape(GlimbarIcon.Folder, 21, _owner._accent)
			};
			var shortcut = new Border
			{
				CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), BorderBrush = _owner._edge,
				Padding = new Thickness(7, 3, 7, 3), Child = controls.CreateTextBlock("Ctrl + O", controls.Theme.SecondaryTextBrush, 12)
			};
			var button = new Button
			{
				Content = Row(folder, Translate("Browse files…"), Translate(".exe or .lnk · Select one or more"), shortcut),
				Cursor = Cursors.Hand, Template = controls.Theme.CreateCompactButtonTemplate(),
				HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 8, 10, 8), Background = Brushes.Transparent
			};
			button.MouseEnter += (_, _) => button.Background = controls.Theme.RowHoverBackgroundBrush;
			button.MouseLeave += (_, _) => button.Background = Brushes.Transparent;
			AutomationProperties.SetName(button, Translate("Browse files…"));
			AutomationProperties.SetAcceleratorKey(button, "Ctrl+O");
			button.Click += (_, _) => _owner.PickApps();
			return new Border { BorderThickness = new Thickness(0, 0, 0, 1), BorderBrush = _owner._edge,
				Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(0, 0, 0, 8), Child = button };
		}

		private DockPanel Row(FrameworkElement icon, string name, string detail, FrameworkElement action)
		{
			action.VerticalAlignment = VerticalAlignment.Center;
			DockPanel.SetDock(action, Dock.Right);
			return new DockPanel { Children = { icon, action, new StackPanel
			{
				Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center,
				Children =
				{
					new TextBlock { Text = name, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = _owner.Foreground, TextTrimming = TextTrimming.CharacterEllipsis },
					new TextBlock { Text = detail, FontSize = 12, Foreground = _owner._controls.Theme.SecondaryTextBrush, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis }
				}
			} } };
		}

		internal async Task LoadRunningAppsAsync()
		{
			try
			{
				_running = await Task.Run(() =>
				{
					string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
					return RunningAppService.EnumerateRunningApps()
						.Where(app => WindowsAppsFilter.CanLaunchTrayAppAsFallback(app.Path, windows, Environment.ProcessPath) && IsLocalApp(app.Path!))
						.DistinctBy(app => app.Path, StringComparer.OrdinalIgnoreCase)
						.ToDictionary(app => app.Path!, app => app.Name, StringComparer.OrdinalIgnoreCase);
				});
			}
			catch (Exception error)
			{
				AppLogger.Log("Launchpad: running apps unavailable: " + error.Message);
				_running = new Dictionary<string, string>();
			}
			if (_owner._addPanel == this && !_owner._closed && _waiting) Filter();
		}

		internal void ShowInvalidPath()
		{
			_waiting = false;
			ShowMessage("Choose a local .exe or .lnk file.");
		}

		private void ShowMessage(string key)
		{
			_apps.Items.Clear();
			_message.Text = Translate(key);
			_message.Visibility = Visibility.Visible;
		}

		private void Filter()
		{
			_apps.Items.Clear();
			string query = Input.Text.Trim().Trim('"');
			_waiting = false;
			if (query.IndexOfAny([':', Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) >= 0)
			{
				if (!IsLocalApp(query)) { ShowInvalidPath(); return; }
				string path = Path.GetFullPath(query);
				AddRow(path, Path.GetFileNameWithoutExtension(path), _owner.ListedPath(path) != null);
			}
			else
			{
				if (_running == null) { _waiting = true; ShowMessage("Looking at what's open…"); return; }
				var matches = LaunchpadLayout.Search(_running.Keys.ToArray(), _running, query);
				if (matches.Count == 0) { ShowMessage(query.Length == 0 ? "No running apps to add" : "No matches"); return; }
				var rows = matches.Select(path => (Path: path, Listed: _owner.ListedPath(path) != null));
				if (query.Length == 0) rows = rows.OrderBy(row => row.Listed);
				foreach (var (path, listed) in rows) AddRow(path, _running[path], listed);
			}
			_message.Visibility = Visibility.Collapsed;
			if (query.Length > 0) _apps.SelectedIndex = 0;
		}

		private void AddRow(string path, string name, bool listed)
		{
			var controls = _owner._controls;
			string label = listed ? "Show in Launchpad" : "Add";
			var action = controls.CreateTextBlock(label, listed ? controls.Theme.SecondaryTextBrush : _owner._accent, 13, FontWeights.Medium);
			var row = new ListBoxItem
			{
				Content = Row(_owner.AppIcon(path, 36), name, Path.GetFileName(path), action), Tag = path,
				ToolTip = path, Cursor = Cursors.Hand, Padding = new Thickness(10, 9, 10, 9)
			};
			AutomationProperties.SetName(row, name + " · " + Translate(label));
			row.MouseLeftButtonUp += (_, e) => { e.Handled = true; _owner.AddApps([path]); };
			_apps.Items.Add(row);
		}

		private void OnListKey(object sender, KeyEventArgs e)
		{
			if (e.Key == Key.Enter)
			{
				e.Handled = true;
				if (!e.IsRepeat && _apps.SelectedItem is ListBoxItem { Tag: string path }) _owner.AddApps([path]);
			}
			else if (sender == Input && e.Key is Key.Up or Key.Down && _apps.Items.Count > 0)
			{
				e.Handled = true;
				int index = Math.Clamp(_apps.SelectedIndex + (e.Key == Key.Up ? -1 : 1), 0, _apps.Items.Count - 1);
				_apps.SelectedIndex = index;
				_apps.ScrollIntoView(_apps.SelectedItem);
			}
		}
	}
}
