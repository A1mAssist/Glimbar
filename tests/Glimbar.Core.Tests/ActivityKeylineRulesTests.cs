using Glimbar.Core.Activities;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class ActivityKeylineRulesTests
{
	[Theory]
	[InlineData(IslandActivity.None, false, false, false, ActivityKeylineTone.None)]
	[InlineData(IslandActivity.Media, false, false, false, ActivityKeylineTone.Neutral)]
	[InlineData(IslandActivity.FocusTimer, false, false, false, ActivityKeylineTone.Accent)]
	[InlineData(IslandActivity.FocusTimer, true, false, false, ActivityKeylineTone.Success)]
	[InlineData(IslandActivity.Call, false, false, false, ActivityKeylineTone.Success)]
	[InlineData(IslandActivity.Call, false, true, false, ActivityKeylineTone.Danger)]
	[InlineData(IslandActivity.Recording, false, false, false, ActivityKeylineTone.Danger)]
	[InlineData(IslandActivity.Download, false, false, false, ActivityKeylineTone.Accent)]
	[InlineData(IslandActivity.Download, false, false, true, ActivityKeylineTone.Warning)]
	[InlineData(IslandActivity.Export, false, false, false, ActivityKeylineTone.Accent)]
	[InlineData(IslandActivity.Agent, false, false, false, ActivityKeylineTone.AgentBrand)]
	public void ResolvesKeylineTone(
		IslandActivity activity,
		bool timerOnBreak,
		bool callMuted,
		bool downloadStalled,
		ActivityKeylineTone expected)
	{
		Assert.Equal(expected, ActivityKeylineRules.Resolve(activity, timerOnBreak, callMuted, downloadStalled));
	}
}
