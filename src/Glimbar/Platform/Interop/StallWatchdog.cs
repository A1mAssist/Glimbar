using System;
using System.IO;
using System.Threading;
using Glimbar.App;

namespace Glimbar.Platform.Interop;

internal sealed class StallWatchdog : IDisposable
{
	private readonly string _operation;

	private readonly Timer _timer;

	private static int _testDelayMs = (int.TryParse(Environment.GetEnvironmentVariable("GLIMBAR_TEST_STALL"), out var configuredDelayMs) ? configuredDelayMs : 0);

	private StallWatchdog(string operation)
	{
		_operation = operation;
		_timer = new Timer(delegate
		{
			ReportStall();
		}, null, 3000, -1);
	}

	public static StallWatchdog WatchOperation(string operation)
	{
		return new StallWatchdog(operation);
	}

	private void ReportStall()
	{
		AppLogger.Log($"Stall: {_operation} has not opened after {3000} ms");
		try
		{
			if (!EventWaitHandle.TryOpenExisting(StallDumpReader.GetStallEventName(Environment.ProcessId), out EventWaitHandle? stallSignal))
			{
				return;
			}
			using (stallSignal)
			{
				stallSignal.Set();
			}
		}
		catch (Exception exception) when (exception is UnauthorizedAccessException || exception is IOException)
		{
			AppLogger.Log("Stall: the guard could not be asked: " + exception.Message);
		}
	}

	public void Dispose()
	{
		_timer.Dispose();
	}

	public static void ApplyTestDelayOnce()
	{
		int delayMs = Interlocked.Exchange(ref _testDelayMs, 0);
		if (delayMs > 0)
		{
			Thread.Sleep(delayMs);
		}
	}
}
