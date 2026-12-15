using System.Collections.Generic;

namespace Glimbar.Core.Deck.Protocol;

public static class Utf16TextSegmenter
{
	public static IEnumerable<(int Start, int Length)> EnumerateSegments(string text)
	{
		for (int index = 0; index < text.Length; index++)
		{
			if (char.IsHighSurrogate(text[index]) && index + 1 < text.Length && char.IsLowSurrogate(text[index + 1]))
			{
				yield return (Start: index, Length: 2);
				index++;
			}
			else
			{
				yield return (Start: index, Length: 1);
			}
		}
	}
}
