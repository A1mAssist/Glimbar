using System;
using System.Threading;
using Glimbar.Core.Common;

namespace Glimbar.Platform.Interop;

internal sealed class SingleInstanceActivationService : IDisposable
{
	private const string ActivationEventName = "Local\\Glimbar.ActivateExistingInstance";
	private const string ProbeEventName = "Local\\Glimbar.ProbeExistingInstance";
	private const string AnswerEventName = "Local\\Glimbar.ExistingInstanceAnswered";
	private const int OpenAttempts = 10;
	private const int OpenRetryDelayMilliseconds = 50;

	private readonly EventWaitHandle _activationEvent = new(false, EventResetMode.AutoReset, ActivationEventName);
	private readonly EventWaitHandle _probeEvent = new(false, EventResetMode.AutoReset, ProbeEventName);
	private readonly EventWaitHandle _answerEvent = new(false, EventResetMode.AutoReset, AnswerEventName);
	private readonly CancellationTokenSource _stop = new();
	private Thread? _listener;
	private bool _disposed;

	public static ExistingInstanceAnswer RequestExistingInstance(bool activateExisting, int timeoutMilliseconds)
	{
		for (int attempt = 0; attempt < OpenAttempts; attempt++)
		{
			try
			{
				if (activateExisting)
				{
					using EventWaitHandle activation = EventWaitHandle.OpenExisting(ActivationEventName);
					try
					{
						using EventWaitHandle answer = EventWaitHandle.OpenExisting(AnswerEventName);
						answer.Reset();
						activation.Set();
						return answer.WaitOne(timeoutMilliseconds) ? ExistingInstanceAnswer.Acknowledged : ExistingInstanceAnswer.NoAnswer;
					}
					catch (WaitHandleCannotBeOpenedException)
					{
						activation.Set();
						return ExistingInstanceAnswer.Legacy;
					}
				}
				try
				{
					using EventWaitHandle probe = EventWaitHandle.OpenExisting(ProbeEventName);
					using EventWaitHandle answer = EventWaitHandle.OpenExisting(AnswerEventName);
					answer.Reset();
					probe.Set();
					return answer.WaitOne(timeoutMilliseconds) ? ExistingInstanceAnswer.Acknowledged : ExistingInstanceAnswer.NoAnswer;
				}
				catch (WaitHandleCannotBeOpenedException)
				{
					return ExistingInstanceAnswer.Legacy;
				}
			}
			catch (WaitHandleCannotBeOpenedException)
			{
				Thread.Sleep(OpenRetryDelayMilliseconds);
			}
			catch (UnauthorizedAccessException)
			{
				return ExistingInstanceAnswer.None;
			}
			catch (ObjectDisposedException)
			{
				return ExistingInstanceAnswer.None;
			}
		}
		return ExistingInstanceAnswer.None;
	}

	public void Start(Action<Action> onActivated, Action<Action> onProbe)
	{
		if (_listener != null)
			return;
		_listener = new Thread(() =>
		{
			WaitHandle[] handles = [_activationEvent, _probeEvent, _stop.Token.WaitHandle];
			while (!_stop.IsCancellationRequested)
			{
				int signaled = WaitHandle.WaitAny(handles);
				if (_stop.IsCancellationRequested)
					break;
				if (signaled is not (0 or 1))
					continue;
				try
				{
					if (signaled == 0)
						onActivated(Acknowledge);
					else
						onProbe(Acknowledge);
				}
				catch (Exception exception)
				{
					PlatformLog.Log("Activation request failed: " + exception.Message);
				}
			}
		})
		{
			IsBackground = true,
			Name = "Glimbar activation listener"
		};
		_listener.Start();
	}

	private void Acknowledge()
	{
		try
		{
			_answerEvent.Set();
		}
		catch (ObjectDisposedException)
		{
			// The process finished shutting down before the main loop handled the request.
		}
	}

	public void Stop()
	{
		if (_disposed)
			return;
		_stop.Cancel();
		_activationEvent.Set();
		_probeEvent.Set();
		_listener?.Join(1000);
	}

	public void Dispose()
	{
		if (_disposed)
			return;
		_disposed = true;
		Stop();
		_stop.Dispose();
		_activationEvent.Dispose();
		_probeEvent.Dispose();
		_answerEvent.Dispose();
	}
}
