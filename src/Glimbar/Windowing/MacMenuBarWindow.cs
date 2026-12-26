using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Collections.Generic;
using Glimbar.App;
using Glimbar.App.Features.Taskbar;
using Glimbar.Core.Taskbar;
using Glimbar.Platform.Windows;
using Glimbar.Services;
using Glimbar.Shell.Taskbar;
using SkiaSharp;

namespace Glimbar.Windowing;

internal sealed class MacMenuBarWindow : Window
{
	private readonly TextBlock _input = Text("中", 12, true);
	private readonly TextBlock _network = Text("●", 13, true);
	private readonly TextBlock _volume = Text("\uE767", 13, true, "Segoe MDL2 Assets");
	private readonly TextBlock _battery = Text("", 12, false);
	private readonly TextBlock _clock = Text("", 12, true);
	private readonly Border _leftGlass = new();
	private readonly Border _rightGlass = new();
	private readonly Action<SKRectI, TrayCardKind> _openCard;
	private readonly StackPanel _right = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

	internal MacMenuBarWindow(Action<SKRectI, TrayCardKind> openCard)
	{
		_openCard = openCard;
		ShowInTaskbar = false;
		WindowStyle = WindowStyle.None;
		AllowsTransparency = true;
		Background = Brushes.Transparent;
		Topmost = true;
		ResizeMode = ResizeMode.NoResize;
		ShowActivated = false;
		Focusable = false;
		Height = 34;
		Content = BuildContent();
		Loaded += (_, _) => PlaceOnPrimaryDisplay();
		DpiChanged += (_, _) => PlaceOnPrimaryDisplay();
	}

	internal IReadOnlyList<(string Id, SKRectI Bounds)> TrayIconPlacements(TaskbarScene scene)
	{
		if (System.Windows.Forms.Screen.PrimaryScreen?.Bounds is not { } screen) return Array.Empty<(string, SKRectI)>();
		var icons = scene.Tray;
		int count = 0;
		foreach (TrayIconState icon in icons) if (icon.Shown) count++;
		int x = screen.Right - 16 - 224 - count * 27;
		int y = screen.Top + Math.Max(0, (int)(5 * VisualTreeHelper.GetDpi(this).DpiScaleY));
		int size = Math.Max(1, (int)(24 * VisualTreeHelper.GetDpi(this).DpiScaleX));
		var placements = new List<(string, SKRectI)>(count);
		foreach (TrayIconState icon in icons)
			if (icon.Shown)
			{
				placements.Add((icon.Id, new SKRectI(x, y, x + size, y + size)));
				x += Math.Max(size, 27);
			}
		return placements;
	}

	internal SKRectI TrayHostBounds
	{
		get
		{
			if (System.Windows.Forms.Screen.PrimaryScreen?.Bounds is not { } screen) return default;
			int height = Math.Max(1, (int)(34 * VisualTreeHelper.GetDpi(this).DpiScaleY));
			return new SKRectI(screen.Left, screen.Top, screen.Right, screen.Top + height);
		}
	}

	internal void Update(TaskbarScene scene)
	{
		_input.Text = scene.Input is { } input ? input.Language : "";
		_network.Text = scene.Quick.Network.Kind == NetworkKind.None ? "\uE774" : "\uE701";
		_network.FontFamily = new FontFamily("Segoe MDL2 Assets");
		_volume.Text = scene.Quick.Muted ? "\uE74F" : "\uE767";
		_battery.Text = scene.Quick.HasBattery ? $"{Math.Clamp(scene.Quick.BatteryPercent, 0, 100)}%" : "";
		_clock.Text = scene.ShowClockSeconds ? scene.Now.ToString("H:mm:ss") : scene.Now.ToString("H:mm");
	}

