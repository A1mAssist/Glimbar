using System;
using System.Linq;
using System.Threading.Tasks;
using Windows.Devices.Radios;
using Windows.Foundation;

namespace Glimbar.Platform.Windows;

internal sealed class RadioController(RadioKind radioKind) : IDisposable
{
	private Radio? _radio;
	private TypedEventHandler<Radio, object>? _stateChangedHandler;
	private readonly object _gate = new();
	private volatile bool _disposed;
	private bool _refreshing;
	private bool _allowed;

	public bool IsAvailable { get; private set; }

	public bool IsOn { get; private set; }
	private RadioState _state;
	public bool CanToggle => _allowed && _state is RadioState.On or RadioState.Off;

	public event Action? RadioStateChanged;

	public void StartMonitoring()
	{
		lock (_gate)
		{
			if (_disposed || _refreshing) return;
			_refreshing = true;
		}
		_ = Task.Run(async () =>
		{
			try
			{
				RadioAccessStatus access = await Radio.RequestAccessAsync();
				if (_disposed)
					return;
				if (access != RadioAccessStatus.Allowed && radioKind != RadioKind.Bluetooth)
				{
					PlatformLog.Log($"{radioKind} radio unavailable: Windows did not allow access ({access})");
					return;
				}

				Radio? found = (await Radio.GetRadiosAsync()).FirstOrDefault(radio => radio.Kind == radioKind);
				if (_disposed)
					return;
				lock (_gate)
				{
					if (_disposed)
						return;
					Unsubscribe(_radio, _stateChangedHandler);
					_stateChangedHandler = null;
					_radio = found;
					_allowed = access == RadioAccessStatus.Allowed;
					_state = found?.State ?? RadioState.Unknown;
					IsOn = _state == RadioState.On;
					IsAvailable = found != null;
					if (found != null)
					{
						_stateChangedHandler = (radio, _) =>
						{
							if (_disposed || _radio != found) return;
							_state = radio.State;
							IsOn = _state == RadioState.On;
							RadioStateChanged?.Invoke();
						};
						found.StateChanged += _stateChangedHandler;
					}
				}
				RadioStateChanged?.Invoke();
			}
			catch (Exception exception)
			{
				PlatformLog.Log($"{radioKind} radio unavailable: {exception.Message}");
			}
			finally { lock (_gate) _refreshing = false; }
		});
	}

	public void TogglePower(Action? onFailure = null)
	{
		if (_radio is not { } radio)
			return;
		var targetState = IsOn ? RadioState.Off : RadioState.On;
		_ = Task.Run(async () =>
		{
			try
			{
				var access = await radio.SetStateAsync(targetState);
				if (access == RadioAccessStatus.Allowed) return;
				PlatformLog.Log($"{radioKind} radio switch refused: {access}");
			}
			catch (Exception exception)
			{
				PlatformLog.Log($"{radioKind} radio switch failed: {exception.Message}");
			}
			if (_disposed || radio != _radio) return;
			_allowed = false;
			onFailure?.Invoke();
		});
	}

	private static void Unsubscribe(Radio? radio, TypedEventHandler<Radio, object>? handler)
	{
		if (radio == null || handler == null) return;
		// An adapter removed during sleep must not prevent binding its replacement.
		try { radio.StateChanged -= handler; }
		catch (Exception error) { PlatformLog.Log($"Radio unsubscribe failed (0x{error.HResult:X8})."); }
	}

	public void Dispose()
	{
		Radio? radio;
		TypedEventHandler<Radio, object>? handler;
		lock (_gate)
		{
			if (_disposed)
				return;
			_disposed = true;
			radio = _radio;
			handler = _stateChangedHandler;
			_radio = null;
			_stateChangedHandler = null;
		}
		Unsubscribe(radio, handler);
	}
}
