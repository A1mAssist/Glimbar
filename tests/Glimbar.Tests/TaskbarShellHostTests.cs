using System.Buffers.Binary;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Shell.Taskbar;

namespace Glimbar.Tests;

public sealed class TaskbarShellHostTests
{
	[Theory]
	[InlineData(1024u, @"C:\Windows\ApplicationFrameHost.exe", true)]
	[InlineData(1023u, @"C:\Windows\ApplicationFrameHost.exe", false)]
	[InlineData(1024u, @"C:\Apps\tray-app.exe", true)]
	[InlineData(1024u, "tray-app", false)]
	[InlineData(49151u, @"C:\Apps\tray-app.exe", true)]
	[InlineData(49152u, @"C:\Apps\tray-app.exe", false)]
	public void CanPersist_RequiresSupportedMessageAndIdentifiableIcon(
		uint callbackMessage,
		string? iconPath,
		bool expected)
	{
		Assert.Equal(expected, TrayClickSettingsPolicy.CanPersist(callbackMessage, iconPath, Guid.Empty));
	}

	[Fact]
	public void CanPersist_AcceptsNonEmptyIconIdWithoutRecognizedPath()
	{
		Assert.True(TrayClickSettingsPolicy.CanPersist(1024, "tray-app", Guid.NewGuid()));
	}

	[Fact]
	public void CollectionRefreshGate_CoalescesEventsWithoutExtendingPendingRefresh()
	{
		var gate = new TaskbarShellRefreshGate();

		Assert.True(gate.TrySchedule());
		Assert.False(gate.TrySchedule());
		Assert.False(gate.TrySchedule());

		gate.Complete();

		Assert.True(gate.TrySchedule());
	}

	[Fact]
	public void IconRetryGate_ThrottlesFailuresButAllowsSourceRecovery()
	{
		var gate = new TaskbarIconRetryGate();
		DateTime failedAt = new(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);
		DateTime retryAt = failedAt.AddSeconds(30);
		gate.RecordFailure("app", null, large: false, retryAt);

		Assert.True(gate.IsBlocked("app", null, large: false, failedAt.AddSeconds(29)));
		Assert.False(gate.IsBlocked("app", null, large: false, retryAt));
		Assert.False(gate.IsBlocked("app", @"C:\Apps\App.exe", large: false, failedAt.AddSeconds(1)));

		gate.RecordFailure("app", @"C:\Apps\App.exe", large: true, DateTime.MaxValue);
		Assert.True(gate.IsBlocked("app", @"C:\Apps\App.exe", large: true, failedAt));
		Assert.False(gate.IsBlocked("app", @"C:\Apps\App.exe", large: false, failedAt));
	}

	[Fact]
	public void IconRetryGate_AlternatingPinAndWindowSourcesKeepIndependentDeadlines()
	{
		var gate = new TaskbarIconRetryGate();
		DateTime now = DateTime.UtcNow;
		gate.RecordFailure("app", "pin.lnk", false, now.AddSeconds(30));
		Assert.False(gate.IsBlocked("app", "app.exe", false, now));
		gate.RecordFailure("app", "app.exe", false, now.AddSeconds(60));
		Assert.True(gate.IsBlocked("app", "PIN.LNK", false, now));
		Assert.True(gate.IsBlocked("app", "app.exe", false, now.AddSeconds(30)));
		Assert.False(gate.IsBlocked("app", "pin.lnk", false, now.AddSeconds(30)));
		gate.Clear("app", false);
		Assert.False(gate.IsBlocked("app", "app.exe", false, now));
	}

