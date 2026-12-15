using System;
using System.Threading;
using System.Threading.Tasks;

namespace Glimbar.App;

internal sealed class StartupExceptionHandlers : IDisposable
{
	private IslandController? _controller;
	private int _disposed;

	internal StartupExceptionHandlers()
	{
		AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

		try
		{
			TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
		}
		catch
		{
			AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;
			throw;
		}
	}

	internal void AttachController(IslandController controller)
	{
		Volatile.Write(ref _controller, controller);
	}

	public void Dispose()
	{
		if (Interlocked.Exchange(ref _disposed, 1) != 0)
		{
			return;
		}

		AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;
		TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
		Interlocked.Exchange(ref _controller, null);
	}

	private void OnUnhandledException(object sender, UnhandledExceptionEventArgs eventArgs)
	{
		AppLogger.Log(
			"Fatal (unhandled, " +
			(eventArgs.IsTerminating ? "terminating" : "continuing") +
			"): " +
			eventArgs.ExceptionObject);

		TryRestoreShellAfterCrash();
	}

	internal void TryRestoreShellAfterCrash()
	{
		try
		{
			Volatile.Read(ref _controller)?.RestoreTaskbarAndRemoveTrayIcon();
		}
		catch (Exception error)
		{
			System.Diagnostics.Trace.TraceError("Shell cleanup during crash recovery failed: {0}", error);
		}
	}

	private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs eventArgs)
	{
		AppLogger.Log("Unobserved task error: " + eventArgs.Exception.GetBaseException().Message);
		eventArgs.SetObserved();
	}
}
