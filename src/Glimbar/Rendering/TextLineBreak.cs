using System;
using System.Globalization;

namespace Glimbar.Rendering;

internal static class TextLineBreak
{
	// Back up only when a CJK mark would be stranded. Keep the measured break
	// if the row is too narrow for any other complete text element.
	internal static int BeforePunctuation(string text, int start, int end)
	{
		if (end <= start || end >= text.Length || CanBreak(text, end)) return end;
		int last = end;
		for (int i = start; i < end;)
		{
			i += StringInfo.GetNextTextElementLength(text.AsSpan(i));
			if (i < end && CanBreak(text, i)) last = i;
		}
		return last;
	}

	private static bool CanBreak(string text, int index) =>
		!"，。、：；！？）》】」』〕〉”’…".Contains(text[index]) && !"（《【「『〔〈“‘".Contains(text[index - 1]);
}
