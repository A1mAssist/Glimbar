using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Glimbar.App;
using Glimbar.Core.Agents.Activity;
using Glimbar.Scene;
using static Glimbar.Windowing.GlimbarLocalization;

namespace Glimbar.Windowing;

internal sealed class LaunchpadSurfaceHost : Border
{
	private readonly UniformGrid _apps = new() { Rows = 1, MaxWidth = 600, Margin = new Thickness(8, 39, 8, 15) };
	private readonly Border _glow = new() { CornerRadius = new CornerRadius(13) };
	private readonly Border _search = new()
	{
		Width = 202, Height = 28, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1),
		VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 12, 0, 0)
	};
	private readonly Border _current = new() { Width = 13, Height = 5, CornerRadius = new CornerRadius(3) };
	private readonly ThemeService _theme;
	private readonly SolidColorBrush _ink = new();
	private readonly List<(Border Icon, TextBlock Label)> _tiles = [];

	internal LaunchpadSurfaceHost(AppSettings settings, Brush borderBrush)
	{
		Height = 176;
		BorderBrush = borderBrush;
		BorderThickness = new Thickness(1);
		CornerRadius = new CornerRadius(14);
		IsHitTestVisible = false;
		var icons = new WindowIconService();
		_theme = new ThemeService(icons);
		var controls = new WindowControlFactory(_theme, icons);
		TextBlock.SetFontFamily(this, _theme.BodyFontFamily);
		TextBlock.SetForeground(this, _ink);
		_search.Child = new StackPanel
		{
			Orientation = Orientation.Horizontal, Margin = new Thickness(11, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
			Children =
			{
				controls.CreateGlimbarIconShape(GlimbarIcon.Search, 13, _ink),
				new TextBlock { Text = Translate("Search apps"), FontSize = 12, Margin = new Thickness(7, 0, 0, 0) }
			}
		};
		var dots = new StackPanel
		{
			Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 11), Children = { _current }
		};
		for (int i = 0; i < 2; i++)
			dots.Children.Add(new Border { Width = 5, Height = 5, CornerRadius = new CornerRadius(3),
				Margin = new Thickness(7, 0, 0, 0), Background = _ink, Opacity = .42 });
		Child = new Grid { Children = { _glow, _search, _apps, dots } };

		// Request five shell icons once, without scanning installed apps or opening the launcher.
		var catalog = new LaunchpadCatalog(new AppLauncherCatalog());
		string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
		Add("File Explorer", Path.Combine(windows, "explorer.exe"), GlimbarIcon.Folder);
		Add("Calculator", @"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App", GlimbarIcon.Calculator);
		Add("Task Manager", Path.Combine(Environment.SystemDirectory, "taskmgr.exe"), GlimbarIcon.Activity);
		Add("Terminal", @"shell:AppsFolder\Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", GlimbarIcon.Terminal);
		Add("Settings", @"shell:AppsFolder\windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel", GlimbarIcon.Settings);
		SizeChanged += (_, _) =>
		{
			int count = Math.Max(1, (int)((ActualWidth - 18) / 88));
			for (int i = 0; i < _apps.Children.Count; i++)
				_apps.Children[i].Visibility = i < count ? Visibility.Visible : Visibility.Collapsed;
		};
		ApplySettings(settings, null);

		void Add(string title, string path, GlimbarIcon fallback)
		{
			var icon = new Border { Child = new Viewbox { Child = controls.CreateGlimbarIconShape(fallback, 48, _ink) } };
			var label = new TextBlock
			{
				Text = Translate(title), TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
				Margin = new Thickness(3, 6, 3, 0), FontWeight = FontWeights.Medium
			};
			_tiles.Add((icon, label));
			_apps.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { icon, label } });
			icon.Loaded += Load;
			async void Load(object sender, RoutedEventArgs args)
			{
				icon.Loaded -= Load;
				if (await catalog.GetIconAsync(path, 144) is { } source)
					icon.Child = new Image { Source = source, Stretch = Stretch.Uniform };
			}
		}
	}

	internal void ApplySettings(AppSettings current, AppSettings? previous)
	{
		if (previous == null || current.Surface != previous.Surface || current.Accent != previous.Accent ||
			current.AccentCustom != previous.AccentCustom || current.HigherContrast != previous.HigherContrast)
		{
			_theme.ApplyThemeSettings(current);
			bool contrast = SettingValueCoercion.CoerceBool(current.HigherContrast, AccessibilitySettings.IsHighContrastEnabled());
			_ink.Color = contrast ? (_theme.LightSurface ? Colors.Black : Colors.White) : _theme.ThemeForegroundColor;
			Background = contrast ? (_theme.LightSurface ? Brushes.White : Brushes.Black) : _theme.WindowSurfaceBrush;
			_glow.Background = contrast ? null : LaunchpadWindow.BackdropGlow(_theme, current.Surface);
			_search.Background = _theme.RowSelectedBackgroundBrush;
			_search.BorderBrush = _current.Background = contrast ? _ink : _theme.AccentTextBrush;
		}
		if (current.LaunchpadIconSize == previous?.LaunchpadIconSize) return;
		double size = LaunchpadWindow.TileIconSize(164, 164, current.LaunchpadIconSize / 100d);
		foreach (var (icon, label) in _tiles)
		{
			icon.Width = icon.Height = Math.Round(size * .8);
			label.FontSize = Math.Max(11.5, LaunchpadWindow.TileLabelSize(size) * .8);
		}
	}
}
