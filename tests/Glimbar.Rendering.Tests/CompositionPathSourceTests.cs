using System.Numerics;
using System.Runtime.InteropServices;
using Glimbar.Platform.Graphics;
using SkiaSharp;
using Vortice.Direct2D1;
using Windows.System;
using Windows.UI.Composition;
using WinRT;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class CompositionPathSourceTests
{
	[ComImport, Guid("0657AF73-53FD-47CF-84FF-C8492D2A80A3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IGeometrySource2DInterop
	{
		nint GetGeometry();
	}

	[Fact]
	public async Task MovingClipKeepsIndependentNativePathsWithoutPerFrameWinRTWrappers()
	{
		var queue = DispatcherQueueController.CreateOnDedicatedThread();
		try
		{
			var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
			Assert.True(queue.DispatcherQueue.TryEnqueue(() =>
			{
				try { CheckClip(); done.SetResult(); }
				catch (Exception error) { done.SetException(error); }
			}));
			await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
		}
		finally
		{
			await queue.ShutdownQueueAsync();
		}
	}

	private static void CheckClip()
	{
		using var compositor = new Compositor();
		using var target = compositor.CreatePathGeometry();
		using var builder = new SKPathBuilder();
		builder.MoveTo(0, 0);
		builder.LineTo(20, 0);
		builder.LineTo(0, 20);
		builder.Close();
		using var triangle = builder.Detach();
		using var mutable = new SKPath();
		var outline = new CompositionOutline();
		var flip = new SKMatrix(-1, 0, 20, 0, 1, 0, 0, 0, 1);
		CompositionPath first, second;
		using (var source = new CompositionPathSource())
		{
			bool Update(SKMatrix matrix)
			{
				triangle.Transform(in matrix, mutable);
				return outline.Update(mutable) && outline.TryApply(source, target);
			}

			Assert.True(Update(SKMatrix.Identity));
			first = target.Path;
			Assert.False(Update(SKMatrix.Identity));
			Assert.Same(first, target.Path);
			Assert.True(Update(flip));
			second = target.Path;
			Assert.NotSame(first, second);

			const int frames = 128;
			long start = GC.GetAllocatedBytesForCurrentThread();
			bool updated = true;
			for (int i = 0; i < frames; i++)
				updated &= Update((i & 1) == 0 ? SKMatrix.Identity : flip);
			long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
			Assert.True(updated);
			Assert.InRange(allocated / frames, 0, 256);
		}

		// The two shapes have identical bounds. Read them back after replacing the target and disposing the source.
		using var left = new ID2D1Geometry(CastExtensions.As<IGeometrySource2DInterop>(first).GetGeometry());
		using var right = new ID2D1Geometry(CastExtensions.As<IGeometrySource2DInterop>(second).GetGeometry());
		Assert.True(left.FillContainsPoint(new Vector2(3, 10)));
		Assert.False(right.FillContainsPoint(new Vector2(3, 10)));
		Assert.True(right.FillContainsPoint(new Vector2(17, 10)));
	}
}
