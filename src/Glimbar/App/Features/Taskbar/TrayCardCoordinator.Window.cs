using System;
using Glimbar.Core.Taskbar;
using System.Globalization;
using System.IO.Compression;
using Glimbar.Platform.Windows;
using System.Threading.Tasks;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using Windows.ApplicationModel.Appointments;
using Windows.UI.Notifications.Management;
using System.Windows.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Input;
using System.IO;
using System.Linq;
using SkiaSharp;
using Glimbar.Windowing;
using Brush = System.Windows.Media.Brush;
using W = System.Windows.Window;
using Glimbar.App.Features.Connectivity;
using Glimbar.App.Features.Notifications;

namespace Glimbar.App.Features.Taskbar;
internal sealed partial class TrayCardCoordinator
{
	private void AttachPlacement(W w, StackPanel body, TaskbarOverlayController? bar, SKRectI slot, int desiredHeight, bool topAnchored = false)
	{
		var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(slot.MidX, slot.MidY)).Bounds;
		if (!topAnchored && bar != null)
		{
			var bounds = bar.MonitorBounds;
			area = System.Drawing.Rectangle.FromLTRB(bounds.Left, bounds.Top, bounds.Right, bounds.Bottom);
		}

		var strip = bar?.StripScreenBounds ?? slot;
		int boundary = topAnchored ? slot.Bottom : Math.Min(slot.Top, strip.Top);
		if (!topAnchored && (boundary < area.Top + 100 || boundary > area.Bottom))
			boundary = slot.Top;
		int inset = 0;
		void Place()
		{
			if (_trayCard != w || !w.IsVisible)
				return;
			var hwnd = new WindowInteropHelper(w).Handle;
			if (!Win32NativeApi.GetWindowRect(hwnd, out var rect))
				return;
			int width = rect.Right - rect.Left, height = rect.Bottom - rect.Top;
			if (width < 1 || height < 1)
				return;
			int left = TrayCardPolicy.Left(slot.MidX, width, area.Left + inset, area.Right - inset);
			int top = topAnchored ? Math.Min(area.Bottom - height, boundary + inset) : Math.Max(area.Top, boundary - height - 6);
			if (rect.Left != left || rect.Top != top)
				Win32NativeApi.SetWindowPos(hwnd, 0, left, top, 0, 0, 21u);
		}

		void Fit()
		{
			if (_trayCard != w)
				return;
			var dpi = VisualTreeHelper.GetDpi(w);
			if (topAnchored) inset = (int)Math.Round(8 * dpi.DpiScaleX);
			int maxHeight = topAnchored ? area.Bottom - boundary - inset : boundary - area.Top - 6;
			double scale = Math.Min(1, Math.Min(Math.Max(100, maxHeight) / (dpi.DpiScaleY * desiredHeight), (area.Width - 2 * inset) / (352 * dpi.DpiScaleX)));
			body.LayoutTransform = new ScaleTransform(scale, scale);
			w.Width = 352 * scale;
			w.MaxHeight = Math.Max(100, maxHeight) / dpi.DpiScaleY;
			w.UpdateLayout();
			Place();
		}

		w.WindowStartupLocation = WindowStartupLocation.Manual;
		w.Left = slot.MidX - 176;
		w.Top = topAnchored ? boundary : Math.Max(area.Top, boundary - 575);
		w.Opacity = 0;
		w.Loaded += (_, _) =>
		{
			Fit();
			w.Opacity = 1;
		};
		w.SizeChanged += (_, _) => w.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(Place));
		w.DpiChanged += (_, _) => w.Dispatcher.BeginInvoke(new Action(Fit));
		long lastInside = Environment.TickCount64;
		var leave = new DispatcherTimer
		{
			Interval = TimeSpan.FromMilliseconds(100)
		};
		leave.Tick += (_, _) =>
		{
			if (_trayCard != w || !w.IsVisible || !Win32NativeApi.GetCursorPos(out var pt))
				return;
			if (!Win32NativeApi.GetWindowRect(new WindowInteropHelper(w).Handle, out var r))
				return;
			bool overCard = pt.X >= r.Left - 3 && pt.X < r.Right + 3 && pt.Y >= r.Top - 3 && pt.Y < r.Bottom + 3;
			bool bridge = pt.X >= slot.Left - 6 && pt.X <= slot.Right + 6 &&
				pt.Y >= Math.Min(slot.Top, r.Bottom) - 6 && pt.Y <= (topAnchored ? r.Top : slot.Bottom + 5);
			if (overCard || bridge || w.IsMouseCaptureWithin || (w.IsKeyboardFocusWithin && Keyboard.FocusedElement is not W && InputManager.Current.MostRecentInputDevice is KeyboardDevice))
				lastInside = Environment.TickCount64;
			else if (Environment.TickCount64 - lastInside >= TrayCardPolicy.LeaveDelayMs)
				w.Close();
		};
		w.Loaded += (_, _) =>
		{
			lastInside = Environment.TickCount64;
			leave.Start();
		};
		w.Closed += (_, _) => leave.Stop();
	}

	private DispatcherTimer AttachScrolling(W w, ScrollViewer scroll, double step)
	{
		var glide = new DispatcherTimer(DispatcherPriority.Render)
		{
			Interval = TimeSpan.FromMilliseconds(16)
		};
		var fade = new DispatcherTimer
		{
			Interval = TimeSpan.FromMilliseconds(750)
		};
		double destination = 0;
		ScrollBar? thumb = null;
		void Reveal()
		{
			if (thumb == null)
				return;
			thumb.BeginAnimation(UIElement.OpacityProperty, null);
			thumb.Opacity = 1;
			fade.Stop();
			fade.Start();
		}

		scroll.Loaded += (_, _) =>
		{
			if (thumb != null)
				return;
			thumb = scroll.Template.FindName("PART_VerticalScrollBar", scroll) as ScrollBar;
			if (thumb != null)
			{
				thumb.Opacity = 0;
				thumb.MouseEnter += (_, _) => Reveal();
				thumb.MouseLeave += (_, _) => Reveal();
			}
		};
		fade.Tick += (_, _) =>
		{
			if (thumb == null)
			{
				fade.Stop();
				return;
			}

			if (thumb.IsMouseOver || thumb.IsMouseCaptureWithin)
				return;
			fade.Stop();
			thumb.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(reduceMotion() ? 0 : 220)));
		};
		glide.Tick += (_, _) =>
		{
			destination = Math.Clamp(destination, 0, scroll.ScrollableHeight);
			double diff = destination - scroll.VerticalOffset;
			if (Math.Abs(diff) < 1.5)
			{
				glide.Stop();
				scroll.ScrollToVerticalOffset(destination);
			}
			else
				scroll.ScrollToVerticalOffset(scroll.VerticalOffset + diff * .32);
		};
		w.PreviewMouseWheel += (_, e) =>
		{
			if (scroll.ScrollableHeight <= 0 || e.Delta == 0)
				return;
			Reveal();
			destination = Math.Clamp((glide.IsEnabled ? destination : scroll.VerticalOffset) - e.Delta / 120.0 * (step), 0, scroll.ScrollableHeight);
			e.Handled = true;
			if (!reduceMotion() && SystemParameters.ClientAreaAnimation)
				glide.Start();
			else
				scroll.ScrollToVerticalOffset(destination);
		};
		scroll.PreviewMouseDown += (_, _) =>
		{
			glide.Stop();
			Reveal();
		};
		w.Closed += (_, _) =>
		{
			glide.Stop();
			fade.Stop();
		};
		return glide;
	}
}
