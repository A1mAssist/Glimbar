using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shell;
using Glimbar.Platform.Interop;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace Glimbar.Windowing;

internal sealed partial class WindowChromeService : IDisposable
{
	private readonly ThemeService _theme;
	private readonly Func<nint, bool> _isWindowHitTestable;
	private readonly ChromaShaderService _chromaShaders = new();
	private readonly RoutedEventHandler _loadedHandler;
	private bool _loadedClassHandlerRegistered;

	internal WindowChromeService(ThemeService theme, Func<nint, bool>? isWindowHitTestable = null)
	{
		_theme = theme;
		_isWindowHitTestable = isWindowHitTestable ?? (_ => false);
		_loadedHandler = OnElementLoaded;
	}

	[DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute")]
	private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int valueSize);

	internal void TryDragWindow(Window window)
	{
		try
		{
			window.DragMove();
		}
		catch (InvalidOperationException)
		{
			// The mouse may have been released before WPF started the drag.
			return;
		}
	}

	internal bool UseNativeWindowFrame() =>
		DwmWindowEffects.SupportsRoundedCorners() || Environment.GetEnvironmentVariable("GLIMBAR_NATIVE_FRAME") == "1";

	internal void ConfigureDialogWindow(Window window, FrameworkElement content, double radius, bool resizable, bool useLiquidGlass = false, bool useCustomCorners = false, bool transparentSurface = false)
	{
		PrepareDialogWindow(window, content, resizable);
		if (transparentSurface)
		{
			// A WPF-drawn card keeps the frame, border, shadow and page in one visual,
			// so the settings window can animate as a single surface instead of letting
			// the native frame appear before its content has finished drawing.
			ConfigureTransparentWindow(window, content, radius, resizable);
		}
		else if (UseNativeWindowFrame())
		{
			ConfigureStandardWindow(window, content, resizable, useLiquidGlass, useCustomCorners);
		}
		else if (_theme.GlassEnabled)
		{
			ConfigureBorderlessWindow(window, content, radius, resizable, useLiquidGlass, useCustomCorners);
		}
		else
		{
			ConfigureTransparentWindow(window, content, radius, resizable);
		}
	}

	internal void ConfigureTransparentPopup(Window window, FrameworkElement content)
	{
		PrepareDialogWindow(window, content, resizable: false);
		EnsureLoadedClassHandler();
		window.ContentRendered += (_, _) => EnableClearType(window);
		window.WindowStyle = WindowStyle.None;
		window.AllowsTransparency = true;
		window.Background = Brushes.Transparent;
		window.Content = content;
	}

	private void PrepareDialogWindow(Window window, FrameworkElement content, bool resizable)
	{
		_theme.ApplyWindowThemeResources(window);
		window.UseLayoutRounding = true;
		window.SnapsToDevicePixels = true;
		window.ResizeMode = (resizable ? ResizeMode.CanResize : ResizeMode.NoResize);
		double scale = ClampWindowScale(window, _theme.UiScale);
		TextOptions.SetTextFormattingMode(window, TextFormattingMode.Ideal);
		TextOptions.SetTextRenderingMode(window, TextRenderingMode.ClearType);
		if (scale > 1.001)
		{
			content.LayoutTransform = new ScaleTransform(scale, scale);
			ApplyWindowScale(window, scale);
		}
	}

	private static double ClampWindowScale(Window window, double scale)
	{
		if (window.ResizeMode == ResizeMode.CanResize)
		{
			return scale;
		}
		Rect workArea = SystemParameters.WorkArea;
		if (!double.IsNaN(window.Width) && window.Width > 0.0)
		{
			scale = Math.Min(scale, (workArea.Width - 40.0) / window.Width);
		}
		if (!double.IsNaN(window.Height) && window.Height > 0.0)
		{
			scale = Math.Min(scale, (workArea.Height - 40.0) / window.Height);
		}
		return Math.Max(1.0, scale);
	}

	private static void ApplyWindowScale(Window window, double scale)
	{
		Rect workArea = SystemParameters.WorkArea;
		if (!double.IsNaN(window.Width))
		{
			window.Width = Math.Min(window.Width * scale, workArea.Width - 40.0);
		}
		if (!double.IsNaN(window.Height))
		{
			window.Height = Math.Min(window.Height * scale, workArea.Height - 40.0);
		}
		window.MinWidth = Math.Min(window.MinWidth * scale, workArea.Width - 40.0);
		window.MinHeight = Math.Min(window.MinHeight * scale, workArea.Height - 40.0);
	}

