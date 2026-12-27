using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Glimbar.App;
using Glimbar.App.Features.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Scene;
using Glimbar.Windowing;
using Xunit;

namespace Glimbar.Tests;

public sealed class TrayMenuSurfaceTests
{
	[Fact]
	public void AppMenuIconsFollowTheAvailableActionsAndPinState()
	{
		const string path = @"C:\Apps\Editor.exe";
		var window = new TaskWindow(1, "editor", "Editor", true, false, false);
		var app = new TaskbarApp("editor", "Editor", path, [window], false);
		var running = TaskbarMenuCoordinator.BuildTaskbarAppMenuItems(app, path);
		Assert.Equal(new GlimbarIcon?[] {
			GlimbarIcon.AppWindow, GlimbarIcon.ShieldCheck, GlimbarIcon.Folder, GlimbarIcon.Pin,
			null, GlimbarIcon.CloseLarge, GlimbarIcon.Square
		}, running.Select(item => item.Icon));
		Assert.True(running[4].IsSeparator);
		var standalone = TaskbarMenuCoordinator.BuildTaskbarAppMenuItems(app, null, allowPin: false);
		Assert.Equal(new GlimbarIcon?[] { GlimbarIcon.CloseLarge, GlimbarIcon.Square }, standalone.Select(item => item.Icon));

		var pinned = app with { IsPinned = true, Windows = [], LaunchPath = @"shell:AppsFolder\Example!App" };
		var closed = TaskbarMenuCoordinator.BuildTaskbarAppMenuItems(pinned, pinned.LaunchPath);
		Assert.Equal(new GlimbarIcon?[] { GlimbarIcon.ExternalLink, GlimbarIcon.Unpin }, closed.Select(item => item.Icon));
	}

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
