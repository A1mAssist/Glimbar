using System.Reflection;
using System.Windows.Interop;
using Microsoft.Win32.SafeHandles;
using Glimbar.App;
using Glimbar.Platform.Graphics;
using Glimbar.Windowing;
using SharpGen.Runtime;
using SkiaSharp;
using Vortice.Direct3D12;
using Xunit.Abstractions;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed partial class GraphicsDeviceTests(ITestOutputHelper output)
{
	private sealed class DesktopGraphicsFactAttribute : FactAttribute
	{
		public DesktopGraphicsFactAttribute()
		{
			if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_DESKTOP_GRAPHICS") != "1")
				Skip = "Set GLIMBAR_TEST_DESKTOP_GRAPHICS=1 on a Windows desktop with Direct3D 12.";
		}
	}

	// WS_POPUP without WS_VISIBLE keeps the composition target private.
	private static HwndSource HiddenHost() => new(new HwndSourceParameters("Glimbar composition test", 320, 160)
	{
		WindowStyle = unchecked((int)0x80000000)
	});

	private static T[] Resources<T>(D3D12CompositionRenderer renderer, string field) where T : class =>
		((T?[])typeof(D3D12CompositionRenderer).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!
			.GetValue(renderer)!).OfType<T>().ToArray();

	private async Task OnDispatcher(Func<Task> test)
	{
		await UiDispatcher.Dispatcher.InvokeAsync(async () =>
		{
			var previousSink = AppLogger.Sink;
			try
			{
				AppLogger.Sink = message => output.WriteLine(message);
				await test();
			}
			finally
			{
				AppLogger.Sink = previousSink;
			}
		}).Task.Unwrap();
	}

	private Task OnDevice(Action<D3D12CompositionRenderer> test) => OnDispatcher(() =>
	{
		using var host = HiddenHost();
		using var renderer = new D3D12CompositionRenderer { FenceTimeoutMs = 5000 };
		renderer.Initialize(host.Handle, 320, 160);
		output.WriteLine($"Adapter {renderer.AdapterName}, software = {renderer.UsesSoftwareAdapter}");
		Assert.False(renderer.UsesSoftwareAdapter);
		test(renderer);
		Assert.DoesNotContain(renderer.GetDebugMessages(), message => message.StartsWith("[Error]") || message.StartsWith("[Corruption]"));
		return Task.CompletedTask;
	});

	[DesktopGraphicsFact]
	public Task SkiaPresentsBeforeAndAfterSwapChainResize() => OnDevice(renderer =>
	{
		int presented = 0;
		foreach (var (width, height) in new[] { (320, 160), (480, 240) })
		{
			renderer.Resize(width, height);
			renderer.RenderFrame(canvas =>
			{
				Assert.Equal(new SKRectI(0, 0, width, height), canvas.DeviceClipBounds);
				using var fill = new SKPaint { Color = SKColors.CornflowerBlue, IsAntialias = true };
				canvas.DrawRoundRect(new SKRect(10, 10, width - 10, height - 10), 18, 18, fill);
			}, () => presented++);
			Assert.False(renderer.LastFrameSkipped);
			Assert.False(renderer.IsDeviceLost());
			output.WriteLine($"{width} × {height}  {renderer.DescribeFrameTimings()}");
		}
		Assert.Equal(2, presented);
	});

	[DesktopGraphicsFact]
	public Task InterruptedDrawAndRejectedSignalRebuildBeforeReusingBuffers() => OnDevice(renderer =>
	{
		int presented = 0;
		foreach (Exception error in new Exception[] { new InvalidOperationException(), new TimeoutException() })
		{
			var buffers = Resources<ID3D12Resource>(renderer, "_backBuffers");
			var allocators = Resources<ID3D12CommandAllocator>(renderer, "_commandAllocators");
			Assert.Same(error, Record.Exception(() => renderer.RenderFrame(canvas =>
			{
				canvas.Save();
				canvas.ClipRect(SKRect.Create(2, 2));
				throw error;
			})));
			var surfaces = Resources<SKSurface>(renderer, "_surfaces");
			Assert.NotEmpty(surfaces);
			renderer.RenderFrame(canvas => Assert.Equal(new SKRectI(0, 0, 320, 160), canvas.DeviceClipBounds), () => presented++);
			Assert.All(surfaces, surface => Assert.Equal(0, surface.Handle));
			Assert.All(buffers, buffer => Assert.Equal(0, buffer.NativePointer));
			Assert.All(allocators, allocator => Assert.Equal(0, allocator.NativePointer));
		}
		var queue = renderer.Timeline;
		var actual = queue.Api;
		try
		{
			queue.Api = actual with { Signal = _ => Result.Fail };
			Assert.Throws<SharpGenException>(() => renderer.RenderFrame(_ => { }, () => presented++));
		}
		finally { queue.Api = actual; }
		renderer.RenderFrame(_ => { }, () => presented++);
		Assert.Equal(3, presented);
		Assert.False(renderer.IsDeviceLost());
	});

	[DesktopGraphicsFact]
	public Task PostPresentSignalFailureNeedsRecoveryButCallbackFailureDoesNot() => OnDevice(renderer =>
	{
		var queue = renderer.Timeline;
		var actual = queue.Api;
		var before = Resources<ID3D12CommandAllocator>(renderer, "_commandAllocators");
		int callbacks = 0, signals = 0;
		try
		{
			queue.Api = actual with { Signal = value => ++signals == 2 ? Result.Fail : actual.Signal(value) };
			Assert.Throws<SharpGenException>(() => renderer.RenderFrame(_ => { }, () => callbacks++));
			Assert.Equal(0, callbacks);
			Assert.Equal(2, signals);
			queue.Api = actual with { CompletedValue = () => 0, RegisterWait = (_, _) => Result.Ok };
			renderer.FenceTimeoutMs = 20;
			Assert.Throws<TimeoutException>(() => renderer.RenderFrame(_ => callbacks++));
			Assert.All(before, allocator => Assert.NotEqual(0, allocator.NativePointer));
			Assert.Equal(0, callbacks);
		}
		finally { queue.Api = actual; }
		renderer.FenceTimeoutMs = 5000;
		Assert.Throws<InvalidOperationException>(() => renderer.RenderFrame(_ => { }, () => throw new InvalidOperationException()));
		Assert.All(before, allocator => Assert.Equal(0, allocator.NativePointer));
		var recovered = Resources<ID3D12CommandAllocator>(renderer, "_commandAllocators");
		renderer.RenderFrame(_ => { }, () => callbacks++);
		Assert.Equal(1, callbacks);
		Assert.Equal(recovered, Resources<ID3D12CommandAllocator>(renderer, "_commandAllocators"));
	});

	[DesktopGraphicsFact]
	public Task SubmittedButTimedOutFrameBlocksReuseAndOffscreenRelease() => OnDevice(renderer =>
	{
		var queue = renderer.Timeline;
		var actual = queue.Api;
		int drawn = 0, presented = 0;
		try
		{
			queue.Api = actual with { CompletedValue = () => 0, RegisterWait = (_, _) => Result.Ok };
			renderer.FenceTimeoutMs = 20;
			Assert.Throws<TimeoutException>(() => renderer.RenderFrame(_ => drawn++, () => presented++));
			renderer.SkipBusyFrames = true;
			renderer.RenderFrame(_ => drawn++);
			Assert.True(renderer.LastFrameSkipped);
			renderer.SkipBusyFrames = false;
			Assert.Throws<TimeoutException>(() => renderer.RenderFrame(_ => drawn++));
			Assert.Equal((1, 0), (drawn, presented));
			Assert.Throws<TimeoutException>(() => renderer.RenderOffscreen(_ => { }));
			Assert.False(D3D12GraphicsDevice.ReleaseCompletedWork());
		}
		finally { queue.Api = actual; }
		renderer.FenceTimeoutMs = 5000;
		renderer.RenderFrame(_ => drawn++, () => presented++);
		Assert.Equal((2, 1), (drawn, presented));
		Assert.True(D3D12GraphicsDevice.ReleaseCompletedWork());
		Assert.False(D3D12GraphicsDevice.ReleaseCompletedWork());
	});

	[DesktopGraphicsFact]
	public Task FailedWaitRegistrationRetainsLastHostAndDeviceUntilRealCompletion() => OnDevice(renderer =>
	{
		renderer.RenderFrame(_ => { });
		var surface = Assert.Single(Resources<SKSurface>(renderer, "_surfaces"));
		var queue = renderer.Timeline;
		var actual = queue.Api;
		ulong marker = 0;
		SafeWaitHandle? wait = null;
		try
		{
			queue.Api = actual with
			{
				CompletedValue = () => 0,
				RegisterWait = (target, handle) =>
				{
					marker = target;
					wait = handle.SafeWaitHandle;
					return Result.Fail;
				}
			};
			renderer.Dispose();
			renderer.Dispose();
			Assert.NotEqual(0UL, marker);
			Assert.False(D3D12GraphicsDevice.ReleaseCompletedWork());
			Assert.NotEqual(0, surface.Handle);
			Assert.NotNull(wait);
			Assert.False(wait.IsClosed);
		}
		finally { queue.Api = actual; }
		Assert.True(queue.Wait(marker, 5000));
		Assert.True(D3D12GraphicsDevice.ReleaseCompletedWork());
		Assert.Equal(0, surface.Handle);
		Assert.True(wait.IsClosed);
		Assert.False(D3D12GraphicsDevice.ReleaseCompletedWork());
	});

	[DesktopGraphicsFact]
	public Task DispatcherDrainsOffThreadDisposalWithoutAnotherFrame() => OnDispatcher(async () =>
	{
		using var host = HiddenHost();
		using var renderer = new D3D12CompositionRenderer();
		renderer.Initialize(host.Handle, 320, 160);
		renderer.RenderFrame(_ => { });
		var surface = Assert.Single(Resources<SKSurface>(renderer, "_surfaces"));
		var queue = renderer.Timeline;
		var actual = queue.Api;
		var submitted = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
		int owner = Environment.CurrentManagedThreadId;
		try
		{
			queue.Api = actual with
			{
				CompletedValue = () => 0,
				Signal = target =>
				{
					submitted.TrySetResult(Environment.CurrentManagedThreadId);
					return actual.Signal(target);
				}
			};
			await Task.WhenAll(Task.Run(renderer.Dispose), Task.Run(renderer.Dispose));
			Assert.Equal(owner, await submitted.Task.WaitAsync(TimeSpan.FromSeconds(4)));
			Assert.NotEqual(0, surface.Handle);
		}
		finally { queue.Api = actual; }
		for (int i = 0; i < 50 && surface.Handle != 0; i++) await Task.Delay(100);
		Assert.Equal(0, surface.Handle);
	});

	[DesktopGraphicsFact]
	public Task ClosingSharedHostsOffThreadReturnsBothSurfaceTypesToOwner() => OnDevice(renderer =>
	{
		var queue = renderer.Timeline;
		var actual = queue.Api;
		int owner = Environment.CurrentManagedThreadId;
		int released = 0;
		for (int i = 0; i < 3; i++)
		{
			using var host = HiddenHost();
			using var other = new D3D12CompositionRenderer { FenceTimeoutMs = 5000 };
			other.Initialize(host.Handle, 320, 160);
			Assert.Same(queue, other.Timeline);
			for (int frame = 0; frame < 4; frame++)
			{
				other.UseDisplayPixelGeometry = frame >= 2;
				other.RenderFrame(_ => { });
			}
			var surfaces = Resources<SKSurface>(other, "_surfaces").Concat(Resources<SKSurface>(other, "_pixelGeometrySurfaces")).ToArray();
			Assert.Equal(DisplayPixelGeometry.Current == SKPixelGeometry.Unknown ? 2 : 4, surfaces.Length);
			int submitter = 0;
			try
			{
				queue.Api = actual with
				{
					CompletedValue = () => 0,
					Submit = () => { submitter = Environment.CurrentManagedThreadId; actual.Submit(); }
				};
				Exception? failure = null;
				var worker = new Thread(() =>
				{
					try { other.Dispose(); }
					catch (Exception error) { failure = error; }
				});
				worker.Start();
				Assert.True(worker.Join(TimeSpan.FromSeconds(5)));
				Assert.Null(failure);
				Assert.Equal(0, submitter);
				Assert.False(D3D12GraphicsDevice.ReleaseCompletedWork());
				Assert.Equal(owner, submitter);
				Assert.All(surfaces, surface => Assert.NotEqual(0, surface.Handle));
			}
			finally { queue.Api = actual; }
			renderer.RenderFrame(_ => { }, () => { });
			Assert.True(D3D12GraphicsDevice.ReleaseCompletedWork());
			Assert.All(surfaces, surface => Assert.Equal(0, surface.Handle));
			released += surfaces.Length;
			Assert.False(D3D12GraphicsDevice.ReleaseCompletedWork());
		}
		output.WriteLine($"Released {released} surfaces across 3 hosts. Display geometry {DisplayPixelGeometry.Current}.");
		renderer.RenderFrame(_ => { }, () => { });
		Assert.False(renderer.IsDeviceLost());
	});
}