	private void ConfigureStandardWindow(Window window, FrameworkElement content, bool resizable, bool useLiquidGlass = false, bool useCustomCorners = false)
	{
		window.AllowsTransparency = false;
		window.WindowStyle = WindowStyle.SingleBorderWindow;
		window.Background = _theme.WindowSurfaceBrush;
		Border border = new Border
		{
			Background = _theme.WindowSurfaceBrush,
			Child = content
		};
		if (_theme.ChromaFinish is { } finish)
		{
			ChromaWindowHost.Attach(border, finish, 8.0, _isWindowHitTestable, _chromaShaders);
		}
		window.Content = border;
		if (useCustomCorners)
		{
			WindowBackdrop.AttachWithCornerRadius(window, border, 0.0, _theme.GetSurfaceColor(), _theme.GlassEnabled, 8.0, () => _theme.ShowGarland);
		}
		else
		{
			WindowBackdrop.Attach(window, border, 0.0, _theme.GetSurfaceColor(), _theme.GlassEnabled, useLiquidGlass, () => _theme.ShowGarland);
		}
		WindowChrome.SetWindowChrome(window, new WindowChrome
		{
			CaptionHeight = 0.0,
			GlassFrameThickness = new Thickness(0.0),
			CornerRadius = new CornerRadius(0.0),
			ResizeBorderThickness = (resizable ? new Thickness(6.0) : new Thickness(0.0)),
			UseAeroCaptionButtons = false
		});
		window.SourceInitialized += delegate
		{
			nint handle = new WindowInteropHelper(window).Handle;
			int darkMode = 1;
			DwmSetWindowAttribute(handle, 20, ref darkMode, 4);
			int cornerPreference = 2;
			DwmSetWindowAttribute(handle, 33, ref cornerPreference, 4);
			int borderColor = ((useCustomCorners && _theme.GlassEnabled) ? (-2) : 4209210);
			DwmSetWindowAttribute(handle, 34, ref borderColor, 4);
		};
	}

	private void PrepareFramelessWindow(Window window, bool transparent)
	{
		EnsureLoadedClassHandler();
		window.ContentRendered += (_, _) => EnableClearType(window);
		window.WindowStyle = WindowStyle.None;
		window.AllowsTransparency = transparent;
		if (!transparent)
			window.ResizeMode = ResizeMode.NoResize;
		window.Background = Brushes.Transparent;

		// Leave ten DIPs on each edge for the shadow, including at minimum size.
		if (!double.IsNaN(window.Width))
			window.Width += 20;
		if (!double.IsNaN(window.Height))
			window.Height += 20;
		window.MinWidth += 20;
		window.MinHeight += 20;
	}

	private Border CreateWindowBorder(FrameworkElement content, double radius, bool showBorder) => new()
	{
		Background = _theme.WindowSurfaceBrush,
		CornerRadius = new CornerRadius(radius),
		BorderBrush = _theme.ControlBorderBrush,
		BorderThickness = new Thickness(showBorder ? 1 : 0),
		Child = content
	};

