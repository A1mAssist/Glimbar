using System.IO;
using System.Windows.Interop;
using Glimbar.App;
using Glimbar.Core.Security;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Shell.Taskbar;
using Glimbar.Taskbar;
using Glimbar.Windowing;
using Microsoft.Web.WebView2.Core;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed partial class GraphicsDeviceTests
{
	[DesktopGraphicsFact]
	public Task StartMenuReloadKeepsWindowsPinsUntilAValidEmptyLayoutArrives() => OnDispatcher(() =>
	{
		string keptFile = Path.Combine(Path.GetTempPath(), "Glimbar-start-pins-" + Guid.NewGuid().ToString("N") + ".json");
		Environment.SetEnvironmentVariable(WindowsStartPinsStore.TestFileVariable, keptFile);
		var settings = new AppSettings { TaskbarPins = [new("Taskbar.exe", "Taskbar only")] };
		var launcher = new IslandWindowHost.AppLauncherPanel("offscreen", settings);
		try
		{
			string[] HomeRowLabels()
			{
				Call(launcher, "ReloadCatalog");
				return Read<List<IslandWindowHost.AppLauncherPanel.AppLauncherRow>>(launcher, "_rows")
					.Select(row => (string)row.Row.ToolTip).ToArray();
			}

			Assert.Empty(HomeRowLabels());
			var pins = new WindowsStartMenuPinSnapshot(true, [
				new(WindowsStartPinKind.DesktopAppLink, @"C:\GlimbarTest\Zulu.lnk"),
				new(WindowsStartPinKind.DesktopAppLink, @"C:\GlimbarTest\Alpha.lnk")]);
			Call(launcher, "OnWindowsStartPinsRead", pins);
			Assert.Equal(["Zulu", "Alpha"], HomeRowLabels());
			Call(launcher, "OnWindowsStartPinsRead", new WindowsStartMenuPinSnapshot(false, []));
			Assert.Equal(["Zulu", "Alpha"], HomeRowLabels());
			Read<System.Windows.Controls.TextBox>(launcher, "_searchBox").Text = " ";
			Call(launcher, "OnWindowsStartPinsRead", new WindowsStartMenuPinSnapshot(true, []));
			Assert.Empty(HomeRowLabels());
		}
		finally
		{
			launcher.Close();
			Environment.SetEnvironmentVariable(WindowsStartPinsStore.TestFileVariable, null);
		}
		return Task.CompletedTask;
	});

	[DesktopGraphicsFact]
	public Task StartMenuDrawsKeptPinsAtOnceAndRefreshesWhenTheLayoutArrives() => OnDispatcher(() =>
	{
		string keptFile = Path.Combine(Path.GetTempPath(), "Glimbar-start-pins-" + Guid.NewGuid().ToString("N") + ".json");
		Environment.SetEnvironmentVariable(WindowsStartPinsStore.TestFileVariable, keptFile);
		var layout = new WindowsStartMenuPinSnapshot(true, [
			new(WindowsStartPinKind.DesktopAppLink, @"C:\GlimbarTest\Kept.lnk")]);
		WindowsStartPinsStore.Keep(layout, [new("Kept App", @"C:\GlimbarTest\Kept.lnk")]);
		var launcher = new IslandWindowHost.AppLauncherPanel("offscreen", new AppSettings());
		try
		{
			Call(launcher, "ReloadCatalog");
			Assert.Equal(["Kept App"], Read<List<IslandWindowHost.AppLauncherPanel.AppLauncherRow>>(launcher, "_rows")
				.Select(row => (string)row.Row.ToolTip).ToArray());

			Call(launcher, "OnWindowsStartPinsRead", layout);
			Assert.Equal(["Kept App"], Read<List<IslandWindowHost.AppLauncherPanel.AppLauncherRow>>(launcher, "_rows")
				.Select(row => (string)row.Row.ToolTip).ToArray());
		}
		finally
		{
			launcher.Close();
			Environment.SetEnvironmentVariable(WindowsStartPinsStore.TestFileVariable, null);
			File.Delete(keptFile);
		}
		return Task.CompletedTask;
	});

	[DesktopGraphicsFact]
	public Task TaskbarPreviewKeepsBrowserPictureAndCloseTargetAcrossConsecutiveCloses() => OnDispatcher(async () =>
	{
		int x = (int)System.Windows.SystemParameters.VirtualScreenLeft - 12000;
		int y = (int)System.Windows.SystemParameters.VirtualScreenTop - 12000;
		HwndSource Source(string name) => new(new HwndSourceParameters(name, 640, 360)
		{
			PositionX = x, PositionY = y, WindowStyle = unchecked((int)0x90000000),
			ExtendedWindowStyle = 0x08000080 // no activation, no taskbar button
		});
		using var browser = Source("Glimbar WebView2 preview test");
		using var first = Source("Glimbar peer 1");
		using var second = Source("Glimbar peer 2");
		var profile = Directory.CreateTempSubdirectory("Glimbar-taskbar-webview-");
		CoreWebView2Controller? page = null;
		var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		try
		{
			var environment = await CoreWebView2Environment.CreateAsync(null, profile.FullName).WaitAsync(TimeSpan.FromSeconds(15));
			environment.BrowserProcessExited += (_, _) => exited.TrySetResult();
			page = await environment.CreateCoreWebView2ControllerAsync(browser.Handle).WaitAsync(TimeSpan.FromSeconds(15));
			page.Bounds = new System.Drawing.Rectangle(0, 0, 640, 360);
			page.IsVisible = true;
			var loaded = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
			page.CoreWebView2.NavigationCompleted += (_, args) => loaded.TrySetResult(args.IsSuccess);
			page.CoreWebView2.NavigateToString("""
				<!doctype html><meta charset=utf-8><style>
				body{margin:0;height:100vh;background:linear-gradient(110deg,#150d2b,#743cf1);color:white;
				display:grid;place-content:center;font:600 12vw Segoe UI;text-align:center}
				small{font:4vw Microsoft YaHei UI;color:#decdfa}</style>Glimbar<small>浏览器预览</small>
				""");
			Assert.True(await loaded.Task.WaitAsync(TimeSpan.FromSeconds(10)));
			using var preview = new TaskbarPreviewController { ReduceMotion = true };
			var screen = new NativeRect { Left = x, Top = y, Right = x + 1920, Bottom = y + 1080 };
			var request = new PreviewRequest("web", screen, 1.5f, PreviewSide.Above, x + 900, y + 950, y + 970,
				[new(first.Handle, "First", false, false), new(second.Handle, "Second", false, false),
				 new(browser.Handle, "WebView2", true, false)], null, null, false);
			preview.ShowPreview(request);
			preview.AdvanceFade(1, 1);
			Assert.True(preview.Render(1));
			var sessions = Read<Dictionary<nint, DwmThumbnailSession>>(preview, "_thumbnailSessions");
			var live = sessions[browser.Handle];
			Assert.True(live.IsRegistered());
			var renderer = Read<Platform.Graphics.D3D12CompositionRenderer>(preview, "_renderer");
			var allocation = (renderer.Width, renderer.Height);
			SKRectI FirstCloseButton() => (SKRectI)Call(preview, "ToPanelRect",
				Read<PreviewPanel>(preview, "_panelLayout").Cards[0].Close)!;
			var close = FirstCloseButton();
			foreach (var neighbour in new[] { first, second })
			{
				preview.ClosePreviewWindow(neighbour.Handle);
				neighbour.Dispose();
				preview.ShowPreview(request); // Shell may still report both closing HWNDs.
				Assert.Equal(close, FirstCloseButton());
				Assert.Same(live, sessions[browser.Handle]);
				Assert.True(live.IsRegistered());
				Assert.Equal(allocation, (renderer.Width, renderer.Height));
			}
			Assert.True(preview.Render(1.1));
			Assert.Same(live, Assert.Single(sessions).Value);
			Assert.True(live.IsRegistered());

			nint handle = browser.Handle;
			using var picture = await Task.Run(() => AltTabRingController.CaptureWindowImage(handle, 480)).WaitAsync(TimeSpan.FromSeconds(5));
			Assert.NotNull(picture);
			Assert.False(AltTabRingController.IsNearlyUniformImage(picture));
			var panel = Read<PreviewPanel>(preview, "_panelLayout");
			var card = Assert.Single(panel.Cards);
			const float scale = 1.5f;
			using var pixels = new SKBitmap((int)Math.Ceiling(panel.Width * scale), (int)Math.Ceiling(panel.Height * scale));
			using var canvas = new SKCanvas(pixels);
			preview.CardRenderer.DrawPreviewPanel(canvas, scale, panel, [new("Glimbar · WebView2", null, null, true, picture)], default);
			IslandFrameSample.SavePreview(pixels, "taskbar-webview.png");
			var color = pixels.GetPixel((int)((card.Picture.Right - 12) * scale), (int)((card.Picture.Top + 12) * scale));
			Assert.True(color.Blue > color.Red + 50, $"The browser's purple background was missing: {color}");
		}
		finally
		{
			page?.Close();
			if (await Task.WhenAny(exited.Task, Task.Delay(5000)) == exited.Task)
				profile.Delete(recursive: true);
		}
	});
}
