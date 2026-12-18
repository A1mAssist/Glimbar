using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Rendering;
using SkiaSharp;

namespace Glimbar.Windowing;

internal static class ChromaWindowHost
{
	public static void Attach(Border hostBorder, ChromaFinish finish, double radius, Func<nint, bool> isWindowHitTestable, ChromaShaderService shaders)
	{
		var host = new SurfaceHost(hostBorder, finish.WithExtendedHold(), radius, isWindowHitTestable, shaders);
		hostBorder.Loaded += host.OnLoaded;
		hostBorder.Unloaded += host.OnUnloaded;
		hostBorder.SizeChanged += host.OnSizeChanged;
	}

	private sealed class SurfaceHost(Border border, ChromaFinish finish, double radius, Func<nint, bool> isWindowHitTestable, ChromaShaderService shaders)
	{
		private readonly Rectangle _overlay = ChromaWindowSurface.CreateOverlayRectangle(border);
		private DispatcherTimer? _resizeTimer;
		private Window? _window;
		private ChromaWindowSurface? _surface;
		private (int Width, int Height, double Scale) _drawnSize;

		public void OnLoaded(object sender, RoutedEventArgs args)
		{
			Window? window = Window.GetWindow(border);
			if (_window != null)
			{
				_window.DpiChanged -= OnDpiChanged;
			}
			if (_window != window)
			{
				_surface?.Dispose();
				_surface = null;
				_drawnSize = default;
			}
			_window = window;
			if (window != null)
			{
				window.DpiChanged += OnDpiChanged;
			}
			Draw("shown");
		}

		public void OnUnloaded(object sender, RoutedEventArgs args)
		{
			_resizeTimer?.Stop();
			if (_window != null)
			{
				_window.DpiChanged -= OnDpiChanged;
				_window = null;
			}
			_surface?.Dispose();
			_surface = null;
			_drawnSize = default;
		}

		private void OnDpiChanged(object sender, DpiChangedEventArgs args) => Draw("scale");

		public void OnSizeChanged(object sender, SizeChangedEventArgs args)
		{
			if (!border.IsLoaded || args.NewSize.Width < 2 || args.NewSize.Height < 2)
			{
				return;
			}
			if (_resizeTimer == null)
			{
				_resizeTimer = new DispatcherTimer(DispatcherPriority.Background, border.Dispatcher)
				{
					Interval = TimeSpan.FromMilliseconds(120)
				};
				_resizeTimer.Tick += OnResizeSettled;
			}
			_resizeTimer.Stop();
			_resizeTimer.Start();
		}

		private void OnResizeSettled(object? sender, EventArgs args) => Draw("size");

		private void Draw(string reason)
		{
			_resizeTimer?.Stop();
			long started = Stopwatch.GetTimestamp();
			try
			{
				DpiScale dpi = VisualTreeHelper.GetDpi(border);
				int width = (int)Math.Round(border.ActualWidth * dpi.DpiScaleX);
				int height = (int)Math.Round(border.ActualHeight * dpi.DpiScaleY);
				if (width < 2 || height < 2 || _drawnSize == (width, height, dpi.DpiScaleX))
				{
					return;
				}

				double scaledRadius = radius * dpi.DpiScaleX;
				byte[]? pixels = ChromaShader.RenderSurfacePixels(finish, SKRect.Create(width, height),
					width, height, (float)scaledRadius, (float)dpi.DpiScaleX);
				if (pixels == null)
				{
					return;
				}

				var bitmap = BitmapSource.Create(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY,
					PixelFormats.Pbgra32, null, pixels, width * 4);
				bitmap.Freeze();
				var brush = new ImageBrush(bitmap) { Stretch = Stretch.Fill };
				brush.Freeze();
				border.Background = brush;
				_drawnSize = (width, height, dpi.DpiScaleX);
				if (_window != null)
				{
					_surface ??= new ChromaWindowSurface(_window, border, _overlay, finish, isWindowHitTestable, shaders);
					_surface.UpdateSurface(brush, width, height, scaledRadius, dpi.DpiScaleX);
				}
				if (TaskbarActivator.LoopDebugEnabled)
				{
					long elapsedMs = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
					AppLogger.Log($"Chroma window surface: {width}x{height} drawn in {elapsedMs} ms ({reason})");
				}
			}
			catch (Exception exception)
			{
				AppLogger.Log("Chroma window surface: " + exception.Message);
			}
		}
	}
}
