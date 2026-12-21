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
	private bool _disposed;

	public bool IsAvailable { get; private set; }

	public bool IsOn { get; private set; }

	public event Action? RadioStateChanged;

	public void StartMonitoring()
	{
		_ = Task.Run(async () =>
		{
			try
			{
				RadioAccessStatus access = await Radio.RequestAccessAsync();
				if (_disposed)
					return;
				if (access != RadioAccessStatus.Allowed)
				{
					PlatformLog.Log($"{radioKind} radio unavailable: Windows did not allow access ({access})");
					return;
				}

				Radio? found = (await Radio.GetRadiosAsync()).FirstOrDefault(radio => radio.Kind == radioKind);
				if (_disposed)
					return;
				if (found is not { } current)
				{
					PlatformLog.Log($"{radioKind} radio unavailable: Windows reports no such radio on this PC");
					return;
				}

				IsOn = current.State == RadioState.On;
				IsAvailable = true;
				TypedEventHandler<Radio, object> handler = (changedRadio, _) =>
				{
					if (_disposed)
						return;
					IsOn = changedRadio.State == RadioState.On;
					RadioStateChanged?.Invoke();
				};
				lock (_gate)
				{
					if (_disposed)
						return;
					current.StateChanged += handler;
					_stateChangedHandler = handler;
					_radio = current;
				}
				RadioStateChanged?.Invoke();
			}
			catch (Exception exception)
			{
				PlatformLog.Log($"{radioKind} radio unavailable: {exception.Message}");
			}
		});
	}

	public void TogglePower()
	{
		if (_radio is not { } radio)
			return;
		var targetState = IsOn ? RadioState.Off : RadioState.On;
		_ = Task.Run(async () =>
		{
			try
			{
				var access = await radio.SetStateAsync(targetState);
				if (access != RadioAccessStatus.Allowed)
					PlatformLog.Log($"{radioKind} radio switch refused: {access}");
			}
			catch (Exception exception)
			{
				PlatformLog.Log($"{radioKind} radio switch failed: {exception.Message}");
			}
		});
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
		if (radio is not null && handler is not null)
			radio.StateChanged -= handler;
	}
}
