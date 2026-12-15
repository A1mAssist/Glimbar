#nullable enable

using Glimbar.App;
using Glimbar.Core.Deck;
using Glimbar.Core.Deck.Protocol;
using Glimbar.Core.Devices;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Platform.Graphics;
using Glimbar.Rendering;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using DeckApp = Glimbar.App.IslandController.DeckApp;
using Router = Glimbar.App.IslandController.DeckCommandRouter;

namespace Glimbar.Tests;

public sealed class IslandControllerDeckTests
{
	private static DeckApp CachedApp(string path, string label, byte[]? icon = null) =>
		new(new DeckAction("old-id", label, "old-group", "old-icon"), path, icon);

	private static IReadOnlyList<DeckApp> FromCache(IReadOnlyList<string> paths, IReadOnlyList<DeckApp> previous) =>
		IslandController.BuildSelectedDeckApps(paths, previous,
			path => throw new InvalidOperationException($"Unexpected shell read for {path}"));

	[Fact]
	public void ExplicitEmptySelectionStaysEmpty()
	{
		Assert.Empty(FromCache([], [CachedApp("old", "Old")]));
	}

	[Fact]
	public void SelectedAppsKeepFirstPathSpellingAndReindexCachedMetadata()
	{
		byte[] artwork = [1, 2, 3];
		DeckApp[] previous = [CachedApp("alpha", "One"), CachedApp("beta", "Two", artwork), CachedApp("BETA", "Duplicate")];
		var apps = FromCache(["", "Beta", "  ", "ALPHA", "beta", "Alpha"], previous);

		Assert.Equal(["Beta", "ALPHA"], apps.Select(app => app.Path));
		Assert.Equal(["Two", "One"], apps.Select(app => app.Action.Label));
		Assert.Equal(["0", "1"], apps.Select(app => app.Action.Icon));
		Assert.Same(artwork, apps[0].Icon);
		Assert.Null(apps[1].Icon);
		Assert.All(apps, app =>
		{
			Assert.Equal(DeckActionKeyMap.GetActions(app.Path), app.Action.Id);
			Assert.Equal("apps", app.Action.Group);
			Assert.False(app.Action.Confirm);
		});
		Assert.Equal("old-icon", previous[1].Action.Icon);
	}

	[Fact]
	public void LimitCountsUniquePathsAndKeepsEqualDisplayNames()
	{
		var previous = Enumerable.Range(0, 50).Select(i => CachedApp($"app-{i}", "Editor")).ToArray();
		var paths = previous.SelectMany(app => new[] { app.Path, app.Path.ToUpperInvariant() }).ToArray();
		var apps = FromCache(paths, previous);

		Assert.Equal(48, apps.Count);
		Assert.Equal("app-47", apps[^1].Path);
		Assert.Equal("47", apps[^1].Action.Icon);
	}

	[Fact]
	public void OnlyNewSelectedPathsNeedShellMetadata()
	{
		var reads = new List<string>();
		var apps = IslandController.BuildSelectedDeckApps(["new", "New", "cached", " ", "second"],
			[CachedApp("CACHED", "Cache")], path =>
			{
				reads.Add(path);
				return (path.ToUpperInvariant(), [7]);
			});

		Assert.Equal(["new", "second"], reads);
		Assert.Equal(["NEW", "Cache", "SECOND"], apps.Select(app => app.Action.Label));
		Assert.Equal(new byte[] { 7 }, apps[0].Icon);
	}

	[Fact]
	public void DefaultAppsPreferSlotsThenSkipTaskbarPathAndPartialLabelDuplicates()
	{
		var reads = new List<string>();
		byte[] icon = [42];
		var apps = IslandController.BuildDefaultDeckApps(
			[("slot", "Code Editor", icon), ("SLOT", "Ignored", null), ("music", "Player", null)],
			[new("slot", "Other"), new("retry", "EDITOR"), new("video", "Media player"),
			 new("retry", "Notes"), new("notes-copy", "notes pro"), new("mail", "Mail")],
			path => { reads.Add(path); return null; });

		Assert.Equal(["slot", "music", "retry", "mail"], apps.Select(app => app.Path));
		Assert.Equal(["Code Editor", "Player", "Notes", "Mail"], apps.Select(app => app.Action.Label));
		Assert.Equal(["retry", "mail"], reads);
		Assert.Same(icon, apps[0].Icon);
		Assert.Equal("3", apps[^1].Action.Icon);
	}

