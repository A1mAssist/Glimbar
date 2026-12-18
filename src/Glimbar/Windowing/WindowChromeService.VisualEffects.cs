using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Glimbar.Windowing;

internal sealed partial class WindowChromeService
{
	private void ApplyRoundedClip(FrameworkElement element, double radius)
	{
		var roundedClip = new RoundedClip
		{
			TargetElement = element,
			CornerRadius = radius
		};
		element.SizeChanged += roundedClip.OnSizeChanged;
	}

	internal FrameworkElement AddScrollFade(ScrollViewer scrollViewer, double fadeHeight = 22.0)
	{
		var color = _theme.WindowSurfaceBrush is SolidColorBrush brush ? brush.Color : Colors.Black;
		var fadeOverlay = new ScrollFadeOverlay(scrollViewer, fadeHeight, color);
		scrollViewer.SizeChanged += fadeOverlay.OnSizeChanged;
		scrollViewer.ScrollChanged += fadeOverlay.OnScrollChanged;
		return new Grid
		{
			Children =
			{
				fadeOverlay.ScrollViewer,
				fadeOverlay.TopFade,
				fadeOverlay.BottomFade
			}
		};
	}

	private void EnsureLoadedClassHandler()
	{
		if (!_loadedClassHandlerRegistered)
		{
			_loadedClassHandlerRegistered = true;
			EventManager.RegisterClassHandler(typeof(FrameworkElement), FrameworkElement.LoadedEvent, _loadedHandler);
		}
	}

	private static bool HasTransparentBackground(Window window)
	{
		if (!window.AllowsTransparency)
		{
			if (window.Background is SolidColorBrush { Color: var color })
			{
				return color.A == 0;
			}
			return false;
		}
		return true;
	}

	private static void EnableClearType(DependencyObject root)
	{
		if (root is UIElement element)
		{
			RenderOptions.SetClearTypeHint(element, ClearTypeHint.Enabled);
			element.InvalidateVisual();
		}
		for (int childIndex = 0; childIndex < VisualTreeHelper.GetChildrenCount(root); childIndex++)
		{
			EnableClearType(VisualTreeHelper.GetChild(root, childIndex));
		}
	}

	private void OnElementLoaded(object sender, RoutedEventArgs args)
	{
		if (!_loadedClassHandlerRegistered)
		{
			return;
		}
		if (sender is FrameworkElement frameworkElement)
		{
			Window window = Window.GetWindow(frameworkElement);
			if (window != null && HasTransparentBackground(window))
			{
				RenderOptions.SetClearTypeHint(frameworkElement, ClearTypeHint.Enabled);
			}
		}
	}
}
