#nullable enable

using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Glimbar.App;
using Glimbar.Core.Widgets;
using Glimbar.Rendering;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class IslandWindowHostWidgetPreviewTests
{
	[Fact]
	public Task WorkerFrameIsCopiedAndReleasedBeforeTheImageThreadShowsIt() => OnSta(async () =>
	{
		var image = new Image();
		var ready = new TaskCompletionSource<TilePicture?>(TaskCreationOptions.RunContinuationsAsynchronously);
		using var picture = RenderFrame();
		var expected = picture.Pixels[..8];
		WidgetTiles? requested = null;
		Thread? displayedOn = null;
		bool releasedWhenShown = false;
		var preview = IslandWindowHost.LoadWidgetPreviewAsync(WidgetTiles.Clock, image, tile =>
		{
			requested = tile;
			return ready.Task;
		}, () =>
		{
			displayedOn = Thread.CurrentThread;
			releasedWhenShown = picture.Pixels.Length == 0 && image.Source is not null;
		});
		Assert.Null(image.Source);
		await Task.Run(() => ready.SetResult(picture));
		await preview;
		Assert.Equal(WidgetTiles.Clock, requested);
		Assert.Same(image.Dispatcher.Thread, displayedOn);
		Assert.True(releasedWhenShown);
		var bitmap = Assert.IsAssignableFrom<BitmapSource>(image.Source);
		Assert.True(bitmap.IsFrozen);
		Assert.Equal(PixelFormats.Pbgra32, bitmap.Format);
		var actual = new byte[8];
		bitmap.CopyPixels(actual, 8, 0);
		Assert.Equal(expected, actual);
	});

	[Fact]
	public Task LateClockPreviewIsReleasedWithoutReplacingTheNewFace() => OnSta(async () =>
	{
		var image = new Image();
		var first = new TaskCompletionSource<TilePicture?>(TaskCreationOptions.RunContinuationsAsynchronously);
		using var oldFrame = RenderFrame();
		using var newFrame = RenderFrame();
		int revision = 1, shown = 0;
		var slow = IslandWindowHost.LoadWidgetPreviewAsync(WidgetTiles.Clock, image, _ => first.Task, () => shown++, () => revision == 1);
		revision++;
		await IslandWindowHost.LoadWidgetPreviewAsync(WidgetTiles.Clock, image, _ => Task.FromResult<TilePicture?>(newFrame),
			() => shown++, () => revision == 2);
		var current = image.Source;
		first.SetResult(oldFrame);
		await slow;
		Assert.Equal(1, shown);
		Assert.NotNull(current);
		Assert.Same(current, image.Source);
		Assert.Empty(oldFrame.Pixels);
		Assert.Empty(newFrame.Pixels);
	});

	[Fact]
	public Task CopyFailureReturnsTheLeaseAndKeepsThePreviousImage() => OnSta(async () =>
	{
		var previous = new DrawingImage();
		var image = new Image { Source = previous };
		using var picture = RenderFrame();
		picture.Width = 0;
		bool displayed = false;
		var messages = await CaptureLog(() => IslandWindowHost.LoadWidgetPreviewAsync(WidgetTiles.Photos, image,
			_ => Task.FromResult<TilePicture?>(picture), () => displayed = true));
		Assert.Empty(picture.Pixels);
		Assert.False(displayed);
		Assert.Same(previous, image.Source);
		Assert.Contains("Photos", Assert.Single(messages));
	});

	[Fact]
	public Task MissingCancelledAndFailedLoadsLeaveTheFallbackVisible() => OnSta(async () =>
	{
		var image = new Image();
		int shown = 0;
		Task Load(Func<WidgetTiles, Task<TilePicture?>> loader) =>
			IslandWindowHost.LoadWidgetPreviewAsync(WidgetTiles.Clock, image, loader, () => shown++);
		var messages = await CaptureLog(async () =>
		{
			await Load(_ => Task.FromResult<TilePicture?>(null));
			await Load(_ => Task.FromCanceled<TilePicture?>(new CancellationToken(true)));
			await Load(_ => throw new InvalidOperationException("start failed"));
			await Load(_ => Task.FromException<TilePicture?>(new InvalidOperationException("render failed")));
		});
		Assert.Equal(0, shown);
		Assert.Null(image.Source);
		Assert.Collection(messages, first => Assert.Contains("start failed", first), second => Assert.Contains("render failed", second));
	});

	[Fact]
	public Task CallbackFailureIsObservedAfterReleasingTheFrame() => OnSta(async () =>
	{
		using var picture = RenderFrame();
		var image = new Image();
		var messages = await CaptureLog(() => IslandWindowHost.LoadWidgetPreviewAsync(WidgetTiles.Todo, image,
			_ => Task.FromResult<TilePicture?>(picture), () => throw new InvalidOperationException("callback failed")));
		Assert.Empty(picture.Pixels);
		Assert.NotNull(image.Source);
		Assert.Contains("callback failed", Assert.Single(messages));
	});

	[Fact]
	public Task FrameArrivingAfterDispatcherShutdownIsReleased() => OnSta(async () =>
	{
		var image = new Image();
		using var picture = RenderFrame();
		var ready = new TaskCompletionSource<TilePicture?>(TaskCreationOptions.RunContinuationsAsynchronously);
		bool displayed = false;
		var preview = IslandWindowHost.LoadWidgetPreviewAsync(WidgetTiles.Date, image, _ => ready.Task, () => displayed = true);
		image.Dispatcher.InvokeShutdown();
		ready.SetResult(picture);
		await preview.ConfigureAwait(false);
		Assert.Empty(picture.Pixels);
		Assert.False(displayed);
	});

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public Task AbortedQueueReleasesItsFrameExactlyOnce(bool abortBeforeRegistration) => OnSta(() =>
	{
		using var picture = RenderFrame();
		int discarded = 0;
		var operation = Dispatcher.CurrentDispatcher.InvokeAsync(() => Assert.Fail("Aborted update ran"));
		if (abortBeforeRegistration)
			Assert.True(operation.Abort());
		IslandWindowHost.QueueWidgetUpdate(() => operation, () =>
		{
			discarded++;
			picture.Dispose();
		});
		if (!abortBeforeRegistration)
			Assert.True(operation.Abort());
		Assert.Equal(1, discarded);
		Assert.Empty(picture.Pixels);
		return Task.CompletedTask;
	});

	[Fact]
	public void FailedEnqueueReturnsTheWholeBatchAndPreservesTheException()
	{
		var pending = new PendingWidgetFrames();
		using var first = RenderFrame();
		using var second = RenderFrame();
		Assert.True(pending.Publish("a", first));
		Assert.False(pending.Publish("b", second));
		var error = new InvalidOperationException("queue unavailable");
		Assert.Same(error, Assert.Throws<InvalidOperationException>(() => IslandWindowHost.QueueWidgetUpdate(
			() => throw error, () => pending.Flush((_, _) => { }))));
		Assert.Empty(first.Pixels);
		Assert.Empty(second.Pixels);
	}

	private static TilePicture RenderFrame()
	{
		var info = new SKImageInfo(2, 1, SKColorType.Bgra8888, SKAlphaType.Premul);
		using var surface = SKSurface.Create(info);
		surface.Canvas.Clear(SKColors.Coral);
		var frame = Assert.IsType<TilePicture>(TilePicture.ReadFrom(surface, info, 2, 1, []));
		Assert.NotEmpty(frame.Pixels);
		return frame;
	}

	private static async Task<List<string>> CaptureLog(Func<Task> work)
	{
		var previous = AppLogger.Sink;
		var messages = new List<string>();
		try
		{
			AppLogger.Sink = messages.Add;
			await work();
			return messages;
		}
		finally
		{
			AppLogger.Sink = previous;
		}
	}

	private static Task OnSta(Func<Task> test)
	{
		var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var thread = new Thread(() =>
		{
			var dispatcher = Dispatcher.CurrentDispatcher;
			dispatcher.BeginInvoke(new Action(async () =>
			{
				try
				{
					await test().ConfigureAwait(false);
					completion.TrySetResult();
				}
				catch (Exception error)
				{
					completion.TrySetException(error);
				}
				finally
				{
					if (!dispatcher.HasShutdownStarted)
						dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);
				}
			}));
			Dispatcher.Run();
		})
		{ IsBackground = true };
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		return completion.Task.WaitAsync(TimeSpan.FromSeconds(15));
	}
}
