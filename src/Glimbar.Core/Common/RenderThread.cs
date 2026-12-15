using System;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Threading;

namespace Glimbar.Core.Common;

public sealed class RenderThread : IDisposable
{
	public const int MaxPendingCount = 8;

	private readonly BlockingCollection<Action> _workQueue = new();
	private readonly Func<WaitHandle, int, bool>? _wait;
	private int _pendingCount;

	public RenderThread(string name, Func<WaitHandle, int, bool>? wait = null)
	{
		_wait = wait;
		var thread = new Thread(ThreadLoop) { IsBackground = true, Name = name };
		thread.Start();
	}

	public int GetPendingWorkCount() => Volatile.Read(ref _pendingCount);

	public bool TryInvoke<T>(Func<T> work, int timeoutMs, bool allowQueue,
		[MaybeNullWhen(false)] out T result, out Exception? error)
	{
		result = default;
		error = null;
		int limit = allowQueue ? MaxPendingCount : 1;
		if (Interlocked.Increment(ref _pendingCount) > limit || _workQueue.IsAddingCompleted)
		{
			Interlocked.Decrement(ref _pendingCount);
			return false;
		}

		// A timeout ends the caller's wait. The queued action still owns the signal until it finishes.
		var completed = new ManualResetEventSlim();
		// A successful callback can itself return null when T is nullable.
		ValueTuple<T>? value = null;
		Exception? failure = null;
		void Execute()
		{
			try
			{
				value = ValueTuple.Create(work());
			}
			catch (Exception exception)
			{
				failure = exception;
			}
			finally
			{
				completed.Set();
			}
		}

		try
		{
			_workQueue.Add(Execute);
		}
		catch (InvalidOperationException)
		{
			// Dispose can close the queue between the capacity check and Add.
			Interlocked.Decrement(ref _pendingCount);
			return false;
		}

		int timeout = Math.Max(0, timeoutMs);
		bool finished = _wait is null
			? completed.Wait(timeout)
			: completed.IsSet || _wait(completed.WaitHandle, timeout);
		if (!finished)
			return false;

		error = failure;
		if (error is not null || value is not { } returned)
			return false;

		result = returned.Item1;
		return true;
	}

	private void ThreadLoop()
	{
		foreach (Action work in _workQueue.GetConsumingEnumerable())
		{
			work();
			Interlocked.Decrement(ref _pendingCount);
		}
	}

	public void Dispose() => _workQueue.CompleteAdding();
}
