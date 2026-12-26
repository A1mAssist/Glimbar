using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Glimbar.App.Features.Taskbar;
using Glimbar.Services;
using Glimbar.Shell.Taskbar;
using SkiaSharp;

namespace Glimbar.Windowing;

internal sealed class MacMenuBarWindow : Window
{
	private readonly TextBlock _input = Text("中", 13, true);
	private readonly TextBlock _network = Text("\uE701", 15, false, "Segoe MDL2 Assets");
	private readonly TextBlock _volume = Text("\uE767", 15, false, "Segoe MDL2 Assets");
	private readonly TextBlock _battery = Text("", 12, false);
	private readonly TextBlock _clock = Text("", 13, true);
	private readonly Action<SKRectI, TrayCardKind> _openCard;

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
		SourceInitialized += (_, _) => PopupService.SetToolWindowStyles(this);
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
			int height = Math.Max(1, (int)Math.Round(Height * VisualTreeHelper.GetDpi(this).DpiScaleY));
			return new SKRectI(screen.Left, screen.Top, screen.Right, screen.Top + height);
		}
	}

	internal void Update(TaskbarScene scene)
	{
		_input.Text = scene.Input is { } input ? input.Language : "";
		_network.Text = scene.Quick.Network.Kind == NetworkKind.None ? "\uE774" : "\uE701";
		_volume.Text = scene.Quick.Muted ? "\uE74F" : "\uE767";
		_battery.Text = scene.Quick.HasBattery ? $"{Math.Clamp(scene.Quick.BatteryPercent, 0, 100)}%" : "";
		_clock.Text = scene.ShowClockSeconds ? scene.Now.ToString("H:mm:ss") : scene.Now.ToString("H:mm");
	}

	private UIElement BuildContent()
	{
		var right = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			VerticalAlignment = VerticalAlignment.Center,
			HorizontalAlignment = HorizontalAlignment.Right,
			Margin = new Thickness(0, 0, 10, 0)
		};
		AddButton(right, _input, TrayCardKind.ControlCenter, "Input language and controls");
		AddButton(right, _network, TrayCardKind.ControlCenter, "Network and controls");
		AddButton(right, _volume, TrayCardKind.Sound, "Sound");
		AddButton(right, _battery, TrayCardKind.ControlCenter, "Battery and controls");
		AddButton(right, _clock, TrayCardKind.Calendar, "Calendar");
		return new Border
		{
			Background = new SolidColorBrush(Color.FromArgb(192, 20, 22, 28)),
			BorderBrush = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255)),
			BorderThickness = new Thickness(0, 0, 0, 1),
			Child = right
		};
	}

	private void AddButton(Panel panel, TextBlock label, TrayCardKind kind, string tooltip)
	{
		var button = new Button
		{
			Content = label,
			Padding = new Thickness(9, 1, 9, 1),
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
			var strip = TrayHostBounds;
			var left = button.PointToScreen(new Point()).X;
			var right = button.PointToScreen(new Point(button.ActualWidth, 0)).X;
			_openCard(new SKRectI((int)Math.Round(left), strip.Top, (int)Math.Round(right), strip.Bottom), kind);
		};
		panel.Children.Add(button);
	}

	private void PlaceOnPrimaryDisplay()
	{
		if (!IsLoaded || TrayHostBounds is not { Width: > 0 } bounds) return;
		Width = bounds.Width / VisualTreeHelper.GetDpi(this).DpiScaleX;
		Win32NativeApi.SetWindowPos(new WindowInteropHelper(this).Handle, 0, bounds.Left, bounds.Top, bounds.Width, bounds.Height, 0x0014u);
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
