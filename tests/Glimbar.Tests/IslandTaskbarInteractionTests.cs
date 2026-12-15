using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Glimbar.App;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using Glimbar.Shell.Taskbar;
using Glimbar.Windowing;

namespace Glimbar.Tests;

public sealed class IslandTaskbarInteractionTests
{
	private static TaskWindow Window(nint handle, string app = "mail", bool active = false, bool minimized = false) =>
		new(handle, app, "Window", active, minimized, false);

	[Theory]
	[InlineData(-1, 0, false)]
	[InlineData(0, 1500, true)]
	[InlineData(100, 1601, false)]
	public void StartAndNumberKeyInput_AcceptsTheDeadlineButNotAnEmptySlot(long queuedAt, long now, bool timely)
	{
		Assert.Equal(timely, IslandController.IsTaskbarInputTimely(queuedAt, now));
	}

	[Fact]
	public void ActivationRetry_WaitsForTwoForegroundSamplesOnlyAfterSeeingStart()
	{
		int samples = 0;
		Assert.False(IslandController.ShouldRetryTaskbarActivation(0, false, 42, ref samples));
		Assert.True(IslandController.ShouldRetryTaskbarActivation(0, true, 99, ref samples));
		Assert.True(IslandController.ShouldRetryTaskbarActivation(1, false, 42, ref samples));
		Assert.True(IslandController.ShouldRetryTaskbarActivation(2, false, 0, ref samples));
		Assert.True(IslandController.ShouldRetryTaskbarActivation(3, false, 42, ref samples));
		Assert.True(IslandController.ShouldRetryTaskbarActivation(4, true, 99, ref samples));
		Assert.True(IslandController.ShouldRetryTaskbarActivation(5, false, 42, ref samples));
		Assert.False(IslandController.ShouldRetryTaskbarActivation(6, false, 43, ref samples));
	}

	[Fact]
	public void ActivationRetry_StopsAtFortyEvenWhenStartStillHasFocus()
	{
		int samples = 0;
		Assert.True(IslandController.ShouldRetryTaskbarActivation(39, true, 99, ref samples));
		Assert.False(IslandController.ShouldRetryTaskbarActivation(40, true, 99, ref samples));
	}

	[Fact]
	public void Activation_OnlyConvertsMinimizeToActivateWhenRequested()
	{
		var single = new TaskbarApp("mail", "Mail", "mail.exe", [Window(1, active: true)], true);
		var multiple = single with { Windows = [Window(2), Window(1, active: true)] };
		Assert.Equal(new TaskbarAppAction(TaskbarAppActionKind.Minimize, 1), IslandController.ResolveTaskbarAppAction(single, false));
		Assert.Equal(new TaskbarAppAction(TaskbarAppActionKind.Activate, 1), IslandController.ResolveTaskbarAppAction(single, true));
		Assert.Equal(new TaskbarAppAction(TaskbarAppActionKind.Activate, 2), IslandController.ResolveTaskbarAppAction(multiple, true));
		Assert.Equal(TaskbarAppActionKind.Launch, IslandController.ResolveTaskbarAppAction(single with { Windows = [] }, true).Kind);
	}

	[Fact]
	public void SharedWindowQuery_ResolvesAliasesInShellOrderAndPrefersTheFirstActiveMatch()
	{
		var controller = Uninitialized<IslandController>();
		var query = Method<Func<string, List<TaskWindow>>>(controller, "GetTaskbarWindowsForApp");
		Assert.Empty(query("mail"));
		var first = Window(1, "alias", minimized: true);
		var active = Window(2, " MAIL ", active: true);
		var otherActive = Window(3, active: true);
		var shell = Uninitialized<TaskbarShellHost>();
		SetByType(shell, ShellState.Empty with { Windows = [Window(4, "notes", true), first, active, otherActive] });
		Set(controller, "_taskbarShellHost", shell);
		TaskbarPin[] pins = [];
		Set(controller, "_settings", new AppSettings { TaskbarPins = pins });
		Set(controller, "_barPins", new IslandController.BarPins(pins, [], new Dictionary<string, string> { ["alias"] = "MAIL" }));

		var matches = query("mail");
		Assert.Equal([first, active, otherActive], matches);
		Assert.Same(active, IslandController.SelectHiddenTaskbarWindow(matches));
		Assert.Same(first, IslandController.SelectHiddenTaskbarWindow([first, Window(5)]));
		Assert.Null(IslandController.SelectHiddenTaskbarWindow([]));
	}

