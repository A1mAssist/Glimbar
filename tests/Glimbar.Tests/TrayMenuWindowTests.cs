using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Glimbar.App;
using Glimbar.Platform.Interop;
using Glimbar.Scene;
using Glimbar.Windowing;
using Xunit.Abstractions;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class TrayMenuWindowTests(ITestOutputHelper output)
{
	[DllImport("user32.dll")]
	private static extern bool GetClientRect(nint hwnd, out NativeRect rect);

	[DllImport("dwmapi.dll")]
	private static extern int DwmGetWindowAttribute(nint hwnd, int attribute, out int value, int size);

	[DllImport("user32.dll")]
	private static extern int GetWindowRgn(nint hwnd, nint region);

	[DllImport("gdi32.dll")]
	private static extern nint CreateRectRgn(int left, int top, int right, int bottom);

	[DllImport("gdi32.dll")]
	private static extern bool PtInRegion(nint region, int x, int y);

	[DllImport("gdi32.dll")]
	private static extern bool DeleteObject(nint gdiObject);

	[Fact]
	public Task TrayMenuCardMeasuresWithoutSizeFeedbackAndClampsToItsViewport() => OnUi(() =>
	{
		ApplyTheme(new AppSettings { Surface = "black", Accent = "lilac", ReduceMotion = true });
		var items = Enumerable.Range(1, 12)
			.Select(index => new TrayMenuItem(index, $"Item {index}"))
			.ToList();
		Border card = IslandWindowHost.CreateTrayMenuCard(items, false, 520, 600, (_, _) => { });
		Size first = IslandWindowHost.MeasureTrayMenuCard(card);
		for (int pass = 0; pass < 8; pass++)
		{
			card.InvalidateMeasure();
			Assert.Equal(first, IslandWindowHost.MeasureTrayMenuCard(card));
		}
		Assert.Equal(218.0, first.Width);
		Assert.True(first.Height > 102.0);
		Border scrolling = IslandWindowHost.CreateTrayMenuCard(items, false, 520, 100, (_, _) => { });
		Size clamped = IslandWindowHost.MeasureTrayMenuCard(scrolling);
		Assert.InRange(clamped.Height, 90.0, 102.0);
		Assert.True(clamped.Width > first.Width);
	});

	[Fact]
	public Task TrayMenuWindowMatchesItsCardAndKeepsItsRoundedRegionThroughTheAnimation() =>
		UiDispatcher.Dispatcher.InvokeAsync(async () =>
		{
			const double windowScale = 1.5;
			string language = GlimbarLocalization.CurrentLanguage.Code;
			var log = AppLogger.Sink;
			nint hwnd = 0;
			try
			{
				AppLogger.Sink = _ => { };
				GlimbarLocalization.SetLanguage("en");
				var settings = new AppSettings
				{
					Surface = "black",
					Accent = "lilac",
					ReduceMotion = false,
					WindowTextSize = windowScale
				};
				var items = new List<TrayMenuItem>
				{
					new(1, "New reminder…"),
					new(2, "Timer"),
					TrayMenuItem.Separator,
					new(3, "Hide island"),
					new(4, "Settings…"),
					new(5, "Quit Glimbar")
				};
				var anchor = new PixelPoint { X = 100, Y = 100 };
				IslandWindowHost.ShowTrayMenu(settings, items, _ => { }, anchorPoint: anchor);
				hwnd = await WaitForTrayWindowAsync(anchor);
				Assert.NotEqual(0, hwnd);
				Win32NativeApi.SetForegroundWindow(hwnd);
				await Task.Delay(450);

				Assert.True(Win32NativeApi.GetWindowRect(hwnd, out NativeRect window));
				Assert.True(GetClientRect(hwnd, out NativeRect client));
				uint dpi = Win32NativeApi.GetDpiForWindow(hwnd);
				Assert.NotEqual(0u, dpi);
				double scale = dpi / 96.0;
				Border expectedCard = IslandWindowHost.CreateTrayMenuCard(items, false, 520, 600, (_, _) => { });
				Size expected = IslandWindowHost.MeasureTrayMenuCard(expectedCard);
				output.WriteLine($"window {window.Width}x{window.Height}, client {client.Width}x{client.Height}, expected {expected.Width}x{expected.Height} DIP x {windowScale} at {dpi} dpi");
				Assert.InRange(Math.Abs(window.Width - Math.Ceiling(expected.Width * windowScale * scale)), 0, 1);
				Assert.InRange(Math.Abs(window.Height - Math.Ceiling(expected.Height * windowScale * scale)), 0, 1);
				Assert.InRange(Math.Abs(client.Width - window.Width), 0, 1);
				Assert.InRange(Math.Abs(client.Height - window.Height), 0, 1);
				Assert.Equal(anchor.X, window.Left);
				Assert.Equal(anchor.Y, window.Top);

				Assert.Equal(0, DwmGetWindowAttribute(hwnd, 33, out int corners, 4));
				Assert.Equal(1, corners);
				long exStyle = (long)Win32NativeApi.GetWindowLongPtr(hwnd, -20);
				Assert.NotEqual(0, exStyle & 0x80);
				Assert.NotEqual(0, exStyle & 0x08000000);

				nint region = CreateRectRgn(0, 0, 0, 0);
				try
				{
					Assert.Equal(3, GetWindowRgn(hwnd, region));
					Assert.False(PtInRegion(region, 0, 0));
					int radius = (int)Math.Round(12.0 * windowScale * scale);
					Assert.False(PtInRegion(region, radius / 4, radius / 4));
					Assert.True(PtInRegion(region, radius / 2, radius / 2));
					Assert.True(PtInRegion(region, window.Width / 2, window.Height / 2));
				}
				finally
				{
					DeleteObject(region);
				}
			}
			finally
			{
				if (hwnd != 0)
				{
					Win32NativeApi.PostMessage(hwnd, 0x0010, 0, 0);
					await Task.Delay(80);
				}
				GlimbarLocalization.SetLanguage(language);
				AppLogger.Sink = log;
			}
		}).Task.Unwrap().WaitAsync(TimeSpan.FromSeconds(15));

	private static async Task<nint> WaitForTrayWindowAsync(PixelPoint anchor)
	{
		uint processId = (uint)Environment.ProcessId;
		for (int attempt = 0; attempt < 100; attempt++)
		{
			nint found = 0;
			Win32NativeApi.EnumWindows((hwnd, _) =>
			{
				Win32NativeApi.GetWindowThreadProcessId(hwnd, out uint windowProcessId);
				if (windowProcessId == processId && Win32NativeApi.IsWindowVisible(hwnd) &&
					Win32NativeApi.GetWindowRect(hwnd, out NativeRect bounds) &&
					bounds.Width is > 50 and < 700 && bounds.Height is > 50 and < 800 &&
					Math.Abs(bounds.Left - anchor.X) <= 1 && Math.Abs(bounds.Top - anchor.Y) <= 1)
				{
					found = hwnd;
					return false;
				}
				return true;
			}, 0);
			if (found != 0)
			{
				return found;
			}
			await Task.Delay(30);
		}
		return 0;
	}

	private static void ApplyTheme(AppSettings settings) =>
		typeof(IslandWindowHost).GetMethod("ApplyThemeSettings",
			System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.Invoke(null, [settings]);

	private static Task OnUi(Action check) => UiDispatcher.Dispatcher.InvokeAsync(() =>
	{
		string language = GlimbarLocalization.CurrentLanguage.Code;
		try
		{
			GlimbarLocalization.SetLanguage("en");
			check();
		}
		finally
		{
			GlimbarLocalization.SetLanguage(language);
		}
	}).Task;
}
