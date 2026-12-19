using Glimbar.Core.Common;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class SingleInstanceRecoveryPolicyTests
{
	[Theory]
	[InlineData(ExistingInstanceAnswer.Acknowledged, false, false, ExistingInstanceAction.UseExisting)]
	[InlineData(ExistingInstanceAnswer.NoAnswer, true, false, ExistingInstanceAction.ReplaceStale)]
	[InlineData(ExistingInstanceAnswer.NoAnswer, false, true, ExistingInstanceAction.LeaveStarting)]
	[InlineData(ExistingInstanceAnswer.Legacy, true, false, ExistingInstanceAction.UseExisting)]
	[InlineData(ExistingInstanceAnswer.Legacy, false, false, ExistingInstanceAction.ReplaceStale)]
	[InlineData(ExistingInstanceAnswer.None, true, false, ExistingInstanceAction.ReplaceStale)]
	public void ChoosesHowToHandleAnExistingInstance(
		ExistingInstanceAnswer answer,
		bool hasRespondingWindow,
		bool hasYoungProcess,
		ExistingInstanceAction expected)
	{
		Assert.Equal(expected, SingleInstanceRecoveryPolicy.Decide(answer, hasRespondingWindow, hasYoungProcess));
	}
}