	private UIElement BuildContent()
	{
		var grid = new Grid();
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(420) });
		grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
		var glass = new SolidColorBrush(Color.FromArgb(220, 25, 27, 32));
		_leftGlass.Background = glass;
		_leftGlass.BorderBrush = new SolidColorBrush(Color.FromArgb(45, 255, 255, 255));
		_leftGlass.BorderThickness = new Thickness(0, 0, 0, 1);
		grid.Children.Add(_leftGlass);
		_rightGlass.Background = glass;
		_rightGlass.BorderBrush = new SolidColorBrush(Color.FromArgb(45, 255, 255, 255));
		_rightGlass.BorderThickness = new Thickness(0, 0, 0, 1);
		Grid.SetColumn(_rightGlass, 2);
		grid.Children.Add(_rightGlass);
		var right = _right;
		right.HorizontalAlignment = HorizontalAlignment.Right;
		AddButton(right, _input, TrayCardKind.ControlCenter, "Input language and controls");
		AddButton(right, _network, TrayCardKind.ControlCenter, "Network and controls");
		AddButton(right, _volume, TrayCardKind.Sound, "Sound");
		AddButton(right, _battery, TrayCardKind.ControlCenter, "Battery and controls");
		AddButton(right, _clock, TrayCardKind.Calendar, "Calendar");
		Grid.SetColumn(right, 2);
		right.Margin = new Thickness(0, 0, 14, 1);
		grid.Children.Add(right);
		var center = new Border { Width = 140, Height = 30, Background = new SolidColorBrush(Color.FromArgb(242, 12, 13, 16)), CornerRadius = new CornerRadius(16), BorderBrush = new SolidColorBrush(Color.FromArgb(55, 255, 255, 255)), BorderThickness = new Thickness(1), IsHitTestVisible = false };
		Grid.SetColumn(center, 1);
		center.HorizontalAlignment = HorizontalAlignment.Center;
		center.VerticalAlignment = VerticalAlignment.Top;
		grid.Children.Add(center);
		return grid;
	}

	private void AddButton(Panel panel, TextBlock label, TrayCardKind kind, string tooltip)
	{
		var button = new Button
		{
			Content = label,
			Padding = new Thickness(7, 1, 7, 1),
			MinWidth = 24,
			Height = 28,
			Foreground = Brushes.White,
			Background = Brushes.Transparent,
			BorderThickness = new Thickness(0),
			ToolTip = tooltip,
			Focusable = true
		};
		button.Click += (_, _) =>
		{
			var p = button.PointToScreen(new Point(0, button.ActualHeight));
			_openCard(new SKRectI((int)p.X, (int)p.Y - (int)button.ActualHeight, (int)(p.X + button.ActualWidth), (int)p.Y), kind);
		};
		panel.Children.Add(button);
	}

	private void PlaceOnPrimaryDisplay()
	{
		if (!IsLoaded || !Win32NativeApi.GetWindowRect(new WindowInteropHelper(this).Handle, out _)) return;
		if (System.Windows.Forms.Screen.PrimaryScreen?.Bounds is not { } screen) return;
		Width = screen.Width / VisualTreeHelper.GetDpi(this).DpiScaleX;
		_leftGlass.Width = Width * 0.46;
		_rightGlass.Width = Width * 0.46;
		_leftGlass.HorizontalAlignment = HorizontalAlignment.Left;
		_rightGlass.HorizontalAlignment = HorizontalAlignment.Right;
		Win32NativeApi.SetWindowPos(new WindowInteropHelper(this).Handle, 0, screen.Left, screen.Top, screen.Width, Math.Max(1, (int)(34 * VisualTreeHelper.GetDpi(this).DpiScaleY)), 0x0010u);
	}

	private static TextBlock Text(string value, double size, bool bold, string? font = null) => new()
	{
		Text = value,
		FontFamily = new FontFamily(font ?? "Segoe UI Variable Text"),
		FontSize = size,
		FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
		VerticalAlignment = VerticalAlignment.Center,
		TextAlignment = TextAlignment.Center
	};
}
