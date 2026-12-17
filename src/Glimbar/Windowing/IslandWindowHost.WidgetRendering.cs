using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Rendering;
using SkiaSharp;
using Image = System.Windows.Controls.Image;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	public static void PublishTilePicture(string tile, TilePicture picture)
	{
		if (_pendingTilePictures.Publish(tile, picture))
			QueueWidgetUpdate(() => GetUiDispatcher().BeginInvoke(DispatcherPriority.Background, new Action(FlushPendingTilePictures)),
				() => _pendingTilePictures.Flush(static (_, _) => { }));
	}

	internal static void QueueWidgetUpdate(Func<DispatcherOperation> enqueue, Action discard)
	{
		DispatcherOperation operation;
		try
		{
			operation = enqueue();
		}
		catch
		{
			discard();
			throw;
		}

		// Shutdown can abort an operation before the handler is attached, or during the status check.
		Action? pending = discard;
		operation.Aborted += OnAborted;
		if (operation.Status == DispatcherOperationStatus.Aborted)
			OnAborted(operation, EventArgs.Empty);

		void OnAborted(object? sender, EventArgs args) => Interlocked.Exchange(ref pending, null)?.Invoke();
	}

	private static void FlushPendingTilePictures()
	{
		_pendingTilePictures.Flush((tile, picture) =>
		{
			if (!_widgetWindows.TryGetValue(tile, out var window)) return;
			bool resized = ResizeWindowToPicture(window, picture, tile);
			RegisterTileWindow(tile, window);
			ConstrainWidgetWindow(tile, window, commit: true);
			if (resized)
			{
				window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
				{
					if (window.IsLoaded)
						ConstrainWidgetWindow(tile, window, commit: true);
				}));
			}
			// WPF owns its copy now. Only the hit regions are needed between frames.
			_tilePictures[tile] = new TilePicture([], picture.Width, picture.Height, picture.WidthDip, picture.HeightDip, picture.Hits);
			LogWidgetHitRegions(tile, window, picture);
		});
	}

	private static void LogWidgetHitRegions(string tile, Window window, TilePicture picture)
	{
		if (!TaskbarActivator.LoopDebugEnabled)
			return;
		nint handle = new WindowInteropHelper(window).Handle;
		if (handle == 0 || picture.WidthDip <= 0 || !Win32NativeApi.GetWindowRect(handle, out var bounds))
			return;

		double scale = picture.Width / picture.WidthDip;
		string FormatHit(TileHit target)
		{
			int x = bounds.Left + (int)(target.Rect.Left * scale);
			int y = bounds.Top + (int)(target.Rect.Top * scale);
			int right = bounds.Left + (int)(target.Rect.Right * scale);
			int bottom = bounds.Top + (int)(target.Rect.Bottom * scale);
			return $"{target.Hit.Kind}{target.Hit.Index}=({x},{y})-({right},{bottom})";
		}

		string hits = string.Join(", ", (picture.Hits ?? Array.Empty<TileHit>()).Select(FormatHit));
		string message = $"Widgets: {tile} on the desktop at ({bounds.Left},{bounds.Top})-({bounds.Right},{bounds.Bottom}), buttons: {(hits.Length > 0 ? hits : "none")}";
		if (!_tileLogSignatures.TryGetValue(tile, out var previous) || previous != message)
		{
			_tileLogSignatures[tile] = message;
			AppLogger.Log(message);
		}
	}

	private static void EnableSoftwareRendering(Window window, bool transparentPlaceholder)
	{
		const int extendedStyle = -20;
		const int layered = 0x80000;
		nint handle = new WindowInteropHelper(window).Handle;
		var source = HwndSource.FromHwnd(handle);
		if (source?.CompositionTarget is { } target)
			target.RenderMode = RenderMode.SoftwareOnly;

		var surface = new LayeredWidgetSurface();
		surface.WindowMessageHook = delegate (nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
		{
			switch (message)
			{
				case 15: // WM_PAINT
					Win32NativeApi.ValidateRect(hwnd, 0);
					surface.UpdateWindow(hwnd);
					handled = true;
					return 0;
				case 20: // WM_ERASEBKGND
					handled = true;
					return 1;
				case 133: // WM_NCPAINT
					handled = true;
					return 0;
				case 71: // WM_WINDOWPOSCHANGED
					surface.ScheduleUpdate(window.Dispatcher, hwnd);
					break;
				case 124 when wParam == extendedStyle: // WM_STYLECHANGING
					int newStyle = Marshal.ReadInt32(lParam, 4);
					Marshal.WriteInt32(lParam, 4, newStyle | layered);
					handled = true;
					break;
			}
			return 0;
		};
		source?.AddHook(surface.WindowMessageHook);
		long style = Win32NativeApi.GetWindowLongPtr(handle, extendedStyle);
		Win32NativeApi.SetWindowLongPtr(handle, extendedStyle, (nint)(style | layered));
		_widgetSurfaces[window] = surface;
		DrawInitialWidgetSurface(surface, handle, VisualTreeHelper.GetDpi(window).DpiScaleX, transparentPlaceholder);
	}

	private static unsafe void DrawInitialWidgetSurface(LayeredWidgetSurface surface, nint handle, double scale, bool transparent)
	{
		int width = (int)Math.Ceiling(230 * scale);
		int height = (int)Math.Ceiling(92 * scale);
		var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
		using var canvas = SKSurface.Create(info);
		if (canvas == null)
			return;

		canvas.Canvas.Clear(SKColors.Transparent);
		using var paint = new SKPaint
		{
			IsAntialias = true,
			Color = transparent ? new SKColor(0, 0, 0, 1) : new SKColor(22, 22, 24, 230)
		};
		float radius = (float)(20 * scale);
		canvas.Canvas.DrawRoundRect(SKRect.Create(width, height), radius, radius, paint);
		byte[] pixels = new byte[width * height * 4];
		fixed (byte* destination = pixels)
		{
			if (!canvas.ReadPixels(info, (nint)destination, width * 4, 0, 0))
				return;
		}
		surface.Update(handle, pixels, width, height);
	}

	private static bool ResizeWindowToPicture(Window window, TilePicture picture, string? tile = null)
	{
		WidgetContextMenu? context = tile != null && _widgetContexts.TryGetValue(tile, out WidgetContextMenu? contextValue)
			? contextValue : null;
		bool resized = false;
		if (Math.Abs(window.Width - picture.WidthDip) > 0.5)
		{
			window.Width = picture.WidthDip;
			resized = true;
		}
		if (Math.Abs(window.Height - picture.HeightDip) > 0.5)
		{
			window.Height = picture.HeightDip;
			resized = true;
		}
		if (_widgetSurfaces.TryGetValue(window, out LayeredWidgetSurface? surface))
		{
			if (picture.WidthDip > 0)
				context?.SetRenderDpiScale(picture.Width / picture.WidthDip);
			surface.Update(new WindowInteropHelper(window).Handle, picture.Pixels, picture.Width, picture.Height,
				context?.GetSurfaceChrome() ?? WidgetSurfaceChrome.Hidden);
			return resized;
		}
		WriteableBitmap? writeableBitmap = window.Tag as WriteableBitmap;
		Image? image = window.Content is Grid root && root.Children.Count > 0
			? root.Children[0] as Image
			: null;
		if (writeableBitmap == null || writeableBitmap.PixelWidth != picture.Width || writeableBitmap.PixelHeight != picture.Height)
		{
			writeableBitmap = new WriteableBitmap(picture.Width, picture.Height, 96.0, 96.0, PixelFormats.Pbgra32, null);
			window.Tag = writeableBitmap;
			image = new Image
			{
				Source = writeableBitmap,
				Width = picture.WidthDip,
				Height = picture.HeightDip,
				Stretch = Stretch.Fill,
				SnapsToDevicePixels = true
			};
			RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
			var grid = new Grid();
			grid.Children.Add(image);
			if (context != null)
			{
				Border grip = CreateWidgetGripVisual();
				grid.Children.Add(grip);
				context.AttachGripVisual(grip);
			}
			window.Content = grid;
		}
		else if (image != null)
		{
			image.Width = picture.WidthDip;
			image.Height = picture.HeightDip;
		}
		writeableBitmap.WritePixels(new Int32Rect(0, 0, picture.Width, picture.Height), picture.Pixels, picture.Width * 4, 0);
		return resized;
	}

	private static Border CreateWidgetGripVisual()
	{
		var canvas = new Canvas { Width = 22.0, Height = 22.0, IsHitTestVisible = false };
		canvas.Children.Add(new Line
		{
			X1 = 7.5, Y1 = 7.5, X2 = 15.5, Y2 = 15.5,
			Stroke = Brushes.White, StrokeThickness = 1.6,
			StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
		});
		canvas.Children.Add(new Line
		{
			X1 = 15.5, Y1 = 15.5, X2 = 10.2, Y2 = 15.5,
			Stroke = Brushes.White, StrokeThickness = 1.6,
			StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
		});
		canvas.Children.Add(new Line
		{
			X1 = 15.5, Y1 = 15.5, X2 = 15.5, Y2 = 10.2,
			Stroke = Brushes.White, StrokeThickness = 1.6,
			StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
		});
		return new Border
		{
			Width = 22.0,
			Height = 22.0,
			CornerRadius = new CornerRadius(7.0),
			Background = CreateArgbBrush(22, 24, 29, 192),
			BorderBrush = CreateArgbBrush(255, 255, 255, 84),
			BorderThickness = new Thickness(1.0),
			HorizontalAlignment = HorizontalAlignment.Right,
			VerticalAlignment = VerticalAlignment.Bottom,
			Margin = new Thickness(4.0),
			IsHitTestVisible = false,
			Child = canvas
		};
	}

	private static void SetClickThrough(Window window, bool enabled)
	{
		nint handle = new WindowInteropHelper(window).Handle;
		long extendedStyle = Win32NativeApi.GetWindowLongPtr(handle, -20);
		extendedStyle |= 0x8000080;
		if (enabled)
		{
			extendedStyle |= 0x80020;
		}
		Win32NativeApi.SetWindowLongPtr(handle, -20, (nint)extendedStyle);
	}
}
