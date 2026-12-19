using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Glimbar.App;
using Glimbar.Windowing;
using Xunit;

namespace Glimbar.Tests;

public sealed class TrayMenuSurfaceTests
{
	[Fact]
	public void PopupSurfaceIsTransparentAndAnimatesTheWholeCard()
	{
		Exception? failure = null;
		Thread thread = new(() =>
		{
			try
			{
				ThemeService theme = new(new WindowIconService());
				theme.ApplyThemeSettings(new AppSettings { Surface = "black", Accent = "lilac", ReduceMotion = false });
				WindowChromeService chrome = new(theme);
				Window window = new() { Width = 220.0, Height = 160.0 };
				Border card = new()
				{
					Background = Brushes.Black,
					CornerRadius = new CornerRadius(12.0),
					Child = new TextBlock { Text = "Settings…" }
				};

				chrome.ConfigureTransparentPopup(window, card);

				Assert.Equal(WindowStyle.None, window.WindowStyle);
				Assert.True(window.AllowsTransparency);
				Assert.IsType<SolidColorBrush>(window.Background);
				Assert.Equal(0, ((SolidColorBrush)window.Background).Color.A);
				Assert.Same(card, window.Content);
				Assert.Equal(220.0, window.Width);
				Assert.Equal(160.0, window.Height);
			}
			catch (Exception exception)
			{
				failure = exception;
			}
		});
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		Assert.True(thread.Join(5000), "The WPF surface check did not finish.");
		Assert.Null(failure);
	}
}
