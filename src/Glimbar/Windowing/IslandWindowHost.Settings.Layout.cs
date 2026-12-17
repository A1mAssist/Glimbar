using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glimbar.Scene;
using Image = System.Windows.Controls.Image;
using Path = System.Windows.Shapes.Path;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static bool IsSideEdge(IslandPosition position) =>
		position is IslandPosition.LeftEdge or IslandPosition.RightEdge;

	private static (NativeRect Rect, float Radius)? GetSettingsMorphBounds(Window window)
	{
		if (window.WindowState != WindowState.Normal)
		{
			return null;
		}
		nint handle = new WindowInteropHelper(window).EnsureHandle();
		if (handle == 0)
		{
			return null;
		}
		Rect workArea = SystemParameters.WorkArea;
		if (window.WindowStartupLocation == WindowStartupLocation.CenterScreen || double.IsNaN(window.Left) || double.IsNaN(window.Top))
		{
			window.WindowStartupLocation = WindowStartupLocation.Manual;
			window.Left = workArea.Left + (workArea.Width - window.Width) / 2.0;
			window.Top = workArea.Top + (workArea.Height - window.Height) / 2.0;
		}
		double scale = (double)Win32NativeApi.GetDpiForWindow(handle) / 96.0;
		double inset = (UseNativeWindowFrame() ? 0.0 : 10.0);
		return (new NativeRect
		{
			Left = (int)Math.Round((window.Left + inset) * scale),
			Top = (int)Math.Round((window.Top + inset) * scale),
			Right = (int)Math.Round((window.Left + window.Width - inset) * scale),
			Bottom = (int)Math.Round((window.Top + window.Height - inset) * scale)
		}, (float)(16.0 * scale));
	}

	private static void ConstrainSettingsWindow(Window window)
	{
		Rect workArea = SystemParameters.WorkArea;
		double maxWidth = Math.Max(320.0, workArea.Width - 32.0);
		double maxHeight = Math.Max(320.0, workArea.Height - 32.0);
		window.MinWidth = Math.Min(window.MinWidth, maxWidth);
		window.MinHeight = Math.Min(window.MinHeight, maxHeight);
		if (!double.IsNaN(window.Width) && window.Width > maxWidth)
		{
			window.Width = maxWidth;
		}
		if (!double.IsNaN(window.Height) && window.Height > maxHeight)
		{
			window.Height = maxHeight;
		}
		if (!double.IsNaN(window.Left) && !double.IsNaN(window.Top) && window.WindowStartupLocation != WindowStartupLocation.CenterScreen)
		{
			if (window.Left < workArea.Left)
			{
				window.Left = workArea.Left;
			}
			if (window.Top < workArea.Top)
			{
				window.Top = workArea.Top;
			}
			if (window.Left + window.Width > workArea.Right)
			{
				window.Left = Math.Max(workArea.Left, workArea.Right - window.Width);
			}
			if (window.Top + window.Height > workArea.Bottom)
			{
				window.Top = Math.Max(workArea.Top, workArea.Bottom - window.Height);
			}
		}
	}

	private static void DisposeIslandSurfaces(DependencyObject root)
	{
		if (root is IslandSurfaceHost surface)
		{
			surface.Unload();
			return;
		}
		foreach (DependencyObject item in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
		{
			DisposeIslandSurfaces(item);
		}
	}

	private enum WindowControlGlyph
	{
		Minimize,
		Maximize,
		Restore
	}

	private static UIElement CreateDraggableSettingsRow(string title = "Settings", bool includeWindowControls = false)
	{
		Grid grid = new Grid();
		grid.Height = 56.0;
		grid.Background = Brushes.Transparent;
		grid.MouseLeftButtonDown += (object obj, MouseButtonEventArgs mouseButtonEvent) =>
		{
			if (Window.GetWindow((DependencyObject)obj) is { } window) TryDragWindow(window);
		};
		StackPanel stackPanel = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			Margin = new Thickness(22.0, 0.0, 0.0, 0.0),
			VerticalAlignment = VerticalAlignment.Center
		};
		BitmapImage? bitmapImage = GetWelcomeImage();
		if (bitmapImage != null)
		{
			stackPanel.Children.Add(new Image
			{
				Source = bitmapImage,
				Width = 26.0,
				Height = 26.0,
				Margin = new Thickness(0.0, 0.0, 10.0, 0.0),
				VerticalAlignment = VerticalAlignment.Center
			});
		}
		TextBlock textBlock = CreateTextBlock("Glimbar", _primaryTextBrush, 15.0, FontWeights.Bold);
		textBlock.VerticalAlignment = VerticalAlignment.Center;
		stackPanel.Children.Add(textBlock);
		TextBlock element = new TextBlock
		{
			Text = GetAppVersion(),
			Foreground = _mutedTextBrush,
			FontFamily = _monoFontFamily,
			FontSize = 10.5,
			Margin = new Thickness(10.0, 1.0, 0.0, 0.0),
			VerticalAlignment = VerticalAlignment.Center
		};
		stackPanel.Children.Add(element);
		grid.Children.Add(stackPanel);
		StackPanel controls = new StackPanel
		{
			Orientation = Orientation.Horizontal,
			HorizontalAlignment = HorizontalAlignment.Right,
			VerticalAlignment = VerticalAlignment.Center,
			Margin = new Thickness(0.0, 0.0, 14.0, 0.0)
		};
		grid.Children.Add(controls);
		Button closeButton = CreateWindowControlButton(CreateGlimbarIconMask(GlimbarIcon.X, 16.0), "Close");
		closeButton.Click += (object obj, RoutedEventArgs routedEvent) =>
		{
			Window.GetWindow((DependencyObject)obj)?.Close();
		};
		if (includeWindowControls)
		{
			Button minimizeButton = CreateWindowControlButton(CreateWindowControlGlyph(WindowControlGlyph.Minimize), "Minimize");
			minimizeButton.Click += (object obj, RoutedEventArgs routedEvent) =>
			{
				if (Window.GetWindow((DependencyObject)obj) is { } window)
				{
					window.WindowState = WindowState.Minimized;
				}
			};
			Button maximizeButton = CreateWindowControlButton(CreateWindowControlGlyph(WindowControlGlyph.Maximize), "Maximize");
			maximizeButton.Click += (object obj, RoutedEventArgs routedEvent) =>
			{
				if (Window.GetWindow((DependencyObject)obj) is { } window)
				{
					window.WindowState = (window.WindowState == WindowState.Maximized) ? WindowState.Normal : WindowState.Maximized;
				}
			};
			Window? observedWindow = null;
			void UpdateMaximizeButton()
			{
				if (observedWindow == null)
				{
					return;
				}
				bool restored = observedWindow.WindowState == WindowState.Maximized;
				maximizeButton.Content = CreateWindowControlGlyph(restored ? WindowControlGlyph.Restore : WindowControlGlyph.Maximize);
				string label = GlimbarLocalization.Translate(restored ? "Restore" : "Maximize");
				maximizeButton.ToolTip = label;
				AutomationProperties.SetName(maximizeButton, label);
			}
			void OnStateChanged(object? sender, EventArgs args) => UpdateMaximizeButton();
			grid.Loaded += (_, _) =>
			{
				Window? window = Window.GetWindow(grid);
				if (ReferenceEquals(window, observedWindow))
				{
					UpdateMaximizeButton();
					return;
				}
				if (observedWindow != null)
				{
					observedWindow.StateChanged -= OnStateChanged;
				}
				observedWindow = window;
				if (observedWindow != null)
				{
					observedWindow.StateChanged += OnStateChanged;
				}
				UpdateMaximizeButton();
			};
			grid.Unloaded += (_, _) =>
			{
				if (observedWindow != null)
				{
					observedWindow.StateChanged -= OnStateChanged;
					observedWindow = null;
				}
			};
			controls.Children.Add(minimizeButton);
			controls.Children.Add(maximizeButton);
		}
		controls.Children.Add(closeButton);
		return grid;
	}

	private static Button CreateWindowControlButton(FrameworkElement glyph, string labelKey)
	{
		Button button = new Button
		{
			Content = glyph,
			Width = 32.0,
			Height = 32.0,
			Background = Brushes.Transparent,
			BorderThickness = new Thickness(0.0),
			Foreground = _secondaryTextBrush,
			FontSize = 14.0,
			Cursor = Cursors.Hand
		};
		button.Template = CreateCardButtonTemplate();
		string label = GlimbarLocalization.Translate(labelKey);
		button.ToolTip = label;
		AutomationProperties.SetName(button, label);
		return button;
	}

	private static FrameworkElement CreateWindowControlGlyph(WindowControlGlyph glyph)
	{
		string data = glyph switch
		{
			WindowControlGlyph.Minimize => "M 1.5,6.5 H 10.5",
			WindowControlGlyph.Maximize => "M 2,2 H 10 V 10 H 2 Z",
			_ => "M 2,4 H 8 V 10 H 2 Z M 4,4 V 2 H 10 V 8 H 8"
		};
		return new Path
		{
			Width = 12.0,
			Height = 12.0,
			Data = Geometry.Parse(data),
			Stretch = Stretch.None,
			Stroke = _secondaryTextBrush,
			StrokeThickness = 1.35,
			StrokeStartLineCap = PenLineCap.Round,
			StrokeEndLineCap = PenLineCap.Round,
			StrokeLineJoin = PenLineJoin.Round,
			SnapsToDevicePixels = true
		};
	}
}
