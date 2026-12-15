using System;
using System.Globalization;

namespace Glimbar.Core.Clipboard;

public static class CountedLabelCodec
{
	private const int _maxCount = 99;

	public static int ParseCount(string? text, string label)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return 0;
		}
		string[] array = text.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
		if (array.Length != 2 || array[1].Trim() != label)
		{
			return 0;
		}
		if (!int.TryParse(array[0], NumberStyles.None, CultureInfo.InvariantCulture, out var result))
		{
			return 0;
		}
		return Math.Clamp(result, 0, 99);
	}

	public static string FormatCountedLabel(int count, string label)
	{
		return Math.Clamp(count, 0, 99).ToString(CultureInfo.InvariantCulture) + " " + label;
	}
}