	[Fact]
	public void TrayIconVisibilityReader_UsesPromotedStateAndWindowsOrderList()
	{
		const ulong hiddenId = 101;
		const ulong volumeId = 202;
		const ulong networkId = 303;
		byte[] orderList = new byte[sizeof(ulong) * 4 + 3];
		BinaryPrimitives.WriteUInt64LittleEndian(orderList.AsSpan(0), networkId);
		BinaryPrimitives.WriteUInt64LittleEndian(orderList.AsSpan(sizeof(ulong)), hiddenId);
		BinaryPrimitives.WriteUInt64LittleEndian(orderList.AsSpan(sizeof(ulong) * 2), volumeId);
		BinaryPrimitives.WriteUInt64LittleEndian(orderList.AsSpan(sizeof(ulong) * 3), 404);

		Guid networkGuid = Guid.Parse("8c13f7a0-4e1b-48d0-9a30-7ce8b4f3c9a1");
		TrayIconRegistryEntry[] entries =
		[
			new(hiddenId, @"C:\Apps\Hidden.exe", null, 9, false),
			new(volumeId, @"C:\Apps\Volume.exe", null, 7, true),
			new(networkId, @"C:\Apps\Network.exe", networkGuid.ToString("D"), 4, true),
			new(505, @"C:\Apps\New.exe", null, 3, true)
		];

		TrayIconVisibilitySnapshot snapshot = TrayIconVisibilityReader.ParseNotifyIconSettings(orderList, entries);
		string networkKey = "id:" + networkGuid.ToString("D");
		string hiddenKey = "file:hidden.exe|9";
		string volumeKey = "file:volume.exe|7";
		string newKey = "file:new.exe|3";

		Assert.Contains(networkKey, snapshot.VisibleKeys);
		Assert.Contains(volumeKey, snapshot.VisibleKeys);
		Assert.Contains(newKey, snapshot.VisibleKeys);
		Assert.DoesNotContain(hiddenKey, snapshot.VisibleKeys);
		Assert.Equal(0, snapshot.OrderByKey[networkKey]);
		Assert.Equal(1, snapshot.OrderByKey[hiddenKey]);
		Assert.Equal(2, snapshot.OrderByKey[volumeKey]);

		string[] shellEnumeration = [volumeKey, hiddenKey, newKey, networkKey];
		IReadOnlyList<string> sorted = TrayIconVisibilityReader.SortByWindowsOrder(shellEnumeration,
			snapshot.OrderByKey, static key => key);
		Assert.Equal([networkKey, hiddenKey, volumeKey, newKey], sorted);
	}

	[Fact]
	public void ReplaceIconEntry_ReplacesKeysIgnoringCaseAndPreservesOtherEntries()
	{
		var existing = new Dictionary<string, TrayClick>
		{
			["{FIRST}"] = new TrayClick(1024, 1),
			["OtherApp.exe"] = new TrayClick(1025, 2)
		};

		List<KeyValuePair<string, TrayClick>> updated = TrayClickSettingsPolicy.ReplaceIconEntry(
			existing,
			"{first}",
			new TrayClick(1026, 3));

		Assert.Equal(2, updated.Count);
		Assert.Equal(new KeyValuePair<string, TrayClick>("OtherApp.exe", new TrayClick(1025, 2)), updated[0]);
		Assert.Equal(new KeyValuePair<string, TrayClick>("{first}", new TrayClick(1026, 3)), updated[1]);
	}

	[Fact]
	public void TrayIconCache_SerializesAndParsesClickSettings()
	{
		var settings = new List<KeyValuePair<string, TrayClick>>
		{
			KeyValuePair.Create("App.exe", new TrayClick(1024, 4)),
			KeyValuePair.Create("{12345678-1234-1234-1234-123456789ABC}", new TrayClick(49151, 2))
		};

		IReadOnlyList<string> lines = TrayIconCache.SerializeClickSettings(settings);
		Dictionary<string, TrayClick> restored = TrayIconCache.ParseClickSettings(lines);

		Assert.Equal(settings.Count, restored.Count);
		Assert.Equal(new TrayClick(1024, 4), restored["app.exe"]);
		Assert.Equal(new TrayClick(49151, 2), restored["{12345678-1234-1234-1234-123456789ABC}"]);
	}

	[Fact]
	public void TrayIconCache_SetItemsKeepsOnlyTheMostRecentHundredEntries()
	{
		List<KeyValuePair<string, TrayClick>> settings = Enumerable.Range(0, 101)
			.Select(index => KeyValuePair.Create($"App{index}.exe", new TrayClick((uint)(1024 + index), 1)))
			.ToList();

		IReadOnlyList<string> lines = TrayIconCache.SerializeClickSettings(settings);

		Assert.Equal(100, lines.Count);
		Assert.DoesNotContain(lines, line => line.StartsWith("App0.exe|", StringComparison.Ordinal));
		Assert.StartsWith("App1.exe|", lines[0], StringComparison.Ordinal);
		Assert.EndsWith("App100.exe|1124|1", lines[^1], StringComparison.Ordinal);
	}
}
