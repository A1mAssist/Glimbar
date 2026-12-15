using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using Glimbar.Core.Common;
using Glimbar.App;
using Glimbar.Windowing;

namespace Glimbar.Platform.Graphics;

internal static class ExplorerCallThrottle
{
	public const int DefaultTimeoutMs = 250;

	public const int IdleWorkerTimeoutMs = 2000;

	private const int MaxLogMessages = 20;

	private static readonly RenderThread _worker = new RenderThread("Glimbar Explorer calls", WaitWithMessagePump);

	private static readonly object _gate = new object();

	private static int _logCount;

	private static int _unansweredCount;

	private static long _stallSinceTicks;

	private const uint WaitTimeout = 258u;

	public static int GetRestoreTimeoutMs()
	{
		if (_worker.GetPendingWorkCount() <= 0)
		{
			return 2000;
		}
		return 250;
	}

	public static bool TryInvoke<T>(string operation, Func<T> work, [MaybeNullWhen(false)] out T result, bool allowQueue = false, int timeoutMs = 250)
	{
		if (_worker.TryInvoke(work, timeoutMs, allowQueue, out result, out Exception? error))
		{
			EndUnansweredBurst();
			return true;
		}
		if (error != null)
		{
			LogLimited("Taskbar: " + operation + ": " + error.Message);
		}
		else
		{
			ReportUnanswered(operation, timeoutMs);
		}
		return false;
	}

	public static bool TryInvokeAction(string operation, Action action, bool allowQueue = false, int timeoutMs = 250)
	{
		return TryInvoke(operation, () =>
		{
			action();
			return true;
		}, out _, allowQueue, timeoutMs);
	}

	private static void ReportUnanswered(string operation, int timeoutMs)
	{
		lock (_gate)
		{
			_unansweredCount++;
			if (_stallSinceTicks != 0L)
			{
				return;
			}
			_stallSinceTicks = Environment.TickCount64;
		}
		LogLimited($"Taskbar: Explorer has not answered {operation} within {timeoutMs} ms (busy); Glimbar goes on without waiting for it");
	}

	private static void EndUnansweredBurst()
	{
		long stallStartMs;
		int unansweredCount;
		lock (_gate)
		{
			if (_stallSinceTicks == 0L)
			{
				return;
			}
			unansweredCount = _unansweredCount;
			stallStartMs = _stallSinceTicks;
			_unansweredCount = 0;
			_stallSinceTicks = 0L;
		}
		LogLimited($"Taskbar: Explorer answers again after {(double)(Environment.TickCount64 - stallStartMs) / 1000.0:0.0} s; {unansweredCount} call(s) went on without it meanwhile");
	}

	private static bool WaitWithMessagePump(WaitHandle waitHandle, int timeoutMs)
	{
		nint[] handles = new nint[1] { waitHandle.SafeWaitHandle.DangerousGetHandle() };
		long deadlineMs = Environment.TickCount64 + timeoutMs;
		int remainingMs;
		do
		{
			remainingMs = (int)Math.Max(0L, deadlineMs - Environment.TickCount64);
			uint waitResult = Win32NativeApi.MsgWaitForMultipleObjectsEx(1u, handles, (uint)remainingMs, 64u, 0u);
			switch (waitResult)
			{
				case 0u:
					return true;
				default:
					return waitHandle.WaitOne((waitResult != 258) ? remainingMs : 0);
				case 1u:
					break;
			}
			Win32NativeApi.PeekMessage(out var _, 0, 0u, 0u, 4194304u);
		}
		while (remainingMs != 0);
		return waitHandle.WaitOne(0);
	}

	private static void LogLimited(string message)
	{
		if (Interlocked.Increment(ref _logCount) <= 20)
		{
			AppLogger.Log(message);
		}
	}
}