	[Theory]
	[InlineData("", "Artist", null)]
	[InlineData("Song", "", "Song")]
	[InlineData("Song", "Artist", "Song – Artist")]
	[InlineData(" ", "Artist", "  – Artist")]
	public void MediaTooltip_PreservesTitlesAndOnlyAddsAnArtistWhenPresent(string title, string artist, string? expected)
	{
		var media = MediaSnapshot.Empty with { Title = title, Artist = artist };
		Assert.Equal(expected, IslandController.FormatTaskbarMediaTooltip(media));
	}

	[Fact]
	public void MissingMediaHasNoTooltip() => Assert.Null(IslandController.FormatTaskbarMediaTooltip(null));

	private delegate IslandController.BarInputs ReadBarInputs(double now, out bool changed);

	[Fact]
	public void UpdateBarInputs_UncommittedLanguageChangePreservesPublishedSnapshotAndRetriesNextFrame()
	{
		const long english = 0x04090409, pinyin = 0xE00E0804;
		var controller = Uninitialized<IslandController>();
		using var media = new MediaSession();
		Set(controller, "_settings", new AppSettings { TaskbarPins = [], TaskbarInputLanguage = true });
		Set(controller, "_mediaSession", media);
		Set(controller, "_focusTimer", new FocusTimer());
		Set(controller, "_audioOutputService", Uninitialized<AudioOutputService>());
		Set(controller, "_powerStatusMonitor", Uninitialized<PowerStatusMonitor>());
		var read = Method<ReadBarInputs>(controller, "UpdateBarInputs");

		// Sample inside the polling interval so no desktop or IME calls are needed.
		Set(controller, "_keyboardLayoutId", english);
		var published = read(0, out bool initial);
		Assert.True(initial);
		Assert.Null(Field(controller, "_barInputs"));
		Set(controller, "_barInputs", published);
		Set(controller, "_keyboardLayoutId", pinyin);
		var candidate = read(0.01, out bool changed);
		Assert.True(changed);
		Assert.NotSame(published, candidate);
		Assert.Equal(pinyin, candidate.InputKeyboard);
		Assert.Same(published, Field(controller, "_barInputs"));
		Assert.Equal(english, published.InputKeyboard);

		// A failed scene refresh never commits the candidate.
		var retry = read(0.02, out bool changedAgain);
		Assert.True(changedAgain);
		Assert.Equal(candidate with { Minute = retry.Minute }, retry);
		Assert.Same(published, Field(controller, "_barInputs"));
		Assert.Equal(english, published.InputKeyboard);

		Set(controller, "_barInputs", retry);
		var next = read(0.03, out bool afterCommit);
		// Only a wall-clock minute boundary can invalidate the committed snapshot here.
		Assert.Equal(retry.Minute != next.Minute, afterCommit);
		if (!afterCommit) Assert.Same(retry, next);
	}

	[Fact]
	public void BatteryTooltip_LeadsWithRemainingTimeOnlyWhileDischargingWithAnEstimate()
	{
		var status = new QuickStatus(new NetworkSnapshot(NetworkKind.Wifi, 4), 0, true, true, 75, false);
		string summary = $"{GlimbarLocalization.Translate("Wi-Fi")} · {GlimbarLocalization.Translate("Muted")}";
		string battery = $"{GlimbarLocalization.Translate("Battery")} 75%";
		string time = GlimbarLocalization.TranslateFormat("{0} min left", 1);
		Assert.Equal(summary, IslandController.FormatQuickStatusTooltip(status with { HasBattery = false }, 60));
		Assert.Equal($"{battery} · {time} · {summary}", IslandController.FormatQuickStatusTooltip(status, 60));
		Assert.Equal($"{summary} · {battery}", IslandController.FormatQuickStatusTooltip(status, -1));
		Assert.Equal($"{summary} · {battery} · {GlimbarLocalization.Translate("Plugged in")}",
			IslandController.FormatQuickStatusTooltip(status with { PluggedIn = true }, 60));
		Assert.Equal($"{summary} · {battery} · {GlimbarLocalization.Translate("Charging")}",
			IslandController.FormatQuickStatusTooltip(status with { Charging = true, PluggedIn = true }, 60));
	}

