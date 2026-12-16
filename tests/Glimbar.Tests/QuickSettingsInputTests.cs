using Glimbar.App;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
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

	[Theory]
	[InlineData(QuickPart.Network, "ms-settings:network-status")]
	[InlineData(QuickPart.Volume, "ms-settings:apps-volume")]
	[InlineData(QuickPart.Battery, "ms-settings:powersleep")]
	public void ContextMenuFallback_OpensTheSameSettingsPageAsWindows(QuickPart part, string expected)
	{
		Assert.Equal(expected, QuickPartLayout.GetContextMenuUri(part));
	}

	[Theory]
	[InlineData(QuickPart.Network, "Network & internet settings", "Diagnose network problems")]
	[InlineData(QuickPart.Volume, "Open volume mixer", "Sound settings")]
	[InlineData(QuickPart.Battery, "Power & battery settings", null)]
	public void QuickSettingsRightClickBuildsTheWindowsContextMenu(QuickPart part, string primary, string? secondary)
	{
		var items = IslandController.BuildQuickSettingsContextMenuItems(part);

		var labels = items.Where(item => !item.IsSeparator).Select(item => item.Text).ToArray();
		string[] expected = secondary == null
			? new[] { primary }
			: new[] { primary, secondary };
		Assert.Equal(expected, labels);
		if (part == QuickPart.Network)
			Assert.Single(items, item => item.IsSeparator);
	}

	[Theory]
	[InlineData(TaskbarSlotKind.Quick, true)]
	[InlineData(TaskbarSlotKind.Input, true)]
	[InlineData(TaskbarSlotKind.Clock, false)]
	[InlineData(TaskbarSlotKind.Tray, false)]
	[InlineData(TaskbarSlotKind.App, false)]
	public void RightClickStaysWithTheIconOwnersForQuickSettingsAndInput(TaskbarSlotKind kind, bool expected)
	{
		Assert.Equal(expected, IslandController.SlotUsesNativeRightClick(kind));
	}
}
