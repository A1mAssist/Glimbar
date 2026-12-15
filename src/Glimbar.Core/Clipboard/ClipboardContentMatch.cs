using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Glimbar.Core.Integrations;

namespace Glimbar.Core.Clipboard;

public partial record struct ClipboardContentMatch(ClipType Type, string Detail, uint Rgb = 0u)
{
	private static readonly string[] _commandNames =
	[
		"git", "npm", "npx", "pnpm", "yarn", "dotnet", "cd", "ls", "cargo", "pip", "python", "node",
		"docker", "kubectl", "winget", "choco", "curl", "ssh", "claude", "codex", "sudo", "powershell", "pwsh"
	];

	public static ClipboardContentMatch ClassifyText(string clipboardText) => Classify(clipboardText.Trim());

	private static ClipboardContentMatch Classify(string text)
	{
		if (text.Length == 0)
			return new ClipboardContentMatch(ClipType.Text, "0");

		bool multiline = text.Contains('\n');
		if (!multiline && !text.Contains(' '))
		{
			if (GetLinkHost(text) is string host)
				return new ClipboardContentMatch(ClipType.Link, host);
			if (_hexColourRegex.IsMatch(text))
				return new ClipboardContentMatch(ClipType.Colour, text.ToUpperInvariant(), ParseHexColour(text[1..]));
		}

		Match rgb = _rgbFunctionRegex.Match(text);
		if (rgb.Success)
			return new ClipboardContentMatch(ClipType.Colour, text, ParseRgb(rgb));
		if (!multiline && _windowsPathRegex.IsMatch(text))
			return new ClipboardContentMatch(ClipType.Path, GetParentLabel(text));
		if (LooksLikeCode(text, multiline))
			return new ClipboardContentMatch(ClipType.Code, multiline ? "code" : "command");
		return new ClipboardContentMatch(ClipType.Text, text.Length.ToString(CultureInfo.InvariantCulture));
	}

	private static string? GetLinkHost(string text)
	{
		string address = text.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + text : text;
		if (!Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) ||
			(uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) || !uri.Host.Contains('.'))
			return null;

		return uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;
	}

	private static uint ParseHexColour(string hex)
	{
		if (hex.Length == 3)
			hex = string.Concat(hex.Select(digit => $"{digit}{digit}"));
		// The badge uses RGB even when the source includes a trailing alpha channel.
		return uint.Parse(hex.AsSpan(0, 6), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
	}

	private static uint ParseRgb(Match rgb)
	{
		int Channel(int group) => Math.Clamp(int.Parse(rgb.Groups[group].ValueSpan, CultureInfo.InvariantCulture), 0, 255);

		return (uint)((Channel(1) << 16) | (Channel(2) << 8) | Channel(3));
	}

	private static string GetParentLabel(string path)
	{
		string directory = Path.GetDirectoryName(path) ?? path;
		string parent = Path.GetFileName(Path.TrimEndingDirectorySeparator(directory));
		return parent.Length > 0 ? parent : path[..Math.Min(3, path.Length)];
	}

	private static bool LooksLikeCode(string text, bool multiline)
	{
		int separator = text.AsSpan().IndexOfAny(' ', '\n', '\t');
		string firstWord = separator < 0 ? text : text[..separator];
		if (_commandNames.Contains(firstWord.ToLowerInvariant()))
			return true;
		if (!multiline)
			return false;

		int punctuation = text.Count(character => character is '(' or ')' or ';' or '<' or '=' or '>' or '{' or '}');
		return punctuation >= 4 && punctuation * 25 >= text.Length;
	}
}
