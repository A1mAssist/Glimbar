using System.Globalization;
using System.Text;

namespace Glimbar.Core.Widgets.Data;

public static class LabelTextNormalizer
{
	public const string DefaultLabel = "Glimbar";
	public const int MaxLength = 32;

	public static string Normalize(string? text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return DefaultLabel;
		}
		var label = new StringBuilder(text.Length);
		bool pendingSpace = false;
		foreach (char character in text)
		{
			if (char.IsWhiteSpace(character) || char.IsControl(character))
			{
				pendingSpace = label.Length > 0;
				continue;
			}
			if (pendingSpace)
			{
				label.Append(' ');
				pendingSpace = false;
			}
			label.Append(character);
		}
		if (label.Length == 0)
		{
			return DefaultLabel;
		}
		var elements = new StringInfo(label.ToString());
		return elements.LengthInTextElements > MaxLength
			? elements.SubstringByTextElements(0, MaxLength).TrimEnd()
			: elements.String;
	}

	public static string NormalizeOrFallback(string? text, string? fallback) => Normalize(text ?? fallback);
}
