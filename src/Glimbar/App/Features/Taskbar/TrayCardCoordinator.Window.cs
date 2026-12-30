using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace Glimbar.App.Features.Taskbar;
internal sealed partial class TrayCardCoordinator
{
	internal static Action AttachScrolling(TrayCardView view, double step, Func<bool> reduceMotion)
	{
		var scroll = view.Scroll;
		var fade = new DispatcherTimer
		{
			Interval = TimeSpan.FromMilliseconds(750)
		};
		double position = 0, destination = 0, halfPixel = .5;
		long started = 0;
		TimeSpan? previousFrame = null;
		ScrollBar? thumb = null;
		void Reveal()
		{
			if (thumb == null || !view.Active)
				return;
			if (!fade.IsEnabled)
			{
				thumb.BeginAnimation(UIElement.OpacityProperty, null);
				thumb.Opacity = 1;
			}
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
		void Stop()
		{
			if (started == 0) return;
			CompositionTarget.Rendering -= Render;
			started = 0;
			previousFrame = null;
		}
		void Render(object? sender, EventArgs args)
		{
			var now = ((RenderingEventArgs)args).RenderingTime;
			if (started == 0 || now == previousFrame) return;
			var elapsed = previousFrame is { } last ? now - last : Stopwatch.GetElapsedTime(started);
			previousFrame = now;
			destination = Math.Min(destination, scroll.ScrollableHeight);
			// Keep the original 32% per 16 ms curve without feeding rounded WPF offsets back into it.
			position = destination + (position - destination) * Math.Pow(.68, elapsed.TotalMilliseconds / 16);
			if (Math.Abs(position - destination) < halfPixel)
			{
				position = destination;
				Stop();
			}
			else if (Math.Abs(position - scroll.VerticalOffset) < halfPixel) return;
			scroll.ScrollToVerticalOffset(position);
		}
		view.PreviewMouseWheel += (_, e) =>
		{
			if (!view.Active || scroll.ScrollableHeight <= 0 || e.Delta == 0)
				return;
			Reveal();
			if (started == 0) position = destination = scroll.VerticalOffset;
			destination = Math.Clamp(destination - e.Delta / 120.0 * step, 0, scroll.ScrollableHeight);
			e.Handled = true;
			if (reduceMotion() || !SystemParameters.ClientAreaAnimation)
			{
				Stop();
				scroll.ScrollToVerticalOffset(destination);
			}
			else if (started == 0 && position != destination)
			{
				halfPixel = .5 / VisualTreeHelper.GetDpi(scroll).DpiScaleY;
				started = Stopwatch.GetTimestamp();
				CompositionTarget.Rendering += Render;
			}
		};
		scroll.PreviewMouseDown += (_, _) =>
		{
			Stop();
			Reveal();
		};
		view.Released += () =>
		{
			Stop();
			fade.Stop();
		};
		return Stop;
	}
}
