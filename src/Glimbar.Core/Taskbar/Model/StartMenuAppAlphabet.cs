using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Glimbar.Core.Taskbar.Model;

public static class StartMenuAppAlphabet
{
	private const string NonLetterGroup = "#";
	private static readonly CompareInfo _pinyinCompare = CultureInfo.GetCultureInfo("zh-CN").CompareInfo;
	private static readonly (char Initial, string Anchor)[] _pinyinAnchors =
	[
		('A', "阿"), ('B', "八"), ('C', "擦"), ('D', "搭"), ('E', "蛾"), ('F', "发"), ('G', "噶"),
		('H', "哈"), ('J', "家"), ('K', "喀"), ('L', "垃"), ('M', "妈"), ('N', "拿"), ('O', "哦"),
		('P', "啪"), ('Q', "七"), ('R', "然"), ('S', "撒"), ('T', "他"), ('W', "挖"), ('X', "西"),
		('Y', "呀"), ('Z', "匝")
	];

	public static string GetInitial(string name)
	{
		if (string.IsNullOrWhiteSpace(name))
			return NonLetterGroup;

		string first = name.TrimStart();
		if (first.Length == 0)
			return NonLetterGroup;

		string normalized = first.Normalize(NormalizationForm.FormD);
		if (!Rune.TryGetRuneAt(normalized, 0, out Rune rune))
			return NonLetterGroup;

		if (rune.IsAscii && char.IsAsciiLetter((char)rune.Value))
			return char.ToUpperInvariant((char)rune.Value).ToString();

		if (!IsCjkIdeograph(rune.Value))
			return NonLetterGroup;

		string han = rune.ToString();
		int low = 0;
		int high = _pinyinAnchors.Length;
		while (low < high)
		{
			int middle = low + (high - low) / 2;
			if (_pinyinCompare.Compare(han, _pinyinAnchors[middle].Anchor, CompareOptions.IgnoreCase) >= 0)
				low = middle + 1;
			else
				high = middle;
		}

		return _pinyinAnchors[Math.Max(0, low - 1)].Initial.ToString();
	}

	public static IReadOnlyList<T> Sort<T>(IEnumerable<T> apps, Func<T, string> getName)
	{
		ArgumentNullException.ThrowIfNull(apps);
		ArgumentNullException.ThrowIfNull(getName);

		return apps
			.OrderBy(app => GroupOrder(GetInitial(getName(app))))
			.ThenBy(getName, PinyinNameComparer.Instance)
			.ToArray();
	}

	private static int GroupOrder(string initial) => initial == NonLetterGroup ? -1 : initial[0] - 'A';

	private static bool IsCjkIdeograph(int value) =>
		value is >= 0x3400 and <= 0x4DBF or
			>= 0x4E00 and <= 0x9FFF or
			>= 0xF900 and <= 0xFAFF or
			>= 0x20000 and <= 0x2FA1F or
			>= 0x30000 and <= 0x323AF;

	private sealed class PinyinNameComparer : IComparer<string>
	{
		public static readonly PinyinNameComparer Instance = new();

		public int Compare(string? left, string? right)
		{
			int result = _pinyinCompare.Compare(left, right, CompareOptions.IgnoreCase | CompareOptions.IgnoreWidth);
			return result != 0 ? result : StringComparer.OrdinalIgnoreCase.Compare(left, right);
		}
	}
}
