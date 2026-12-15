using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Glimbar.App;

namespace Glimbar.Windowing;

internal static class UiDispatcher
{
	private static readonly Lazy<Dispatcher> UiThread = new(StartDispatcher);

	public static Dispatcher Dispatcher => UiThread.Value;

	public static void Post(Action action) => Dispatcher.BeginInvoke(action);

	private static Dispatcher StartDispatcher()
	{
		var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
		var thread = new Thread(() =>
		{
			try
			{
				Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
				dispatcher.UnhandledException += OnUnhandledException;
				ready.SetResult(dispatcher);
			}
			catch (Exception exception)
			{
				ready.SetException(exception);
				return;
			}
			Dispatcher.Run();
		})
		{
			IsBackground = true,
			Name = "Glimbar UI"
		};
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		return ready.Task.GetAwaiter().GetResult();
	}

	private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs args)
	{
		AppLogger.Log("UI thread: " + args.Exception);
		args.Handled = true;
	}
}
