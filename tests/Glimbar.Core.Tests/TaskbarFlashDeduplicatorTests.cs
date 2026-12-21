using Glimbar.Core.Notifications;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class TaskbarFlashDeduplicatorTests
{
	[Fact]
	public void ATaskbarFlashWaitsForAPendingWindowsToast()
	{
		var dedup = new TaskbarFlashDeduplicator();

		Assert.Equal(TaskbarFlashDecision.WaitForToast, dedup.FlashObserved(TaskbarFlashApp.Slack, "slack.exe", 10.0, toastMirrorActive: true));
		Assert.Empty(dedup.TakeDue(12.9));
		Assert.True(dedup.ToastObserved(TaskbarFlashApp.Slack, 11.0));
		Assert.Empty(dedup.TakeDue(20.0));
	}

	[Fact]
	public void AWaitedFlashIsPublishedWhenNoToastArrives()
	{
		var dedup = new TaskbarFlashDeduplicator();

		Assert.Equal(TaskbarFlashDecision.WaitForToast, dedup.FlashObserved(TaskbarFlashApp.Telegram, @"C:\Telegram\Telegram.exe", 10.0, toastMirrorActive: true));
		Assert.Empty(dedup.TakeDue(12.99));
		PendingFlashAlert alert = Assert.Single(dedup.TakeDue(13.0));
		Assert.Equal(TaskbarFlashApp.Telegram, alert.App);
		Assert.Equal(@"C:\Telegram\Telegram.exe", alert.Hint);
		Assert.Empty(dedup.TakeDue(20.0));
	}

	[Fact]
	public void AWindowsToastFirstSuppressesTheFollowingFlash()
	{
		var dedup = new TaskbarFlashDeduplicator();

		Assert.False(dedup.ToastObserved(TaskbarFlashApp.Discord, 5.0));
		Assert.Equal(TaskbarFlashDecision.Ignore, dedup.FlashObserved(TaskbarFlashApp.Discord, "Discord.exe", 6.0, toastMirrorActive: true));
		Assert.Empty(dedup.TakeDue(20.0));
		Assert.Equal(TaskbarFlashDecision.WaitForToast, dedup.FlashObserved(TaskbarFlashApp.Discord, "Discord.exe", 8.1, toastMirrorActive: true));
	}

	[Fact]
	public void AToastFromAnotherAppDoesNotSuppressTheFlash()
	{
		var dedup = new TaskbarFlashDeduplicator();

		Assert.Equal(TaskbarFlashDecision.WaitForToast, dedup.FlashObserved(TaskbarFlashApp.WhatsApp, "WhatsApp.exe", 10.0, toastMirrorActive: true));
		Assert.False(dedup.ToastObserved(TaskbarFlashApp.Telegram, 11.0));
		Assert.Equal(TaskbarFlashApp.WhatsApp, Assert.Single(dedup.TakeDue(13.0)).App);
	}

	[Fact]
	public void FlashAlertsPublishImmediatelyWithoutWindowsToastMirroring()
	{
		var dedup = new TaskbarFlashDeduplicator();

		Assert.Equal(TaskbarFlashDecision.PublishNow, dedup.FlashObserved(TaskbarFlashApp.Messenger, "Messenger.exe", 10.0, toastMirrorActive: false));
		Assert.Empty(dedup.TakeDue(20.0));
	}

	[Fact]
	public void ClearingPendingDropsHeldAlerts()
	{
		var dedup = new TaskbarFlashDeduplicator();

		dedup.FlashObserved(TaskbarFlashApp.Teams, "ms-teams.exe", 10.0, toastMirrorActive: true);
		dedup.ClearPending();
		Assert.Empty(dedup.TakeDue(20.0));
	}

	[Theory]
	[InlineData("com.slack.Slack", "Slack", TaskbarFlashApp.Slack)]
	[InlineData("MSTeams_8wekyb3d8bbwe!MSTeams", "Microsoft Teams", TaskbarFlashApp.Teams)]
	[InlineData("5319275A.WhatsAppDesktop_abc!App", "WhatsApp", TaskbarFlashApp.WhatsApp)]
	[InlineData("opaque-id", "微信", TaskbarFlashApp.WeChat)]
	[InlineData("opaque-id", "企业微信", TaskbarFlashApp.WeCom)]
	[InlineData("opaque-id", "飞书", TaskbarFlashApp.Feishu)]
	[InlineData("opaque-id", "钉钉", TaskbarFlashApp.DingTalk)]
	[InlineData("opaque-id", "Notepad", TaskbarFlashApp.None)]
	public void WindowsToastsMapToTheirTaskbarFlashApp(string aumid, string appName, TaskbarFlashApp expected)
	{
		Assert.Equal(expected, TaskbarFlashApps.ClassifyToast(aumid, appName));
	}
}
