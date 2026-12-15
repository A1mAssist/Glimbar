using System;
using System.Collections.Generic;
using System.Globalization;

namespace Glimbar.Core.Security;

public record struct HotkeyGesture(uint Modifiers, uint VirtualKey)
{
	public const uint AltModifier = 1u;

	public const uint CtrlModifier = 2u;

	public const uint ShiftModifier = 4u;

	public const uint WinModifier = 8u;

	private static readonly Dictionary<string, uint> _keyNames = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase)
	{
		["Space"] = 32u,
		["Enter"] = 13u,
		["Return"] = 13u,
		["Tab"] = 9u,
		["Esc"] = 27u,
		["Escape"] = 27u,
		["Backspace"] = 8u,
		["Delete"] = 46u,
		["Insert"] = 45u,
		["Home"] = 36u,
		["End"] = 35u,
		["PageUp"] = 33u,
		["PageDown"] = 34u,
		["Left"] = 37u,
		["Up"] = 38u,
		["Right"] = 39u,
		["Down"] = 40u,
		["Pause"] = 19u,
		["PrintScreen"] = 44u,
		["ScrollLock"] = 145u,
		["Plus"] = 187u,
		["Minus"] = 189u,
		["Comma"] = 188u,
		["Period"] = 190u,
		["Slash"] = 191u,
		["Backtick"] = 192u,
		["Semicolon"] = 186u,
		["Quote"] = 222u,
		["LeftBracket"] = 219u,
		["RightBracket"] = 221u,
		["Backslash"] = 220u,
		["CapsLock"] = 20u,
		["NumLock"] = 144u,
		["Menu"] = 93u,
		["Num0"] = 96u,
		["Num1"] = 97u,
		["Num2"] = 98u,
		["Num3"] = 99u,
		["Num4"] = 100u,
		["Num5"] = 101u,
		["Num6"] = 102u,
		["Num7"] = 103u,
		["Num8"] = 104u,
		["Num9"] = 105u,
		["NumPlus"] = 107u,
		["NumMinus"] = 109u,
		["NumMultiply"] = 106u,
		["NumDivide"] = 111u,
		["NumDot"] = 110u,
		["MediaPlayPause"] = 179u,
		["MediaNext"] = 176u,
		["MediaPrevious"] = 177u,
		["MediaStop"] = 178u,
		["VolumeMute"] = 173u,
		["VolumeDown"] = 174u,
		["VolumeUp"] = 175u
	};

	public static bool TryParse(string? text, out HotkeyGesture gesture)
	{
		gesture = default;
		if (string.IsNullOrWhiteSpace(text))
		{
			return false;
		}
		uint modifiers = 0;
		uint virtualKey = 0;
		foreach (string part in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			switch (part.ToLowerInvariant())
			{
				case "ctrl" or "control":
					modifiers |= CtrlModifier;
					continue;
				case "alt":
					modifiers |= AltModifier;
					continue;
				case "shift":
					modifiers |= ShiftModifier;
					continue;
				case "win" or "windows" or "meta":
					modifiers |= WinModifier;
					continue;
			}
			if (virtualKey != 0 || !TryParseKey(part, out virtualKey))
			{
				return false;
			}
		}
		if (virtualKey == 0 || modifiers == 0)
		{
			return false;
		}
		gesture = new HotkeyGesture(modifiers, virtualKey);
		return true;
	}

	private static bool TryParseKey(string text, out uint virtualKey)
	{
		if (_keyNames.TryGetValue(text, out virtualKey))
		{
			return true;
		}
		if (text.Length == 1)
		{
			char character = char.ToUpperInvariant(text[0]);
			if (character is >= '0' and <= '9' or >= 'A' and <= 'Z')
			{
				virtualKey = character;
				return true;
			}
		}
		if (text.Length is 2 or 3 && (text[0] == 'F' || text[0] == 'f') && int.TryParse(text.Substring(1), out var functionNumber) && functionNumber >= 1 && functionNumber <= 24)
		{
			virtualKey = (uint)(112 + (functionNumber - 1));
			return true;
		}
		if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && uint.TryParse(text.Substring(2), NumberStyles.HexNumber, null, out virtualKey))
		{
			if (virtualKey != 0 && virtualKey < 255)
			{
				return true;
			}
		}
		virtualKey = 0u;
		return false;
	}

	public override string ToString()
	{
		List<string> parts = new List<string>(4);
		if ((Modifiers & 2) != 0)
		{
			parts.Add("Ctrl");
		}
		if ((Modifiers & 1) != 0)
		{
			parts.Add("Alt");
		}
		if ((Modifiers & 4) != 0)
		{
			parts.Add("Shift");
		}
		if ((Modifiers & 8) != 0)
		{
			parts.Add("Win");
		}
		parts.Add(FormatKey(VirtualKey));
		return string.Join("+", parts);
	}

	public static string FormatKey(uint virtualKey)
	{
		foreach (var (keyName, keyCode) in _keyNames)
		{
			if (keyCode == virtualKey)
			{
				return keyName;
			}
		}
		if (virtualKey is >= '0' and <= '9' or >= 'A' and <= 'Z')
		{
			return ((char)virtualKey).ToString();
		}
		if (virtualKey >= 112 && virtualKey <= 135)
		{
			return "F" + (virtualKey - 112 + 1);
		}
		return "0x" + virtualKey.ToString("X2");
	}
}