	[Fact]
	public void UpdateBarInputs_TracksWhetherTheInputRegionIsInformative()
	{
		const long english = 0x04090409;
		var controller = Uninitialized<IslandController>();
		using var media = new MediaSession();
		Set(controller, "_settings", new AppSettings { TaskbarPins = [], TaskbarInputLanguage = true });
		Set(controller, "_mediaSession", media);
		Set(controller, "_focusTimer", new FocusTimer());
		Set(controller, "_audioOutputService", Uninitialized<AudioOutputService>());
		Set(controller, "_powerStatusMonitor", Uninitialized<PowerStatusMonitor>());
		Set(controller, "_keyboardLayoutId", english);
		Set(controller, "_keyboardLayoutCheckedAt", 0.0);
		var read = Method<ReadBarInputs>(controller, "UpdateBarInputs");

		// Stay inside the 0.25 s poll window so the flag comes from the sampled cache.
		Set(controller, "_keyboardShowInputRegion", false);
		var single = read(0.05, out bool initial);
		Assert.True(initial);
		Assert.Equal(english, single.InputKeyboard);
		Assert.False(single.ShowInputRegion);
		Set(controller, "_barInputs", single);

		Set(controller, "_keyboardShowInputRegion", true);
		var multiple = read(0.10, out bool changed);
		Assert.True(changed);
		Assert.True(multiple.ShowInputRegion);
		Set(controller, "_barInputs", multiple);

		// An unchanged visibility flag must reuse the published snapshot.
		Set(controller, "_keyboardShowInputRegion", true);
		var unknown = read(0.15, out bool unknownChanged);
		Assert.True(unknown.ShowInputRegion);
		if (!unknownChanged) Assert.Same(multiple, unknown);
	}

	[Fact]
	public void BuildTaskbarScene_DropsOrKeepsInputRegionWithTheLoadedLayoutCount()
	{
		const long english = 0x04090409;
		var controller = Uninitialized<IslandController>();
		using var media = new MediaSession();
		Set(controller, "_settings", new AppSettings { TaskbarPins = [], TaskbarInputLanguage = true });
		Set(controller, "_mediaSession", media);
		Set(controller, "_focusTimer", new FocusTimer());
		Set(controller, "_audioOutputService", Uninitialized<AudioOutputService>());
		Set(controller, "_powerStatusMonitor", Uninitialized<PowerStatusMonitor>());
		Set(controller, "_secondaryTaskbarOverlays", new List<TaskbarOverlayController>());
		var pins = new IslandController.BarPins([], [], new Dictionary<string, string>());
		var singleInputs = new IslandController.BarInputs("", ShellState.Empty, pins, 500, false, false, 0, null,
			default, default, default, false, inputKeyboard: english, showInputRegion: false);

		var single = controller.BuildTaskbarScene(singleInputs);
		Assert.Equal("ENG", single.Input?.Language);
		Assert.Equal("", single.Input?.Region);
		Set(controller, "_barInputs", singleInputs);
		Set(controller, "_taskbarScene", single);

		var reused = controller.BuildTaskbarScene(singleInputs);
		Assert.Equal("", reused.Input?.Region);

		var multiple = controller.BuildTaskbarScene(singleInputs with { ShowInputRegion = true });
		Assert.NotSame(single, multiple);
		Assert.Equal("ENG", multiple.Input?.Language);
		Assert.Equal("US", multiple.Input?.Region);

		Set(controller, "_barInputs", singleInputs with { ShowInputRegion = true });
		Set(controller, "_taskbarScene", multiple);
		var backToSingle = controller.BuildTaskbarScene(singleInputs);
		Assert.NotSame(multiple, backToSingle);
		Assert.Equal("ENG", backToSingle.Input?.Language);
		Assert.Equal("", backToSingle.Input?.Region);
	}

