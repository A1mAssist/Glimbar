using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Glimbar.Windowing;

internal sealed partial class WindowChromeService
{
	private sealed class ScrollFadeOverlay
	{
		public System.Windows.Media.Color FadeColor;

		public double FadeHeight;

		public ScrollViewer ScrollViewer;

		public System.Windows.Shapes.Rectangle TopFade;

		public System.Windows.Shapes.Rectangle BottomFade;

		internal ScrollFadeOverlay(ScrollViewer scrollViewer, double height, Color color)
		{
			ScrollViewer = scrollViewer;
			FadeHeight = height;
			FadeColor = color;
			TopFade = CreateFade(true);
			BottomFade = CreateFade(false);
		}

		internal System.Windows.Shapes.Rectangle CreateFade(bool atTop)
		{
			LinearGradientBrush linearGradientBrush = new LinearGradientBrush
			{
				StartPoint = new System.Windows.Point(0.0, (!atTop) ? 1 : 0),
				EndPoint = new System.Windows.Point(0.0, atTop ? 1 : 0)
			};
			linearGradientBrush.GradientStops.Add(new GradientStop(FadeColor, 0.0));
			linearGradientBrush.GradientStops.Add(new GradientStop(System.Windows.Media.Color.FromArgb(0, FadeColor.R, FadeColor.G, FadeColor.B), 1.0));
			linearGradientBrush.Freeze();
			return new System.Windows.Shapes.Rectangle
			{
				Height = FadeHeight,
				Fill = linearGradientBrush,
				IsHitTestVisible = false,
				VerticalAlignment = ((!atTop) ? VerticalAlignment.Bottom : VerticalAlignment.Top),
				Visibility = Visibility.Collapsed
			};
		}

		internal void UpdateFadeVisibility()
		{
			bool hasRoomForFades = ScrollViewer.ActualHeight > FadeHeight * 2.0;
			TopFade.Visibility = ((!hasRoomForFades || !(ScrollViewer.VerticalOffset > 0.5)) ? Visibility.Collapsed : Visibility.Visible);
			BottomFade.Visibility = ((!hasRoomForFades || !(ScrollViewer.VerticalOffset < ScrollViewer.ScrollableHeight - 0.5)) ? Visibility.Collapsed : Visibility.Visible);
		}

		internal void OnSizeChanged(object sender, SizeChangedEventArgs e)
		{
			UpdateFadeVisibility();
		}

		internal void OnScrollChanged(object sender, ScrollChangedEventArgs e)
		{
			UpdateFadeVisibility();
		}
	}
}