	[Fact]
	public void DefaultSlotsAndTaskbarShareOneCapacityLimit()
	{
		var pins = Enumerable.Range(0, 50).Select(i => new TaskbarPin($"app-{i}", $"Pin {i:D2}")).ToArray();
		var apps = IslandController.BuildDefaultDeckApps([("slot", "Editor", null)], pins, _ => null);
		Assert.Equal(48, apps.Count);
		Assert.Equal("app-46", apps[^1].Path);
	}

	[Fact]
	public void ChoicesRetainCatalogueIdsAndFilterOnlyExactPathOrLabelMatchesIgnoringCase()
	{
		var choices = IslandController.BuildDeckAppChoices(
			[new("Player", "same"), new("EDITOR", "alias"), new("Editor Pro", "pro"), new("Chat", "chat")]);
		var visible = IslandController.AvailableDeckAppChoices([CachedApp("SAME", "Editor")], choices);
		Assert.Equal(["choice:2", "choice:3"], visible.Select(choice => choice.Id));
		Assert.Equal(["Editor Pro", "Chat"], visible.Select(choice => choice.Name));
		Assert.Equal("pro", choices[2].Path);
	}

	[Fact]
	public void FirstEditCopiesDisplayedDefaultsWhileLaterEditsUseTheSavedSelection()
	{
		DeckApp[] displayed = [CachedApp("A", "Alpha"), CachedApp("B", "Beta")];
		var pinned = IslandController.UpdateDeckAppPaths(null, displayed, "C", pinned: true);
		Assert.Equal(["A", "B", "C"], pinned);
		Assert.Equal(["B"], IslandController.UpdateDeckAppPaths(null, displayed, "a", pinned: false));
		Assert.Equal(["C"], IslandController.UpdateDeckAppPaths([], displayed, "C", pinned: true));
		Assert.Equal(["C"], IslandController.UpdateDeckAppPaths(["A", "C", "a"], displayed, "a", pinned: false));
		Assert.Equal(["A", "B"], displayed.Select(app => app.Path));
	}

	[Fact]
	public void SystemCommandsBindToTheExistingHandlersWithoutInvokingThem()
	{
		Assert.Equal<Action>(SystemActionService.ShowDesktop, Router.ResolveSystemCommand("pc:desktop"));
		Assert.Equal<Action>(SystemActionService.LockComputer, Router.ResolveSystemCommand("sys:lock"));
		Assert.Equal<Action>(SystemActionService.SleepComputer, Router.ResolveSystemCommand("sys:sleep"));
		Assert.Equal<Action>(SystemActionService.ScheduleRestart, Router.ResolveSystemCommand("sys:restart"));
		Assert.Equal<Action>(SystemActionService.ScheduleShutdown, Router.ResolveSystemCommand("sys:shutdown"));
		Assert.Null(Router.ResolveSystemCommand("sys:LOCK"));
		Assert.Null(Router.ResolveSystemCommand("sys:shutdown "));
		Assert.Null(Router.ResolveSystemCommand("app:sys:sleep"));
	}

	[Theory]
	[InlineData("media:next", true, "chrome", "player", "media:next")]
	[InlineData("media:prev", true, "vlc", "player", "media:prev")]
	[InlineData("media:play-pause", true, "", "player", "media:play-pause")]
	[InlineData("media:next", true, "appletv", "AppleTV", null)]
	[InlineData("media:prev", false, "vlc", "vlc", null)]
	[InlineData("movie:play", true, "chrome", "CHROME.exe", "media:play-pause")]
	[InlineData("movie:play", true, "chrome", "player", null)]
	[InlineData("movie:play", true, "ApplicationFrameHost", "player", null)]
	[InlineData("movie:play", true, "unknown", "player", "media:play-pause")]
	[InlineData("movie:play", false, "unknown", "unknown", null)]
	public void MediaSelectionKeepsForegroundRulesAndOriginalKeyFallback(string id, bool hasSession,
		string foreground, string appId, string? expected)
	{
		var media = MediaSnapshot.Empty with { HasSession = hasSession, AppId = appId };
		Assert.Equal(expected, Router.ResolveMediaAction(id, media, () => foreground));
		if (expected is null)
		{
			ushort key = id switch { "media:next" => 176, "media:prev" => 177, _ => 32 };
			Assert.Equal(new[] { key }, DeckActionKeyMap.TryGetKeys(id));
		}
	}

	[Fact]
	public void OtherCommandsDoNotReadTheForegroundWindow()
	{
		var ids = DeckActionKeyMap.BuiltInActions.Select(action => action.Id)
			.Except(["media:next", "media:prev", "media:play-pause", "movie:play"])
			.Concat(["MEDIA:NEXT", "app:one", "unknown", ""]);
		foreach (string id in ids)
			Assert.Null(Router.ResolveMediaAction(id, MediaSnapshot.Empty,
				() => throw new InvalidOperationException($"Unexpected foreground lookup for {id}")));
	}

