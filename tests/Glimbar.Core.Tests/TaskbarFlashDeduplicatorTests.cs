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
		var source = new TaskbarFlashSource(0x123, 42);

		Assert.Equal(TaskbarFlashDecision.WaitForToast, dedup.FlashObserved(TaskbarFlashApp.Telegram, @"C:\Telegram\Telegram.exe", 10.0, true, source));
		PendingFlashAlert alert = Assert.Single(dedup.TakePending());
		Assert.Same(source, alert.Source);
		Assert.Equal(TaskbarFlashApp.Telegram, alert.App);
		Assert.Equal(@"C:\Telegram\Telegram.exe", alert.Hint);
		Assert.Empty(dedup.TakePending());
	}

	[Fact]
	public void MatchingEitherOrderBindsTheOriginalWindowButNeverRetargetsAnOlderToast()
	{
		var dedup = new TaskbarFlashDeduplicator();
		var one = new TaskbarFlashSource(10, 42);
		var two = new TaskbarFlashSource(20, 43);
		var first = new TaskbarFlashMatch();
		var next = new TaskbarFlashMatch();
		const TaskbarFlashApp app = TaskbarFlashApp.QQ;
		Assert.Equal(TaskbarFlashDecision.WaitForToast, dedup.FlashObserved(app, "QQ", 10, true, one));
		Assert.True(dedup.ToastObserved(app, 10.1, first));
		Assert.Same(one, first.Source);
		Assert.False(dedup.ToastObserved(app, 20, next));
		Assert.Equal(TaskbarFlashDecision.Ignore, dedup.FlashObserved(app, "QQ", 20.1, true, two));
		Assert.Same(two, next.Source);
		Assert.Same(one, first.Source);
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
	[InlineData("QQ", "", TaskbarFlashApp.QQ)]
	[InlineData(@"shell:AppsFolder\QQ", "", TaskbarFlashApp.QQ)]
	[InlineData("opaque-id", "腾讯QQ", TaskbarFlashApp.QQ)]
	[InlineData(@"{6D809377-6AF0-444B-8957-A3773F02200E}\Tencent\QQNT\QQ.exe", "", TaskbarFlashApp.QQ)]
	[InlineData("Tencent.QQMusic", "QQ音乐", TaskbarFlashApp.None)]
	[InlineData("QQBrowser.exe", "QQ浏览器", TaskbarFlashApp.None)]
	[InlineData("QQ Chat Exporter.exe", "QQ Chat Exporter", TaskbarFlashApp.None)]
	[InlineData("opaque-id", "企业微信", TaskbarFlashApp.WeCom)]
	[InlineData("opaque-id", "飞书", TaskbarFlashApp.Feishu)]
	[InlineData("opaque-id", "钉钉", TaskbarFlashApp.DingTalk)]
	[InlineData("opaque-id", "Notepad", TaskbarFlashApp.None)]
	public void WindowsToastsMapToTheirTaskbarFlashApp(string aumid, string appName, TaskbarFlashApp expected)
	{
		Assert.Equal(expected, TaskbarFlashApps.ClassifyToast(aumid, appName));
	}
}
