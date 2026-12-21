using Glimbar.Core.Common;

namespace Glimbar.Core.Input;

public readonly record struct InputSwitchState(long LayoutId, bool? ChineseMode, bool IsMicrosoftPinyin);

public readonly record struct InputSwitchDescription(string Text, string Badge);

public static class InputSwitchNotice
{
	public static bool IsAwaitingChineseMode(InputSwitchState previous, InputSwitchState current, bool sameWindow) =>
		sameWindow && current.LayoutId != 0 && current.LayoutId != previous.LayoutId &&
		LanguageTag.IsSimplifiedChineseLayout(current.LayoutId) && !current.ChineseMode.HasValue;

	public static bool TryDescribe(InputSwitchState previous, InputSwitchState current, string layoutName, bool cultureKnown,
		bool sameWindow, out InputSwitchDescription description)
	{
		description = default;
		if (!sameWindow || current.LayoutId == 0)
			return false;
		bool layoutChanged = current.LayoutId != previous.LayoutId;
		// An unknown previous mode is a fresh baseline (new window or recovery), not a switch.
		bool modeChanged = previous.ChineseMode.HasValue && current.ChineseMode.HasValue
			&& current.ChineseMode != previous.ChineseMode;
		if (!layoutChanged && !modeChanged)
			return false;
		bool chineseLayout = LanguageTag.IsSimplifiedChineseLayout(current.LayoutId);
		string mode = chineseLayout ? current.ChineseMode switch
		{
			true => "中",
			false => "英",
			null => "",
		} : "";
		string name = cultureKnown && !string.IsNullOrWhiteSpace(layoutName) ? layoutName : "";
		string badge = chineseLayout ? mode : LanguageBadge(current.LayoutId);
		if (mode.Length == 0 && name.Length == 0 && badge.Length == 0)
			return false;
		description = new InputSwitchDescription(name, badge);
		return true;
	}

	private static string LanguageBadge(long layoutId)
	{
		string language = LanguageTag.FromLanguageId(layoutId).Language;
		return language.Length == 0 || language is "?" or "中" ? "" : language;
	}
}
