using System.Diagnostics;
using Glimbar.App;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Runtime;
using Glimbar.Core.Notifications;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class NotificationFeedTests
{
	[Fact]
	public void UnchangedFramesSkipAgentFilteringButSettingsAndNewVersionsStillApply()
	{
		var clock = new Stopwatch();
		using var store = new RuntimeSettingsStore(new AppSettings { AgentsEnabled = false }, () => throw new InvalidOperationException());
		using var hud = new HudCoordinator(store, clock, _ => { });
		using var notifications = new NotificationCoordinator(store, clock, 1, 2, [], hud);
		SystemNotificationRecord[] records = [new(1, 10, "OpenAI.Codex_test!App", "Codex", "Done", "Task"),
			new(2, 20, "Mail", "Mail", "Message", "Body")];
		int changes = 0;
		notifications.WindowsNotificationsChanged += () => changes++;
		notifications.ApplyWindowsFeed(records, 1, mirror: true);
		Assert.Equal(2, notifications.WindowsNotificationCount);
		notifications.ApplyWindowsFeed(records, 1, mirror: true);
		long before = GC.GetAllocatedBytesForCurrentThread();
		for (int i = 0; i < 32; i++) notifications.ApplyWindowsFeed(records, 1, mirror: true);
		long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
		Assert.Equal(0, allocated);
		Assert.Equal(1, changes);
		store.Current.WindowsNotificationBlockedApps = ["mail"];
		notifications.ApplyWindowsFeed(records, 1, mirror: true);
		Assert.Equal(records[0], Assert.Single(notifications.WindowsNotificationRecords));
		notifications.ApplyWindowsFeed([], 2, mirror: true);
		Assert.Empty(notifications.WindowsNotificationRecords);
		Assert.Equal(3, changes);
	}
}
