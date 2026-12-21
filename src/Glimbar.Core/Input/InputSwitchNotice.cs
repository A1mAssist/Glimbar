namespace Glimbar.Core.Input;

public readonly record struct InputSwitchState(long LayoutId, bool? ChineseMode, bool IsMicrosoftPinyin);

public static class InputSwitchNotice
{
	public static bool TryDescribe(InputSwitchState previous, InputSwitchState current, string layoutName, bool cultureKnown,
		bool sameWindow, out string text)
	{
		text = "";
		if (!sameWindow || current.LayoutId == 0)
			return false;
		bool layoutChanged = current.LayoutId != previous.LayoutId;
		// An unknown previous mode is a fresh baseline (new window or recovery), not a switch.
		bool modeChanged = previous.ChineseMode.HasValue && current.ChineseMode.HasValue
			&& current.ChineseMode != previous.ChineseMode;
		if (!layoutChanged && !modeChanged)
			return false;
		string mode = current.ChineseMode switch
		{
			true => "中",
			false => "英",
			null => "",
		};
		string name = cultureKnown && !string.IsNullOrWhiteSpace(layoutName) ? layoutName : "";
		if (mode.Length > 0 && name.Length > 0)
			text = mode + " · " + name;
		else if (name.Length > 0)
			text = name;
		else
			text = mode;
		return text.Length > 0;
	}
}
