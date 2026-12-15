using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Glimbar.Core.Common;

public static class BidiTextSegmenter
{
	public enum Kind : byte
	{
		L,
		R,
		EN,
		AN,
		ES,
		ET,
		CS,
		NSM,
		WS,
		ON
	}

	public static bool ContainsRightToLeft(string text)
	{
		foreach (Rune rune in text.EnumerateRunes())
		{
			if (ClassifyRune(rune) == Kind.R)
				return true;
		}
		return false;
	}

	// Runs are in visual order. Each range still indexes the original UTF-16 string.
	public static IReadOnlyList<BidiRun> GetRuns(string? text)
	{
		if (string.IsNullOrEmpty(text))
			return Array.Empty<BidiRun>();

		var offsets = new int[text.Length + 1];
		var kinds = new Kind[text.Length];
		var arabic = new bool[text.Length];
		Kind? firstStrong = null;
		int count = 0;
		foreach (Rune rune in text.EnumerateRunes())
		{
			Kind kind = ClassifyRune(rune);
			if (kind is Kind.L or Kind.R)
				firstStrong ??= kind;

			kinds[count] = kind;
			arabic[count] = kind == Kind.R && IsArabicCodePoint(rune.Value);
			offsets[count + 1] = offsets[count] + rune.Utf16SequenceLength;
			count++;
		}

		Kind baseDirection = firstStrong ?? Kind.L;
		Span<Kind> resolved = kinds.AsSpan(0, count);
		int trailingWhitespace = count;
		while (trailingWhitespace > 0 && resolved[trailingWhitespace - 1] == Kind.WS)
			trailingWhitespace--;

		ResolveMarksAndDigits(resolved, arabic, baseDirection);
		ResolveNumberPunctuation(resolved);
		ResolveDirections(resolved, baseDirection);
		resolved[trailingWhitespace..].Fill(baseDirection);
		return BuildVisualRuns(resolved, offsets, baseDirection);
	}

	private static bool IsArabicCodePoint(int codePoint) => codePoint is
		>= 0x0600 and <= 0x07BF or >= 0x0860 and <= 0x08FF or
		>= 0xFB50 and <= 0xFDFF or >= 0xFE70 and <= 0xFEFF;

