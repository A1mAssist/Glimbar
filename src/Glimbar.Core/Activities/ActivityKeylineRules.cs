namespace Glimbar.Core.Activities;

public enum ActivityKeylineTone
{
	None,
	Neutral,
	Accent,
	Success,
	Warning,
	Danger,
	Working
}

public static class ActivityKeylineRules
{
	public static ActivityKeylineTone Resolve(
		IslandActivity activity,
		bool timerOnBreak = false,
		bool callMuted = false,
		bool downloadStalled = false,
		bool agentWaiting = false,
		bool agentError = false,
		bool agentWorking = false,
		bool agentDone = false)
	{
		return activity switch
		{
			IslandActivity.None => ActivityKeylineTone.None,
			IslandActivity.Media => ActivityKeylineTone.Neutral,
			IslandActivity.FocusTimer => timerOnBreak ? ActivityKeylineTone.Success : ActivityKeylineTone.Accent,
			IslandActivity.Call => callMuted ? ActivityKeylineTone.Danger : ActivityKeylineTone.Success,
			IslandActivity.Recording => ActivityKeylineTone.Danger,
			IslandActivity.Download => downloadStalled ? ActivityKeylineTone.Warning : ActivityKeylineTone.Accent,
			IslandActivity.Export => ActivityKeylineTone.Accent,
			IslandActivity.Agent => agentError ? ActivityKeylineTone.Danger
				: agentWaiting ? ActivityKeylineTone.Warning
				: agentWorking ? ActivityKeylineTone.Working
				: agentDone ? ActivityKeylineTone.Success
				: ActivityKeylineTone.Neutral,
			_ => ActivityKeylineTone.None
		};
	}
}
