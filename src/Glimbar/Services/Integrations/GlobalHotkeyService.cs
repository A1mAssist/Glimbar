using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.App;
using Glimbar.Windowing;
using Glimbar.Core.Security;
using Glimbar.Platform.Interop;

namespace Glimbar.Services.Integrations;

internal sealed class GlobalHotkeyService : IDisposable
{
	private readonly Dictionary<int, string> _commandByHotkeyId = new Dictionary<int, string>();

	private nint _windowHandle;

	public event Action<string>? HotkeyPressed;

	public const string _deleteHoveredCommand = "delete-hovered";

	private const int _deleteHoveredHotkeyId = 48896;

	private const uint _deleteHotkeyVirtualKey = 46u;

	private bool _deleteHotkeyRegistered;

	private readonly Dictionary<string, string> _fallbackHotkeys = new Dictionary<string, string>();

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

	public IReadOnlyDictionary<string, string> FallbackHotkeys => _fallbackHotkeys;

	public IReadOnlyList<string> RegisterHotkeys(IEnumerable<HotkeyBinding> bindings)
	{
		UnregisterCommandHotkeys();
		_fallbackHotkeys.Clear();
		List<string> failedGestures = new List<string>();
		int nextHotkeyId = 1;
		List<HotkeyBinding> validBindings = bindings.Where((HotkeyBinding binding) => HotkeyGesture.TryParse(binding.Gesture, out var _)).ToList();
		HashSet<(uint, uint)> requestedChords = validBindings.Select((HotkeyBinding binding) =>
		{
			HotkeyGesture.TryParse(binding.Gesture, out var parsedGesture);
			return (Modifiers: parsedGesture.Modifiers, VirtualKey: parsedGesture.VirtualKey);
		}).ToHashSet();
		foreach (HotkeyBinding requestedBinding in validBindings)
		{
			bool registered = false;
			foreach (string candidateGesture in GetFallbackGestures(requestedBinding.Gesture))
			{
				if (HotkeyGesture.TryParse(candidateGesture, out var hotkeyGesture)
					&& (candidateGesture == requestedBinding.Gesture || !requestedChords.Contains((hotkeyGesture.Modifiers, hotkeyGesture.VirtualKey)))
					&& Win32NativeApi.RegisterHotKey(_windowHandle, nextHotkeyId, hotkeyGesture.Modifiers | 0x4000, hotkeyGesture.VirtualKey))
				{
					_commandByHotkeyId[nextHotkeyId++] = requestedBinding.Action;
					registered = true;
					if (candidateGesture != requestedBinding.Gesture)
					{
						_fallbackHotkeys[requestedBinding.Action] = candidateGesture;
						AppLogger.Log($"Hotkey {requestedBinding.Gesture} is taken by another app; {requestedBinding.Action} is on {candidateGesture} instead.");
					}
					break;
				}
			}
			if (!registered)
			{
				failedGestures.Add(requestedBinding.Gesture);
				AppLogger.Log($"Hotkey {requestedBinding.Gesture} is taken by another app; {requestedBinding.Action} has no shortcut.");
			}
		}
		return failedGestures;
	}

	private static IEnumerable<string> GetFallbackGestures(string gesture)
	{
		yield return gesture;
		string[] parts = gesture.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		if (parts.Length >= 2)
		{
			string key = parts[^1];
			List<string> modifiers = parts[..^1].ToList();
			if (!modifiers.Contains("Shift", StringComparer.OrdinalIgnoreCase))
			{
				yield return string.Join("+", modifiers.Append("Shift").Append(key));
			}
			if (!modifiers.Contains("Win", StringComparer.OrdinalIgnoreCase))
			{
				yield return string.Join("+", new string[1] { "Win" }.Concat(modifiers).Append(key));
			}
		}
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
	}
}
