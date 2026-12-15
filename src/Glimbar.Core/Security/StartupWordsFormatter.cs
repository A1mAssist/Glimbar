namespace Glimbar.Core.Security;

public static class StartupWordsFormatter
{
	public static string Format(bool enabled, string prefix, string suffix, StartupWords words)
	{
		prefix = prefix.Trim();
		string text;
		if (enabled)
		{
			text = words.Graphics + "\n\n" + words.Advice + ((prefix.Length > 0) ? ("\n\n" + words.Details + " " + prefix) : "");
		}
		else
		{
			text = ((prefix.Length > 0) ? prefix : words.Fallback);
		}
		if (suffix.Length <= 0)
		{
			return text;
		}
		return text + "\n\n" + words.Log + " " + suffix;
	}
}
