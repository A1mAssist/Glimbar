using Glimbar.Core.Activities;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class ActivityKeylineRulesTests
{
	[Theory]
	[InlineData(IslandActivity.None, false, false, false, false, false, false, false, ActivityKeylineTone.None)]
	[InlineData(IslandActivity.Media, false, false, false, false, false, false, false, ActivityKeylineTone.Neutral)]
	[InlineData(IslandActivity.FocusTimer, false, false, false, false, false, false, false, ActivityKeylineTone.Accent)]
	[InlineData(IslandActivity.FocusTimer, true, false, false, false, false, false, false, ActivityKeylineTone.Success)]
	[InlineData(IslandActivity.Call, false, false, false, false, false, false, false, ActivityKeylineTone.Success)]
	[InlineData(IslandActivity.Call, false, true, false, false, false, false, false, ActivityKeylineTone.Danger)]
	[InlineData(IslandActivity.Recording, false, false, false, false, false, false, false, ActivityKeylineTone.Danger)]
	[InlineData(IslandActivity.Download, false, false, false, false, false, false, false, ActivityKeylineTone.Accent)]
	[InlineData(IslandActivity.Download, false, false, true, false, false, false, false, ActivityKeylineTone.Warning)]
	[InlineData(IslandActivity.Export, false, false, false, false, false, false, false, ActivityKeylineTone.Accent)]
	[InlineData(IslandActivity.Agent, false, false, false, false, false, false, false, ActivityKeylineTone.Neutral)]
	[InlineData(IslandActivity.Agent, false, false, false, false, false, false, true, ActivityKeylineTone.Success)]
	[InlineData(IslandActivity.Agent, false, false, false, false, false, true, false, ActivityKeylineTone.Working)]
	[InlineData(IslandActivity.Agent, false, false, false, false, false, true, true, ActivityKeylineTone.Working)]
	[InlineData(IslandActivity.Agent, false, false, false, true, false, false, false, ActivityKeylineTone.Warning)]
	[InlineData(IslandActivity.Agent, false, false, false, true, false, true, true, ActivityKeylineTone.Warning)]
	[InlineData(IslandActivity.Agent, false, false, false, false, true, false, false, ActivityKeylineTone.Danger)]
	[InlineData(IslandActivity.Agent, false, false, false, true, true, true, true, ActivityKeylineTone.Danger)]
	public void ResolvesKeylineTone(
		IslandActivity activity,
		bool timerOnBreak,
		bool callMuted,
		bool downloadStalled,
		bool agentWaiting,
		bool agentError,
		bool agentWorking,
		bool agentDone,
		ActivityKeylineTone expected)
	{
		Assert.Equal(
			expected,
			ActivityKeylineRules.Resolve(activity, timerOnBreak, callMuted, downloadStalled, agentWaiting, agentError, agentWorking, agentDone));
	}
}