	private delegate void PreviewTick(double now, float delta, bool flyout, ref bool dirty);

	[Theory]
	[InlineData(false, false, true)]
	[InlineData(true, false, false)]
	[InlineData(false, true, false)]
	public void ClosingPreview_StillAdvancesFadeAndKeepsThumbnailsUntilDisabled(bool flyout, bool menu, bool expectedDirty)
	{
		// Drive the real frame path without creating an overlay or capturing the desktop.
		var controller = Uninitialized<IslandController>();
		var settings = new AppSettings { TaskbarPreviews = true };
		var island = Uninitialized<IslandWindow>();
		island.IsFullscreenOrGame = true;
		var panel = Uninitialized<CardPanelController>();
		panel.ReduceMotion = true;
		SetByType(island, panel);
		var bar = Uninitialized<TaskbarOverlayController>();
		SetByType(bar, new TaskbarArrangement([], 0));
		bar.IsPreviewOpen = true;
		bar.SetPreviewSlotIndex(2);
		var hover = new HysteresisLabel();
		hover.ForceLabel("stale", 10);
		using var preview = new TaskbarPreviewController();
		Set(preview, "_isOpen", true);
		Set(preview, "_isOnScreen", true);
		Set(preview, "_fadeProgress", 1f);
		Set(controller, "_settings", settings);
		Set(controller, "_uptimeStopwatch", new Stopwatch());
		Set(controller, "_islandWindows", new List<IslandWindow> { island });
		Set(controller, "_primaryTaskbarOverlay", bar);
		Set(controller, "_secondaryTaskbarOverlays", new List<TaskbarOverlayController>());
		Set(controller, "_hoverLabel", hover);
		Set(controller, "_taskbarMenuOpen", menu);
		Set(controller, "_taskbarPreviewController", preview);
		Set(controller, "_activePreviewTarget", new IslandController.PreviewTarget("stale", Uninitialized<TaskbarOverlayController>(), "app", default));
		Set(controller, "_previewErrorCount", 2);
		var tick = Method<PreviewTick>(controller, "TickTaskbarPreview");
		bool dirty = false;
		tick(10.1, 0.01f, flyout, ref dirty);

		Assert.Equal(0, Field(controller, "_previewErrorCount"));
		Assert.Equal(expectedDirty, dirty);
		Assert.Null(hover.CurrentLabel);
		Assert.Null(Field(controller, "_activePreviewTarget"));
		Assert.False(bar.IsPreviewOpen);
		Assert.Equal(-1, bar.GetPreviewSlotIndex());
		Assert.True(preview.ReduceMotion);
		Assert.Equal(10.1, Field(preview, "_nowSeconds"));
		Assert.True(preview.IsFading());
		Assert.True(preview.IsOpenOrOnScreen());
		Assert.NotNull(Field(controller, "_taskbarThumbnailCache"));

		settings.TaskbarPreviews = false;
		tick(11, 0.01f, false, ref dirty);
		Assert.Equal(expectedDirty, dirty);
		Assert.False(preview.IsOpenOrOnScreen());
		Assert.Null(Field(controller, "_taskbarThumbnailCache"));
		Assert.Equal(0, Field(controller, "_previewErrorCount"));
	}

	private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
	private static T Uninitialized<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
	private static T Method<T>(IslandController controller, string name) where T : Delegate =>
		typeof(IslandController).GetMethod(name, PrivateInstance)!.CreateDelegate<T>(controller);
	private static object? Field(object target, string name) => target.GetType().GetField(name, PrivateInstance)!.GetValue(target);
	private static void Set(object target, string name, object value) => target.GetType().GetField(name, PrivateInstance)!.SetValue(target, value);
	private static void SetByType<T>(object target, T value) =>
		target.GetType().GetFields(PrivateInstance).Single(field => field.FieldType == typeof(T)).SetValue(target, value);
}
