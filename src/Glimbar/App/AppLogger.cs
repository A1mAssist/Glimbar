using System;
using System.Globalization;
using System.Threading;
using Glimbar.Windowing;

namespace Glimbar.App;

internal static class AppLogger
{
	private static readonly LogFileBuffer Buffer = new(GlimbarAppDataPaths.LogFile);
	private static int _drainScheduled;

	public static Action<string>? Sink { get; set; }

	static AppLogger() => AppDomain.CurrentDomain.ProcessExit += (_, _) => Flush();

	public static void Log(string message)
	{
		if (Sink is { } sink)
		{
			sink(message);
			return;
		}

		string line = string.Create(CultureInfo.InvariantCulture, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {message}");
		if (message.StartsWith("Fatal", StringComparison.Ordinal))
		{
			Buffer.Drain(flushToDisk: true, finalLine: line);
			return;
		}

		Buffer.Enqueue(line);
		if (Interlocked.CompareExchange(ref _drainScheduled, 1, 0) == 0)
			ThreadPool.UnsafeQueueUserWorkItem(static _ => DrainLogQueue(), null);
	}

	public static void Flush() => Buffer.Drain(flushToDisk: true);

	private static void DrainLogQueue()
	{
		bool written;
		do
		{
			try { written = Buffer.Drain(); }
			finally { Volatile.Write(ref _drainScheduled, 0); }
			// A producer can enqueue while the worker still owns the scheduling flag.
			// After an I/O error, let the next log call retry instead of spinning.
		} while (written && Buffer.HasPendingLines && Interlocked.CompareExchange(ref _drainScheduled, 1, 0) == 0);
	}
}
