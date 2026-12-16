using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Glimbar.Core.Clipboard;
using Glimbar.Core.Common;
using Glimbar.Platform.Interop;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static void ShowPopupAt(Window window, FrameworkElement anchor, PopupPlacement? placement, bool animate, Action? onShown = null,
		bool showSystemBorder = true)
	{
		if (placement is not { } target)
		{
			window.Close();
			return;
		}

		var request = new PopupPlacementRequest
		{
			PopupWindow = window,
			AnimateOnShow = animate,
			AnimationTarget = anchor,
			OnShown = onShown,
			TargetPlacement = target,
			ShowSystemBorder = showSystemBorder
		};
		window.Closed += request.OnWindowClosed;
		if (animate)
		{
			anchor.RenderTransformOrigin = target.Origin;
			anchor.RenderTransform = new ScaleTransform(0.94, 0.94);
		}
		SetWindowBorderColor(window, false);
		if (!WindowBackdrop.RefreshRegion(window, target.Rect, 150, request.OnBackdropReady))
			request.SchedulePlacement();
	}

	private static void SetWindowBounds(Window window, PixelRect bounds)
	{
		nint handle = new WindowInteropHelper(window).Handle;
		Win32NativeApi.SetWindowPos(handle, Win32NativeApi.TopmostWindow, bounds.Left, bounds.Top, 0, 0, 17u);
		if (Win32NativeApi.GetWindowRect(handle, out var actual) && (actual.Left != bounds.Left || actual.Top != bounds.Top))
		{
			Win32NativeApi.SetWindowPos(handle, Win32NativeApi.TopmostWindow, bounds.Left, bounds.Top, 0, 0, 17u);
		}
	}

	private static void AnimatePopIn(FrameworkElement element)
	{
		CubicEasePreset easing = default;
		easing.EasingFunction = new CubicEase
		{
			EasingMode = EasingMode.EaseOut
		};
		element.RenderTransform.BeginAnimation(ScaleTransform.ScaleXProperty, CreatePopInAnimation(ref easing));
		element.RenderTransform.BeginAnimation(ScaleTransform.ScaleYProperty, CreatePopInAnimation(ref easing));
	}

	private static bool TryMeasurePopupOnMonitor(Window window, PixelPoint anchor, out NativeRect screen,
		out double scale, out int width, out int height)
	{
		screen = default;
		scale = 1;
		width = height = 0;
		nint handle = new WindowInteropHelper(window).Handle;
		if (handle == 0 || !Win32NativeApi.GetWindowRect(handle, out var bounds))
			return false;

		var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
		nint monitor = Win32NativeApi.MonitorFromPoint(anchor, 2u);
		if (!Win32NativeApi.GetMonitorInfo(monitor, ref info))
			return false;

		screen = info.Bounds;
		double windowScale = VisualTreeHelper.GetDpi(window).DpiScaleX;
		scale = Win32NativeApi.GetDpiForMonitor(monitor, 0, out var dpi, out _) == 0 && dpi != 0
			? dpi / 96.0 : windowScale;
		width = (int)Math.Round(bounds.Width * scale / windowScale);
		height = (int)Math.Round(bounds.Height * scale / windowScale);
		return true;
	}

	private static (int Left, int Top, int Right, int Bottom) GetElementScreenBounds(FrameworkElement element)
	{
		try
		{
			Point start = element.PointToScreen(new Point(0, 0));
			Point end = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));
			return ((int)Math.Round(Math.Min(start.X, end.X)), (int)Math.Round(Math.Min(start.Y, end.Y)),
				(int)Math.Round(Math.Max(start.X, end.X)), (int)Math.Round(Math.Max(start.Y, end.Y)));
		}
		catch (InvalidOperationException)
		{
			return default;
		}
	}

	private static PopupPlacement? ComputeFlyoutPlacement(Window window, (int Left, int Top, int Right, int Bottom) bar,
		(int Left, int Top, int Right, int Bottom) opener)
	{
		var center = new PixelPoint { X = (opener.Left + opener.Right) / 2, Y = (opener.Top + opener.Bottom) / 2 };
		if (!TryMeasurePopupOnMonitor(window, center, out var screen, out var scale, out var width, out var height))
			return null;

		int gap = (int)Math.Round(8 * scale);
		if (bar.Bottom - bar.Top <= bar.Right - bar.Left)
		{
			bool below = bar.Top - screen.Top < screen.Bottom - bar.Bottom;
			int y = below ? bar.Bottom + gap : bar.Top - gap - height;
			return ClampPopup(screen, center.X - width / 2, y, width, height, new Point(0.5, below ? 0 : 1));
		}

		bool right = bar.Left - screen.Left < screen.Right - bar.Right;
		int x = right ? bar.Right + gap : bar.Left - gap - width;
		return ClampPopup(screen, x, center.Y - height / 2, width, height, new Point(right ? 0 : 1, 0.5));
	}

	private static PopupPlacement? ComputePopupPlacementForPoint(Window window, PixelPoint anchorPoint,
		(int Left, int Top, int Right, int Bottom)? clearOf = null)
	{
		if (!TryMeasurePopupOnMonitor(window, anchorPoint, out var screen, out var scale, out var width, out var height))
			return null;
		return PlaceTrayMenu(screen, anchorPoint.X, anchorPoint.Y, width, height, (int)Math.Round(8 * scale),
			GlimbarLocalization.CurrentLanguage.RightToLeft, clearOf);
	}

	internal static PopupPlacement PlaceTrayMenu(NativeRect screen, int x, int y, int width, int height, int gap,
		bool rightToLeft, (int Left, int Top, int Right, int Bottom)? clearOf = null)
	{
		bool horizontalBar = clearOf is { } bounds && bounds.Bottom - bounds.Top <= bounds.Right - bounds.Left;
		bool right = ScreenOverlap.FitsHorizontally(x, width, screen.Left, screen.Right, rightToLeft);
		bool below = y + height <= screen.Bottom;
		if (clearOf is { } bar)
		{
			if (horizontalBar)
			{
				int aboveSpace = bar.Top - screen.Top;
				int belowSpace = screen.Bottom - bar.Bottom;
				below = height + gap <= belowSpace || (height + gap > aboveSpace && belowSpace >= aboveSpace);
				y = below ? bar.Bottom + gap : bar.Top - gap;
			}
			else
			{
				right = ChooseSide(screen.Left, screen.Right, bar.Left, bar.Right, width, gap, !rightToLeft);
				x = right ? bar.Right + gap : bar.Left - gap;
			}
		}
		int left = right ? x : x - width;
		int top = below ? y : y - height;
		return ClampPopup(screen, left, top, width, height,
			new Point(right ? 0 : 1, below ? 0 : 1));
	}

	private static bool ChooseSide(int screenStart, int screenEnd, int openerStart, int openerEnd,
		int popupExtent, int gap, bool preferEnd)
	{
		int before = openerStart - screenStart;
		int after = screenEnd - openerEnd;
		if (popupExtent + gap <= after) return true;
		if (popupExtent + gap <= before) return false;
		return after > before || (after == before && preferEnd);
	}

	internal static PopupPlacement PlaceSubmenu(NativeRect screen, (int Left, int Top, int Right, int Bottom) opener,
		int width, int height, int gap)
	{
		bool openRight = ChooseSide(screen.Left, screen.Right, opener.Left, opener.Right, width, gap, true);
		int x = openRight ? opener.Right + gap : opener.Left - gap - width;
		return ClampPopup(screen, x, opener.Top, width, height, new Point(openRight ? 0 : 1, 0));
	}

	private static (double Width, double Height) GetPopupMaxContentSize(PixelPoint anchor, double uiScale)
	{
		nint monitor = Win32NativeApi.MonitorFromPoint(anchor, 2u);
		var info = new MonitorInfo { Size = (uint)Marshal.SizeOf<MonitorInfo>() };
		if (!Win32NativeApi.GetMonitorInfo(monitor, ref info))
			return (double.PositiveInfinity, double.PositiveInfinity);

		double dpiScale = Win32NativeApi.GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 && dpi != 0
			? dpi / 96.0 : 1.0;
		return GetPopupMaxContentSize(info.Bounds, dpiScale, uiScale);
	}

	internal static (double Width, double Height) GetPopupMaxContentSize(NativeRect screen, double dpiScale, double uiScale)
	{
		double combinedScale = Math.Max(1, dpiScale) * Math.Max(1, uiScale);
		return (Math.Max(1, screen.Width - 64) / combinedScale,
			Math.Max(1, screen.Height - 64) / combinedScale);
	}

	private static PopupPlacement? ComputePopupPlacementForSubmenu(Window window, PixelRect opener)
	{
		var center = new PixelPoint { X = opener.Left + opener.Width / 2, Y = opener.Top + opener.Height / 2 };
		if (!TryMeasurePopupOnMonitor(window, center, out var screen, out var scale, out var width, out var height))
			return null;

		var openerBounds = (opener.Left, opener.Top, opener.Left + opener.Width, opener.Top + opener.Height);
		return PlaceSubmenu(screen, openerBounds, width, height, (int)Math.Round(4 * scale));
	}

	private static PopupPlacement ClampPopup(NativeRect screen, int x, int y, int width, int height, Point origin)
	{
		x = Math.Clamp(x, screen.Left, Math.Max(screen.Left, screen.Right - width));
		y = Math.Clamp(y, screen.Top, Math.Max(screen.Top, screen.Bottom - height));
		return new PopupPlacement(new PixelRect(x, y, width, height), origin);
	}

	private static void RunAfterFrames(Action action, int frameCount = 2)
	{
		int frames = 0;
		bool completed = false;
		var timeout = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(120) };
		CompositionTarget.Rendering += OnRendering;
		timeout.Tick += Complete;
		timeout.Start();

		void OnRendering(object? sender, EventArgs args)
		{
			if (++frames > frameCount)
				Complete(sender, args);
		}

		void Complete(object? sender, EventArgs args)
		{
			if (completed)
				return;
			completed = true;
			CompositionTarget.Rendering -= OnRendering;
			timeout.Stop();
			action();
		}
	}

	internal static DoubleAnimation CreatePopInAnimation(ref CubicEasePreset preset)
	{
		return new DoubleAnimation(0.94, 1.0, TimeSpan.FromMilliseconds(150L))
		{
			EasingFunction = preset.EasingFunction
		};
	}
}
