using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public sealed partial class AppLauncherPanel
	{
		private const string NonLetterGroup = "#";
		private const int LetterPickerColumns = 7;

		private void ShowAllAppsView()
		{
			BuildAllAppsView(null);
		}

		private void BuildAllAppsView(string? initial)
		{
			_view = AppLauncherView.All;
			_rows.Clear();
			_rowIndex = -1;
			_columns = 1;
			StackPanel appList = new StackPanel();
			FrameworkElement? selectedHeading = null;
			var sortedApps = StartMenuAppAlphabet.Sort(_apps, app => app.Name);
			foreach (var group in sortedApps.GroupBy(app => StartMenuAppAlphabet.GetInitial(app.Name)))
			{
				string key = group.Key;
				Button button = new Button
				{
					Content = new TextBlock
					{
						Text = key,
						Foreground = _accentTextBrush,
						FontFamily = _bodyFontFamily,
						FontSize = 13.0,
						FontWeight = FontWeights.SemiBold,
						Margin = new Thickness(10.0, 4.0, 10.0, 4.0)
					},
					HorizontalAlignment = HorizontalAlignment.Left,
					Margin = new Thickness(0.0, (appList.Children.Count != 0) ? 10 : 0, 0.0, 2.0),
					Cursor = Cursors.Hand,
					Focusable = false,
					Background = System.Windows.Media.Brushes.Transparent,
					BorderThickness = new Thickness(0.0),
					Template = CreateStartMenuButtonTemplate(),
					ToolTip = GlimbarLocalization.Translate("Jump to a letter")
				};
				button.Click += delegate
				{
					BuildAllAppsLetterPicker();
				};
				appList.Children.Add(button);
				if (key == initial)
				{
					selectedHeading = button;
				}
				foreach (InstalledApp app in group)
				{
					StackPanel appContent = new StackPanel
					{
						Orientation = Orientation.Horizontal
					};
					FrameworkElement icon = CreateAppTile(app.ShellPath, 24.0);
					icon.Margin = new Thickness(0.0, 0.0, 12.0, 0.0);
					appContent.Children.Add(icon);
					appContent.Children.Add(new TextBlock
					{
						Text = app.Name,
						Foreground = _primaryTextBrush,
						FontFamily = _bodyFontFamily,
						FontSize = 13.0,
						VerticalAlignment = VerticalAlignment.Center,
						TextTrimming = TextTrimming.CharacterEllipsis
					});
					string path = app.ShellPath;
					string name = app.Name;
					Action open = () => LaunchApp(path);
					var row = CreateInteractiveRow(appContent, new Thickness(10.0, 7.0, 10.0, 7.0), name, open,
						() => ShowFolderItemMenu(path, name));
					appList.Children.Add(row);
					_rows.Add(new AppLauncherRow(row, open));
				}
			}
			DockPanel dockPanel = new DockPanel();
			FrameworkElement element = CreateSectionHeader(GlimbarLocalization.Translate("All apps"), GlimbarLocalization.Translate("Back"), BuildHomeView);
			DockPanel.SetDock(element, Dock.Top);
			dockPanel.Children.Add(element);
			dockPanel.Children.Add((_apps.Count == 0) ? ((UIElement)CreateDescriptionText(GlimbarLocalization.Translate("Loading your apps…"))) : ((UIElement)IslandWindowHost.WrapInWheelScrollViewer((FrameworkElement)appList)));
			_contentHost.Content = dockPanel;
			if (selectedHeading == null)
			{
				return;
			}
			_window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, (Action)(() =>
			{
				if (selectedHeading.Parent is StackPanel { Parent: ScrollViewer parent })
				{
					GeneralTransform generalTransform = selectedHeading.TransformToAncestor(parent);
					if (generalTransform != null)
					{
						parent.ScrollToVerticalOffset(parent.VerticalOffset + generalTransform.Transform(default).Y);
					}
				}
			}));
		}

		private void BuildAllAppsLetterPicker()
		{
			var available = _apps.Select(app => StartMenuAppAlphabet.GetInitial(app.Name)).ToHashSet(StringComparer.Ordinal);
			var letters = Enumerable.Range('A', 26).Select(code => ((char)code).ToString()).Prepend(NonLetterGroup);
			UniformGrid uniformGrid = new UniformGrid
			{
				Columns = LetterPickerColumns,
				HorizontalAlignment = HorizontalAlignment.Center,
				VerticalAlignment = VerticalAlignment.Center
			};
			foreach (string letter in letters)
			{
				bool enabled = available.Contains(letter);
				Button button = new Button
				{
					Content = new TextBlock
					{
						Text = letter,
						Foreground = (enabled ? _primaryTextBrush : _secondaryTextBrush),
						Opacity = (enabled ? 1.0 : 0.45),
						FontFamily = _bodyFontFamily,
						FontSize = 18.0,
						FontWeight = FontWeights.SemiBold,
						HorizontalAlignment = HorizontalAlignment.Center,
						VerticalAlignment = VerticalAlignment.Center
					},
					Width = 52.0,
					Height = 52.0,
					Margin = new Thickness(3.0),
					IsEnabled = enabled,
					Cursor = Cursors.Hand,
					Focusable = false,
					Background = System.Windows.Media.Brushes.Transparent,
					BorderThickness = new Thickness(0.0),
					Template = CreateStartMenuButtonTemplate()
				};
				button.Click += delegate
				{
					BuildAllAppsView(letter);
				};
				uniformGrid.Children.Add(button);
			}
			_contentHost.Content = uniformGrid;
		}
	}
}
