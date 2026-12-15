using Glimbar.Core.Common;

namespace Glimbar.Tests;

public sealed class RenderThreadTests
{
	[Fact]
	public void WorkerReturnsTheOriginalExceptionAndContinuesOnTheSameThread()
	{
		using var worker = new RenderThread("test renderer");
		Assert.True(worker.TryInvoke(() => Thread.CurrentThread, 5000, true, out var thread, out var error));
		Assert.Null(error);
		Assert.NotSame(Thread.CurrentThread, thread);
		Assert.Equal("test renderer", thread.Name);
		Assert.True(thread.IsBackground);

		var failure = new InvalidOperationException("draw");
		Assert.False(worker.TryInvoke<int>(() => throw failure, 5000, true, out var value, out error));
		Assert.Same(failure, error);
		Assert.Equal(0, value);
		Assert.True(worker.TryInvoke(() => Thread.CurrentThread, 5000, true, out var next, out error));
		Assert.Same(thread, next);
		Assert.Null(error);
		Assert.True(worker.TryInvoke<string?>(() => null, 5000, true, out var result, out error));
		Assert.Null(result);
		Assert.Null(error);
	}

	[Fact]
	public void CustomWaitReceivesTheClampedTimeoutAndCanWaitForCompletion()
	{
		using var release = new ManualResetEventSlim();
		int? suppliedTimeout = null;
		using var worker = new RenderThread("test waiter", (handle, timeout) =>
		{
			suppliedTimeout = timeout;
			release.Set();
			return handle.WaitOne(5000);
		});
		Assert.True(worker.TryInvoke(() => release.Wait(5000), -100, true, out var released, out var error));
		Assert.True(released);
		Assert.Null(error);
		Assert.Equal(0, suppliedTimeout);
	}

	[Fact]
	public void TimeoutLeavesAcceptedWorkInOrderAndDisposalRejectsNewWorkWhileDraining()
	{
		using var release = new ManualResetEventSlim();
		using var worker = new RenderThread("blocked renderer");
		var completed = new List<int>();
		try
		{
			Assert.False(worker.TryInvoke(() => release.Wait(5000), 0, false, out var ready, out var error));
			Assert.False(ready);
			Assert.Null(error);
			Assert.False(worker.TryInvoke(() => -1, 0, false, out _, out error));
			Assert.Null(error);
			Assert.Equal(1, worker.GetPendingWorkCount());

			for (int i = 1; i <= 8; i++)
			{
				int index = i;
				Assert.False(worker.TryInvoke(() => { completed.Add(index); return index; }, 0, true, out int value, out error));
				Assert.Equal(0, value);
				Assert.Null(error);
			}
			Assert.Equal(8, worker.GetPendingWorkCount());
			worker.Dispose();
		}
		finally
		{
			release.Set();
			Assert.True(SpinWait.SpinUntil(() => worker.GetPendingWorkCount() == 0, 5000));
		}
		Assert.Equal(Enumerable.Range(1, 7), completed);
		Assert.False(worker.TryInvoke(() => 42, 5000, true, out int rejected, out var rejectedError));
		Assert.Equal(0, rejected);
		Assert.Null(rejectedError);
		Assert.Equal(0, worker.GetPendingWorkCount());
	}
}
