using System.Diagnostics;
using System.IO;
using System.Reflection;
using Glimbar.App;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Runtime;
using Glimbar.Core.Notifications;
using Glimbar.Platform.Windows;
using Xunit;

namespace Glimbar.Tests;

public sealed class NotificationHistoryIntegrationTests
{
	[Fact]
	public async Task WindowsOriginalIsOnlyDeletedAfterItsEncryptedCopyIsReadable()
	{
		using var fixture = new Fixture();
		await fixture.Start();
		await fixture.Deliver();
		fixture.BeforeRemove = record => Assert.Equal(record, Assert.Single(new TakeoverNotificationHistoryStore(fixture.HistoryPath).Load()));
		fixture.Retain();
		await fixture.Until(() => fixture.Removed.Count == 1);
		Assert.Equal(fixture.Record, Assert.Single(fixture.History.Snapshot));
		Assert.Equal(fixture.Record, Assert.Single(fixture.Notices.CenterEntries).Toast);
		fixture.Settings.Current.WindowsNotificationMirror = false;
		fixture.Notices.ProcessHudQueue();
		Assert.Equal(fixture.Record, Assert.Single(fixture.Notices.CenterEntries).Toast);
		Assert.False(fixture.Notices.ManagesDoNotDisturb);
	}

	[Fact]
	public async Task RestartRestoresHistoryWithoutReplayingItAndClearingCannotResurrectIt()
	{
		using var fixture = new Fixture();
		Assert.True(await fixture.History.UpsertAsync(fixture.Record));
		var clock = new Stopwatch();
		using var settings = new RuntimeSettingsStore(new AppSettings { CustomTaskbar = true, MacMenuBar = true, NotificationsPanel = true,
			WindowsNotificationMirror = false, WindowsNotificationEvents = false, TaskbarFlashAlerts = false }, () => throw new InvalidOperationException());
		using var hud = new HudCoordinator(settings, clock, _ => { });
		var feed = new SystemNotificationFeed(_ => Task.FromResult(new SystemNotificationRead(SystemNotificationAccessStatus.Allowed, [])),
			remove: _ => Task.FromResult(true));
		var history = new TakeoverNotificationHistoryStore(fixture.HistoryPath);
		using var notices = new NotificationCoordinator(settings, clock, 1, 2, [], hud, feed, history);
		await Until(() => { notices.ProcessHudQueue(); return notices.CenterEntries.Count == 1; });
		Assert.Empty(notices.Queue.Snapshot);
		Assert.False(hud.HasPending(Glimbar.Scene.HudKind.Notification));
		Assert.True(await notices.DismissWindowsNotificationsAsync([fixture.Record]));
		await Until(() => { notices.ProcessHudQueue(); return notices.CenterEntries.Count == 0; });
		Assert.Empty(new TakeoverNotificationHistoryStore(fixture.HistoryPath).Load());
	}

	[Fact]
	public async Task ClearingWhileASaveIsPendingDoesNotRestoreTheRecordOrDeleteWindowsTwice()
	{
		using var fixture = new Fixture();
		await fixture.Start();
		await fixture.Deliver();
		fixture.Retain();
		Assert.True(await fixture.Notices.DismissWindowsNotificationsAsync([fixture.Record]));
		await fixture.History.FlushAsync();
		await fixture.Until(() => fixture.Notices.CenterEntries.Count == 0);
		Assert.Single(fixture.Removed);
		Assert.Empty(new TakeoverNotificationHistoryStore(fixture.HistoryPath).Load());
	}

	[Fact]
	public async Task FailedPersistenceLeavesTheWindowsOriginalUntouched()
	{
		using var fixture = new Fixture(corruptHistory: true);
		await fixture.Start();
		await fixture.Deliver();
		fixture.Retain();
		await fixture.History.FlushAsync();
		fixture.Notices.ProcessHudQueue();
		Assert.Empty(fixture.Removed);
		Assert.Equal(fixture.Record, Assert.Single(fixture.Records));
		Assert.Equal("corrupt", File.ReadAllText(fixture.HistoryPath));
	}

	private static async Task Until(Func<bool> condition)
	{
		using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
		while (!condition()) await Task.Delay(5, timeout.Token);
	}

	private sealed class Fixture : IDisposable
	{
		private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("Glimbar.NotificationIntegration-");
		private readonly HudCoordinator _hud;
		internal string HistoryPath => Path.Combine(_directory.FullName, "history.dat");
		internal TakeoverNotificationHistoryStore History { get; }
		internal RuntimeSettingsStore Settings { get; }
		internal NotificationCoordinator Notices { get; }
		internal SystemNotificationRecord Record { get; } = new(1, DateTimeOffset.UtcNow.AddMinutes(-1).UtcTicks, "TestMail", "Mail", "Title", "Private body");
		internal SystemNotificationRecord[] Records = [];
		internal readonly List<SystemNotificationRecord> Removed = [];
		internal Action<SystemNotificationRecord>? BeforeRemove;
		internal Fixture(bool corruptHistory = false)
		{
			if (corruptHistory) File.WriteAllText(HistoryPath, "corrupt");
			History = new(HistoryPath);
			var clock = new Stopwatch();
			Settings = new(new AppSettings { CustomTaskbar = true, MacMenuBar = true, NotificationsPanel = true, AgentsEnabled = false,
				WindowsNotificationMirror = true, WindowsNotificationTakeover = true, WindowsNotificationEvents = false, TaskbarFlashAlerts = false },
				() => throw new InvalidOperationException());
			_hud = new(Settings, clock, _ => { });
			var feed = new SystemNotificationFeed(_ => Task.FromResult(new SystemNotificationRead(SystemNotificationAccessStatus.Allowed, Records)),
				remove: record =>
				{
					BeforeRemove?.Invoke(record);
					Removed.Add(record);
					Records = [.. Records.Where(current => current != record)];
					return Task.FromResult(true);
				});
			string profile = "off";
			var session = new NotificationTakeoverSession(() => profile, value => { profile = value; return true; }, "on", Path.Combine(_directory.FullName, "session.json"));
			Notices = new(Settings, clock, 1, 2, [], _hud, feed, History, session);
		}
		internal Task Until(Func<bool> condition) => NotificationHistoryIntegrationTests.Until(() => { Notices.ProcessHudQueue(); return condition(); });
		internal Task Start() => Until(() => Notices.WindowsNotificationAccessStatus == SystemNotificationAccessStatus.Allowed);
		internal async Task Deliver()
		{
			Records = [Record];
			Notices.RequestWindowsNotificationPoll(force: true);
			await Until(() => Notices.Queue.Snapshot.Count == 1);
		}
		// Simulate acceptance by the island without creating windows or changing real Focus assist.
		internal void Retain() => typeof(NotificationCoordinator).GetMethod("RetainAfterTakeoverRemoval", BindingFlags.Instance | BindingFlags.NonPublic)!
			.Invoke(Notices, [Record.SourceKey, Record]);
		public void Dispose()
		{
			Notices.Dispose();
			_hud.Dispose();
			Settings.Dispose();
			_directory.Delete(recursive: true);
		}
	}
}
