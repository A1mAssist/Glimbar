using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Glimbar.Core.Security;

public static class LaunchSlotParser
{
	public const int MaxSlotCount = 6;

	private const string _slotPrefix = "launch-slot-";

	public static readonly IReadOnlyList<string> SlotNames = (from slotNumber in Enumerable.Range(1, 6)
															  select "launch-slot-" + slotNumber).ToArray();

	public static bool TryParseSlot(string value, out int slotIndex)
	{
		slotIndex = -1;
		if (value == null || !value.StartsWith("launch-slot-", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}
		if (!int.TryParse(value.AsSpan("launch-slot-".Length), NumberStyles.None, CultureInfo.InvariantCulture, out var parsedNumber))
		{
			return false;
		}
		if (parsedNumber < 1 || parsedNumber > 6)
		{
			return false;
		}
		slotIndex = parsedNumber - 1;
		return true;
	}
}
