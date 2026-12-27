using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Glimbar.App;
using Glimbar.Windowing;
using Xunit;

namespace Glimbar.Tests;

public sealed class LaunchpadPreviewTests
{
	[Fact]
	public void ChangingScaleKeepsTheSampleTilesAndFitsNarrowSettings()
	{
		Exception? failure = null;
		var thread = new Thread(() =>
		{
			try
			{
				var small = new AppSettings { LaunchpadIconSize = 70, Surface = "black", HigherContrast = false };
				var preview = new LaunchpadSurfaceHost(small, Brushes.Gray);
				var grid = Assert.IsType<Grid>(preview.Child);
				var apps = Assert.Single(grid.Children.OfType<UniformGrid>());
				var first = Assert.IsType<StackPanel>(apps.Children[0]);
				var icon = Assert.IsType<Border>(first.Children[0]);
				var label = Assert.IsType<TextBlock>(first.Children[1]);
				void Layout(double width)
				{
					preview.Measure(new Size(width, preview.Height));
					preview.Arrange(new Rect(0, 0, width, preview.Height));
					preview.UpdateLayout();
				}
				Layout(520);
				Assert.IsType<RadialGradientBrush>(Assert.IsType<Border>(grid.Children[0]).Background);
				var before = (icon.ActualWidth, label.FontSize);
				var large = small with { LaunchpadIconSize = 130, Surface = "purewhite", HigherContrast = true };
				preview.ApplySettings(large, small);
				Layout(300);
				Assert.Same(first, apps.Children[0]);
				Assert.True(icon.ActualWidth > before.ActualWidth && label.FontSize > before.FontSize);
				Assert.True(icon.ActualWidth <= first.ActualWidth && first.ActualHeight <= apps.ActualHeight);
				Assert.Equal(3, apps.Children.Cast<UIElement>().Count(item => item.Visibility == Visibility.Visible));
				Assert.Equal(Colors.Black, Assert.IsType<SolidColorBrush>(label.Foreground).Color);
				Assert.Null(Assert.IsType<Border>(grid.Children[0]).Background);
				Layout(520);
				Assert.All(apps.Children.Cast<UIElement>(), item => Assert.Equal(Visibility.Visible, item.Visibility));
			}
			catch (Exception error) { failure = error; }
		});
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		Assert.True(thread.Join(10000));
		Assert.Null(failure);
	}
}
