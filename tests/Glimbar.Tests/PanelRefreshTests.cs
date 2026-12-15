using Glimbar.App;
using Glimbar.Core.Devices;
using Glimbar.Core.Integrations;
using Glimbar.Core.Widgets.Data;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Shell.Taskbar;
using SkiaSharp;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;

namespace Glimbar.Tests;

[Collection(nameof(SettingsWindowTests))]
public sealed class PanelRefreshTests
{
	[Theory]
	[InlineData(false, false, null, true)]
	[InlineData(true, false, null, false)]
	[InlineData(false, true, null, false)]
	[InlineData(false, false, "widgets", false)]
	public void FirstRunRespectsTheRequestedWindow(bool seen, bool settings, string? demo, bool expected) =>
		Assert.Equal(expected, IslandController.ShouldOfferWelcome(seen, settings, demo));

	[Fact]
	public void OptionalFeaturesDoNotClaimSystemShortcutsUntilEnabled()
	{
		var settings = new AppSettings();
		Assert.False(settings.DesktopSnow);
		Assert.False(settings.DeckPanel);
		Assert.False(settings.ChatOverlay);
		Assert.False(settings.ObsEnabled);
		Assert.Empty(settings.SitesWatch);
		Assert.Empty(settings.TickerSymbols);
		var active = IslandController.ActiveHotkeys(settings).Select(binding => binding.Action).ToArray();
		Assert.DoesNotContain(IslandActionCatalog.ObsRecord, active);
		Assert.DoesNotContain(IslandActionCatalog.ChatDrawer, active);
		Assert.Contains(IslandActionCatalog.ScreenRecord, active);
		var stream = settings with { ObsEnabled = true, ChatOverlay = true };
		Assert.DoesNotContain(IslandController.ActiveHotkeys(stream), binding => binding.Action == IslandActionCatalog.ChatDrawer);
		Assert.Equal(settings.Hotkeys, IslandController.ActiveHotkeys(stream with { ChatYouTube = "channel" }));
	}

	[Fact]
	public void PhoneClipboardRequiresActiveSharingAndOptInAndUsesOnlyRecentText()
	{
		var settings = new AppSettings();
		var entries = Enumerable.Range(0, 7).Select(i => new ClipboardEntry($"t{i}", "", DateTimeOffset.UnixEpoch.AddSeconds(i))).ToList();
		entries.Add(new ClipboardEntry("photo", "", DateTimeOffset.Now, imagePath: "cover.png"));
		entries.Add(new ClipboardEntry("file", "", DateTimeOffset.Now, files: ["todo.txt"]));
		Assert.Empty(IslandController.PhoneClipboardSnapshot(settings, true, entries, "text"));
		settings.PhoneShareCopiedText = true;
		Assert.Empty(IslandController.PhoneClipboardSnapshot(settings, false, entries, "text"));
		Assert.Equal(["t6", "t5", "t4", "t3", "t2"], IslandController.PhoneClipboardSnapshot(settings, true, entries, null));
		Assert.Equal(["text"], IslandController.PhoneClipboardSnapshot(settings, true, [], "text"));
		settings.PhoneShare = false;
		Assert.Empty(IslandController.PhoneClipboardSnapshot(settings, true, [], "text"));
	}

	[Fact]
	public void TaskbarReusesOnlyUnchangedAppGroupsAcrossStatusUpdates()
	{
		var pins = new IslandController.BarPins([], [], new Dictionary<string, string>());
		var state = ShellState.Empty with { Windows = [new TaskWindow(42, "One", "Title", true, false, false)] };
		var first = new IslandController.BarInputs("1,", state, pins, 500, true, true, 10, null, default, default, default, false);
		Assert.False(IslandController.CanReuseTaskbarApps(null, first));
		Assert.True(IslandController.CanReuseTaskbarApps(first, first with { Minute = 501, Music = false, Timer = "00:10" }));
		Assert.False(IslandController.CanReuseTaskbarApps(first, first with { WindowScreens = "2," }));
		Assert.False(IslandController.CanReuseTaskbarApps(first, first with { Pins = pins with { } }));
		Assert.False(IslandController.CanReuseTaskbarApps(first, first with { Shell = state with { Windows = [] } }));
		Assert.False(IslandController.CanReuseTaskbarApps(first, first with
		{
			Shell = state with { Running = new Dictionary<string, RunningApp> { ["One"] = new("one", "New title") } }
		}));
	}

	[Fact]
	public void DrawerArtworkOutlivesTheMainFrame()
	{
		using var bitmap = new SKBitmap(60, 28);
		bitmap.Erase(SKColors.Teal);
		using var source = SKImage.FromBitmap(bitmap);
		using var copy = IslandController.CloneImage(source);
		Assert.NotNull(copy);
		source.Dispose();
		using var sampled = SKBitmap.FromImage(copy);
		Assert.Equal(SKColors.Teal, sampled.GetPixel(59, 27));
	}

