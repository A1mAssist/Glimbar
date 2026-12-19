namespace Glimbar.Core.Common;

public enum ExistingInstanceAnswer
{
	None,
	Acknowledged,
	Legacy,
	NoAnswer
}

public enum ExistingInstanceAction
{
	UseExisting,
	LeaveStarting,
	ReplaceStale
}

public static class SingleInstanceRecoveryPolicy
{
	public static ExistingInstanceAction Decide(ExistingInstanceAnswer answer, bool hasRespondingWindow, bool hasYoungProcess)
	{
		if (answer == ExistingInstanceAnswer.Acknowledged)
			return ExistingInstanceAction.UseExisting;
		if (hasYoungProcess)
			return ExistingInstanceAction.LeaveStarting;
		if (answer == ExistingInstanceAnswer.Legacy && hasRespondingWindow)
			return ExistingInstanceAction.UseExisting;
		return ExistingInstanceAction.ReplaceStale;
	}
}
