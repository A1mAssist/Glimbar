using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Clipboard;
using Glimbar.Rendering;
using Glimbar.Windowing;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class WindowSurfaceTests
{
	[Fact]
	public async Task ConcurrentPostsUseOneBackgroundSta()
	{
		var calls = Enumerable.Range(0, 8).Select(_ => Task.Run(async () =>
		{
			var posted = new TaskCompletionSource<Thread>(TaskCreationOptions.RunContinuationsAsynchronously);
			UiDispatcher.Post(() => posted.SetResult(Thread.CurrentThread));
			return await posted.Task;
		}));
		Thread[] threads = await Task.WhenAll(calls).WaitAsync(TimeSpan.FromSeconds(10));
		Thread owner = UiDispatcher.Dispatcher.Thread;
		Assert.All(threads, thread => Assert.Same(owner, thread));
		Assert.True(owner.IsBackground);
		Assert.Equal(ApartmentState.STA, owner.GetApartmentState());
		Assert.Equal("Glimbar UI", owner.Name);
	}

	[Fact]
	public async Task ChromaPreservesContentAndReusesTheFrozenBrushUntilSizeChanges()
	{
		await UiDispatcher.Dispatcher.InvokeAsync(() =>
		{
			var content = new Border();
			var host = new Border { Child = content };
			var finish = new ChromaFinish("chroma", 1, 1.15f);
			ChromaWindowHost.Attach(host, finish, 8);
			var layers = Assert.IsType<Grid>(host.Child);
			Assert.False(layers.Children[0].IsHitTestVisible);
			Assert.Same(content, layers.Children[1]);
			Assert.Equal(1.15f, finish.Hold);

			void Load(int width)
			{
				host.Measure(new Size(width, 60));
				host.Arrange(new Rect(0, 0, width, 60));
				host.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
			}

			Load(0);
			Assert.Null(host.Background);
			Load(128);
			var brush = Assert.IsType<ImageBrush>(host.Background);
			Assert.True(brush.IsFrozen);
			Assert.True(brush.ImageSource.IsFrozen);
			host.RaiseEvent(new RoutedEventArgs(FrameworkElement.UnloadedEvent));
			Load(128);
			Assert.Same(brush, host.Background);
			Load(176);
			var resized = Assert.IsType<ImageBrush>(host.Background);
			Assert.NotSame(brush, resized);
			int pixelWidth = (int)Math.Round(176 * VisualTreeHelper.GetDpi(host).DpiScaleX);
			Assert.Equal(pixelWidth, Assert.IsAssignableFrom<BitmapSource>(resized.ImageSource).PixelWidth);
		});
	}

	[Fact]
	public async Task ChromaResizesOnItsDispatcherAndCancelsPendingWorkWhenUnloaded()
	{
		await UiDispatcher.Dispatcher.InvokeAsync(async () =>
		{
			var host = new Border { Width = 96, Height = 60 };
			ChromaWindowHost.Attach(host, ChromaFinish.ChromaBlack, 8);
			using var source = new HwndSource(new HwndSourceParameters("Chroma resize test", 640, 320)
			{
				WindowStyle = 0
			});
			source.RootVisual = new Grid { Children = { host } };
			await WaitUntilAsync(() => host.IsLoaded && host.Background != null);
			var initial = Assert.IsType<ImageBrush>(host.Background);
			host.Width = 120;
			host.UpdateLayout();
			host.Width = 150;
			host.UpdateLayout();
			Assert.Same(initial, host.Background);
			await WaitUntilAsync(() => host.Background != initial);
			var resized = Assert.IsType<ImageBrush>(host.Background);
			int expected = (int)Math.Round(150 * VisualTreeHelper.GetDpi(host).DpiScaleX);
			Assert.Equal(expected, Assert.IsAssignableFrom<BitmapSource>(resized.ImageSource).PixelWidth);

			host.Width = 190;
			host.UpdateLayout();
			source.RootVisual = null;
			await WaitUntilAsync(() => !host.IsLoaded);
			await Task.Delay(180);
			Assert.Same(resized, host.Background);
		}).Task.Unwrap().WaitAsync(TimeSpan.FromSeconds(20));
	}

	[Fact]
	public async Task PreviewRendersAfterReloadAndStopsAfterExplicitUnload()
	{
		await UiDispatcher.Dispatcher.InvokeAsync(CheckPreviewAsync).Task.Unwrap().WaitAsync(TimeSpan.FromSeconds(20));
	}

	private static async Task CheckPreviewAsync()
	{
		var settings = new AppSettings { ReduceMotion = true, Visualizer = "bars" };
		var preview = new IslandSurfaceHost(settings, _ => throw new InvalidOperationException());
		var root = Assert.IsType<Grid>(preview.Child);
		var image = Assert.IsType<Image>(root.Children[0]);
		var footer = Assert.IsType<Grid>(root.Children[1]);
		var toggle = Assert.IsType<IslandSurfaceHost.SurfaceModeToggle>(footer.Children[1]);
		var buttons = Assert.IsType<StackPanel>(toggle.Child);
		var resting = Assert.IsType<Border>(buttons.Children[0]);
		var open = Assert.IsType<Border>(buttons.Children[1]);
		var window = new Window
		{
			Content = preview,
			ShowActivated = false,
			ShowInTaskbar = false,
			Opacity = 0,
			WindowStyle = WindowStyle.None,
			Width = 640,
			Height = 210
		};
		try
		{
			window.Show();
			await WaitUntilAsync(() => image.Source != null);
			var first = Assert.IsType<WriteableBitmap>(image.Source);
			var pixel = new byte[4];
			first.CopyPixels(new Int32Rect(0, 0, 1, 1), pixel, 4, 0);
			Assert.Equal(255, pixel[3]);
			Assert.Same(Brushes.Transparent, resting.Background);
			var changed = settings with { Visualizer = "wave" };
			preview.ApplySettings(changed, settings);
			Assert.Same(Brushes.Transparent, open.Background);
			open.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
			{
				RoutedEvent = UIElement.MouseLeftButtonUpEvent
			});
			Assert.Same(Brushes.Transparent, resting.Background);

			window.Content = null;
			await WaitUntilAsync(() => !preview.IsLoaded);
			window.Width = 510;
			window.Content = preview;
			await WaitUntilAsync(() => image.Source != first);
			var reloaded = Assert.IsType<WriteableBitmap>(image.Source);
			Assert.True(reloaded.PixelWidth < first.PixelWidth);
			preview.Unload();
			preview.Visibility = Visibility.Collapsed;
			window.Width = 720;
			preview.Visibility = Visibility.Visible;
			preview.ApplySettings(settings, changed);
			await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
			await Task.Delay(100);
			Assert.Same(reloaded, image.Source);
		}
		finally
		{
			window.Close();
		}
	}

	private static async Task WaitUntilAsync(Func<bool> condition)
	{
		var elapsed = Stopwatch.StartNew();
		while (!condition() && elapsed.Elapsed < TimeSpan.FromSeconds(5))
		{
			await Task.Delay(15);
		}
		Assert.True(condition(), "The surface did not finish its WPF lifecycle transition.");
	}

	[Fact]
	public async Task BackdropSkipsRefreshForDisabledAndClosedWindows()
	{
		await UiDispatcher.Dispatcher.InvokeAsync(() =>
		{
			var border = new Border();
			var window = new Window { Content = border };
			static void UnexpectedCallback() => throw new InvalidOperationException();
			WindowBackdrop.Attach(window, border, 4, Colors.Gray, isCompact: false);
			Assert.False(WindowBackdrop.RefreshAfter(window, UnexpectedCallback, 0, UnexpectedCallback));
			WindowBackdrop.AttachWithCornerRadius(window, border, 4, Colors.Gray, true, 10);
			window.Close();
			Assert.False(WindowBackdrop.RefreshRegion(window, new PixelRect(1, 1, 20, 20), 0, UnexpectedCallback));
		});
	}

	[Theory]
	[InlineData(-750, 600, true)]
	[InlineData(-749, 800, false)]
	[InlineData(-1000, 599, false)]
	[InlineData(0, 800, false)]
	public void SwitcherCoverageIsMeasuredOnEachAxis(int left, int bottom, bool expected)
	{
		var monitor = new NativeRect { Left = -1000, Top = 0, Right = 0, Bottom = 800 };
		var window = new NativeRect { Left = left, Top = -10, Right = 120, Bottom = bottom };
		Assert.Equal(expected, TaskSwitcherDetector.CoversMostOfMonitor(window, monitor));
	}

	[Fact]
	public void MissingMonitorNameFallsBackToPrimaryThenFirst()
	{
		Assert.Equal(1, Win32NativeApi.FindMonitorIndex([new(), new() { Flags = 1 }], null));
		Assert.Equal(0, Win32NativeApi.FindMonitorIndex([new(), new()], string.Empty));
	}
}
