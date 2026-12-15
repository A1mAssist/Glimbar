using System;

namespace Glimbar.Core.Common;

public static class TextWidthEstimator
{
	private const float WideCharacterRatio = 0.38f;

	// Compact titles use this offset from the vertical midpoint to the text baseline.
	public static float EstimateWidth(string text, float fontSize, float capHeight, float xHeight)
	{
		ArgumentNullException.ThrowIfNull(text, "words");
		bool hasLowercase = false;
		foreach (char character in text)
		{
			if (IsWideCharacter(character))
				return fontSize * WideCharacterRatio;
			if (char.IsLower(character))
				hasLowercase = true;
		}
		return hasLowercase ? (capHeight + xHeight) / 4f : capHeight / 2f;
	}

	private static bool IsWideCharacter(char character) => character is
		>= '\u3040' and <= '\u30FF' or // Hiragana and Katakana
		>= '\u3400' and <= '\u9FFF' or // CJK ideographs
		>= '\uAC00' and <= '\uD7A3' or // Hangul syllables
		>= '\uF900' and <= '\uFAFF';   // CJK compatibility ideographs
}
