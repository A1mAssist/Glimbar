using static Glimbar.Core.Clipboard.CaptureRecorderState;

namespace Glimbar.Tests;

public sealed class CaptureRecorderStateTests
{
	[Theory]
	[InlineData("not JSON")]
	[InlineData("[]")]
	[InlineData("{\"settings\":null}")]
	[InlineData("{\"settings\":{\"video\":false}}")]
	public void UnavailableSettingsKeepTheDefaultShortcuts(string json)
	{
		var settings = ParseShareSettings(json);
		Assert.False(settings.ReplayWanted);
		Assert.Equal(3, settings.Shortcuts.Count);
		Assert.True(settings.Shortcuts[0].MatchesShortcut(120, false, false, true));
		Assert.True(settings.Shortcuts[1].MatchesShortcut(121, true, false, true));
		Assert.True(settings.Shortcuts[2].MatchesShortcut(90, false, false, true));
	}

	[Fact]
	public void CustomShortcutsRequireTheExactModifiersAndAPrimaryKey()
	{
		var settings = ParseShareSettings("""
			{"settings":{"video":{"irEnabled":true},"shortcuts":{"RecordToggle":[17,65],"OpenIGO":[16,18,91]}}}
			""");
		var shortcut = Assert.Single(settings.Shortcuts);
		Assert.True(shortcut.MatchesShortcut(65, false, true, false));
		Assert.False(shortcut.MatchesShortcut(65, true, true, false));
		Assert.False(shortcut.MatchesShortcut(65, false, false, false));
		var snapshot = new CaptureSnapshot(true, settings, default, false, false, 10);
		Assert.True(IsReplayActiveOrEnabled(snapshot));
		Assert.True(ShouldReportMissingReplayRegistryValue(snapshot, false));
		Assert.False(ShouldReportMissingReplayRegistryValue(snapshot, true));
		Assert.False(HasCaptureActivity(snapshot with { OverlayOn = false }));
	}

	[Fact]
	public void LogStreamsUpdateIndependentlyUntilASessionSnapshotReplacesBoth()
	{
		var log = new CaptureLogState().ApplyLogLine("CaptureControlRecord: cmd(1)")
			.ApplyLogLine("CaptureControlRecord: cmd(3)");
		Assert.Equal(new CaptureLogState(true, true), log);
		Assert.Equal(new CaptureLogState(false, true), log.ApplyLogLine("CaptureControlRecord: cmd(2)"));
		Assert.Equal(new CaptureLogState(true, false), log.ApplyLogLine("active concurrent sessions [MR]"));
		Assert.Equal(default, log.ApplyLogLine("active concurrent sessions []"));
		Assert.Equal(log, log.ApplyLogLine("irrelevant"));
	}

	[Fact]
	public void ShortcutHintEndsAtTheBoundary()
	{
		var snapshot = new CaptureSnapshot(true, ShareSettings.Default, default, false, false, ShortcutHintSeconds);
		Assert.False(HasCaptureActivity(snapshot));
		Assert.Empty(DescribeCaptureActivity(snapshot));
		Assert.True(HasCaptureActivity(snapshot with { SecondsSinceShortcut = ShortcutHintSeconds - 0.001 }));
		Assert.True(HasCaptureActivity(snapshot with { PanelOpen = true }));
	}
}
