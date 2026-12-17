using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Glimbar.App;
using Glimbar.Windowing;
using Glimbar.Core.Security;
using Glimbar.Platform.Interop;

namespace Glimbar.Services.Integrations;

internal enum HotkeyRegistrationState
{
	Unset,
	Registered,
	Duplicate,
	Unavailable,
	Invalid
}

internal sealed record HotkeyRegistrationResult(string Action, string Gesture, HotkeyRegistrationState State);

internal sealed class GlobalHotkeyService : IDisposable
{
	private readonly Dictionary<int, string> _commandByHotkeyId = new Dictionary<int, string>();

	private nint _windowHandle;

	public event Action<string>? HotkeyPressed;

	public const string _deleteHoveredCommand = "delete-hovered";

	private const int _deleteHoveredHotkeyId = 48896;

	private const uint _deleteHotkeyVirtualKey = 46u;

	private bool _deleteHotkeyRegistered;

	private IReadOnlyDictionary<string, HotkeyRegistrationResult> _registrationResults =
		new Dictionary<string, HotkeyRegistrationResult>(StringComparer.Ordinal);

	public void AttachWindow(OverlayWindow window)
	{
		_windowHandle = window.Handle;
		window.HotkeyPressed += (int hotkeyId) =>
		{
			if (hotkeyId == _deleteHoveredHotkeyId)
			{
				HotkeyPressed?.Invoke(_deleteHoveredCommand);
			}
			else if (_commandByHotkeyId.TryGetValue(hotkeyId, out string? command))
			{
				HotkeyPressed?.Invoke(command);
			}
		};
	}

	public void SetDeleteHotkeyEnabled(bool enabled)
	{
		if (enabled != _deleteHotkeyRegistered && _windowHandle != 0)
		{
			_deleteHotkeyRegistered = enabled;
			if (enabled)
			{
				Win32NativeApi.RegisterHotKey(_windowHandle, 48896, 16384u, 46u);
			}
			else
			{
				Win32NativeApi.UnregisterHotKey(_windowHandle, 48896);
			}
		}
	}

	public IReadOnlyDictionary<string, HotkeyRegistrationResult> RegistrationResults => Volatile.Read(ref _registrationResults);

	public IReadOnlyList<HotkeyRegistrationResult> RegisterHotkeys(IEnumerable<HotkeyBinding> bindings)
	{
		UnregisterCommandHotkeys();
		List<HotkeyRegistrationResult> results = new List<HotkeyRegistrationResult>();
		List<(HotkeyBinding Binding, HotkeyGesture Gesture)> parsedBindings = new List<(HotkeyBinding, HotkeyGesture)>();
		foreach (HotkeyBinding binding in bindings)
		{
			if (string.IsNullOrWhiteSpace(binding.Gesture))
			{
				results.Add(new HotkeyRegistrationResult(binding.Action, binding.Gesture, HotkeyRegistrationState.Unset));
				continue;
			}
			if (!HotkeyGesture.TryParse(binding.Gesture, out HotkeyGesture gesture))
			{
				results.Add(new HotkeyRegistrationResult(binding.Action, binding.Gesture, HotkeyRegistrationState.Invalid));
				AppLogger.Log($"Hotkey {binding.Gesture} is invalid; {binding.Action} has no shortcut.");
				continue;
			}
			parsedBindings.Add((binding, gesture));
		}
		HashSet<HotkeyGesture> duplicateGestures = parsedBindings
			.GroupBy(static item => item.Gesture)
			.Where(static group => group.Count() > 1)
			.Select(static group => group.Key)
			.ToHashSet();
		int nextHotkeyId = 1;
		foreach (var item in parsedBindings)
		{
			HotkeyRegistrationResult result;
			if (duplicateGestures.Contains(item.Gesture))
			{
				result = new HotkeyRegistrationResult(item.Binding.Action, item.Binding.Gesture, HotkeyRegistrationState.Duplicate);
				AppLogger.Log($"Hotkey {item.Binding.Gesture} is used by more than one Glimbar action; {item.Binding.Action} has no shortcut.");
			}
			else if (Win32NativeApi.RegisterHotKey(_windowHandle, nextHotkeyId, item.Gesture.Modifiers | 0x4000, item.Gesture.VirtualKey))
			{
				_commandByHotkeyId[nextHotkeyId] = item.Binding.Action;
				nextHotkeyId++;
				result = new HotkeyRegistrationResult(item.Binding.Action, item.Binding.Gesture, HotkeyRegistrationState.Registered);
			}
			else
			{
				result = new HotkeyRegistrationResult(item.Binding.Action, item.Binding.Gesture, HotkeyRegistrationState.Unavailable);
				AppLogger.Log($"Hotkey {item.Binding.Gesture} is taken by another app; {item.Binding.Action} has no shortcut.");
			}
			results.Add(result);
		}
		Dictionary<string, HotkeyRegistrationResult> byAction = new Dictionary<string, HotkeyRegistrationResult>(StringComparer.Ordinal);
		foreach (HotkeyRegistrationResult result in results)
		{
			byAction[result.Action] = result;
		}
		Volatile.Write(ref _registrationResults, byAction);
		return results;
	}

	private void UnregisterCommandHotkeys()
	{
		foreach (int key in _commandByHotkeyId.Keys)
		{
			Win32NativeApi.UnregisterHotKey(_windowHandle, key);
		}
		_commandByHotkeyId.Clear();
	}

	public void Dispose()
	{
		SetDeleteHotkeyEnabled(false);
		UnregisterCommandHotkeys();
		Volatile.Write(ref _registrationResults, new Dictionary<string, HotkeyRegistrationResult>(StringComparer.Ordinal));
	}
}
