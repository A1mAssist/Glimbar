using System;
using System.Collections.Generic;

namespace Glimbar.Core.Deck.Protocol;

public static class KeyboardKeyMap
{
	public const int MaxKeyRepeatCount = 20;

	private static readonly Dictionary<string, (ushort Code, bool Extended)> _keysByLabel = new Dictionary<string, (ushort, bool)>(StringComparer.Ordinal)
	{
		["backspace"] = (8, false),
		["enter"] = (13, false),
		["tab"] = (9, false),
		["escape"] = (27, false),
		["delete"] = (46, true),
		["left"] = (37, true),
		["up"] = (38, true),
		["right"] = (39, true),
		["down"] = (40, true),
		["home"] = (36, true),
		["end"] = (35, true)
	};

	public static IReadOnlyCollection<string> SupportedKeyNames => _keysByLabel.Keys;

	public static (ushort Code, bool Extended)? TryGetKeyCode(string? name)
	{
		if (name == null || !_keysByLabel.TryGetValue(name, out (ushort, bool) value))
		{
			return null;
		}
		return value;
	}
}
