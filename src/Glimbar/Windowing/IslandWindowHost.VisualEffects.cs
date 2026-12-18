using System.Windows;
using System.Windows.Controls;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static FrameworkElement AddScrollFade(ScrollViewer scrollViewer, double fadeHeight = 22.0) =>
		_windowChromeService.AddScrollFade(scrollViewer, fadeHeight);
}
