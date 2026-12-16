using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Glimbar.Scene;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	// Stable IDs are shared with tray, demo and widget links. Only the display text is localized.
	private sealed record ExtensionPage(string Id, GlimbarIcon Icon, SettingText Label);
	private static readonly ExtensionPage[] Extensions =
	[
		new("Streaming", GlimbarIcon.Radio, new("Live streaming", "Twitch and YouTube chat, OBS Studio")),
		new("Gaming", GlimbarIcon.Cpu, new("Performance monitoring", "FPS, game overlay and hardware monitoring")),
		new("Wallpaper", GlimbarIcon.Image, new("Desktop visuals", "Live wallpaper and falling snow")),
		new("Online widgets", GlimbarIcon.TrendingUp, new("Online widgets", "Market prices, exchange rates, website checks and ping")),
		new("Capture center", GlimbarIcon.Camera, new("Capture center", "Screenshots, screen recording and capture library")),
		new("Web workspace", GlimbarIcon.Globe, new("Web workspace", "Web panel, website shortcuts and browser extensions")),
		new("AI agents", GlimbarIcon.Terminal, new("AI agents", "Agent sessions, notifications and hooks")),
		new("Tools", GlimbarIcon.Zap, new("Tools", "Photo and video tools, scripts and builds"))
	];

	private static ExtensionPage? FindExtension(string id)
	{
		foreach (var page in Extensions)
			if (page.Id == id) return page;
		return null;
	}

	private sealed partial class GeneralSettingsPage
	{
		private static bool IsSettingsPage(string id) => PageOrder.Contains(id) || FindExtension(id) != null;

		private void BuildExtensions()
		{
			var panel = GetOrCreatePanel("Extensions");
			var template = CreateNavigationTemplate();
			var links = Extensions.Select(extension =>
			{
				var icon = CreateGlimbarIconMask(extension.Icon, 20);
				icon.Margin = new Thickness(0, 0, 16, 0);
				var arrow = CreateGlimbarIconMask(GlimbarIcon.ChevronRight, 16);
				arrow.Margin = new Thickness(12, 0, 0, 0);
				DockPanel.SetDock(arrow, Dock.Right);
				var title = CreateTextBlock(extension.Label.Title, _primaryTextBrush, 14, FontWeights.SemiBold);
				var summary = CreateTextBlock(extension.Label.Description, _secondaryTextBrush, 12);
				summary.Margin = new Thickness(0, 3, 0, 0);
				var link = new Button
				{
					Template = template,
					Background = Brushes.Transparent,
					Foreground = _secondaryTextBrush,
					HorizontalContentAlignment = HorizontalAlignment.Stretch,
					Padding = new Thickness(12, 13, 12, 13),
					Content = new DockPanel { Children = { icon, arrow, new StackPanel { Children = { title, summary } } } },
					Cursor = Cursors.Hand
				};
				AutomationProperties.SetName(link, title.Text);
				AutomationProperties.SetHelpText(link, summary.Text);
				link.Click += (_, _) => SelectPage(extension.Id);
				RegisterSearchableSettingRow(extension.Label, link);
				return link;
			}).ToArray();
			panel.Children.Add(AddSectionSpacing(BuildSettingsSection(links)));
		}

		private Button CreateBackButton()
		{
			var icon = CreateGlimbarIconMask(GlimbarIcon.ChevronLeft, 14);
			icon.Margin = new Thickness(0, 0, 4, 0);
			var label = CreateTextBlock("Extensions", _secondaryTextBrush, 12, FontWeights.SemiBold);
			var back = new Button
			{
				Template = CreateNavigationTemplate(),
				Foreground = _secondaryTextBrush,
				Background = Brushes.Transparent,
				HorizontalAlignment = HorizontalAlignment.Left,
				Padding = new Thickness(4, 5, 8, 5),
				Margin = new Thickness(-5, -5, 0, 0),
				Cursor = Cursors.Hand,
				Content = new DockPanel { Children = { icon, label } }
			};
			AutomationProperties.SetName(back, GlimbarLocalization.Translate("Back to extensions"));
			back.Click += (_, _) => SelectPage("Extensions");
			return back;
		}
	}
}
