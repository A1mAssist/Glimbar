using System.Windows;
using System.Windows.Media;

namespace Glimbar.Windowing;

internal sealed partial class WindowChromeService
{
	private sealed class RoundedClip
	{
		public required FrameworkElement TargetElement;

		public double CornerRadius;

		internal void UpdateClip()
		{
			TargetElement.Clip = new RectangleGeometry(new Rect(0.0, 0.0, TargetElement.ActualWidth, TargetElement.ActualHeight), CornerRadius, CornerRadius);
		}

		internal void OnSizeChanged(object sender, SizeChangedEventArgs e)
		{
			UpdateClip();
		}
	}
}
