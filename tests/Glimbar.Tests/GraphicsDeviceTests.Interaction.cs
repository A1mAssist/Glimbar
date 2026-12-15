using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Glimbar.App;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Windowing;
using SharpGen.Runtime;
using SkiaSharp;
using Vortice.DXGI;
using Morph = Glimbar.Platform.Graphics.LiquidMorphController.LiquidMorphRenderer;

namespace Glimbar.Tests;

public sealed partial class GraphicsDeviceTests
{
	// Exercise the real render paths without running ShowDrawer or StartMorph, which show windows.
	private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
	private const BindingFlags PrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;

	private static T Read<T>(object instance, string name) =>
		(T)instance.GetType().GetField(name, PrivateInstance)!.GetValue(instance)!;

	private static void Set(object instance, string name, object value) =>
		instance.GetType().GetField(name, PrivateInstance)!.SetValue(instance, value);

	private static object? Call(object instance, string name, params object?[] args) =>
		instance.GetType().GetMethod(name, PrivateInstance)!.Invoke(instance, args);

	[DesktopGraphicsFact]
	public Task IslandRetainsArtworkAndBothWidgetRowsAcrossExpansion() => OnDevice(device =>
	{
		const float dpi = 1.5f;
		var metrics = new IslandMetrics();
		float stage = metrics.ExpandedWidth + 2 * metrics.StagePadding;
		device.Resize((int)(stage * dpi), (int)((metrics.MaxExpandedHeight + metrics.TopOffset + metrics.StagePadding) * dpi));
		using var pixels = new SKBitmap(device.Width, device.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
		using var cover = IslandFrameSample.CreateCover();
		using var renderer = new IslandRenderer(metrics) { ReduceMotion = true };
		var controller = new CardPanelController(metrics);
		controller.SetMediaSessionAvailable(true);
		var media = IslandFrameSample.Playing;
		var content = IslandFrameSample.CreateWidgetContent();
		int presented = 0;
		SKColor Pixel(float x, float y) => pixels.GetPixel((int)((stage / 2 + x) * dpi), (int)((metrics.TopOffset + y) * dpi));
		foreach (string state in new[] { "compact", "widgets", "collapsed" })
		{
			bool open = state == "widgets";
			if (open) controller.SelectPanel(CardPanel.Widgets);
			controller.SetOpenRequested(open);
			for (int i = 0; i < 90; i++) controller.AdvanceAnimations(1f / 60);
			device.RenderFrame(canvas =>
			{
				renderer.DrawFrame(canvas, dpi, stage, controller, media, cover, default, content, IslandFrameSample.Now, presented + 1);
				Assert.True(canvas.Surface!.ReadPixels(pixels.Info, pixels.GetPixels(), pixels.RowBytes, 0, 0));
			}, () => presented++);
			IslandFrameSample.SavePreview(pixels, $"gpu-{state}.png");
			if (open)
			{
				Assert.True(Pixel(-94, 64).Red > Pixel(0, 64).Red);
				Assert.True(Pixel(94, 170).Red > Pixel(0, 170).Red);
			}
			else
			{
				Assert.Equal(SKColors.Orange, Pixel(-82, 28));
				Assert.Equal(0, Pixel(94, 170).Alpha);
			}
		}
		Assert.Equal(3, presented);
	});

	[DesktopGraphicsFact]
	public Task DrawerRetriesLastSizeAfterDragWithoutAnotherSizeMessage() => OnDispatcher(async () =>
	{
		var drawer = new BrowserChromeController();
		Set(drawer, "_noActivate", true);
		Call(drawer, "EnsureDrawerWindow");
		var window = Read<GlimbarDrawerWindow>(drawer, "_window");
		var renderer = Read<D3D12CompositionRenderer>(drawer, "_renderer");
		var chain = Read<IDXGISwapChain1>(renderer, "_swapChain");
		var queue = renderer.Timeline;
		var actual = queue.Api;
		var profile = Directory.CreateTempSubdirectory("Glimbar-gpu-webview-");
		var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		try
		{
			Assert.False(Win32NativeApi.IsWindowVisible(window.Handle));
			Assert.False(renderer.UsesSoftwareAdapter);
			// A blank composition controller with its own disposable profile. No site or settings are opened.
			var environment = await CoreWebView2Environment.CreateAsync(null, profile.FullName).WaitAsync(TimeSpan.FromSeconds(15));
			environment.BrowserProcessExited += (_, _) => exited.TrySetResult();
			var page = await environment.CreateCoreWebView2CompositionControllerAsync(window.Handle).WaitAsync(TimeSpan.FromSeconds(15));
			Set(drawer, "_mainController", page);
			Call(drawer, "ConfigureControllerScale", page);
			Call(drawer, "AttachMainVisual", page);
			Set(drawer, "_isVisible", true);
			Call(drawer, "RenderChromeFrame");
			var original = (renderer.Width, renderer.Height);
			var presented = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			int submissions = 0;
			var observed = actual with
			{
				Submit = () => { submissions++; actual.Submit(); },
				Signal = target =>
				{
					var result = actual.Signal(target);
					if (result.Success && submissions == 2 && renderer.Width == window.Width && renderer.Height == window.Height)
						presented.TrySetResult();
					return result;
				}
			};
			queue.Api = observed with { CompletedValue = () => 0, RegisterWait = (_, _) => Result.Ok };
			renderer.FenceTimeoutMs = 20;
			Set(drawer, "_inMoveResize", true);
			for (int i = 1; i <= 20; i++)
			{
				// SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE
				Assert.True(Win32NativeApi.SetWindowPos(window.Handle, 0, 0, 0, 440 + 3 * i, 640 - 4 * i, 0x16u));
				Call(drawer, "RenderChromeFrame");
			}
			Assert.Equal((500, 560), (window.Width, window.Height));
			Assert.Equal(0, submissions);
			var dragHeight = page.Bounds.Height;
			Call(drawer, "FinishMoveResize");
			Assert.Equal(1, submissions);
			Assert.Equal(original, (renderer.Width, renderer.Height));
			Assert.True(Read<bool>(drawer, "_resizePending"));
			queue.Api = observed;
			renderer.FenceTimeoutMs = 5000;
			await presented.Task.WaitAsync(TimeSpan.FromSeconds(5));
			Assert.Equal(2, submissions);
			Assert.False(Read<bool>(drawer, "_resizePending"));
			Assert.Same(chain, Read<IDXGISwapChain1>(renderer, "_swapChain"));
			Assert.Equal((500u, 560u), (chain.Description1.Width, chain.Description1.Height));
			var layout = (BrowserChromeController.BrowserChromeLayout)Call(drawer, "BuildChromeLayout")!;
			Assert.Equal(window.Width - 16 * layout.Scale, layout.Page.Width, 2);
			Assert.Equal(window.Height - 52 * layout.Scale, layout.Page.Height, 2);
			Assert.Equal(((int)Math.Round(layout.Page.Width), (int)Math.Round(layout.Page.Height)), (page.Bounds.Width, page.Bounds.Height));
			Assert.True(page.Bounds.Height < dragHeight);
			Assert.False(Win32NativeApi.IsWindowVisible(window.Handle));
			output.WriteLine($"20 intermediate sizes, 0 intermediate submits, {submissions} final attempts, " +
				$"client and DXGI {window.Width}x{window.Height}, WebView2 {page.Bounds.Width}x{page.Bounds.Height}, drag height {dragHeight}.");
			var expected = page.Bounds;
			Set(drawer, "_inMoveResize", true);
			Assert.True(Win32NativeApi.SetWindowPos(window.Handle, 0, 0, 0, 620, 600, 0x16u));
			Assert.True(Win32NativeApi.SetWindowPos(window.Handle, 0, 0, 0, 500, 560, 0x16u));
			Assert.True(page.Bounds.Width > expected.Width);
			Call(drawer, "FinishMoveResize");
			Assert.Equal(expected, page.Bounds);
			Assert.Equal(2, submissions);
		}
		finally
		{
			queue.Api = actual;
			Set(drawer, "_isVisible", false);
			Call(drawer, "TearDownPlayer");
			if (await Task.WhenAny(exited.Task, Task.Delay(5000)) == exited.Task)
				profile.Delete(recursive: true);
		}
	});

	private static D3D12CompositionRenderer PrepareHiddenMorph(Morph morph)
	{
		Call(morph, "EnsureResources");
		Assert.False(Win32NativeApi.IsWindowVisible(Read<GlimbarDrawerWindow>(morph, "_window").Handle));
		Set(morph, "_targetRect", new NativeRect { Right = 64, Bottom = 64 });
		Set(morph, "_fromRect", new NativeRect { Left = 12, Right = 52, Bottom = 12 });
		Set(morph, "_toRect", new NativeRect { Left = 2, Top = 14, Right = 62, Bottom = 62 });
		Set(morph, "_targetCornerRadius", 8f);
		var renderer = Read<D3D12CompositionRenderer>(morph, "_renderer");
		Assert.False(renderer.UsesSoftwareAdapter);
		Call(morph, "RenderFrame");
		return renderer;
	}

	[DesktopGraphicsFact]
	public Task HiddenMorphYieldsToInputCancelsAndReleasesOnlyItsOwnResources() => OnDispatcher(async () =>
	{
		using var morph = new Morph();
		var renderer = PrepareHiddenMorph(morph);
		var effect = Read<SKRuntimeEffect>(morph, "_shaderEffect");
		var clock = Read<Stopwatch>(morph, "_clock");
		var queue = renderer.Timeline;
		var actual = queue.Api;
		var frames = new List<long>();
		var inputs = new List<double>();
		var dispatcher = UiDispatcher.Dispatcher;
		var active = typeof(LiquidMorphController).GetField("_renderer", PrivateStatic)!;
		Assert.Null(active.GetValue(null));
		active.SetValue(null, morph);
		try
		{
			bool cancelledCompletion = false;
			Action cancel = () => cancelledCompletion = true;
			Set(morph, "_completed", cancel);
			Set(morph, "_expanding", true);
			var cancelled = (Task)Call(morph, "RunFramesAsync", Stopwatch.GetTimestamp())!;
			morph.CancelExpansion(cancel);
			Assert.False(morph.Running);
			Assert.False(cancelledCompletion);
			Set(morph, "_expanding", false);
			queue.Api = actual with
			{
				Signal = target =>
				{
					var result = actual.Signal(target);
					long submitted = Stopwatch.GetTimestamp();
					frames.Add(submitted);
					dispatcher.InvokeAsync(() => inputs.Add(Stopwatch.GetElapsedTime(submitted).TotalMilliseconds), DispatcherPriority.Input);
					return result;
				}
			};
			int completions = 0;
			Set(morph, "_completed", (Action)(() => completions++));
			clock.Restart();
			var replaced = (Task)Call(morph, "RunFramesAsync", Stopwatch.GetTimestamp())!;
			var current = (Task)Call(morph, "RunFramesAsync", Stopwatch.GetTimestamp())!;
			await Task.WhenAll(cancelled, replaced, current).WaitAsync(TimeSpan.FromSeconds(5));
			queue.Api = actual;
			Assert.Equal(1, completions);
			Assert.False(cancelledCompletion);
			Assert.False(morph.Running);
			Assert.True(frames.Count >= 2);
			Assert.Equal(frames.Count, inputs.Count);
			var intervals = frames.Zip(frames.Skip(1), (a, b) => Stopwatch.GetElapsedTime(a, b).TotalMilliseconds).ToArray();
			output.WriteLine($"{frames.Count} hidden frames, mean spacing {intervals.Average():F2} ms, " +
				$"input dispatch mean {inputs.Average():F2} ms, max {inputs.Max():F2} ms.");
			Assert.False(renderer.IsDeviceLost());
			Assert.NotEqual(0, effect.Handle);
			clock.Reset();
			Assert.True(ProcessMemoryReader.TryReadCurrent(out var warmBefore));
			Assert.Same(renderer, PrepareHiddenMorph(morph));
			Assert.True(ProcessMemoryReader.TryReadCurrent(out var warmAfter));
			var release = (Task)typeof(LiquidMorphController).GetMethod("ReleaseWhenIdleAsync", PrivateStatic)!.Invoke(null, [TimeSpan.FromMilliseconds(10)])!;
			await release.WaitAsync(TimeSpan.FromSeconds(3));
			Assert.Null(active.GetValue(null));
			Assert.Equal(0, effect.Handle);
			Assert.Equal(0, renderer.FrameLatencyWaitable);
			Assert.True(ProcessMemoryReader.TryReadCurrent(out var before));
			using var reopened = new Morph();
			Assert.False(PrepareHiddenMorph(reopened).IsDeviceLost());
			Assert.True(ProcessMemoryReader.TryReadCurrent(out var after));
			output.WriteLine($"Hidden morph reopen, process page faults warm +{warmAfter.PageFaultCount - warmBefore.PageFaultCount}, " +
				$"after idle release +{after.PageFaultCount - before.PageFaultCount}.");
		}
		finally
		{
			queue.Api = actual;
			active.SetValue(null, null);
		}
	});
}
