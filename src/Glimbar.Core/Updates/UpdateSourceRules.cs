using System;
using System.Globalization;

namespace Glimbar.Core.Updates;

public enum UpdateSourceKind
{
	Auto,
	GitHub,
	Gitee
}

public static class UpdateSourceRules
{
	public const string Auto = "auto";
	public const string GitHub = "github";
	public const string Gitee = "gitee";

	public static string Normalize(string? value) => Format(Parse(value));

	public static UpdateSourceKind Parse(string? value)
	{
		if (string.IsNullOrWhiteSpace(value)) return UpdateSourceKind.Auto;
		string trimmed = value.Trim();
		if (trimmed.Equals(GitHub, StringComparison.OrdinalIgnoreCase)) return UpdateSourceKind.GitHub;
		if (trimmed.Equals(Gitee, StringComparison.OrdinalIgnoreCase)) return UpdateSourceKind.Gitee;
		return UpdateSourceKind.Auto;
	}

	public static string Format(UpdateSourceKind kind) => kind switch
	{
		UpdateSourceKind.GitHub => GitHub,
		UpdateSourceKind.Gitee => Gitee,
		_ => Auto
	};

	public static bool TryParseStableVersion(string? value, out string? version)
	{
		version = null;
		if (!TryParse(value, out ParsedVersion parsed) || parsed.Prerelease.Length != 0) return false;
		version = parsed.Normalized;
		return true;
	}

	public static int? CompareVersions(string? left, string? right)
	{
		if (!TryParse(left, out ParsedVersion a) || !TryParse(right, out ParsedVersion b)) return null;
		return Compare(a, b);
	}

	public static UpdateSourceKind? ChooseAutoWinner(string? giteeVersion, string? githubVersion)
	{
		bool hasGitee = TryParse(giteeVersion, out ParsedVersion gitee);
		bool hasGitHub = TryParse(githubVersion, out ParsedVersion github);
		if (!hasGitee) return hasGitHub ? UpdateSourceKind.GitHub : null;
		if (!hasGitHub) return UpdateSourceKind.Gitee;
		return Compare(gitee, github) >= 0 ? UpdateSourceKind.Gitee : UpdateSourceKind.GitHub;
	}

	private static bool TryParse(string? value, out ParsedVersion parsed)
	{
		parsed = default;
		if (string.IsNullOrWhiteSpace(value)) return false;
		string text = value.Trim();
		if (text.Length > 1 && (text[0] == 'v' || text[0] == 'V') && IsAsciiDigit(text[1])) text = text[1..];

		string metadata = string.Empty;
		int plus = text.IndexOf('+');
		if (plus >= 0)
		{
			metadata = text[(plus + 1)..];
			if (!IsValidIdentifiers(metadata, rejectNumericLeadingZero: false)) return false;
			text = text[..plus];
		}

		string prerelease = string.Empty;
		int dash = text.IndexOf('-');
		if (dash >= 0)
		{
			prerelease = text[(dash + 1)..];
			if (!IsValidIdentifiers(prerelease, rejectNumericLeadingZero: true)) return false;
			text = text[..dash];
		}

		string[] parts = text.Split('.');
		if (parts.Length is < 3 or > 4) return false;
		int[] numbers = new int[parts.Length];
		for (int index = 0; index < parts.Length; index++)
		{
			string part = parts[index];
			if (!IsNumericIdentifier(part)) return false;
			if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out numbers[index])) return false;
		}

		string normalized = text;
		if (prerelease.Length > 0) normalized += "-" + prerelease;
		if (metadata.Length > 0) normalized += "+" + metadata;
		parsed = new ParsedVersion(numbers[0], numbers[1], numbers[2],
			numbers.Length == 4 ? numbers[3] : 0, prerelease, metadata, normalized);
		return true;
	}

	private static int Compare(in ParsedVersion left, in ParsedVersion right)
	{
		int result = left.Major.CompareTo(right.Major);
		if (result != 0) return result;
		result = left.Minor.CompareTo(right.Minor);
		if (result != 0) return result;
		result = left.Patch.CompareTo(right.Patch);
		if (result != 0) return result;
		result = left.Revision.CompareTo(right.Revision);
		if (result != 0) return result;

		bool leftHasPrerelease = left.Prerelease.Length > 0;
		bool rightHasPrerelease = right.Prerelease.Length > 0;
		if (!leftHasPrerelease && !rightHasPrerelease) return 0;
		if (!leftHasPrerelease) return 1;
		if (!rightHasPrerelease) return -1;

		string[] leftIdentifiers = left.Prerelease.Split('.');
		string[] rightIdentifiers = right.Prerelease.Split('.');
		int shared = Math.Min(leftIdentifiers.Length, rightIdentifiers.Length);
		for (int index = 0; index < shared; index++)
		{
			string a = leftIdentifiers[index];
			string b = rightIdentifiers[index];
			bool aNumeric = IsAllDigits(a);
			bool bNumeric = IsAllDigits(b);
			if (aNumeric && bNumeric)
			{
				result = a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b);
				if (result != 0) return result;
				continue;
			}
			if (aNumeric != bNumeric) return aNumeric ? -1 : 1;
			result = string.CompareOrdinal(a, b);
			if (result != 0) return result;
		}
		return leftIdentifiers.Length.CompareTo(rightIdentifiers.Length);
	}

	private static bool IsValidIdentifiers(string text, bool rejectNumericLeadingZero)
	{
		if (text.Length == 0) return false;
		foreach (string identifier in text.Split('.'))
		{
			if (identifier.Length == 0) return false;
			foreach (char character in identifier)
			{
				if (!IsAsciiLetterOrDigit(character) && character != '-') return false;
			}
			if (rejectNumericLeadingZero && IsAllDigits(identifier) && identifier.Length > 1 && identifier[0] == '0')
				return false;
		}
		return true;
	}

	private static bool IsNumericIdentifier(string text)
	{
		if (text.Length == 0 || !IsAllDigits(text)) return false;
		return text.Length == 1 || text[0] != '0';
	}

	private static bool IsAllDigits(string text)
	{
		if (text.Length == 0) return false;
		foreach (char character in text)
		{
			if (!IsAsciiDigit(character)) return false;
		}
		return true;
	}

	private static bool IsAsciiDigit(char character) => character is >= '0' and <= '9';

	private static bool IsAsciiLetterOrDigit(char character) =>
		IsAsciiDigit(character) || character is >= 'a' and <= 'z' or >= 'A' and <= 'Z';

	private readonly record struct ParsedVersion(int Major, int Minor, int Patch, int Revision,
		string Prerelease, string Metadata, string Normalized);
}
