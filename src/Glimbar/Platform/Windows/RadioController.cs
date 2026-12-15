using System;
using System.Linq;
using System.Threading.Tasks;
using Glimbar.App;
using Windows.Devices.Radios;

namespace Glimbar.Platform.Windows;

internal sealed class RadioController(RadioKind radioKind) : IDisposable
{
	private Radio? _radio;

	public bool IsAvailable { get; private set; }

	public bool IsOn { get; private set; }

	public event Action? RadioStateChanged;

	public void StartMonitoring()
	{
		_ = Task.Run(async () =>
		{
			try
			{
				if (await Radio.RequestAccessAsync() != RadioAccessStatus.Allowed)
					return;

				_radio = (await Radio.GetRadiosAsync()).FirstOrDefault(radio => radio.Kind == radioKind);
				if (_radio is not { } current)
					return;

				IsOn = current.State == RadioState.On;
				IsAvailable = true;
				current.StateChanged += (changedRadio, _) =>
				{
					IsOn = changedRadio.State == RadioState.On;
					RadioStateChanged?.Invoke();
				};
				RadioStateChanged?.Invoke();
			}
			catch (Exception exception)
			{
				AppLogger.Log($"{radioKind} radio unavailable: {exception.Message}");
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
					AppLogger.Log($"{radioKind} radio switch refused: {access}");
			}
			catch (Exception exception)
			{
				AppLogger.Log($"{radioKind} radio switch failed: {exception.Message}");
			}
		});
	}

	public void Dispose()
	{
		_radio = null;
	}
}
