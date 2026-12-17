using System;
using System.Threading;
using Glimbar.App;

namespace Glimbar.Platform.Interop;

internal sealed class SingleInstanceActivationService : IDisposable
{
	private const string ActivationEventName = "Local\\Glimbar.ActivateExistingInstance";
	private const int NotifyAttempts = 10;
	private const int NotifyRetryDelayMilliseconds = 50;

	private readonly EventWaitHandle _activationEvent = new(false, EventResetMode.AutoReset, ActivationEventName);
	private readonly CancellationTokenSource _stop = new();
	private Thread? _listener;
	private bool _disposed;

	public static bool NotifyExistingInstance()
	{
		for (int attempt = 0; attempt < NotifyAttempts; attempt++)
		{
			try
			{
				using EventWaitHandle existing = EventWaitHandle.OpenExisting(ActivationEventName);
				existing.Set();
				return true;
			}
			catch (WaitHandleCannotBeOpenedException)
			{
				Thread.Sleep(NotifyRetryDelayMilliseconds);
			}
			catch (UnauthorizedAccessException)
			{
				return false;
			}
			catch (ObjectDisposedException)
			{
				return false;
			}
		}
		return false;
	}

	public void Start(Action onActivated)
	{
		if (_listener != null)
			return;
		_listener = new Thread(() =>
		{
			WaitHandle[] handles = [_activationEvent, _stop.Token.WaitHandle];
			while (!_stop.IsCancellationRequested)
			{
				int signaled = WaitHandle.WaitAny(handles);
				if (signaled == 0)
				{
					try
					{
						onActivated();
					}
					catch (Exception exception)
					{
						AppLogger.Log("Activation request failed: " + exception.Message);
					}
				}
				else
				{
					break;
				}
			}
		})
		{
			IsBackground = true,
			Name = "Glimbar activation listener"
		};
		_listener.Start();
	}

	public void Stop()
	{
		if (_disposed)
			return;
		_stop.Cancel();
		_activationEvent.Set();
		_listener?.Join(1000);
	}

	public void Dispose()
	{
		if (_disposed)
			return;
		_disposed = true;
		_stop.Cancel();
		_activationEvent.Set();
		_listener?.Join(1000);
		_stop.Dispose();
		_activationEvent.Dispose();
	}
}
