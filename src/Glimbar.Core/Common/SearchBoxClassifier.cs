using System.Linq;
using Glimbar.Core.Taskbar;

namespace Glimbar.Core.Common;

public static class SearchBoxClassifier
{
	public const uint HiddenToolbarMessageResourceId = 705u;

	public const uint TaskbarTitleResourceId = 518u;

	public const double MaxTypedAgeSeconds = 30.0;

	public const double MinQueryAgeSeconds = 0.4;

	private const int _minimumQueryLength = 8;

	public static BoxAnswer ClassifyAnswer(string? currentText, string? lastQuery, string? typedText, string? lastTypedText, double secondsSinceQuery, double? secondsSinceTyped)
	{
		if (NormalizeQuery(lastQuery).Length == 0 || NormalizeQuery(currentText) != NormalizeQuery(lastQuery))
		{
			return BoxAnswer.Leave;
		}
		if (NormalizeQuery(typedText).Length > 0)
		{
			if (!IsSameQuery(typedText, lastTypedText))
			{
				return BoxAnswer.Leave;
			}
			return BoxAnswer.Close;
		}
		if (!(secondsSinceQuery >= 0.4) || !(secondsSinceTyped <= 30.0))
		{
			return BoxAnswer.LookAgain;
		}
		return BoxAnswer.Close;
	}

	public static bool IsSameQuery(string? left, string? right)
	{
		string text = NormalizeQuery(right);
		if (text.Length >= 8)
		{
			return NormalizeQuery(left) == text;
		}
		return false;
	}

	private static string NormalizeQuery(string? text)
	{
		if (text != null)
		{
			return string.Concat(text.Where((char character) => !char.IsWhiteSpace(character) && !char.IsControl(character)));
		}
		return "";
	}
}
