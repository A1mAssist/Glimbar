using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Glimbar.Core.Formatting;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal sealed partial class WidgetWindowManager
{
	private const int WidgetMenuEditText = 1;
	private const int WidgetMenuBigger = 2;
	private const int WidgetMenuSmaller = 3;
	private const int WidgetMenuColour = 4;
	private const int WidgetMenuStyle = 5;
	private const int WidgetMenuLock = 6;
	private const int WidgetMenuSettings = 7;
	private const int WidgetMenuRemove = 8;
	private const int WidgetMenuResetSize = 9;
	private const int WidgetMenuArrange = 10;

	private List<TrayMenuItem> BuildWidgetMenuItems(string kind, bool isScrollableWidget, bool widgetsLocked, string? style)
	{
		var items = new List<TrayMenuItem>();
		if (kind == "Text")
		{
			items.Add(new TrayMenuItem(WidgetMenuEditText, GlimbarLocalization.Translate("Change text...")));
		}
		items.Add(new TrayMenuItem(WidgetMenuBigger, GlimbarLocalization.Translate("Bigger"),
			enabled: !widgetsLocked,
			shortcut: isScrollableWidget ? GlimbarLocalization.Translate("Ctrl+Scroll up") : GlimbarLocalization.Translate("Scroll up")));
		items.Add(new TrayMenuItem(WidgetMenuSmaller, GlimbarLocalization.Translate("Smaller"),
			enabled: !widgetsLocked,
			shortcut: isScrollableWidget ? GlimbarLocalization.Translate("Ctrl+Scroll down") : GlimbarLocalization.Translate("Scroll down")));
		items.Add(new TrayMenuItem(WidgetMenuResetSize, GlimbarLocalization.Translate("Reset size"), enabled: !widgetsLocked));
		if (WidgetTypeRules.IsStandalone(kind, style) && kind != "Text")
		{
			items.Add(new TrayMenuItem(WidgetMenuColour, GlimbarLocalization.Translate("Colour...")));
			if (kind == "Clock" && style == "date")
			{
				items.Add(new TrayMenuItem(WidgetMenuStyle, GlimbarLocalization.Translate("Style"), hasSubmenu: true));
			}
		}
		items.Add(TrayMenuItem.Separator);
		items.Add(new TrayMenuItem(WidgetMenuArrange, GlimbarLocalization.Translate("Arrange desktop widgets"), enabled: !widgetsLocked));
		items.Add(new TrayMenuItem(WidgetMenuLock, GlimbarLocalization.Translate("Lock widgets"), widgetsLocked));
		items.Add(new TrayMenuItem(WidgetMenuSettings, GlimbarLocalization.Translate("Widget settings")));
		items.Add(new TrayMenuItem(WidgetMenuRemove, GlimbarLocalization.Translate("Remove from desktop")));
		return items;
	}

	private List<TrayMenuItem> BuildWidgetStyleMenuItems(string? currentStyle)
	{
		var items = new List<TrayMenuItem>(DatePartFormatter.StylePresets.Count);
		for (int index = 0; index < DatePartFormatter.StylePresets.Count; index++)
		{
			var preset = DatePartFormatter.StylePresets[index];
			items.Add(new TrayMenuItem(index + 1, GlimbarLocalization.Translate(preset.Name), preset.Key == currentStyle));
		}
		return items;
	}

	private void ShowColorPickerFlyout(Action<string> onColorPicked)
	{
		string text = DatePartFormatter.ResolveHexColor(_services.DayClockColor) ?? "#FFFFFF";
		Window colorPicker = new Window
		{
			Title = GlimbarLocalization.Translate("Glimbar widget"),
			WindowStyle = WindowStyle.None,
			AllowsTransparency = true,
			Background = Brushes.Transparent,
			ShowInTaskbar = false,
			ResizeMode = ResizeMode.NoResize,
			SizeToContent = SizeToContent.WidthAndHeight,
			WindowStartupLocation = WindowStartupLocation.Manual,
			Topmost = true,
			Content = new Border
			{
				Background = _services.WindowSurfaceBrush,
				BorderBrush = _services.ControlBorderBrush,
				BorderThickness = new Thickness(1.0),
				CornerRadius = new CornerRadius(14.0),
				Padding = new Thickness(16.0),
				Child = new ColorWheelPicker(text, _services.PrimaryTextBrush, _services.BodyFontFamily, onColorPicked)
			}
		};
		_services.ApplyWindowThemeResources(colorPicker);
		colorPicker.Deactivated += delegate
		{
			colorPicker.Close();
		};
		colorPicker.KeyDown += (object obj, KeyEventArgs keyEvent) =>
		{
			if (keyEvent.Key == Key.Escape)
			{
				colorPicker.Close();
			}
		};
		Point point = Mouse.GetPosition(null);
		if (Win32NativeApi.GetCursorPos(out PixelPoint cursorPosition))
		{
			double dpiScaleX = VisualTreeHelper.GetDpi(Application.Current?.MainWindow ?? colorPicker).DpiScaleX;
			point = new Point((double)cursorPosition.X / dpiScaleX, (double)cursorPosition.Y / dpiScaleX);
		}
		colorPicker.Left = Math.Min(point.X, SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 190.0);
		colorPicker.Top = Math.Min(point.Y, SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 250.0);
		colorPicker.Show();
		colorPicker.Activate();
	}
}
