using System.Linq;

namespace Glimbar.Core.Taskbar.Model;

public static class TaskbarPutBackPreference
{
	private const int _maxPutBackIndex = 3;

	private const string _putBackKeyPrefix = "taskbar-before";

	public static int? ParseSavedState(string? savedText)
	{
		string? text = savedText?.Trim();
		if (string.IsNullOrEmpty(text) || text.Length > 1 || !char.IsAsciiDigit(text[0]))
		{
			return null;
		}
		int state = text[0] - 48;
		if (state > _maxPutBackIndex)
		{
			return null;
		}
		return state;
	}

	public static int ResolveRestoreState(int? savedState, int currentState)
	{
		return savedState ?? currentState;
	}

	public static bool ShouldKeepSavedState(TaskbarPutBack reason)
	{
		return reason == TaskbarPutBack.SessionEnd;
	}

	public static TaskbarPutBack ResolveRestoreReason(bool sessionEndSignaled, bool systemShuttingDown)
	{
		if (!(sessionEndSignaled | systemShuttingDown))
		{
			return TaskbarPutBack.AfterLastRun;
		}
		return TaskbarPutBack.SessionEnd;
	}

	public static int? PreferSharedState(int? sharedState, int? roamingState)
	{
		return sharedState ?? roamingState;
	}

	public static string GetUserStateFileName(string? person)
	{
		string text = new string((person ?? "").Where((char character) => char.IsAsciiLetterOrDigit(character) || character == '-').ToArray()).Trim('-');
		return "taskbar-before-" + ((text.Length > 0) ? text : "unknown");
	}
}
