using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Glimbar.Core.Formatting;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static void AddWidgetSizeMenuItems(ContextMenu contextMenu, Action<int> onResizeStep, bool useCtrlGesture)
	{
		MenuItem biggerItem = new MenuItem
		{
			Header = GlimbarLocalization.Translate("Bigger"),
			InputGestureText = (useCtrlGesture ? GlimbarLocalization.Translate("Ctrl+Scroll up") : GlimbarLocalization.Translate("Scroll up"))
		};
		biggerItem.Click += delegate
		{
			onResizeStep(1);
		};
		MenuItem smallerItem = new MenuItem
		{
			Header = GlimbarLocalization.Translate("Smaller"),
			InputGestureText = (useCtrlGesture ? GlimbarLocalization.Translate("Ctrl+Scroll down") : GlimbarLocalization.Translate("Scroll down"))
		};
		smallerItem.Click += delegate
		{
			onResizeStep(-1);
		};
		contextMenu.Items.Add(biggerItem);
		contextMenu.Items.Add(smallerItem);
	}

	private static void AddWidgetStyleMenuItems(ContextMenu contextMenu, Action<string> onPickColor, Action<string>? restyled = null)
	{
		MenuItem colorItem = new MenuItem
		{
			Header = GlimbarLocalization.Translate("Colour...")
		};
		colorItem.Click += delegate
		{
			ShowColorPickerFlyout(onPickColor);
		};
		contextMenu.Items.Add(colorItem);
		if (restyled != null)
		{
			MenuItem styleMenu = new MenuItem
			{
				Header = GlimbarLocalization.Translate("Style")
			};
			foreach (var preset in DatePartFormatter.StylePresets)
			{
				string styleKey = preset.Key;
				MenuItem styleItem = new MenuItem
				{
					Header = GlimbarLocalization.Translate(preset.Name),
					IsCheckable = true
				};
				styleItem.Click += delegate
				{
					restyled(styleKey);
				};
				styleMenu.Items.Add(styleItem);
			}
			styleMenu.SubmenuOpened += delegate
			{
				int presetIndex = 0;
				foreach (var preset in DatePartFormatter.StylePresets)
				{
					string styleKey = preset.Key;
					((MenuItem)styleMenu.Items[presetIndex++]).IsChecked = styleKey == DayClockStyle;
				}
			};
			contextMenu.Items.Add(styleMenu);
		}
	}

	private static void ShowColorPickerFlyout(Action<string> onColorPicked)
	{
		string text = DatePartFormatter.ResolveHexColor(DayClockColor) ?? "#FFFFFF";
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
				Background = _windowSurfaceBrush,
				BorderBrush = _controlBorderBrush,
				BorderThickness = new Thickness(1.0),
				CornerRadius = new CornerRadius(14.0),
				Padding = new Thickness(16.0),
				Child = new ColorWheelPicker(text, _primaryTextBrush, _bodyFontFamily, onColorPicked)
			}
		};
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
