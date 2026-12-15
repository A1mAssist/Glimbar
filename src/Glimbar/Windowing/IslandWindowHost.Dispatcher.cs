using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Glimbar.App;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static Dispatcher GetUiDispatcher()
	{
		lock (_settingsLock)
		{
			if (_uiDispatcher != null)
			{
				return _uiDispatcher;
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
						if (IsWpfRenderingError(error.Exception))
							dispatcher.BeginInvoke(() => FallbackToSoftwareRendering("WPF could not draw it"));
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
			return _uiDispatcher = ready.Task.GetAwaiter().GetResult();
		}
	}

	private static void RunOnDispatcherAsync<T>(Dispatcher dispatcher, Func<T> work, Action<T> onCompleted, string errorPrefix, Action? failed = null)
	{
		ContinueOnDispatcher(Task.Run(work), dispatcher, onCompleted, errorPrefix, failed);
	}

	private static void RunOnDedicatedThread<T>(Dispatcher dispatcher, Func<T> work, Action<T> onCompleted, string errorPrefix, Action? failed = null)
	{
		TaskCompletionSource<T> completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
		Thread thread = new Thread(() =>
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

	private static void ContinueOnDispatcher<T>(Task<T> task, Dispatcher dispatcher, Action<T> onCompleted, string errorPrefix, Action? failed)
	{
		task.ContinueWith((Task<T> task) =>
		{
			if (task.IsCompletedSuccessfully)
			{
				dispatcher.BeginInvoke((Action)(() =>
				{
					onCompleted(task.Result);
				}));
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

	private static void ActivateWindow(Window window)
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
