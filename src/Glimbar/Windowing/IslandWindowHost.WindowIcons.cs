using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Glimbar.App;
using Glimbar.Rendering;
using Glimbar.Scene;
using SkiaSharp;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static void ApplyProcessWindowIcons(Window window)
	{
		Win32NativeApi.ApplyProcessIcons(new WindowInteropHelper(window).Handle);
	}

	private static ImageSource? GetApplicationIcon()
	{
		if (_appIcon != null)
		{
			return _appIcon;
		}
		try
		{
			string? processPath = Environment.ProcessPath;
			if (processPath == null)
			{
				return null;
			}
			if (Win32NativeApi.ExtractIconEx(processPath, 0, out var largeIcon, out var smallIcon, 1u) == 0)
			{
				return null;
			}
			nint icon = ((largeIcon != 0) ? largeIcon : smallIcon);
			if (icon != 0)
			{
				_appIcon = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
				_appIcon.Freeze();
			}
			if (largeIcon != 0)
			{
				Win32NativeApi.DestroyIcon(largeIcon);
			}
			if (smallIcon != 0)
			{
				Win32NativeApi.DestroyIcon(smallIcon);
			}
		}
		catch (Exception exception)
		{
			AppLogger.Log("Window icon: " + exception.Message);
		}
		return _appIcon;
	}

	private static FrameworkElement CreateLucideIconMask(LucideIcon icon, double size = 17.0)
	{
		Rectangle rectangle = new Rectangle();
		rectangle.Width = size;
		rectangle.Height = size;
		rectangle.OpacityMask = new ImageBrush(RenderLucideIcon(icon, size));
		rectangle.SnapsToDevicePixels = true;
		rectangle.SetBinding(Shape.FillProperty, new Binding("Foreground")
		{
			RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Control), 1)
		});
		return rectangle;
	}

	private static ImageSource RenderLucideIcon(LucideIcon icon, double size)
	{
		int pixelSize = (int)Math.Ceiling(size * 3.0);
		if (_iconImageCache.TryGetValue((icon, pixelSize), out ImageSource? value))
		{
			return value;
		}
		using SKBitmap bitmap = new SKBitmap(new SKImageInfo(pixelSize, pixelSize, SKColorType.Bgra8888, SKAlphaType.Premul));
		using (SKCanvas canvas = new SKCanvas(bitmap))
		{
			canvas.Clear(SKColors.Transparent);
			IconPainter.DrawIconInBounds(canvas, icon, SKRect.Create(0f, 0f, pixelSize, pixelSize), SKColors.White);
		}
		BitmapSource bitmapSource = BitmapSource.Create(pixelSize, pixelSize, 96.0, 96.0, PixelFormats.Pbgra32, null, bitmap.Bytes, bitmap.RowBytes);
		bitmapSource.Freeze();
		_iconImageCache[(icon, pixelSize)] = bitmapSource;
		return bitmapSource;
	}

	private static LucideIcon MapIconNameToLucide(string iconName) => iconName switch
	{
		"General" => LucideIcon.Sliders,
		"Taskbar" => LucideIcon.PanelBottom,
		"Widgets" => LucideIcon.Gauge,
		"Island" => LucideIcon.AppWindow,
		"Panels" => LucideIcon.LayoutGrid,
		"Gaming" => LucideIcon.Gamepad,
		"Wallpaper" => LucideIcon.Image,
		"Streaming" => LucideIcon.Radio,
		"AI agents" => LucideIcon.Terminal,
		"Calls" => LucideIcon.Mic,
		"Tools" => LucideIcon.Zap,
		"About" => LucideIcon.Info,
		"Accessibility" => LucideIcon.Eye,
		"Appearance" => LucideIcon.Palette,
		"Keys" => LucideIcon.Keyboard,
		_ => LucideIcon.LayoutGrid
	};
}