	private static Kind ClassifyRune(Rune rune)
	{
		// Numeric punctuation takes precedence over script and whitespace ranges.
		switch (rune.Value)
		{
			case >= '0' and <= '9' or >= 0x06F0 and <= 0x06F9:
				return Kind.EN;
			case >= 0x0660 and <= 0x0669 or 0x066B or 0x066C:
				return Kind.AN;
			case '+' or '-' or 0x2212:
				return Kind.ES;
			case '#' or '$' or '%' or 0x00A2 or 0x00A3 or 0x00A5 or 0x00B0 or 0x066A or 0x2030 or 0x20AC:
				return Kind.ET;
			case ',' or '.' or '/' or ':' or 0x00A0 or 0x060C:
				return Kind.CS;
		}

		UnicodeCategory category = Rune.GetUnicodeCategory(rune);
		if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark)
			return Kind.NSM;
		if (rune.Value is >= 0x0590 and <= 0x08FF or >= 0xFB1D and <= 0xFDFF or
			>= 0xFE70 and <= 0xFEFF or >= 0x10800 and <= 0x10FFF or >= 0x1E800 and <= 0x1EFFF)
			return Kind.R;
		if (Rune.IsWhiteSpace(rune))
			return Kind.WS;
		if (Rune.IsLetter(rune) || category == UnicodeCategory.SpacingCombiningMark)
			return Kind.L;
		return Kind.ON;
	}

	private static void ResolveMarksAndDigits(Span<Kind> kinds, ReadOnlySpan<bool> arabic, Kind baseDirection)
	{
		for (int i = 0; i < kinds.Length; i++)
		{
			if (kinds[i] == Kind.NSM)
				kinds[i] = i == 0 ? baseDirection : kinds[i - 1];
		}

		// A mark inherits its neighbour's direction but retains its own script flag.
		bool followsArabic = false;
		for (int i = 0; i < kinds.Length; i++)
		{
			if (kinds[i] is Kind.L or Kind.R)
				followsArabic = arabic[i];
			else if (kinds[i] == Kind.EN && followsArabic)
				kinds[i] = Kind.AN;
		}
	}

	private static void ResolveNumberPunctuation(Span<Kind> kinds)
	{
		for (int i = 1; i < kinds.Length - 1; i++)
		{
			Kind left = kinds[i - 1];
			if (left != kinds[i + 1])
				continue;

			if (kinds[i] == Kind.ES && left == Kind.EN)
				kinds[i] = Kind.EN;
			else if (kinds[i] == Kind.CS && left is Kind.EN or Kind.AN)
				kinds[i] = left;
		}

		// A whole group of currency or percent signs can belong to an adjacent number.
		for (int i = 0; i < kinds.Length; i++)
		{
			if (kinds[i] != Kind.ET)
				continue;

			int start = i;
			while (i + 1 < kinds.Length && kinds[i + 1] == Kind.ET)
				i++;
			if ((start > 0 && kinds[start - 1] == Kind.EN) || (i + 1 < kinds.Length && kinds[i + 1] == Kind.EN))
				kinds[start..(i + 1)].Fill(Kind.EN);
		}
	}

	private static void ResolveDirections(Span<Kind> kinds, Kind baseDirection)
	{
		Kind lastStrong = baseDirection;
		for (int i = 0; i < kinds.Length; i++)
		{
			if (kinds[i] is Kind.L or Kind.R)
				lastStrong = kinds[i];
			else if (kinds[i] == Kind.EN && lastStrong == Kind.L)
				kinds[i] = Kind.L;
			else if (kinds[i] is Kind.ES or Kind.ET or Kind.CS)
				kinds[i] = Kind.ON;
		}

		// Numbers act as right-to-left neighbours when resolving neutral spans.
		static Kind Direction(Kind kind) => kind == Kind.L ? Kind.L : Kind.R;

		for (int i = 0; i < kinds.Length; i++)
		{
			if (kinds[i] is not (Kind.WS or Kind.ON))
				continue;

			int start = i;
			while (i + 1 < kinds.Length && kinds[i + 1] is Kind.WS or Kind.ON)
				i++;
			Kind left = start == 0 ? baseDirection : Direction(kinds[start - 1]);
			Kind right = i + 1 == kinds.Length ? baseDirection : Direction(kinds[i + 1]);
			kinds[start..(i + 1)].Fill(left == right ? left : baseDirection);
		}
	}

	private static int EmbeddingLevel(Kind kind, Kind baseDirection) => kind switch
	{
		Kind.L when baseDirection == Kind.L => 0,
		Kind.R => 1,
		_ => 2 // Numbers and left-to-right text embedded in a right-to-left paragraph.
	};

	private static List<BidiRun> BuildVisualRuns(ReadOnlySpan<Kind> kinds, ReadOnlySpan<int> offsets, Kind baseDirection)
	{
		var runs = new List<BidiRun>();
		int firstEmbeddedRun = 0;
		int start = 0;
		while (start < kinds.Length)
		{
			int level = EmbeddingLevel(kinds[start], baseDirection);
			int end = start + 1;
			while (end < kinds.Length && EmbeddingLevel(kinds[end], baseDirection) == level)
				end++;

			// Only levels 0, 1 and 2 occur. Reverse each embedded group as a unit.
			// The shaper handles direction within each run, including level-2 numbers.
			if (level == 0)
			{
				runs.Reverse(firstEmbeddedRun, runs.Count - firstEmbeddedRun);
				firstEmbeddedRun = runs.Count + 1;
			}
			runs.Add(new BidiRun(offsets[start], offsets[end] - offsets[start], level == 1));
			start = end;
		}
		runs.Reverse(firstEmbeddedRun, runs.Count - firstEmbeddedRun);
		return runs;
	}
}
