using System;
using System.Collections.Generic;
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

internal sealed partial class WindowIconService
{
	private ImageSource? _appIcon;
	private readonly Dictionary<(GlimbarIcon, bool, int), ImageSource> _iconImageCache = new();

	internal void ApplyProcessWindowIcons(Window window)
	{
		Win32NativeApi.ApplyProcessIcons(new WindowInteropHelper(window).Handle);
	}

	internal ImageSource? GetApplicationIcon()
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

	internal FrameworkElement CreateGlimbarIconMask(GlimbarIcon icon, double size = 17.0, bool filled = false)
	{
		Rectangle rectangle = new Rectangle();
		rectangle.Width = size;
		rectangle.Height = size;
		rectangle.OpacityMask = new ImageBrush(RenderGlimbarIcon(icon, size, filled));
		rectangle.SnapsToDevicePixels = true;
		rectangle.SetBinding(Shape.FillProperty, new Binding("Foreground")
		{
			RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Control), 1)
		});
		return rectangle;
	}

	internal ImageSource RenderGlimbarIcon(GlimbarIcon icon, double size, bool filled = false)
	{
		int pixelSize = (int)Math.Ceiling(size * 3.0);
		if (_iconImageCache.TryGetValue((icon, filled, pixelSize), out ImageSource? value))
		{
			return value;
		}
		using SKBitmap bitmap = new SKBitmap(new SKImageInfo(pixelSize, pixelSize, SKColorType.Bgra8888, SKAlphaType.Premul));
		using (SKCanvas canvas = new SKCanvas(bitmap))
		{
			canvas.Clear(SKColors.Transparent);
			IconPainter.DrawIconInBounds(canvas, icon, SKRect.Create(0f, 0f, pixelSize, pixelSize), SKColors.White, filled);
		}
		BitmapSource bitmapSource = BitmapSource.Create(pixelSize, pixelSize, 96.0, 96.0, PixelFormats.Pbgra32, null, bitmap.Bytes, bitmap.RowBytes);
		bitmapSource.Freeze();
		_iconImageCache[(icon, filled, pixelSize)] = bitmapSource;
		return bitmapSource;
	}

	internal GlimbarIcon MapIconNameToGlimbarIcon(string iconName) => iconName switch
	{
		"General" => GlimbarIcon.Sliders,
		"Extensions" => GlimbarIcon.Puzzle,
		"Taskbar" => GlimbarIcon.PanelBottom,
		"MenuBar" => GlimbarIcon.PanelBottom,
		"Activities" => GlimbarIcon.Activity,
		"Windowing" => GlimbarIcon.AppWindow,
		"Launchpad" => GlimbarIcon.Rocket,
		"Widgets" => GlimbarIcon.Gauge,
		"Island" => GlimbarIcon.Island,
		"Panels" => GlimbarIcon.LayoutGrid,
		"Notifications" => GlimbarIcon.Bell,
		"Gaming" => GlimbarIcon.Gamepad,
		"Wallpaper" => GlimbarIcon.Image,
		"AI agents" => GlimbarIcon.Terminal,
		"Calls" => GlimbarIcon.Mic,
		"Capture center" => GlimbarIcon.Camera,
		"Online widgets" => GlimbarIcon.TrendingUp,
		"Tools" => GlimbarIcon.Zap,
		"About" => GlimbarIcon.Info,
		"Accessibility" => GlimbarIcon.Eye,
		"Appearance" => GlimbarIcon.Palette,
		"Keys" => GlimbarIcon.Keyboard,
		_ => GlimbarIcon.LayoutGrid
	};

	internal void ClearGlyphCache() => _iconImageCache.Clear();
}
