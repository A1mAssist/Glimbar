using Glimbar.Core.Notifications;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class TaskbarFlashDeduplicatorTests
{
	[Fact]
	public void AMatchingWindowsToastCancelsThePendingFlash()
	{
		var dedup = new TaskbarFlashDeduplicator();

		Assert.Equal(TaskbarFlashDecision.WaitForToast, dedup.FlashObserved(TaskbarFlashApp.Slack, "slack.exe", 10.0, toastMirrorActive: true));
		Assert.True(dedup.ToastObserved(TaskbarFlashApp.Slack, 10.1));
		Assert.Empty(dedup.TakePending());
	}

	[Fact]
	public void APendingFlashIsPublishedWhenTheFreshToastReadFindsNothing()
	{
		var dedup = new TaskbarFlashDeduplicator();

		Assert.Equal(TaskbarFlashDecision.WaitForToast, dedup.FlashObserved(TaskbarFlashApp.Telegram, @"C:\Telegram\Telegram.exe", 10.0, toastMirrorActive: true));
		PendingFlashAlert alert = Assert.Single(dedup.TakePending());
		Assert.Equal(TaskbarFlashApp.Telegram, alert.App);
		Assert.Equal(@"C:\Telegram\Telegram.exe", alert.Hint);
		Assert.Empty(dedup.TakePending());
	}

	[Fact]
	public void AWindowsToastFirstSuppressesTheFollowingFlash()
	{
		var dedup = new TaskbarFlashDeduplicator();

		Assert.False(dedup.ToastObserved(TaskbarFlashApp.Discord, 5.0));
		Assert.Equal(TaskbarFlashDecision.Ignore, dedup.FlashObserved(TaskbarFlashApp.Discord, "Discord.exe", 6.0, toastMirrorActive: true));
		Assert.Empty(dedup.TakePending());
		Assert.Equal(TaskbarFlashDecision.WaitForToast, dedup.FlashObserved(TaskbarFlashApp.Discord, "Discord.exe", 8.1, toastMirrorActive: true));
	}

	[Fact]
	public void AToastFromAnotherAppDoesNotSuppressTheFlash()
	{
		var dedup = new TaskbarFlashDeduplicator();

		Assert.Equal(TaskbarFlashDecision.WaitForToast, dedup.FlashObserved(TaskbarFlashApp.WhatsApp, "WhatsApp.exe", 10.0, toastMirrorActive: true));
		Assert.False(dedup.ToastObserved(TaskbarFlashApp.Telegram, 10.1));
		Assert.Equal(TaskbarFlashApp.WhatsApp, Assert.Single(dedup.TakePending()).App);
	}

	[Fact]
	public void FlashAlertsPublishImmediatelyWithoutWindowsToastMirroring()
	{
		var dedup = new TaskbarFlashDeduplicator();

		Assert.Equal(TaskbarFlashDecision.PublishNow, dedup.FlashObserved(TaskbarFlashApp.Messenger, "Messenger.exe", 10.0, toastMirrorActive: false));
		Assert.Empty(dedup.TakePending());
	}

	[Fact]
	public void ClearingPendingDropsHeldAlerts()
	{
		var dedup = new TaskbarFlashDeduplicator();

		dedup.FlashObserved(TaskbarFlashApp.Teams, "ms-teams.exe", 10.0, toastMirrorActive: true);
		dedup.ClearPending();
		Assert.Empty(dedup.TakePending());
	}

	[Fact]
	public void StuckToastReadsFallBackAfterTheMaximumWait()
	{
		var dedup = new TaskbarFlashDeduplicator();

		dedup.FlashObserved(TaskbarFlashApp.Line, "LINE.exe", 10.0, toastMirrorActive: true);
		Assert.Empty(dedup.TakeExpired(15.9, 6.0));
		Assert.Equal(TaskbarFlashApp.Line, Assert.Single(dedup.TakeExpired(16.0, 6.0)).App);
	}

	[Fact]
	public void ResetForgetsRecentToastsAndPendingAlerts()
	{
		var dedup = new TaskbarFlashDeduplicator();

		dedup.ToastObserved(TaskbarFlashApp.Viber, 5.0);
		dedup.FlashObserved(TaskbarFlashApp.Zalo, "Zalo.exe", 6.0, toastMirrorActive: true);
		dedup.Reset();
		Assert.Empty(dedup.TakePending());
		Assert.Equal(TaskbarFlashDecision.WaitForToast, dedup.FlashObserved(TaskbarFlashApp.Viber, "Viber.exe", 6.0, toastMirrorActive: true));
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
