using System.Diagnostics;
using Glimbar.App;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Runtime;
using Glimbar.Core.Notifications;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Shell.Taskbar;
using ManagedShell.WindowsTray;
using Xunit;
using ChatTarget = Glimbar.Shell.Taskbar.TaskbarShellHost.ChatTarget;

namespace Glimbar.Rendering.Tests;

public sealed class ChatNotificationTests
{
	[Theory]
	[InlineData("Weixin.exe", "微信", TaskbarFlashApp.WeChat, false)]
	[InlineData("WeChat.exe", "WeChat", TaskbarFlashApp.WeChat, true)]
	[InlineData("QQ", "QQ", TaskbarFlashApp.QQ, true)]
	public void NoticeAndBellKeepTheFlashingWindowThroughDedupAndEdits(string key, string name, TaskbarFlashApp app, bool mirror)
	{
		using var window = new MessageWindow("Test message source", (_, _, _) => { });
		var handle = window.Start();
		Assert.NotEqual(0, handle);
		var clock = new Stopwatch();
		using var store = new RuntimeSettingsStore(new AppSettings { AgentsEnabled = false }, () => throw new InvalidOperationException());
		using var hud = new HudCoordinator(store, clock, _ => { });
		using var notices = new NotificationCoordinator(store, clock, 1, 2, [], hud);
		var clicks = new List<(TaskbarFlashApp App, TaskbarFlashSource? Source)>();
		TaskWindow[] windows = [new(handle, key, "", false, false, true)];
		notices.AttachTaskbar(() => windows, (kind, _, source) => clicks.Add((kind, source)));
		var toast = new SystemNotificationRecord(7, 100, key, name, "Message", "Body");
		if (mirror) notices.ApplyWindowsFeed([], 1, true);
		notices.ObserveWindowFlashes(windows, 0, mirror);
		if (mirror)
		{
			Assert.Empty(notices.Queue.Snapshot);
			notices.ApplyWindowsFeed([toast], 2, true);
			store.Current.WindowsNotificationHideBody = true;
			notices.ApplyWindowsFeed([toast with { Body = "Edited" }], 3, true);
			notices.OpenWindowsNotification(toast);
		}
		var notice = Assert.Single(notices.UpdatePanelNotices());
		Assert.Equal(mirror ? NotificationSourceKind.System : NotificationSourceKind.AppAlert, notice.Item.Source);
		Assert.True(NotificationCoordinator.IsFromForegroundChat(notice.Item, app == TaskbarFlashApp.WeChat ? "weixin" : "qqnt"));
		Assert.False(NotificationCoordinator.IsFromForegroundChat(notice.Item, app == TaskbarFlashApp.WeChat ? "QQ" : "WeChat"));
		NotificationCoordinator.ActivateNotice(notice);
		Assert.Single(notice.Actions!, a => a.Id == "open").Invoke();
		Assert.Equal(mirror ? 3 : 2, clicks.Count);
		Assert.All(clicks, click =>
		{
			Assert.Equal(app, click.App);
			Assert.Equal(new TaskbarFlashSource(handle, (uint)Environment.ProcessId), click.Source);
		});
	}

	[Theory]
	[InlineData("opaque", "微信", "WeChat", true)]
	[InlineData("opaque", "微信", "WeChatAppEx", false)]
	[InlineData("Tencent.QQ", "QQ", "QQMusic", false)]
	[InlineData("com.slack.Slack", "Slack", "slack", true)]
	[InlineData("opaque", "Mail", "QQ", false)]
	[InlineData("QQ", "QQ", "", false)]
	public void OnlyTheSendingChatClientInFrontSilencesAToast(string id, string name, string process, bool quiet)
	{
		var item = new NotificationItem(1, name, id, "QQ", "微信", null) { Source = NotificationSourceKind.System };
		Assert.Equal(quiet, NotificationCoordinator.IsFromForegroundChat(item, process));
		Assert.False(NotificationCoordinator.IsFromForegroundChat(item with { Source = NotificationSourceKind.Internal }, process));
	}

