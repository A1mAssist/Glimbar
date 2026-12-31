using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Platform.Graphics;
using Glimbar.Services.Updates;

namespace Glimbar.Windowing;

internal sealed partial class SettingsWindowService
{
	private bool _releaseNotesShown;
	private bool _releaseNotesOpen;

	private void QueueReleaseNotes(Window window)
	{
		if (_releaseNotesShown || _releaseNotesOpen || !GlimbarUpdateService.IsManagedCopy) return;
		window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () =>
		{
			if (_settingsWindow != window || !window.IsVisible || IsSettingsWindowClosing(window)) return;
			if (window.IsActive) ShowReleaseNotes(automatic: true);
			else window.Activated += OnActivated;
		});

		void OnActivated(object? sender, EventArgs args)
		{
			window.Activated -= OnActivated;
			QueueReleaseNotes(window);
		}
	}

	private void ShowReleaseNotes(bool automatic)
	{
		if (_releaseNotesOpen || _settingsWindow is not { IsVisible: true, IsEnabled: true } owner ||
			owner.WindowState == WindowState.Minimized || _settingsContextSnapshot is not { } snapshot) return;
		var (settings, _, update) = snapshot;
		string current = ReleaseNotes.Version;
		bool pending = !_releaseNotesShown && ReleaseNotes.ShouldShow(current, settings.LastSeenRelease, settings.HasSeenWelcome);
		if (automatic && !pending) return;
		string[] history = ReleaseNotes.History(current);
		if (history.Length == 0 || (automatic && history[0] != current))
		{
			if (!automatic) OpenUrl(AboutRepositoryUrl + "/blob/main/CHANGELOG.md");
			return;
		}

		var dialog = new Window
		{
			Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner,
			ShowInTaskbar = false, SizeToContent = SizeToContent.Height, Width = 536,
			FontFamily = _bodyFontFamily, FlowDirection = owner.FlowDirection,
			Title = GlimbarLocalization.Translate("What’s new in Glimbar"), Icon = GetApplicationIcon()
		};
		var content = BuildReleaseNotes(history, dialog.Close);
		content.MaxHeight = Math.Clamp((owner.ActualHeight - 68) / _uiScale, 240, 550);
		ConfigureDialogWindow(dialog, content, 18, false);
		dialog.SourceInitialized += (_, _) => ApplyProcessWindowIcons(dialog);
		dialog.KeyDown += (_, args) => { if (args.Key == Key.Escape) dialog.Close(); };
		dialog.ContentRendered += (_, _) =>
		{
			if (!pending || _releaseNotesShown || history[0] != current || !GlimbarUpdateService.IsManagedCopy) return;
			_releaseNotesShown = true;
			update(previous => previous with { LastSeenRelease = current });
		};
		_releaseNotesOpen = true;
		try { dialog.ShowDialog(); }
		finally { _releaseNotesOpen = false; }
	}

	internal FrameworkElement BuildReleaseNotes(string[] history, Action close)
	{
		var versions = CreateOptionComboBox(history.Select(v => (v, "v" + v)).ToArray(), history[0], 132);
		AutomationProperties.SetName(versions, GlimbarLocalization.Translate("Changelog"));
		var header = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
		DockPanel.SetDock(versions, Dock.Right);
		header.Children.Add(versions);
		header.Children.Add(new TextBlock
		{
			Text = GlimbarLocalization.Translate("What’s new in Glimbar"), Foreground = _primaryTextBrush,
			FontSize = 20, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center
		});
		var done = CreateTextButton("Got it", close);
		done.IsDefault = true;
		done.HorizontalAlignment = HorizontalAlignment.Right;
		done.Background = _accentBrush;
		done.Foreground = _onAccentTextBrush;
		done.Template = _themeService.CreateTourButtonTemplate();
		done.MinWidth = 94;
		done.Padding = new Thickness(16, 7, 16, 7);
		done.Margin = new Thickness(0, 18, 0, 0);
		var body = new StackPanel { Margin = new Thickness(0, 0, 12, 0) };
		var viewer = new ScrollViewer
		{
			Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
			VerticalScrollBarVisibility = ScrollBarVisibility.Auto
		};
		viewer.Resources[typeof(ScrollBar)] = CreateScrollBarStyle();
		versions.SelectionChanged += (_, _) => Render();
		Render();
		DockPanel.SetDock(header, Dock.Top);
		DockPanel.SetDock(done, Dock.Bottom);
		return new DockPanel { Margin = new Thickness(24), Children = { header, done, viewer } };

		void Render()
		{
			if (versions.SelectedIndex < 0) return;
			body.Children.Clear();
			foreach (string line in ReleaseNotes.Read(history[versions.SelectedIndex], GlimbarLocalization.CurrentLanguage.Code == "zh-Hans"))
			{
				bool heading = line.StartsWith("## ", StringComparison.Ordinal);
				bool bullet = line.StartsWith("- ", StringComparison.Ordinal);
				var text = new TextBlock
				{
					TextWrapping = TextWrapping.Wrap, Foreground = heading ? _primaryTextBrush : _secondaryTextBrush,
					FontSize = heading ? 15 : 13, LineHeight = 21, FontWeight = heading ? FontWeights.SemiBold : FontWeights.Normal,
					Margin = new Thickness(0, body.Children.Count == 0 ? 0 : heading ? 17 : 7, 0, 0)
				};
				string label = heading ? line[3..] : bullet ? line[2..] : line;
				if (!label.Contains("**")) text.Text = label;
				else
				{
					bool strong = false;
					foreach (string part in label.Split("**"))
					{
						if (strong) text.Inlines.Add(new Run(part) { FontWeight = FontWeights.SemiBold, Foreground = _primaryTextBrush });
						else text.Inlines.Add(part);
						strong = !strong;
					}
				}
				if (bullet)
				{
					var row = new DockPanel { Margin = text.Margin };
					text.Margin = default;
					row.Children.Add(new TextBlock { Text = "•", Width = 16, LineHeight = 21, Foreground = _accentTextBrush });
					row.Children.Add(text);
					body.Children.Add(row);
				}
				else body.Children.Add(text);
			}
			viewer.ScrollToTop();
		}
	}
}
