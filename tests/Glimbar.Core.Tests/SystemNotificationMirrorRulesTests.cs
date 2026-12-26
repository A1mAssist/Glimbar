using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Notifications;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class SystemNotificationMirrorRulesTests
{
	private static SystemNotificationRecord Toast(uint id, long ticks, string aumid = "App.A", string title = "Title", string body = "Body", string appName = "App") =>
		new(id, ticks, aumid, appName, title, body);

	[Fact]
	public void FirstSnapshotOnlyBuildsBaseline()
	{
		var rules = new SystemNotificationMirrorRules();
		Assert.Empty(rules.Apply([Toast(1, 100), Toast(2, 200)]));
		Assert.True(rules.IsBaselined);
		Assert.Equal(2, rules.TrackedCount);
		Assert.Empty(rules.Apply([Toast(1, 100), Toast(2, 200)]));
	}

	[Fact]
	public void NewToastIsAddedAndSameKeyChangeIsUpdated()
	{
		var rules = new SystemNotificationMirrorRules();
		rules.Apply([Toast(1, 100)]);
		var added = Assert.Single(rules.Apply([Toast(1, 100), Toast(2, 200)]));
		Assert.Equal(SystemNotificationChangeKind.Added, added.Kind);
		Assert.Equal(2u, added.Record.Id);
		var updated = Assert.Single(rules.Apply([Toast(1, 100, body: "Changed"), Toast(2, 200)]));
		Assert.Equal(SystemNotificationChangeKind.Updated, updated.Kind);
		Assert.Equal("Changed", updated.Record.Body);
		Assert.Empty(rules.Apply([Toast(1, 100, body: "Changed"), Toast(2, 200)]));
	}

	[Fact]
	public void MissingToastIsRemovedAndDifferentCreationTimeIsANewIdentity()
	{
		var rules = new SystemNotificationMirrorRules();
		rules.Apply([Toast(1, 100)]);
		var replaced = rules.Apply([Toast(1, 150)]);
		Assert.Equal(2, replaced.Count);
		Assert.Contains(replaced, change => change.Kind == SystemNotificationChangeKind.Removed && change.Record.CreationTimeUtcTicks == 100);
		Assert.Contains(replaced, change => change.Kind == SystemNotificationChangeKind.Added && change.Record.CreationTimeUtcTicks == 150);
		var removed = Assert.Single(rules.Apply([]));
		Assert.Equal(SystemNotificationChangeKind.Removed, removed.Kind);
		Assert.Empty(rules.Apply([]));
	}

	[Fact]
	public void BlockedAppIsNeverDeliveredAndUnblockingDoesNotReplay()
	{
		var rules = new SystemNotificationMirrorRules();
		Assert.Empty(rules.Apply([Toast(1, 100, aumid: "Blocked.App")], ["blocked.app"]));
		var added = Assert.Single(rules.Apply([Toast(1, 100, aumid: "Blocked.App"), Toast(2, 200, aumid: "Other.App")], ["blocked.app"]));
		Assert.Equal(2u, added.Record.Id);
		Assert.Empty(rules.Apply([Toast(1, 100, aumid: "Blocked.App"), Toast(2, 200, aumid: "Other.App")]));
	}

	[Fact]
	public void BlockingAnExistingAppRemovesIt()
	{
		var rules = new SystemNotificationMirrorRules();
		rules.Apply([Toast(1, 100, aumid: "Chat.App"), Toast(2, 200, aumid: "Mail.App")]);
		var removed = Assert.Single(rules.Apply([Toast(1, 100, aumid: "Chat.App"), Toast(2, 200, aumid: "Mail.App")], ["chat.app"]));
		Assert.Equal(SystemNotificationChangeKind.Removed, removed.Kind);
		Assert.Equal("Chat.App", removed.Record.AppUserModelId);
	}

	[Fact]
	public void DismissKeepsTheToastOutUntilWindowsForgetsIt()
	{
		var rules = new SystemNotificationMirrorRules();
		rules.Apply([Toast(1, 100)]);
		Assert.True(rules.Dismiss(Toast(1, 100).SourceKey));
		Assert.Empty(rules.Apply([Toast(1, 100)]));
		Assert.Empty(rules.Apply([]));
	}

	[Fact]
	public void InvalidRecordsAreIgnored()
	{
		var rules = new SystemNotificationMirrorRules();
		Assert.Empty(rules.Apply([new SystemNotificationRecord(1, 100, "", "", "Title", "Body"), new SystemNotificationRecord(2, 100, "App.A", "App", "", "")]));
		Assert.Equal(0, rules.TrackedCount);
	}

	[Fact]
	public void NotificationSourceKeysGroupByApplication()
	{
		string first = NotificationSourceKeys.ForSystem(1, 100, "App.Chat_123!App");
		string second = NotificationSourceKeys.ForSystem(2, 100, "app.chat_123!app");
		Assert.NotEqual(first, second);
		Assert.Equal(NotificationSourceKeys.GroupKey(first, "App.Chat_123!App", "Chat", "Hello"), NotificationSourceKeys.GroupKey(second, "app.chat_123!app", "Chat", "Bye"));
		Assert.Equal("src:flash|wechat", NotificationSourceKeys.GroupKey(NotificationSourceKeys.ForAppAlert("wechat", 7), "", "WeChat", "New message"));
		Assert.Equal("Chat", NotificationSourceKeys.GroupKey("", "", "Chat", "Hi"));
		Assert.Equal("Hi", NotificationSourceKeys.GroupKey("", "", "", "Hi"));
	}

	[Theory]
	[InlineData(false, false, false, false, false, false, true)]
	[InlineData(true, false, false, false, false, false, false)]
	[InlineData(false, true, false, false, false, false, false)]
	[InlineData(false, true, true, false, false, false, true)]
	[InlineData(false, false, false, true, false, false, false)]
	[InlineData(false, false, false, false, true, false, false)]
	[InlineData(false, false, false, false, true, true, true)]
	public void SystemAlertsRespectQuietStates(bool islandHidden, bool focusAssist, bool ownFocusAssist,
		bool sessionLocked, bool fullscreen, bool fullScreenEnabled, bool expected)
	{
		Assert.Equal(expected, NotificationDeliveryPolicy.ShouldShowHud(NotificationSourceKind.System, focusAssist, ownFocusAssist,
			sessionLocked, fullscreen, fullScreenEnabled, islandHidden));
		Assert.Equal(expected, NotificationDeliveryPolicy.ShouldShowHud(NotificationSourceKind.AppAlert, focusAssist, ownFocusAssist,
			sessionLocked, fullscreen, fullScreenEnabled, islandHidden));
	}

	[Theory]
	[InlineData(false, true, false, true, true, false, true)]
	[InlineData(true, false, false, false, false, false, false)]
	public void InternalNoticesKeepTheirHudUnlessEveryIslandIsHidden(bool islandHidden, bool focusAssist, bool ownFocusAssist,
		bool sessionLocked, bool fullscreen, bool fullScreenEnabled, bool expected)
	{
		Assert.Equal(expected, NotificationDeliveryPolicy.ShouldShowHud(NotificationSourceKind.Internal, focusAssist, ownFocusAssist,
			sessionLocked, fullscreen, fullScreenEnabled, islandHidden));
	}

	[Fact]
	public void SmartScreensRouteOnlyToAFreeIslandAndRespectExplicitFullscreenOptIn()
	{
		NotificationDelivery Route(bool free, bool target, bool allow, bool smart) =>
			NotificationDeliveryPolicy.RouteAlert(false, false, false, false, true, free, target, allow, smart);
		Assert.Equal(NotificationDelivery.Show, Route(true, true, false, true));
		Assert.False(NotificationDeliveryPolicy.UseFullscreenIsland(true, true, true));
		Assert.True(NotificationDeliveryPolicy.UseFullscreenIsland(true, false, true));
		Assert.True(NotificationDeliveryPolicy.UseFullscreenIsland(false, true, true));
		Assert.Equal(NotificationDelivery.MissedInFullscreen, Route(true, true, false, false));
		Assert.Equal(NotificationDelivery.MissedInFullscreen, Route(false, true, false, true));
		Assert.Equal(NotificationDelivery.Show, Route(false, true, true, true));
		Assert.Equal(NotificationDelivery.Silent, Route(false, false, true, true));
	}

	[Theory]
	[InlineData(true, false, false)]
	[InlineData(false, true, false)]
	[InlineData(false, false, true)]
	public void QuietReasonsNeverBecomeMissedFullscreenAlerts(bool muted, bool focusAssist, bool locked)
	{
		foreach (bool free in new[] { true, false })
			Assert.Equal(NotificationDelivery.Silent, NotificationDeliveryPolicy.RouteAlert(muted, focusAssist, false,
				locked, fullscreen: true, hasFreeIsland: free, hasFullscreenTarget: true, allowFullscreen: false, smartScreens: true));
	}

	[Fact]
	public void TaskbarFlashRulesFireOnRisingEdgeWithCooldown()
	{
		var rules = new TaskbarFlashNoticeRules();
		Assert.Equal(new[] { TaskbarFlashApp.WeChat }, rules.Observe([TaskbarFlashApp.WeChat], 0));
		Assert.Empty(rules.Observe([TaskbarFlashApp.WeChat], 1));
		Assert.Empty(rules.Observe([], 2));
		Assert.Empty(rules.Observe([TaskbarFlashApp.WeChat], 3));
		Assert.Empty(rules.Observe([], 10));
		Assert.Equal(new[] { TaskbarFlashApp.WeChat }, rules.Observe([TaskbarFlashApp.WeChat], 11));
		Assert.True(rules.ObserveHook(TaskbarFlashApp.DingTalk, 20));
		Assert.False(rules.ObserveHook(TaskbarFlashApp.DingTalk, 21));
		Assert.True(rules.ObserveHook(TaskbarFlashApp.DingTalk, 29));
	}

	[Theory]
	[InlineData(@"C:\Program Files\Tencent\WeChat\WeChat.exe", TaskbarFlashApp.WeChat)]
	[InlineData("weixin.exe", TaskbarFlashApp.WeChat)]
	[InlineData(@"C:\Program Files\WXWork\WXWork.exe", TaskbarFlashApp.WeCom)]
	[InlineData("Feishu.exe", TaskbarFlashApp.Feishu)]
	[InlineData("Lark.exe", TaskbarFlashApp.Feishu)]
	[InlineData(@"C:\Program Files\DingDing\DingtalkLauncher.exe", TaskbarFlashApp.DingTalk)]
	[InlineData(@"C:\Program Files\WindowsApps\5319275A.WhatsAppDesktop_1.0_x64__8wekyb3d8bbwe\WhatsApp.Root.exe", TaskbarFlashApp.WhatsApp)]
	[InlineData("5319275A.WhatsAppDesktop_2p2nqsd0c76g0!App", TaskbarFlashApp.WhatsApp)]
	[InlineData(@"C:\Program Files\Telegram Desktop\Telegram.exe", TaskbarFlashApp.Telegram)]
	[InlineData(@"C:\Users\me\AppData\Local\Discord\app-1.0\Discord.exe", TaskbarFlashApp.Discord)]
	[InlineData("DiscordCanary.exe", TaskbarFlashApp.Discord)]
	[InlineData("slack.exe", TaskbarFlashApp.Slack)]
	[InlineData("Signal.exe", TaskbarFlashApp.Signal)]
	[InlineData("Messenger.exe", TaskbarFlashApp.Messenger)]
	[InlineData("ms-teams.exe", TaskbarFlashApp.Teams)]
	[InlineData("Teams.exe", TaskbarFlashApp.Teams)]
	[InlineData("LINE.exe", TaskbarFlashApp.Line)]
	[InlineData("Viber.exe", TaskbarFlashApp.Viber)]
	[InlineData("Zalo.exe", TaskbarFlashApp.Zalo)]
	[InlineData("KakaoTalk.exe", TaskbarFlashApp.KakaoTalk)]
	[InlineData("Element.exe", TaskbarFlashApp.Element)]
	[InlineData(@"C:\Windows\notepad.exe", TaskbarFlashApp.None)]
	[InlineData("online.exe", TaskbarFlashApp.None)]
	[InlineData("outline", TaskbarFlashApp.None)]
	[InlineData("", TaskbarFlashApp.None)]
	public void TaskbarFlashAppsClassifyKnownMessengers(string appKey, TaskbarFlashApp expected)
	{
		Assert.Equal(expected, TaskbarFlashApps.Classify(appKey));
	}

	[Fact]
	public void TaskbarFlashAppsExposeRunningProcessNamesForIconLookup()
	{
		Assert.Contains("Weixin", TaskbarFlashApps.ProcessNames(TaskbarFlashApp.WeChat));
		Assert.Contains("WeChat", TaskbarFlashApps.ProcessNames(TaskbarFlashApp.WeChat));
		Assert.Contains("WXWork", TaskbarFlashApps.ProcessNames(TaskbarFlashApp.WeCom));
		Assert.Contains("Feishu", TaskbarFlashApps.ProcessNames(TaskbarFlashApp.Feishu));
		Assert.Contains("DingTalk", TaskbarFlashApps.ProcessNames(TaskbarFlashApp.DingTalk));
		Assert.Contains("WhatsApp.Root", TaskbarFlashApps.ProcessNames(TaskbarFlashApp.WhatsApp));
		Assert.Contains("Telegram", TaskbarFlashApps.ProcessNames(TaskbarFlashApp.Telegram));
		Assert.Contains("Discord", TaskbarFlashApps.ProcessNames(TaskbarFlashApp.Discord));
		Assert.Contains("Slack", TaskbarFlashApps.ProcessNames(TaskbarFlashApp.Slack));
		Assert.Contains("Signal", TaskbarFlashApps.ProcessNames(TaskbarFlashApp.Signal));
		Assert.Contains("ms-teams", TaskbarFlashApps.ProcessNames(TaskbarFlashApp.Teams));
		Assert.Contains("LINE", TaskbarFlashApps.ProcessNames(TaskbarFlashApp.Line));
		Assert.Contains("Element", TaskbarFlashApps.ProcessNames(TaskbarFlashApp.Element));
		Assert.Empty(TaskbarFlashApps.ProcessNames(TaskbarFlashApp.None));
	}

	[Fact]
	public void TaskbarFlashAppsUseTheBlockListAsIs()
	{
		Assert.True(TaskbarFlashApps.IsBlocked(TaskbarFlashApp.WeChat, ["wechat.exe"]));
		Assert.True(TaskbarFlashApps.IsBlocked(TaskbarFlashApp.DingTalk, [@"C:\Program Files\DingDing\DingTalk.exe"]));
		Assert.False(TaskbarFlashApps.IsBlocked(TaskbarFlashApp.Feishu, ["wechat.exe"]));
		Assert.False(TaskbarFlashApps.IsBlocked(TaskbarFlashApp.WeChat, []));
	}

	[Fact]
	public void BlockListEditsAreCaseInsensitiveAndMergedAppsKeepBlockedEntries()
	{
		IReadOnlyList<string> blocked = SystemNotificationApps.SetBlocked([], "App.Chat_123!App", true);
		Assert.Equal(new[] { "App.Chat_123!App" }, blocked);
		blocked = SystemNotificationApps.SetBlocked(blocked, "app.chat_123!app", true);
		Assert.Single(blocked);
		Assert.True(SystemNotificationApps.IsBlocked(blocked, "APP.CHAT_123!APP"));
		var merged = SystemNotificationApps.Merge([new SystemNotificationApp("App.Chat_123!App", "Chat"), new SystemNotificationApp("App.Mail", "")], blocked);
		Assert.Equal(2, merged.Count);
		Assert.Contains(merged, app => app.AppUserModelId == "App.Chat_123!App" && app.DisplayName == "Chat");
		Assert.Contains(merged, app => app.AppUserModelId == "App.Mail" && app.DisplayName == "App.Mail");
		blocked = SystemNotificationApps.SetBlocked(blocked, "APP.chat_123!app", false);
		Assert.Empty(blocked);
		blocked = SystemNotificationApps.SetBlocked(["Orphan.App"], "App.Chat_123!App", true);
		Assert.Equal(new[] { "Orphan.App", "App.Chat_123!App" }, blocked);
	}
}
