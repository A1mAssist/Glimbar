using Glimbar.Core.Updates;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class UpdateExitRulesTests
{
	[Fact]
	public void AppliesDownloadedUpdateWhenQuittingFromTray() =>
		Assert.True(UpdateExitRules.ShouldApplyOnExit(false, true, true, false, "Quit from the tray menu", false));

	[Theory]
	[InlineData(true, true, true, false, "Quit from the tray menu", false)]
	[InlineData(false, false, true, false, "Quit from the tray menu", false)]
	[InlineData(false, true, false, false, "Quit from the tray menu", false)]
	[InlineData(false, true, true, true, "Quit from the tray menu", false)]
	[InlineData(false, true, true, false, "", false)]
	[InlineData(false, true, true, false, null, false)]
	[InlineData(false, true, true, false, "restarting from the tray menu", false)]
	[InlineData(false, true, true, false, "it started itself again to bring the island back (island rescue)", false)]
	[InlineData(false, true, true, false, "installing an update", false)]
	[InlineData(false, true, true, false, "installing an update from the tray menu", false)]
	[InlineData(false, true, true, false, "Windows' quit message reached the loop", true)]
	public void SkipsExitApplyWhenIneligible(bool demoMode, bool autoUpdate, bool managedCopy, bool hasPendingApply,
		string? shutdownReason, bool sessionEnding) =>
		Assert.False(UpdateExitRules.ShouldApplyOnExit(demoMode, autoUpdate, managedCopy, hasPendingApply, shutdownReason, sessionEnding));
}