	[Fact]
	public void LicenceDisplayObservesTheExactCutoffAndNonemptyTestOverride()
	{
		var cutoff = DeckPassTokenCodec.FreeAccessEndsAt;
		var before = cutoff.AddTicks(-1);
		Assert.False(IslandController.ShouldShowDeckLicence(before, _ => null));
		Assert.False(IslandController.ShouldShowDeckLicence(before, _ => ""));
		Assert.True(IslandController.ShouldShowDeckLicence(before, key => key == "GLIMBAR_TEST_DECK_LICENCE" ? "0" : null));
		Assert.True(IslandController.ShouldShowDeckLicence(cutoff, _ => throw new InvalidOperationException()));
	}

	[Fact]
	public void StartupPairingCodeAndPendingApprovalKeepThePanelOpen()
	{
		var ready = new DeckPanelState(DeckState.On, [], null, []);
		Assert.False(IslandController.ShouldReleaseDeckPanel(ready with { State = DeckState.Starting }));
		Assert.False(IslandController.ShouldReleaseDeckPanel(ready with { Modules = [[true]] }));
		Assert.False(IslandController.ShouldReleaseDeckPanel(ready with { Pending = new("Phone", "local") }));
		Assert.True(IslandController.ShouldReleaseDeckPanel(ready));
	}

	[Fact]
	public void PhoneRowsKeepPairingOrderAndChangeAtSixSeconds()
	{
		var now = DateTimeOffset.UnixEpoch;
		DeckDevice[] phones = [new("a", "Phone A", "", now, now), new("b", "Phone B", "", now)];
		var initial = IslandController.BuildDeckPhoneRows(phones, null, now);
		Assert.Equal(["a", "b"], initial.Select(row => row.Id));
		Assert.True(initial[0].Live);
		Assert.False(initial[1].Live);
		Assert.Same(initial, IslandController.BuildDeckPhoneRows(phones, initial, now.AddSeconds(6).AddTicks(-1)));
		var expired = IslandController.BuildDeckPhoneRows(phones, initial, now.AddSeconds(6));
		Assert.NotSame(initial, expired);
		Assert.False(expired[0].Live);
		Assert.Single(IslandController.BuildDeckPhoneRows([phones[1]], expired, now));
	}

	[Fact]
	public void PhoneBatteryExpiresAfterFiveMinutesAndDefersToAnExistingPhoneWithBattery()
	{
		var now = DateTime.UnixEpoch;
		var reading = new IslandController.DeckPhoneReading("My phone", 0, true, now.AddMinutes(-5));
		var phone = new BluetoothDeviceInfo("bt", "Phone", null, false, BatteryDevice.Phone);
		var other = new BluetoothDeviceInfo("mouse", "Mouse", 80, false, BatteryDevice.Mouse);
		Assert.Equal(new BluetoothDeviceInfo("deck:phone", "My phone", 0, false, BatteryDevice.Phone, true),
			IslandController.GetDeckPhoneDevice(reading, [phone, other], now));
		Assert.Null(IslandController.GetDeckPhoneDevice(reading, [phone with { BatteryPercent = 0 }], now));
		Assert.Null(IslandController.GetDeckPhoneDevice(reading, [], now.AddTicks(1)));
		Assert.Null(IslandController.GetDeckPhoneDevice(null, [], now));
	}

	[Fact]
	public void MediaStatusRequiresATitleAndOnlySeeksOnAKnownTimeline()
	{
		var now = DateTimeOffset.UnixEpoch;
		var timeline = new LyricMediaTimeline(TimeSpan.FromSeconds(7), TimeSpan.FromSeconds(20), now, true);
		var media = new MediaSnapshot(true, true, "Track", "Artist", "player", timeline, true, false, false, 15);
		Assert.Equal(new DeckMedia("Track", "Artist", true, 0.5, 20, true, 15),
			IslandController.BuildDeckMedia(media, now.AddSeconds(3)));
		Assert.Null(IslandController.BuildDeckMedia(media with { Title = "" }, now));
		Assert.Null(IslandController.BuildDeckMedia(media with { HasSession = false }, now));
		var stream = IslandController.BuildDeckMedia(media with { Timeline = LyricMediaTimeline.Empty }, now);
		Assert.NotNull(stream);
		Assert.False(stream.CanSeek);
		Assert.Equal(0, stream.Position);
	}
}
