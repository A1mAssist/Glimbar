using System;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace Glimbar.App.Features.Taskbar;
internal sealed partial class TrayCardCoordinator
{
	private DispatcherTimer AttachScrolling(TrayCardView view, double step)
	{
		var scroll = view.Scroll;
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
		view.PreviewMouseWheel += (_, e) =>
		{
			if (scroll.ScrollableHeight <= 0 || e.Delta == 0)
				return;
			Reveal();
			destination = Math.Clamp((glide.IsEnabled ? destination : scroll.VerticalOffset) - e.Delta / 120.0 * step, 0, scroll.ScrollableHeight);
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
		view.Released += () =>
		{
			glide.Stop();
			fade.Stop();
		};
		return glide;
	}
}
