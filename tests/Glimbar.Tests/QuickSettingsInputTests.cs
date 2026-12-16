using Glimbar.App;
using Glimbar.Taskbar;

namespace Glimbar.Tests;

public sealed class QuickSettingsInputTests
{
	[Theory]
	[InlineData(true, TaskbarButton.Left, true)]
	[InlineData(true, TaskbarButton.Right, true)]
	[InlineData(false, TaskbarButton.Left, false)]
	[InlineData(false, TaskbarButton.Right, true)]
	public void RightClickUsesTheIconSpecificWindowsMenuOnEveryBuild(
		bool usesLegacyFlyouts, TaskbarButton button, bool expected)
	{
		Assert.Equal(expected, IslandController.ShouldSendQuickIconClick(usesLegacyFlyouts, button));
	}
}
