using System;
using System.Collections.Generic;

namespace Glimbar.Core.Clipboard;

public sealed record NoticeText
{
	public string Title { get; set; }

	public IReadOnlyList<string> Lines { get; set; }

	public const int MaxLines = 24;

	public const int MaxTextLength = 1000;

	public const string LineIndent = "  ";

	public static readonly NoticeText Empty = new NoticeText("", Array.Empty<string>());

	private static readonly char[] _lineSeparators = new char[4] { '\r', '\n', '\u2028', '\u2029' };

	private static readonly char[] _lineAndTabSeparators = [.. _lineSeparators, '\t'];

	public NoticeText(string title, IReadOnlyList<string> lines)
	{
		this.Title = title;
		this.Lines = lines;

	}

	public string Body => string.Join("  ", Lines);

	public static NoticeText FromTextElements(IEnumerable<string?>? elements, string? fallbackTitle)
	{
		string title = "";
		List<string> lines = new List<string>();
		foreach (string? element in elements ?? [])
		{
			if (string.IsNullOrWhiteSpace(element))
			{
				continue;
			}
			if (title.Length == 0)
			{
				title = NormalizeTitle(element);
				continue;
			}
			foreach (string line in SplitBodyLines(element))
			{
				if (lines.Count == MaxLines)
				{
					break;
				}
				lines.Add(line);
			}
		}
		return new NoticeText((title.Length > 0) ? title : (fallbackTitle ?? "").Trim(), lines);
	}

	public static IReadOnlyList<string> SplitBodyLines(string? body)
	{
		if (string.IsNullOrWhiteSpace(body))
		{
			return Array.Empty<string>();
		}
		List<string> list = new List<string>();
		string[] array = body.Split(_lineSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		foreach (string text in array)
		{
			if (list.Count == MaxLines)
			{
				break;
			}
			list.Add(TruncateWithEllipsis(text));
		}
		return list;
	}

	private static string NormalizeTitle(string text)
	{
		return TruncateWithEllipsis(string.Join(' ', text.Split(_lineAndTabSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)));
	}

	private static string TruncateWithEllipsis(string text)
	{
		if (text.Length <= MaxTextLength)
		{
			return text;
		}
		return text[..(char.IsHighSurrogate(text[MaxTextLength - 1]) ? MaxTextLength - 1 : MaxTextLength)].TrimEnd() + "…";
	}

	public void Deconstruct(out string title, out IReadOnlyList<string> lines)
	{
		title = Title;
		lines = Lines;
	}
}
