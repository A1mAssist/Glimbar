using System;
using System.Windows;
using System.Windows.Threading;

namespace Glimbar.Windowing;

internal static partial class IslandWindowHost
{
	private static Dispatcher GetUiDispatcher() => _uiThreadService.GetDispatcher();

	private static void RunOnDispatcherAsync<T>(Dispatcher dispatcher, Func<T> work, Action<T> onCompleted,
		string errorPrefix, Action? failed = null) =>
		_uiThreadService.RunOnDispatcherAsync(dispatcher, work, onCompleted, errorPrefix, failed);

	private static void RunOnDedicatedThread<T>(Dispatcher dispatcher, Func<T> work, Action<T> onCompleted,
		string errorPrefix, Action? failed = null) =>
		_uiThreadService.RunOnDedicatedThread(dispatcher, work, onCompleted, errorPrefix, failed);

	private static void ActivateWindow(Window window) => UiThreadService.ActivateWindow(window);
}
