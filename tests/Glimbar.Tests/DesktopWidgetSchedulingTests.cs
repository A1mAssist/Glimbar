using System.IO;
using Glimbar.App;
using Glimbar.Core.Media.Lyrics;
using Glimbar.Core.Widgets;
using Glimbar.Core.Widgets.Data;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class DesktopWidgetSchedulingTests
{
	private static readonly NativeRect Left = new() { Left = -1920, Top = -120, Right = 0, Bottom = 960 };
	private static readonly NativeRect Right = new() { Left = 0, Top = 0, Right = 2560, Bottom = 1440 };
	private static readonly NativeRect Clock = new() { Left = -720, Top = -30, Right = -534, Bottom = 156 };
	private static readonly NativeRect Stats = new() { Left = 250, Top = 300, Right = 490, Bottom = 400 };

	[Fact]
	public void SelectionCache_TracksInPlaceEditsOrderAndSwitchesBackToDefaults()
	{
		var names = new List<string> { "Ping", "Photos", "Ping", "Unknown" };
		var settings = new AppSettings { ChosenWidgets = names };
		var cache = new IslandController.WidgetSelectionCache();
		var first = cache.Resolve(settings);
		Assert.Equal(WidgetTiles.Ping | WidgetTiles.Photos, first.Flags);
		Assert.Same(first.Tiles, cache.Resolve(settings with { ChosenWidgets = [.. names] }).Tiles);
		names[0] = "Website";
		Assert.Equal([WidgetTiles.Website, WidgetTiles.Photos, WidgetTiles.Ping], cache.Resolve(settings).Tiles);
		names.Reverse();
		Assert.Equal([WidgetTiles.Ping, WidgetTiles.Photos, WidgetTiles.Website], cache.Resolve(settings).Tiles);
		Assert.Equal([WidgetTiles.Ping, WidgetTiles.Photos], first.Tiles);
		names.Clear();
		Assert.Equal(WidgetTiles.None, cache.Resolve(settings).Flags);
		settings.ChosenWidgets = null;
		Assert.Equal(WidgetTiles.All, cache.Resolve(settings).Flags);
		settings.ChosenWidgets = ["Date", "Weather", "Stats"];
		Assert.Equal(WidgetTiles.All & ~WidgetTiles.Timer, cache.Resolve(settings).Flags);
	}

	[Fact]
	public void DesktopLayout_DetectsEditsToTheSameObjectsAndTaggedKeys()
	{
		var widgets = new List<DesktopWidget> { new("Text", -700, 10, 100, "A"), new("Text@2", 20, 10, 125, "B") };
		var layout = new IslandController.DesktopWidgetLayout();
		Assert.True(layout.Update(widgets));
		Assert.False(layout.Update(widgets));
		var rendered = new Dictionary<string, double> { ["Text"] = 1, ["Text@2"] = 1 };
		var previous = layout.Items;
		widgets[1].Text = "C";
		Assert.True(layout.Update(widgets));
		Assert.False(layout.InvalidateEdits(previous, rendered));
		Assert.Equal("Text", Assert.Single(rendered).Key);
		Assert.Equal("B", previous[1].Text);
		Assert.Equal("C", layout.Items[1].Text);
		Assert.False(layout.Update(widgets, "Global"));
		widgets[1].Text = null;
		Assert.True(layout.Update(widgets, "Global"));
		Assert.True(layout.Update(widgets, "Edited"));
		Assert.Equal("Edited", layout.Items[1].Text);
		previous = layout.Items;
		widgets[0].Size = 120;
		Assert.True(layout.Update(widgets, "Edited"));
		Assert.False(layout.InvalidateEdits(previous, rendered));
		Assert.Empty(rendered);
		previous = layout.Items;
		widgets[0].X = 200;
		Assert.True(layout.Update(widgets));
		Assert.True(layout.InvalidateEdits(previous, rendered));
		widgets.Reverse();
		Assert.True(layout.Update(widgets));
		Assert.Equal("Text@2", layout.Items[0].Key);
		widgets[0].Tile = "Ping@2";
		Assert.True(layout.Update(widgets));
		Assert.Equal(WidgetTiles.Ping | WidgetTiles.Text, layout.Configured);
		widgets.Clear();
		Assert.True(layout.Update(widgets));
		Assert.Equal(WidgetTiles.None, layout.Configured | layout.Visible);
	}

	[Fact]
	public void DrawerAnchor_SelectsTheDisplayWithMostOverlapOnBothAxes()
	{
		var upper = new NativeRect { Left = 0, Top = -1440, Right = 2560, Bottom = 0 };
		var monitors = new List<MonitorInfo> { new() { Bounds = Right }, new() { Bounds = upper }, new() { Bounds = Left } };
		var anchor = new NativeRect { Left = 800, Top = -1400, Right = 1024, Bottom = -1360 };
		Assert.Equal(upper, DesktopWidgetWindow.GetAnchorMonitor(anchor, monitors).Bounds);
		Assert.Equal(Right, DesktopWidgetWindow.GetAnchorMonitor(anchor with { Top = -2, Bottom = 38 }, monitors).Bounds);
		Assert.Equal(Left, DesktopWidgetWindow.GetAnchorMonitor(Clock, monitors).Bounds);
	}

	[Fact]
	public void PausedSeek_UpdatesBothCoverProgressBarsButLeavesTheStillRecordAlone()
	{
		var timeline = new LyricMediaTimeline(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(100), DateTimeOffset.UnixEpoch, false);
		var media = new MediaSnapshot(true, false, "Song", "Artist", "Player", timeline, true, true, false, 1);
		var first = IslandController.WidgetMusicState.From(media, null);
		using var renderer = new IslandRenderer(new IslandMetrics());
		var panel = new IslandController.PanelFrame(_ => throw new InvalidOperationException("A cover needs no panel data"));
		var pending = new PendingWidgetFrames();
		var layout = new IslandController.DesktopWidgetLayout();
		layout.Update([new("MusicCover", -720, 0), new("MusicCover@2", 250, 0)]);
		var samples = new Dictionary<string, byte>();
		void Draw(double now)
		{
			panel.Begin(now);
			renderer.SetMediaSnapshot(media, null);
			foreach (ref readonly var item in layout.Items)
			{
				float scale = item.X < 0 ? 1 : 1.5f;
				var frame = renderer.RenderWidgetPicture(item.Tile, panel.ForDesktop(item.Tile), DateTimeOffset.UnixEpoch,
					scale, desktop: new DesktopView());
				Assert.NotNull(frame);
				pending.Publish(item.Key, frame);
			}
			pending.Flush((key, picture) =>
			{
				Assert.Equal(key == "MusicCover" ? 196 : 294, picture.Width);
				var rows = MusicRowsLayout.BuildExpanded((float)picture.HeightDip);
				Assert.Equal(IslandHit.PlayPause, picture.HitTest(picture.WidthDip / 2, rows.ButtonsY).Kind);
				Assert.Equal(IslandHit.Next, picture.HitTest(picture.WidthDip / 2 + rows.Gap, rows.ButtonsY).Kind);
				int y = (int)(rows.LineY * picture.Height / picture.HeightDip);
				samples[key] = picture.Pixels[4 * (y * picture.Width + picture.Width / 2)];
				if (Environment.GetEnvironmentVariable("GLIMBAR_TEST_RENDER_DIR") is { Length: > 0 } directory)
				{
					Directory.CreateDirectory(directory);
					using var image = SKImage.FromPixelCopy(new SKImageInfo(picture.Width, picture.Height,
						SKColorType.Bgra8888, SKAlphaType.Premul), picture.Pixels, picture.Width * 4);
					using var data = image.Encode(SKEncodedImageFormat.Png, 100);
					File.WriteAllBytes(Path.Combine(directory, $"cover-{picture.Width}-{media.Timeline.Position.TotalSeconds:F0}.png"), data.ToArray());
				}
			});
		}
		Draw(1);
		var before = new Dictionary<string, byte>(samples);
		media.Timeline = timeline with { Position = TimeSpan.FromSeconds(80) };
		var afterSeek = IslandController.WidgetMusicState.From(media, null);
		Assert.Equal(WidgetTiles.MusicCover, afterSeek.ChangesSince(first));
		Draw(1.05);
		Assert.Equal(2, samples.Count);
		foreach (var (key, value) in samples) Assert.True(value > before[key] + 100);
		media.IsPlaying = true;
		var playing = IslandController.WidgetMusicState.From(media, null);
		Assert.Equal(WidgetTiles.MusicRecord | WidgetTiles.MusicCover, playing.ChangesSince(afterSeek));
		media.Timeline = timeline with { IsPlaying = true, Position = TimeSpan.FromSeconds(81) };
		Assert.Equal(WidgetTiles.None, IslandController.WidgetMusicState.From(media, null).ChangesSince(playing));
	}

	[Fact]
	public void HiddenCopy_RedrawsOnReturnEvenWithTheSameDpiAndAnUnchangedSibling()
	{
		var hidden = new HashSet<string>();
		var scales = new Dictionary<string, float>();
		bool Changed(string key, float? scale) => IslandController.UpdateWidgetDisplay(key, scale, hidden, scales);
		Assert.True(Changed("MusicCover", 1));
		Assert.True(Changed("MusicCover@2", 1.5f));
		Assert.False(Changed("MusicCover@2", 1.5f));
		Assert.True(Changed("MusicCover@2", null));
		Assert.False(Changed("MusicCover@2", null));
		Assert.False(Changed("MusicCover", 1));
		Assert.True(Changed("MusicCover@2", 1.5f));
		Assert.True(Changed("MusicCover@2", 2));
		Assert.Equal(2, scales["MusicCover@2"]);
		Assert.Equal(1, scales["MusicCover"]);
		Assert.Empty(hidden);
	}

	[Fact]
	public void StaticPictures_WaitForInvalidationWhileMotionKeepsItsCadence()
	{
		var schedule = new IslandController.DesktopSchedule(double.PositiveInfinity, 2, false, false);
		Assert.True(schedule.CanWait(300, 2, false, false));
		Assert.False(schedule.CanWait(300, 1, false, false));
		Assert.False(schedule.CanWait(300, 2, true, false));
		Assert.False(schedule.CanWait(300, 2, false, true));
		Assert.True(IslandController.RefreshOnChange(WidgetTiles.Text, true, true));
		Assert.True(IslandController.RefreshOnChange(WidgetTiles.MusicCover, false, false));
		Assert.True(IslandController.RefreshOnChange(WidgetTiles.MusicRecord, false, false));
		Assert.False(IslandController.RefreshOnChange(WidgetTiles.MusicRecord, true, false));
		Assert.False(IslandController.RefreshOnChange(WidgetTiles.MusicCover, false, true));
		Assert.Equal((true, 1.0 / 15), IslandController.PlanWidgetRefresh(WidgetTiles.MusicRecord, true, false, true, true, 0, null));
		Assert.Equal((true, 61.0 / 750), IslandController.PlanWidgetRefresh(WidgetTiles.MusicCover, true, false, false, true, 0, null));
	}

	[Theory]
	[InlineData("date")]
	[InlineData("analog")]
	public void MinuteChange_InvalidatesAllClockCopiesIncludingWhenTimeGoesBack(string style)
	{
		var clock = new IslandController.WidgetClockCache();
		var layout = new IslandController.DesktopWidgetLayout();
		var settings = new AppSettings { ClockStyle = style };
		layout.Update([new("Clock", 1, 0), new("Clock@2", 2, 0), new("Clock@3", 3, 0), new("Text", 4, 0)], clockStyle: settings.ClockStyle);
		var rendered = new Dictionary<string, double> { ["Text"] = 1 };
		void RenderClocks() => rendered["Clock"] = rendered["Clock@2"] = rendered["Clock@3"] = 1;
		var now = new DateTime(2026, 12, 14, 23, 59, 0);
		clock.Update(now, settings, layout.Items, rendered);
		RenderClocks();
		clock.Update(now.AddSeconds(59), settings, layout.Items, rendered);
		Assert.Equal(4, rendered.Count);
		clock.Update(now.AddMinutes(1), settings, layout.Items, rendered);
		Assert.Equal("Text", Assert.Single(rendered).Key);
		RenderClocks();
		clock.Update(now, settings, layout.Items, rendered);
		Assert.Equal("Text", Assert.Single(rendered).Key);
		RenderClocks();
		settings.DayClockColor = "red";
		clock.Update(now, settings, layout.Items, rendered);
		Assert.Equal("Text", Assert.Single(rendered).Key);
	}

	[Fact]
	public void WallpaperRegions_DiscardMovedResizedAndHiddenFramesOnly()
	{
		var old = new Dictionary<string, NativeRect> { ["Todo"] = Clock, ["Todo@2"] = Stats, ["Ping"] = Stats, ["Stats"] = Clock };
		var current = new Dictionary<string, NativeRect>
		{
			["Todo"] = Clock with { Bottom = Clock.Bottom + 30 }, ["Todo@2"] = Stats,
			["Ping"] = Stats with { Left = Stats.Left + 10, Right = Stats.Right + 10 }
		};
		var rendered = old.Keys.ToDictionary(key => key, _ => 1d);
		var fresh = old.Keys.ToHashSet();
		using var surface = SKSurface.Create(new SKImageInfo(8, 8));
		var frames = old.Keys.ToDictionary(key => key, _ => new GlassBackdrop(surface.Snapshot(), default, 0.5f));
		IslandController.InvalidateMovedBackdrops(old, current, frames, fresh, rendered);
		Assert.Equal("Todo@2", Assert.Single(rendered).Key);
		Assert.Equal("Todo@2", Assert.Single(fresh));
		Assert.Equal("Todo@2", Assert.Single(frames).Key);
		frames["Todo@2"].Image.Dispose();
	}

	[Fact]
	public void ServiceDemand_FollowsTheLastVisibleCopyAndKeepsBackgroundTracking()
	{
		var layout = new IslandController.DesktopWidgetLayout();
		layout.Update([new("Ping", -400, 0), new("Ping@2", 50, 0), new("Website", 0, 0), new("PlayTime", 0, 0)]);
		const WidgetTiles selected = WidgetTiles.Photos | WidgetTiles.ScreenTime;
		const WidgetTiles tracking = WidgetTiles.Website | WidgetTiles.ScreenTime | WidgetTiles.PlayTime;
		WidgetTiles Services(bool panel = false, bool calculator = false) =>
			IslandController.WidgetServices(selected, panel, layout.Configured, layout.Visible, calculator);
		layout.UpdateVisibility(new() { ["Ping"] = (0, true), ["Ping@2"] = (0, true) });
		Assert.Equal(tracking | WidgetTiles.Ping, Services());
		layout.UpdateVisibility(new() { ["Ping"] = (1, false), ["Ping@2"] = (1, true) });
		Assert.True(layout.HasBackdropTiles);
		Assert.Equal(tracking | WidgetTiles.Ping, Services());
		layout.UpdateVisibility(new() { ["Ping@2"] = (2, false) });
		Assert.False(layout.HasBackdropTiles);
		Assert.Equal(tracking, Services());
		Assert.Equal(tracking | WidgetTiles.Photos | WidgetTiles.Currency, Services(panel: true, calculator: true));
		layout.UpdateVisibility(new() { ["Ping"] = (3, true) });
		Assert.Equal(tracking | WidgetTiles.Ping, Services());
		layout.Update([]);
		Assert.Equal(WidgetTiles.ScreenTime, Services());
		Assert.Equal(WidgetTiles.None, IslandController.WidgetServices(0, false, 0, 0, false));
	}

	[Fact]
	public void FullscreenSwitch_KeepsTheOtherDisplayRenderingAndResumesBeforeTheOldDeadline()
	{
		using var renderer = new IslandRenderer(new IslandMetrics());
		var pending = new PendingWidgetFrames();
		var timer = new IslandController.WidgetWakeSchedule();
		var last = new Dictionary<WidgetTiles, double>();
		int wakes = 0, draws = 0, submissions = 0;
		var delivered = new List<string>();

		int? Pass(double now, bool timerFired, params NativeRect[] fullscreen)
		{
			if (timerFired)
			{
				timer.Fired();
				wakes++;
			}
			var clock = DateTimeOffset.UnixEpoch.AddSeconds(now);
			double due = double.PositiveInfinity;
			foreach (var (tile, bounds) in new[] { (WidgetTiles.AnalogClock, Clock), (WidgetTiles.Stats, Stats) })
			{
				bool visible = !IslandWindowHost.IsCoveredByFullscreen(bounds, fullscreen);
				var plan = IslandController.PlanWidgetRefresh(tile, visible, false, false, false, now,
					last.TryGetValue(tile, out var previous) ? previous : null);
				due = Math.Min(due, plan.NextAt);
				if (!visible) last.Remove(tile);
				if (!plan.Draw) continue;
				last[tile] = now;
				draws++;
				var picture = tile == WidgetTiles.AnalogClock
					? renderer.RenderAnalogClockPicture(clock, 1, 100, "white")
					: renderer.RenderWidgetPicture(tile, new PanelContent { TimerNow = now, Stats = StatsSnapshot.Empty },
						clock, 1.5f, desktop: new DesktopView());
				Assert.NotNull(picture);
				pending.Publish(tile.ToString(), picture);
				submissions++;
			}
			pending.Flush((key, image) =>
			{
				Assert.True(image.Pixels.Length >= image.Width * image.Height * 4);
				Assert.Contains(image.Pixels, b => b != 0);
				delivered.Add(key);
			});
			return timer.ChangeDelay(due, now);
		}

		Assert.Equal(1000, Pass(0, false, Left));
		Assert.Equal(1000, Pass(1, true, Left));
		Assert.Equal(1000, Pass(1.25, false, Right));
		Assert.Equal(1000, Pass(2.25, true, Right));
		Assert.Equal(Timeout.Infinite, Pass(2.5, false, Left, Right));
		Assert.Null(Pass(2.75, false, Right, Left));
		Assert.Equal((2, 4, 4), (wakes, draws, submissions));
		Assert.Equal(1000, Pass(3, false));
		Assert.Equal((2, 6, 6), (wakes, draws, submissions));
		Assert.Equal(["Stats", "Stats", "AnalogClock", "AnalogClock", "AnalogClock", "Stats"], delivered);
	}

	[Fact]
	public void StraddlingWidget_UsesStackSamplesInsteadOfBeingSuppressedByEitherMonitor()
	{
		var across = new NativeRect { Left = -100, Top = 160, Right = 150, Bottom = 300 };
		Assert.False(IslandWindowHost.IsCoveredByFullscreen(across, [Left]));
		Assert.False(IslandWindowHost.IsCoveredByFullscreen(across, [Right]));
		Assert.True(IslandWindowHost.IsCoveredByFullscreen(across with { Right = 0 }, [Left]));
		Assert.False(WindowStackQuery.IsTopmost(1, [2, 2, 1], (_, _) => false));
		Assert.True(WindowStackQuery.IsTopmost(1, [2, 2, 3], (_, _) => false));
	}

	[Fact]
	public void HiddenRecord_AndPausedPlaybackDoNotOutrunTheStoppedTimer()
	{
		var stopped = IslandController.PlanWidgetRefresh(WidgetTiles.Timer, true, false, true, false, 5, 0);
		var running = IslandController.PlanWidgetRefresh(WidgetTiles.Timer, true, true, true, false, 5, null);
		var hidden = IslandController.PlanWidgetRefresh(WidgetTiles.MusicRecord, false, true, true, true, 5, null);
		var paused = IslandController.PlanWidgetRefresh(WidgetTiles.MusicRecord, true, false, false, false, 5, null);
		Assert.Equal((false, 20d), stopped);
		Assert.Equal((true, 6d), running);
		Assert.Equal((false, double.PositiveInfinity), hidden);
		Assert.Equal((true, 25d), paused);
		Assert.Equal(20, Math.Min(stopped.NextAt, Math.Min(hidden.NextAt, paused.NextAt)));
		Assert.Equal((false, double.PositiveInfinity), IslandController.PlanWidgetRefresh(
			WidgetTiles.MusicRecord, false, false, false, false, 10, 5));
		Assert.Equal((true, 11d), IslandController.PlanWidgetRefresh(WidgetTiles.DayClock, true, false, false, true, 10, null));
	}

	[Fact]
	public void OneShot_RearmsOnAnEarlyWakeAndCancelsWhenPlaybackIsHidden()
	{
		var timer = new IslandController.WidgetWakeSchedule();
		var first = IslandController.PlanWidgetRefresh(WidgetTiles.MusicRecord, true, false, true, false, 0, null);
		Assert.Equal(67, timer.ChangeDelay(first.NextAt, 0));
		Assert.Null(timer.ChangeDelay(first.NextAt, 0.050));
		timer.Fired();
		var early = IslandController.PlanWidgetRefresh(WidgetTiles.MusicRecord, true, false, true, false, 0.066, 0);
		Assert.False(early.Draw);
		Assert.Equal(1, timer.ChangeDelay(early.NextAt, 0.066));
		var hidden = IslandController.PlanWidgetRefresh(WidgetTiles.MusicRecord, false, false, true, false, 0.067, 0);
		Assert.Equal(Timeout.Infinite, timer.ChangeDelay(hidden.NextAt, 0.067));
		Assert.Null(timer.ChangeDelay(hidden.NextAt, 120));
		var restored = IslandController.PlanWidgetRefresh(WidgetTiles.MusicRecord, true, false, false, false, 120, null);
		Assert.True(restored.Draw);
		Assert.Equal(20000, timer.ChangeDelay(restored.NextAt, 120));
	}

	[Fact]
	public void OnePanelSnapshot_IsSharedAcrossDesktopAndTwoWindowsWithStableHitIndices()
	{
		int builds = 0;
		var first = new TodoItem("1", "One");
		var second = new TodoItem("2", "Two");
		var source = new List<TodoItem> { first, second };
		IReadOnlyList<TodoItem> items = [];
		var frame = new IslandController.PanelFrame(now =>
		{
			builds++;
			items = IslandController.SnapshotItems(source, items);
			return new PanelContent { TimerNow = now, Extras = new WidgetExtras { Todos = items } };
		});
		frame.Begin(1);
		frame.Begin(2);
		Assert.Equal(0, builds);
		using var renderer = new IslandRenderer(new IslandMetrics());
		using var desktop = renderer.RenderWidgetPicture(WidgetTiles.Todo, frame.Get(), DateTimeOffset.UnixEpoch,
			1, desktop: new DesktopView());
		Assert.NotNull(desktop);
		var hit = desktop.HitTest(35, 56);
		Assert.Equal(new Hit(IslandHit.TodoToggle, 1), hit);
		source.Reverse();
		var left = frame.Get();
		var right = frame.Get();
		using var secondScreen = new IslandRenderer(new IslandMetrics());
		using var leftPicture = renderer.RenderWidgetPicture(WidgetTiles.Todo, left, DateTimeOffset.UnixEpoch, 1);
		using var rightPicture = secondScreen.RenderWidgetPicture(WidgetTiles.Todo, right, DateTimeOffset.UnixEpoch, 1.5f);
		Assert.Equal(hit, leftPicture!.HitTest(35, 56));
		Assert.Equal(hit, rightPicture!.HitTest(35, 56));
		Assert.Equal(1, builds);
		Assert.Equal(2, right.TimerNow);
		Assert.Same(left.Extras.Todos, right.Extras.Todos);
		Assert.Same(second, right.Extras.Todos![hit.Index]);
		frame.Begin(3);
		Assert.Same(first, frame.Get().Extras.Todos![hit.Index]);
		Assert.Equal(2, builds);
	}

	[Fact]
	public void OptionalCitiesKeepThePrimaryCityShownInSettingsForLegacySelections()
	{
		var cache = new IslandController.WidgetCityCache();
		var east = TimeSpan.FromHours(8);
		var missing = cache.Resolve("", "Tokyo", "New York", east);
		Assert.Equal(["New York", "Tokyo"], missing.Cities.Select(city => city.City));
		Assert.Equal(missing.City, missing.Cities[0]);
		var padded = cache.Resolve("  Paris ", "Tokyo", "", east);
		Assert.Equal("Paris", padded.City.City);
		Assert.Equal(padded.City, padded.Cities[0]);
	}

	[Fact]
	public void CityCache_ReusesResultsUntilAnySelectionOrLocalOffsetChanges()
	{
		var cache = new IslandController.WidgetCityCache();
		var east = TimeSpan.FromHours(8);
		var initial = cache.Resolve("", "", "", east);
		Assert.Equal("New York", initial.City.City);
		Assert.Same(initial.Cities, cache.Resolve("", "", "", east).Cities);
		var west = cache.Resolve("", "", "", TimeSpan.FromHours(-3));
		Assert.Equal("London", Assert.Single(west.Cities).City);
		var chosen = cache.Resolve("London", "Tokyo", "New York", east);
		Assert.Same(chosen.Cities, cache.Resolve("London", "Tokyo", "New York", east).Cities);
		Assert.Equal("Paris", cache.Resolve("Paris", "Tokyo", "New York", east).City.City);
		Assert.Equal("London", cache.Resolve("Paris", "London", "New York", east).Cities[1].City);
		Assert.Equal("Tokyo", cache.Resolve("Paris", "London", "Tokyo", east).Cities[2].City);
	}
}