	private Grid WrapWindowShadow(Window window, Border border, FrameworkElement content, double radius)
	{
		var shadowEffect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 2, Opacity = 0.32, Color = Colors.Black };
		var cached = new BitmapCache();
		var shadow = new Border
		{
			Background = _theme.WindowSurfaceBrush,
			CornerRadius = new CornerRadius(radius),
			Effect = shadowEffect,
			CacheMode = cached
		};
		RenderOptions.SetClearTypeHint(border, ClearTypeHint.Enabled);
		ApplyRoundedClip(content, (radius - 1) / Math.Max(1, _theme.UiScale));
		var wrapper = new Grid { Margin = new Thickness(10), Children = { shadow, border } };
		void UpdateMaximizedEdge(object? sender, EventArgs args)
		{
			bool maximized = window.WindowState == WindowState.Maximized;
			wrapper.Margin = maximized ? new Thickness(0) : new Thickness(10);
			shadow.Effect = maximized ? null : shadowEffect;
			shadow.CacheMode = maximized ? null : cached;
		}
		window.StateChanged += UpdateMaximizedEdge;
		UpdateMaximizedEdge(window, EventArgs.Empty);
		return wrapper;
	}

	private void ConfigureTransparentWindow(Window window, FrameworkElement content, double radius, bool resizable)
	{
		PrepareFramelessWindow(window, transparent: true);
		var border = CreateWindowBorder(content, radius, showBorder: true);
		WindowBackdrop.Attach(window, border, 10, _theme.GetSurfaceColor(), _theme.GlassEnabled, showGarland: () => _theme.ShowGarland);
		if (_theme.ChromaFinish is { } finish)
			ChromaWindowHost.Attach(border, finish, radius, _isWindowHitTestable, _chromaShaders);
		window.Content = WrapWindowShadow(window, border, content, radius);
		if (resizable)
		{
			WindowChrome.SetWindowChrome(window, new WindowChrome
			{
				CaptionHeight = 0,
				CornerRadius = new CornerRadius(0),
				GlassFrameThickness = new Thickness(0),
				ResizeBorderThickness = new Thickness(10),
				UseAeroCaptionButtons = false
			});
		}
	}

	private void ConfigureBorderlessWindow(Window window, FrameworkElement content, double radius,
		bool resizable, bool useLiquidGlass, bool useCustomCorners)
	{
		PrepareFramelessWindow(window, transparent: false);
		WindowChrome.SetWindowChrome(window, new WindowChrome
		{
			CaptionHeight = 0,
			GlassFrameThickness = new Thickness(-1),
			CornerRadius = new CornerRadius(0),
			ResizeBorderThickness = new Thickness(0),
			UseAeroCaptionButtons = false
		});
		var border = CreateWindowBorder(content, radius, showBorder: !useCustomCorners);
		if (useCustomCorners)
			WindowBackdrop.AttachWithCornerRadius(window, border, 10, _theme.GetSurfaceColor(), true, radius, () => _theme.ShowGarland);
		else
			WindowBackdrop.Attach(window, border, 10, _theme.GetSurfaceColor(), true, useLiquidGlass, () => _theme.ShowGarland);

		var root = new Grid { Children = { WrapWindowShadow(window, border, content, radius) } };
		if (resizable)
			AddResizeGrips(window, root);
		window.Content = root;
	}

	private static void AddResizeGrips(Window window, Grid grid)
	{
		(HorizontalAlignment, VerticalAlignment, int, int, Cursor)[] grips =
		[
			(HorizontalAlignment.Left, VerticalAlignment.Stretch, -1, 0, Cursors.SizeWE),
			(HorizontalAlignment.Right, VerticalAlignment.Stretch, 1, 0, Cursors.SizeWE),
			(HorizontalAlignment.Stretch, VerticalAlignment.Top, 0, -1, Cursors.SizeNS),
			(HorizontalAlignment.Stretch, VerticalAlignment.Bottom, 0, 1, Cursors.SizeNS),
			(HorizontalAlignment.Left, VerticalAlignment.Top, -1, -1, Cursors.SizeNWSE),
			(HorizontalAlignment.Right, VerticalAlignment.Bottom, 1, 1, Cursors.SizeNWSE),
			(HorizontalAlignment.Right, VerticalAlignment.Top, 1, -1, Cursors.SizeNESW),
			(HorizontalAlignment.Left, VerticalAlignment.Bottom, -1, 1, Cursors.SizeNESW)
		];
		foreach (var (horizontal, vertical, edgeX, edgeY, cursor) in grips)
		{
			double size = edgeX != 0 && edgeY != 0 ? 20 : 10;
			var grip = new Rectangle
			{
				Fill = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
				HorizontalAlignment = horizontal,
				VerticalAlignment = vertical,
				Width = edgeX == 0 ? double.NaN : size,
				Height = edgeY == 0 ? double.NaN : size,
				Cursor = cursor
			};
			AttachResizeDrag(window, grip, edgeX, edgeY);
			grid.Children.Add(grip);
		}
	}

	private static void AttachResizeDrag(Window window, Rectangle grip, int edgeX, int edgeY)
	{
		PixelPoint start = default;
		NativeRect initial = default;
		grip.MouseLeftButtonDown += (_, args) =>
		{
			nint handle = new WindowInteropHelper(window).Handle;
			if (handle != 0 && window.WindowState == WindowState.Normal &&
				Win32NativeApi.GetCursorPos(out start) && Win32NativeApi.GetWindowRect(handle, out initial))
			{
				grip.CaptureMouse();
				args.Handled = true;
			}
		};
		grip.MouseMove += (_, _) =>
		{
			if (!grip.IsMouseCaptured || !Win32NativeApi.GetCursorPos(out var cursor))
				return;

			nint handle = new WindowInteropHelper(window).Handle;
			double scale = Win32NativeApi.GetDpiForWindow(handle) / 96.0;
			var bounds = ResizeFromEdge(initial, edgeX, edgeY, cursor.X - start.X, cursor.Y - start.Y,
				(int)Math.Ceiling(window.MinWidth * scale), (int)Math.Ceiling(window.MinHeight * scale));
			Win32NativeApi.SetWindowPos(handle, 0, bounds.Left, bounds.Top, bounds.Width, bounds.Height, 20u);
		};
		grip.MouseLeftButtonUp += (_, _) => grip.ReleaseMouseCapture();
	}

	internal static NativeRect ResizeFromEdge(NativeRect bounds, int edgeX, int edgeY, int dx, int dy, int minWidth, int minHeight)
	{
		if (edgeX < 0)
			bounds.Left = Math.Min(bounds.Left + dx, bounds.Right - minWidth);
		else if (edgeX > 0)
			bounds.Right = Math.Max(bounds.Right + dx, bounds.Left + minWidth);
		if (edgeY < 0)
			bounds.Top = Math.Min(bounds.Top + dy, bounds.Bottom - minHeight);
		else if (edgeY > 0)
			bounds.Bottom = Math.Max(bounds.Bottom + dy, bounds.Top + minHeight);
		return bounds;
	}

	public void Dispose()
	{
		if (_loadedClassHandlerRegistered)
		{
			_loadedClassHandlerRegistered = false;
		}
	}
}