	[Fact]
	public void BaselineBellUsesExistingClientEvenWithoutAFlashOrMirroredEntry()
	{
		var clock = new Stopwatch();
		using var store = new RuntimeSettingsStore(new AppSettings(), () => throw new InvalidOperationException());
		using var hud = new HudCoordinator(store, clock, _ => { });
		using var notices = new NotificationCoordinator(store, clock, 1, 2, [], hud);
		var calls = new List<TaskbarFlashApp>();
		notices.AttachTaskbar(() => null, (app, _, source) => { Assert.Null(source); calls.Add(app); });
		notices.OpenWindowsNotification(new(7, 100, "QQ", "", "Message", ""));
		notices.OpenWindowsNotification(new(8, 110, "opaque", "微信", "Message", ""));
		Assert.Equal([TaskbarFlashApp.QQ, TaskbarFlashApp.WeChat], calls);
	}

	[Fact]
	public void UniqueTrayOwnerBeatsAnotherLoginWindowAndAmbiguityDoesNotPickAnAccount()
	{
		var login = new ChatTarget(1, 42);
		var main = new ChatTarget(2, 43);
		var tray = new ChatTarget(3, 43, Icon: new NotifyIcon(null!, 3));
		var second = new ChatTarget(4, 42, Icon: new NotifyIcon(null!, 4));
		Assert.Equal(tray, TaskbarShellHost.SelectChatTarget([login, tray]));
		Assert.Equal(main, TaskbarShellHost.SelectChatTarget([login, main, tray]));
		Assert.Equal(default, TaskbarShellHost.SelectChatTarget([login, main, tray, second]));
		Assert.Equal(default, TaskbarShellHost.SelectChatTarget([login, main]));
		var flashing = main with { Flashing = true };
		Assert.Equal(flashing, TaskbarShellHost.SelectChatTarget([login, flashing, tray, second]));
		Assert.False(TaskbarShellHost.TryActivateChatTarget(default));
	}

	[Theory]
	[InlineData(0u)]
	[InlineData(4u)]
	public async Task TrayOnlyActivationDeliversOneClickToTheRegisteredOwnerWithoutMovingThePointer(uint version)
	{
		const uint callback = 0x8042;
		var received = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
		int down = 0;
		using var window = new MessageWindow("Test tray owner", (msg, wParam, lParam) =>
		{
			if (msg != callback) return;
			if ((lParam & 0xffff) is 0x0201 or 0x0203) down = (int)(lParam & 0xffff);
			if ((lParam & 0xffff) == 0x0202)
				received.TrySetResult(version == 4 ? (int)(lParam >> 16) : (int)wParam);
		});
		nint handle = window.Start();
		Assert.NotEqual(0, handle);
		var icon = new NotifyIcon(null!, handle) { UID = 57, Version = version };
		var target = new ChatTarget(handle, (uint)Environment.ProcessId, Icon: icon);
		Assert.False(TaskbarShellHost.TryActivateChatTarget(target));
		icon.CallbackMessage = callback;
		Assert.False(TaskbarShellHost.TryActivateChatTarget(target with { ProcessId = target.ProcessId + 1 }));
		Assert.False(TaskbarShellHost.TryActivateChatTarget(target with { Icon = null }));
		Assert.False(received.Task.IsCompleted);
		Assert.True(TaskbarShellHost.TryActivateChatTarget(target));
		Assert.Equal(57, await received.Task.WaitAsync(TimeSpan.FromSeconds(2)));
		Assert.Equal(0x0201, down);
	}

	[Fact]
	public void ChatIdentityUsesTheExecutableNotTheWindowCaptionOrFolderName()
	{
		const string qq = @"C:\Apps\QQNT\QQ.exe";
		Assert.True(TaskbarShellHost.MatchesChatImage(TaskbarFlashApp.QQ, qq, qq.ToLowerInvariant()));
		Assert.False(TaskbarShellHost.MatchesChatImage(TaskbarFlashApp.QQ, qq, @"D:\Other\QQ.exe"));
		Assert.False(TaskbarShellHost.MatchesChatImage(TaskbarFlashApp.WeChat, @"C:\WeChat\helper.exe", ""));
		Assert.True(TaskbarShellHost.MatchesChatImage(TaskbarFlashApp.WeChat, @"C:\Apps\Weixin.exe", ""));
	}
}
