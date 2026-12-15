using System.Collections.Generic;

namespace Glimbar.Core.Deck.Protocol;

public static class JsonIntReader
{
	public static int? TryReadLevel(object? value)
	{
		if (!(value is byte number) || number > 100)
		{
			return null;
		}
		return number;
	}

	public static int? FirstLevel(IEnumerable<object?> values)
	{
		foreach (object? value in values)
		{
			if (TryReadLevel(value) is int level)
				return level;
		}
		return null;
	}
}
