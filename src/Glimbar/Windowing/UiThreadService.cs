using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Glimbar.App;

namespace Glimbar.Windowing;

internal sealed class UiThreadService
{
	private readonly object _lock = new();
	private readonly Func<Exception, bool>? _isRenderingError;
	private readonly Action<string>? _fallbackToSoftwareRendering;
	private Dispatcher? _dispatcher;

	internal UiThreadService(Func<Exception, bool>? isRenderingError = null,
		Action<string>? fallbackToSoftwareRendering = null)
	{
		_isRenderingError = isRenderingError;
		_fallbackToSoftwareRendering = fallbackToSoftwareRendering;
	}

	internal Dispatcher? ExistingDispatcher => _dispatcher;

	internal Dispatcher GetDispatcher()
	{
		lock (_lock)
		{
			if (_dispatcher != null)
			{
				return _dispatcher;
			}
			var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
			var thread = new Thread(() =>
			{
				try
				{
					Dispatcher dispatcher = Dispatcher.CurrentDispatcher;
					dispatcher.UnhandledException += (_, error) =>
					{
						AppLogger.Log("Settings UI: " + error.Exception);
						error.Handled = true;
						if (_isRenderingError?.Invoke(error.Exception) == true && _fallbackToSoftwareRendering != null)
							dispatcher.BeginInvoke(() => _fallbackToSoftwareRendering("WPF could not draw it"));
					};
					ready.SetResult(dispatcher);
				}
				catch (Exception error)
				{
					ready.SetException(error);
					return;
				}
				Dispatcher.Run();
			})
			{ IsBackground = true, Name = "Glimbar settings" };
			thread.SetApartmentState(ApartmentState.STA);
			thread.Start();
			return _dispatcher = ready.Task.GetAwaiter().GetResult();
		}
	}

	internal void RunOnDispatcherAsync<T>(Dispatcher dispatcher, Func<T> work, Action<T> onCompleted,
		string errorPrefix, Action? failed = null)
	{
		ContinueOnDispatcher(Task.Run(work), dispatcher, onCompleted, errorPrefix, failed);
	}

	internal void RunOnDedicatedThread<T>(Dispatcher dispatcher, Func<T> work, Action<T> onCompleted,
		string errorPrefix, Action? failed = null)
	{
		TaskCompletionSource<T> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
		Thread thread = new(() =>
		{
			try
			{
				completion.SetResult(work());
			}
			catch (Exception exception)
			{
				completion.SetException(exception);
			}
		});
		thread.IsBackground = true;
		thread.Name = "Glimbar shell read";
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		ContinueOnDispatcher(completion.Task, dispatcher, onCompleted, errorPrefix, failed);
	}

	private static void ContinueOnDispatcher<T>(Task<T> task, Dispatcher dispatcher, Action<T> onCompleted,
		string errorPrefix, Action? failed)
	{
		task.ContinueWith((Task<T> task) =>
		{
			if (task.IsCompletedSuccessfully)
			{
				dispatcher.BeginInvoke((Action)(() => onCompleted(task.Result)));
			}
			else
			{
				AppLogger.Log(errorPrefix + ": " + (task.Exception?.GetBaseException().Message ?? "cancelled"));
				if (failed != null)
				{
					dispatcher.BeginInvoke(failed);
				}
			}
		}, TaskScheduler.Default);
	}

	internal static void ActivateWindow(Window window)
	{
		window.Show();
		if (window.WindowState == WindowState.Minimized)
		{
			window.WindowState = WindowState.Normal;
		}
		window.Topmost = true;
		window.Activate();
		window.Topmost = false;
		window.Focus();
	}
}
