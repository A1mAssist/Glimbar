using System;
using System.Globalization;

namespace Glimbar.Core.Widgets.Data;

public static class VolumeControlProtocol
{
	public const string Read = "read";
	public const string Toggle = "toggle";
	public const string Quit = "quit";
	public const int PercentScale = 100;

	private const string StrengthCommand = "strength";
	private const string StateCommand = "state";
	private const string NotePrefix = "note ";

	public static string FormatStrength(int percent) => $"{StrengthCommand} {Math.Clamp(percent, 0, PercentScale)}";

	public static int? TryParseStrength(string? line) =>
		Tokenize(line) is [StrengthCommand, var level] ? TryParseLevel(level) : null;

	public static string FormatToggle(bool available, bool on, int? strength = null)
	{
		string state = $"{StateCommand} {(available ? 1 : 0)} {(on ? 1 : 0)}";
		return strength is int level ? $"{state} {Math.Clamp(level, 0, PercentScale)}" : state;
	}

	public static (bool Available, bool On, int? Strength)? TryParseToggle(string? line)
	{
		string[] parts = Tokenize(line);
		if (parts.Length is < 3 or > 4 || parts[0] != StateCommand
			|| parts[1] is not ("0" or "1") || parts[2] is not ("0" or "1"))
		{
			return null;
		}
		int? strength = parts.Length == 4 ? TryParseLevel(parts[3]) : null;
		if (parts.Length == 4 && strength is null)
		{
			return null;
		}
		return (parts[1] == "1", parts[2] == "1", strength);
	}

	public static string PrefixNote(string text) => NotePrefix + text.ReplaceLineEndings(" ");

	public static string? TryParseNote(string? line)
	{
		string? trimmed = line?.Trim();
		return trimmed is not null && trimmed.StartsWith(NotePrefix, StringComparison.Ordinal) ? trimmed[NotePrefix.Length..] : null;
	}

	private static string[] Tokenize(string? line) =>
		line?.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>();

	private static int? TryParseLevel(string text) =>
		int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int level) && level <= PercentScale ? level : null;
}