	[Fact]
	public void FirstLaunchHasNoFalseMediaButRealDisconnectsKeepTheirGracePeriod()
	{
		var presence = new IslandController.MediaPresence();
		Assert.False(presence.Update(false, 0));
		Assert.False(presence.Update(false, 1));
		Assert.True(presence.Update(true, 2));
		Assert.True(presence.Update(false, 3));
		Assert.True(presence.Update(true, 5));
		Assert.True(presence.Update(false, 7));
		Assert.True(presence.Update(false, 9.999));
		Assert.False(presence.Update(false, 10));
		Assert.False(presence.Update(false, 11));
	}

	[Fact]
	public void BatteryRowsReactToDisconnectsPhoneExpirationAndChangingLevels()
	{
		var cache = new IslandController.BatteryDeviceList();
		var now = DateTime.UnixEpoch;
		var phone = new IslandController.DeckPhoneReading("Phone", 70, false, now);
		BluetoothDeviceInfo[] connected = [new("bt", "Mouse", 45, false, BatteryDevice.Mouse)];
		BluetoothDeviceInfo[] controllers = [new("usb", "Controller", 23, false)];
		var first = cache.Resolve(connected, controllers, phone, now);
		Assert.Equal(["bt", "usb", "deck:phone"], first.Select(d => d.Id));
		Assert.Same(first, cache.Resolve(connected, controllers, phone, now.AddMinutes(5)));
		phone.Percent = 12;
		Assert.Equal(12, cache.Resolve(connected, controllers, phone, now)[2].BatteryPercent);
		Assert.Equal(70, first[2].BatteryPercent);
		Assert.Equal(["bt", "usb"], cache.Resolve(connected, controllers, phone, now.AddMinutes(6)).Select(d => d.Id));
		Assert.Same(connected, cache.Resolve(connected, [], null, now));
		Assert.Single(cache.Resolve([], controllers, null, now));
	}

	[Fact]
	public void ChatStatusRefreshesWhenLanguageOrChannelChanges()
	{
		var lines = new IslandController.ChatStatusLines();
		var twitch = new ChatSource(ChatPlatform.Twitch, "demo", ChatStatus.Live);
		var video = ChatSource.CreateOff(ChatPlatform.YouTube);
		var previous = GlimbarLocalization.CurrentLanguage.Code;
		try
		{
			GlimbarLocalization.SetLanguage("en");
			var en = lines.Resolve(twitch, video);
			Assert.Same(en, lines.Resolve(twitch, video));
			Assert.Equal("Twitch: connected", Assert.Single(en));
			GlimbarLocalization.SetLanguage("zh-Hans");
			Assert.Contains("已连接", Assert.Single(lines.Resolve(twitch, video)));
			Assert.Equal(2, lines.Resolve(twitch, video with { Status = ChatStatus.Live }).Count);
			Assert.Empty(lines.Resolve(ChatSource.CreateOff(ChatPlatform.Twitch), video));
		}
		finally { GlimbarLocalization.SetLanguage(previous); }
	}

	[Fact]
	public void UnseenIdsWithSameCountDoNotReuseStaleRows()
	{
		var ids = new HashSet<string> { "A", "B" };
		var previous = IslandController.SnapshotUnseen(ids, []);
		Assert.Same(previous, IslandController.SnapshotUnseen(ids, previous));
		ids.Remove("A");
		ids.Add("C");
		var next = IslandController.SnapshotUnseen(ids, previous);
		Assert.Contains("A", previous);
		Assert.DoesNotContain("A", next);
		Assert.Contains("C", next);
		Assert.Empty(IslandController.SnapshotUnseen([], next));
	}

	[Fact]
	public void TimerKeepsCeilingThroughPauseResumeAndReset()
	{
		var timer = new FocusTimer { FocusSeconds = 61 };
		timer.Start(10);
		var atStart = timer.GetRemainingText(10);
		Assert.Equal("01:01", atStart);
		Assert.Same(atStart, timer.GetRemainingText(10.99));
		Assert.Equal("01:00", timer.GetRemainingText(11));
		timer.Pause(11.5);
		Assert.Equal("01:00", timer.GetRemainingText(22));
		timer.Resume(23);
		Assert.Equal("00:59", timer.GetRemainingText(23.5));
		Assert.Equal("00:00", timer.GetRemainingText(83));
		timer.Reset();
		Assert.Equal(atStart, timer.GetRemainingText(90));
	}
}
