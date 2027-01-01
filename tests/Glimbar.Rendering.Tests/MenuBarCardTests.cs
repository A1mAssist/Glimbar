using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Glimbar.App;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Features.Taskbar;
using Glimbar.App.Features.Tray;
using Glimbar.App.Runtime;
using Glimbar.Core.Agents.Activity;
using Glimbar.Core.Notifications;
using Glimbar.Core.Protocol;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Platform.Windows;
using Glimbar.Rendering;
using Glimbar.Services;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;
using Xunit;

namespace Glimbar.Tests;

[Collection("Settings language")]
public sealed class MenuBarCardTests
{
	[Fact]
	public void DropdownMovesBesideExpandedIslandAndDropsBelowItWhenSpaceIsTight()
	{
		var area = new System.Drawing.Rectangle(-1440, -48, 1440, 900);
		var slot = new SKRectI(-510, -48, -478, 0);
		var island = new SKRectI(-920, -42, -520, 124);
		Assert.Equal((-654, 0), MenuBarCardWindow.Placement(area, slot, default, 320, 300, 8));
		Assert.Equal((-512, 0), MenuBarCardWindow.Placement(area, slot, island, 320, 300, 8));
		Assert.Equal((-1248, 0), MenuBarCardWindow.Placement(area, new(-980, -48, -948, 0), island, 320, 300, 8));
		area.Width = 1200;
		Assert.Equal((-654, 124), MenuBarCardWindow.Placement(area, slot, island, 320, 300, 8));
		area.Height = 470;
		Assert.Null(MenuBarCardWindow.Placement(area, slot, island, 320, 300, 8));
	}

	[Fact]
	public void CardRetargetsContinuouslyFromOpenerAndReturnsToLatestAnchor()
	{
		var spring = new MenuBarCardMotion();
		spring.Open(360, 320, 300, 520);
		Assert.Equal(520, spring.Left);
		Assert.Equal(0, spring.Height);
		spring.Step(.065f);
		Assert.InRange(spring.Height, 30, 275);
		Assert.Equal(520, spring.Left + spring.Width / 2, 3);
		var before = (spring.Left, spring.Width, spring.Height, spring.Reveal);
		spring.Open(490, 352, 444, 802, drop: 124);
		Assert.Equal(before, (spring.Left, spring.Width, spring.Height, spring.Reveal));
		Assert.Equal(0, spring.Drop);
		for (int i = 0; i < 60 && !spring.IsSettled; ++i) spring.Step(1 / 60f);
		Assert.True(spring.IsSettled);
		Assert.Equal(124, spring.Drop);
		Assert.Equal((490d, 352d, 444d, 1d), (spring.Left, spring.Width, spring.Height, spring.Reveal));
		spring.SwitchContent(false);
		Assert.Equal(1, spring.OutgoingReveal);
		Assert.Equal(0, spring.Reveal);
		Assert.True(spring.Shift < 0);
		for (int i = 0; i < 60 && !spring.IsSettled; ++i)
		{
			spring.Step(1 / 60f);
			Assert.Equal(0, spring.Reveal * spring.OutgoingReveal);
		}
		Assert.Equal(1, spring.Reveal);
		spring.Close();
		spring.Step(.045f);
		Assert.InRange(spring.Height, 100, 420);
		spring.Step(.5f);
		Assert.Equal(0, spring.Drop);
		Assert.Equal((802d, 0d, 0d, 0d), (spring.Left, spring.Width, spring.Height, spring.Reveal));
		spring.Open(100, 320, 300, 260, reduceMotion: true);
		Assert.True(spring.IsSettled);
		Assert.Equal(300, spring.Height);
		spring.Close(reduceMotion: true);
		Assert.True(spring.IsSettled);
		Assert.Equal(0, spring.Width);
	}

	[Theory]
	[InlineData("black")]
	[InlineData("purewhite")]
	[InlineData("glass")]
	public void OnlyTheMenuPlateTransmitsTheBackdropAndItsClipFollowsTheSpring(string surface) => RunSta(() =>
	{
		var theme = ThemePalette.Resolve(surface, "lilac");
		var card = new TrayCardView(theme, TrayCardKind.Sound, new WindowIconService(), () => { });
		card.SoundControls(() => { }, _ => { }, () => false, () => { });
		Arrange(card);
		var pixel = new byte[4];
		void ReadPlate() => Render(card).CopyPixels(new Int32Rect(200, 64, 1, 1), pixel, 4, 0);
		ReadPlate();
		Assert.Equal(255, pixel[3]);
		card.SetMenuGlass(true);
		ReadPlate();
		Assert.InRange((int)pixel[3], 155, 215);
		var text = Assert.IsType<SolidColorBrush>(card.Body.Children.OfType<TextBlock>().First().Foreground).Color;
		int behind = theme.LightSurface ? 0 : 255 - pixel[3];
		var background = new RgbColor((byte)(pixel[2] + behind), (byte)(pixel[1] + behind), (byte)(pixel[0] + behind));
		Assert.True(ColorMath.GetContrastRatio(new(text.R, text.G, text.B), background) >= 4.5);
		card.SetFrame(200, 100, .45, 3);
		Assert.Equal(GlassBackdropShape.RoundedRect(new(20, 10, 270, 135), 22.5f), card.BackdropShape(16, 8, 1.25));
		Assert.Equal(.45, Assert.IsType<Grid>(card.Body.Parent).Opacity);
		card.SetMenuGlass(false);
		Assert.Equal(1, card.Plate.Background.Opacity);
		var standard = new TrayCardView(theme, TrayCardKind.Sound, new WindowIconService(), () => { }, menu: false);
		standard.SetMenuGlass(true);
		Assert.Equal(1, standard.Plate.Background.Opacity);
	});

	[Theory]
	[InlineData("black", "zh-Hans")]
	[InlineData("purewhite", "en")]
	public void CardsUseThemedControlsAndClipWithoutScalingContent(string surface, string language) => RunSta(() =>
	{
		string previous = GlimbarLocalization.CurrentLanguage.Code;
		try
		{
			GlimbarLocalization.SetLanguage(language);
			var theme = ThemePalette.Resolve(surface, "lilac");
			AudioOutput[] outputs = [new("1", "Razer Speakers", true), new("2", "AirPods Pro", false), new("3", "Monitor Audio", false)];
			var sound = Assert.IsType<TrayCardView>(TrayCardCoordinator.CreateSoundPreview(theme, .68f, false, outputs));
			Arrange(sound);
			Assert.Equal(320, sound.ActualWidth);
			Assert.Equal(28.8, sound.BackdropShape(0, 0, 1).Radius, 2);
			Assert.Equal(3, sound.List.Children.Count);
			var slider = Assert.Single(sound.Body.Children.OfType<CompactSlider>());
			Assert.Equal(68, slider.Value);
			Assert.InRange(slider.ActualWidth, 260, 300);
			double height = sound.ActualHeight;
			var complete = Render(sound);
			var pixel = new byte[4];
			complete.CopyPixels(new Int32Rect(200, 64, 1, 1), pixel, 4, 0);
			Assert.Equal(255, pixel[3]);
			Assert.Equal(theme.LightSurface, pixel[0] > 127);
			sound.SetFrame(100, 82, .4, -4);
			Arrange(sound);
			Assert.Equal(14, sound.BackdropShape(0, 0, 1).Radius);
			Assert.Equal(height, sound.ActualHeight);
			var opening = Render(sound);
			opening.CopyPixels(new Int32Rect(200, 64, 1, 1), pixel, 4, 0);
			Assert.Equal(0, pixel[3]);
			opening.CopyPixels(new Int32Rect(50, 85, 1, 1), pixel, 4, 0);
			Assert.InRange((int)pixel[3], 1, 24);
			Assert.Null(sound.InputHitTest(new Point(50, 85)));
			var calendar = Assert.IsType<TrayCardView>(TrayCardCoordinator.CreateCalendarPreview(theme, new DateTime(2026, 12, 26), ["13:30   设计评审", "16:00   版本发布"]));
			Arrange(calendar);
			Assert.Equal(352, calendar.ActualWidth);
			Assert.InRange(calendar.ActualHeight, 330, 575);
			Assert.Equal(2, calendar.List.Children.Count);
			var center = new TrayCardView(theme, TrayCardKind.ControlCenter, new WindowIconService(), () => { });
			var ui = center.ControlCenterControls(null);
			ui.Update(new TrayCardView.CenterState(true, true, false, false, new BrightnessSnapshot(true, 100), new VolumeSnapshot(.68f, false)), false);
			ui.Networks(new WifiReading(WifiAccess.Ready, [new("Studio", 98, true, true), new("Guest", 75, false, false), new("Apartment Wi-Fi", 50, true, false)]));
			Arrange(center);
			Assert.Empty(center.List.Children.Cast<UIElement>());
			Assert.Equal("Studio", ui.Status.Text);
			Assert.Equal(Visibility.Collapsed, center.Scroll.Visibility);
			Assert.InRange(center.ActualHeight, 320, 365);
			Assert.Equal(352, center.ActualWidth);
			ui.Wifi();
			Assert.Equal(3, center.List.Children.Count);
			ui.More();
			Arrange(center);
			Assert.InRange(center.ActualHeight, 460, 550);
			var extra = center.Body.Children.OfType<UniformGrid>().Last();
			Assert.Equal(6, extra.Children.Count);
			Assert.Equal(Visibility.Visible, extra.Visibility);
			ui.Wifi();
			ui.Networks(new WifiReading(WifiAccess.Ready, Enumerable.Range(0, 18)
				.Select(i => new Glimbar.Core.Protocol.WifiNetwork(new string('W', 32) + i, 85, true, i == 5)).ToArray()));
			Arrange(center);
			Assert.Equal(Visibility.Collapsed, extra.Visibility);
			Assert.Equal(Visibility.Visible, center.Scroll.Visibility);
			Assert.True(center.Scroll.ScrollableHeight > 0);
			Assert.InRange(center.ActualHeight, 500, 565);
			Assert.Equal(352, center.ActualWidth);
			ui.Wifi();
			Assert.Equal(Visibility.Collapsed, center.Scroll.Visibility);
		}
		finally { GlimbarLocalization.SetLanguage(previous); }
	});

	[Fact]
	public void DesktopDropdownKeepsTrayCommandsAndDoesNotPaintASecondPlate() => RunSta(() =>
	{
		var items = TrayCoordinator.DesktopMenuItems(true);
		int dismissed = 0, selected = -1;
		var card = new TrayCardView(ThemePalette.Resolve("black", "lilac"), TrayCardKind.Desktop, new WindowIconService(), () => dismissed++);
		card.DesktopMenu(items, false, 1.25, id => selected = id);
		card.SetMenuGlass(true);
		Arrange(card);
		Assert.Equal(275, card.Width);
		Assert.InRange(Math.Abs(card.ActualWidth - card.Width), 0, .5);
		Assert.Equal(items.Count, card.Body.Children.Count);
		Assert.True(card.Plate.Background.Opacity < 1);
		Assert.Null(card.Body.Background);
		Click(card.Body.Children[1]);
		Assert.Equal(items[1].Id, selected);
		Assert.Equal(1, dismissed);
	});

	[Theory]
	[InlineData("en", true, true, "Restart", "Restart Windows now?", false)]
	[InlineData("en", true, false, "Shut down", "Shut down Windows now?", true)]
	[InlineData("zh-Hans", false, true, "关机", "现在关机？", false)]
	[InlineData("zh-Hans", true, true, "重启", "现在重启？", true)]
	public void DesktopPowerRequiresAnExplicitSecondClick(string language, bool enabled, bool onTaskbar,
		string action, string question, bool confirm) => RunSta(() =>
	{
		string previous = GlimbarLocalization.CurrentLanguage.Code;
		try
		{
			GlimbarLocalization.SetLanguage(language);
			var settings = new AppSettings { LaunchpadEnabled = enabled, LaunchpadOnTaskbar = onTaskbar };
			List<int> selected = [];
			List<TrayMenuItem> items = [];
			TrayCardView card = null!;
			int dismissed = 0;
			void Show(List<TrayMenuItem> rows, Action<int> click)
			{
				items = rows;
				card = new TrayCardView(ThemePalette.Resolve("black", "lilac"), TrayCardKind.Desktop, new WindowIconService(), () => dismissed++);
				card.DesktopMenu(rows, false, 1.25, click);
				Arrange(card);
				Assert.Equal(rows.Where(i => !i.IsSeparator).Select(i => i.Text), Visuals(card.Body).OfType<TextBlock>().Select(t => t.Text));
			}

			TrayCoordinator.ShowDesktopMenu(settings, Show, selected.Add);
			Assert.Equal(enabled && onTaskbar, items.Any(i => i.Text == GlimbarLocalization.Translate("Launchpad")));
			Assert.Equal(GlimbarLocalization.Translate("Settings…"), items[^4].Text);
			Assert.True(items[^3].IsSeparator);
			Assert.Equal([GlimbarLocalization.Translate("Restart"), GlimbarLocalization.Translate("Shut down")], items.TakeLast(2).Select(i => i.Text));
			int index = items.FindIndex(i => i.Text == action);
			int command = items[index].Id;
			Assert.True(items[index].HasSubmenu);
			double openerTop = card.Body.Children[index].TranslatePoint(default, card).Y;
			Click(card.Body.Children[index]);
			Assert.Empty(selected);
			Assert.Equal(1, dismissed);
			Assert.True(card.ActualHeight < openerTop); // A double-click must not land on confirmation.
			Assert.Equal(question, items[0].Text);
			Assert.False(items[0].Enabled);
			Assert.True(items[1].IsSeparator);
			Assert.Equal(GlimbarLocalization.Translate("Cancel"), items[2].Text);
			Assert.Equal(action, items[3].Text);
			Click(card.Body.Children[confirm ? 3 : 2]);
			Assert.Equal(2, dismissed);
			if (confirm) Assert.Equal(command, Assert.Single(selected));
			else Assert.Empty(selected);
		}
		finally { GlimbarLocalization.SetLanguage(previous); }
	});

	[Fact]
	public void CalendarCanOpenNotificationsWithoutAnUnreadBadge() => RunSta(() =>
	{
		var view = new TrayCardView(ThemePalette.Resolve("black", "lilac"), TrayCardKind.Calendar, new WindowIconService(), () => { });
		bool opened = false;
		view.BuildCalendar(DateTime.Today, _ => Task.FromResult<IReadOnlyList<string>>([]), notifications: () => opened = true);
		Arrange(view);
		var header = Assert.IsType<DockPanel>(view.Body.Children[0]);
		Click(Assert.Single(header.Children.OfType<Border>(), b => b.ToolTip != null));
		Assert.True(opened);
	});

	[Fact]
	public void NotificationQuietSwitchMirrorsWindowsWithoutWritingOnRefreshOrDuringTakeover() => RunSta(() =>
	{
		var view = new TrayCardView(ThemePalette.Resolve("black", "lilac"), TrayCardKind.Notifications, new WindowIconService(), () => { });
		var writes = new List<bool>();
		string? uri = null;
		bool managed = false;
		var update = view.QuietControls(on => { writes.Add(on); return on; }, () => managed = true, value => uri = value);
		update(true, false);
		Arrange(view);
		var toggle = Assert.Single(Visuals(view).OfType<ToggleSwitch>());
		Assert.True(toggle.IsOn && toggle.IsEnabled);
		update(false, false);
		Assert.False(toggle.IsOn);
		Assert.Empty(writes);
		toggle.IsChecked = true;
		Assert.True(toggle.IsOn);
		toggle.IsChecked = false;
		Assert.True(toggle.IsOn); // The profile write was refused.
		var options = Assert.IsType<StackPanel>(toggle.Parent);
		Click(Assert.Single(options.Children.OfType<Border>(), b => b.ToolTip != null));
		Assert.Equal(ShellPanelLauncher.IsWindows11OrLater() ? "ms-settings:notifications" : "ms-settings:quiethours", uri);
		uri = null;
		var link = Assert.IsType<Border>(options.Children[0]);
		Assert.Equal(Visibility.Visible, link.Visibility);
		update(null, false);
		Assert.Equal(Visibility.Collapsed, toggle.Visibility);
		Click(link);
		Assert.Equal(ShellPanelLauncher.IsWindows11OrLater() ? "ms-settings:notifications" : "ms-settings:quiethours", uri);
		update(true, true);
		Assert.True(toggle.IsOn && !toggle.IsEnabled);
		Click(link);
		Assert.True(managed);
		update(false, false);
		Assert.True(toggle.IsEnabled && !toggle.IsOn);
		Assert.Equal(Visibility.Collapsed, link.Visibility);
		Assert.Equal([true, false], writes);
		view.Release();
	});

	[Fact]
	public void NotificationPermissionActionOpensGlimbarPreferencesWithoutClearingAnything() => RunSta(() =>
	{
		var clock = new System.Diagnostics.Stopwatch();
		using var store = new RuntimeSettingsStore(new AppSettings(), () => throw new InvalidOperationException());
		using var hud = new HudCoordinator(store, clock, _ => { });
		var feed = new SystemNotificationFeed(_ => Task.FromResult(new SystemNotificationRead(SystemNotificationAccessStatus.Unspecified)));
		using var notices = new NotificationCoordinator(store, clock, 1, 2, [], hud, feed);
		bool closed = false, opened = false;
		var view = new TrayCardView(ThemePalette.Resolve("purewhite", "lilac"), TrayCardKind.Notifications, new WindowIconService(), () => closed = true);
		view.BuildNotifications(notices, () => opened = closed);
		Arrange(view);
		Click(Assert.Single(Visuals(view.Scroll).OfType<Border>(), b => AutomationProperties.GetName(b).Contains("Glimbar")));
		Assert.True(opened);
		view.Release();
	});

	[Fact]
	public void BellDismissesWindowsAndLocalRowsWithoutOpeningThemOrClearingNewArrivals() => RunSta(() =>
	{
		var clock = new System.Diagnostics.Stopwatch();
		using var store = new RuntimeSettingsStore(new AppSettings { WindowsNotificationBlockedApps = ["hidden"] },
			() => throw new InvalidOperationException());
		using var hud = new HudCoordinator(store, clock, _ => { });
		var removed = new List<uint>();
		var feed = new SystemNotificationFeed(_ => Task.FromResult(new SystemNotificationRead(SystemNotificationAccessStatus.Allowed, [])),
			remove: record => { removed.Add(record.Id); return Task.FromResult(true); });
		using var notices = new NotificationCoordinator(store, clock, 1, 2, [], hud, feed);
		SystemNotificationRecord[] records = [new(1, 100, "test/Mail", "Mail", "Title", "Body"),
			new(2, 200, "test/Chat", "Chat", "Title", "Message"), new(3, 300, "hidden", "Hidden", "Title", "Body")];
		notices.ApplyWindowsFeed(records, 1, mirror: false);
		notices.Enqueue(new NotificationItem(4, "Local", "Local", "Title", "Note", null));
		var view = new TrayCardView(ThemePalette.Resolve("black", "lilac"), TrayCardKind.Notifications,
			new WindowIconService(), () => throw new InvalidOperationException("Opened the row"));
		view.BuildNotifications(notices, () => throw new InvalidOperationException());
		Arrange(view);
		var rows = Visuals(view.Scroll).OfType<Border>().Where(b => b.Child is StackPanel && AutomationProperties.GetName(b).Contains("  ·  ")).ToArray();
		Assert.Equal(3, rows.Length);
		Assert.StartsWith("Local  ·  ", AutomationProperties.GetName(rows[0]));
		var row = Assert.Single(rows, b => AutomationProperties.GetName(b).StartsWith("Chat  ·  ", StringComparison.Ordinal));
		var header = Assert.IsType<DockPanel>(Assert.IsType<StackPanel>(row.Child).Children[0]);
		void RevealAndClick(UIElement owner, UIElement button)
		{
			bool alwaysVisible = InputManager.Current.MostRecentInputDevice is StylusDevice || SystemParameters.HighContrast;
			Assert.Equal(alwaysVisible, button.IsHitTestVisible);
			Assert.True(button.Focusable);
			owner.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseEnterEvent });
			Assert.True(button.IsHitTestVisible);
			Assert.Equal(1, button.Opacity);
			Click(button);
			owner.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseLeaveEvent });
			Assert.Equal(alwaysVisible, button.IsHitTestVisible);
		}
		RevealAndClick(row, header.Children[0]);
		Assert.Equal([2u], removed);
		notices.Enqueue(new NotificationItem(5, "New", "New", "Title", "Note", null));
		var heading = Assert.IsType<DockPanel>(view.Body.Children[0]);
		var clear = Assert.Single(heading.Children.OfType<Border>(), b => AutomationProperties.GetName(b) == GlimbarLocalization.Translate("Clear all"));
		Assert.Contains(heading.Children.OfType<Border>(), b => b.ToolTip != null);
		heading.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseLeaveEvent });
		Assert.True(clear.IsEnabled && clear.IsHitTestVisible);
		Assert.Equal(1, clear.Opacity);
		Click(clear);
		Assert.Equal([2u, 1u], removed);
		Assert.Equal(5u, Assert.Single(notices.Queue.Snapshot).Item.Id);
		notices.RemoveNotice(notices.Queue.Snapshot[0]);
		notices.ApplyWindowsFeed([], 2, mirror: false);
		view.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
		Assert.Equal(Visibility.Visible, clear.Visibility);
		Assert.False(clear.IsEnabled);
		Assert.True(clear.Opacity > 0);
		notices.Enqueue(new NotificationItem(6, "Next", "Next", "Title", "Note", null));
		view.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
		Assert.True(clear.IsEnabled);
		view.Release();
	});

	[Fact]
	public void ClearAllIncludesWindowsHistoryBeyondOneHundredRecords() => RunSta(() =>
	{
		var clock = new System.Diagnostics.Stopwatch();
		using var store = new RuntimeSettingsStore(new AppSettings(), () => throw new InvalidOperationException());
		using var hud = new HudCoordinator(store, clock, _ => { });
		var removed = new List<uint>();
		var feed = new SystemNotificationFeed(_ => Task.FromResult(new SystemNotificationRead(SystemNotificationAccessStatus.Allowed, [])),
			remove: record => { removed.Add(record.Id); return Task.FromResult(true); });
		using var notices = new NotificationCoordinator(store, clock, 1, 2, [], hud, feed);
		var records = Enumerable.Range(1, 150).Select(i => new SystemNotificationRecord((uint)i, i, "test/Mail", "Mail", "Title", "Body")).ToArray();
		notices.ApplyWindowsFeed(records, 1, mirror: false);
		var view = new TrayCardView(ThemePalette.Resolve("black", "lilac"), TrayCardKind.Notifications, new WindowIconService(), () => { });
		view.BuildNotifications(notices, () => { });
		Arrange(view);
		var heading = Assert.IsType<DockPanel>(view.Body.Children[0]);
		var clear = Assert.Single(heading.Children.OfType<Border>(), b => AutomationProperties.GetName(b) == GlimbarLocalization.Translate("Clear all"));
		Click(clear);
		Assert.Equal(records.Length, removed.Count);
		Assert.Equal(records.Select(record => record.Id).Order(), removed.Order());
		notices.ApplyWindowsFeed(records.Where(record => !removed.Contains(record.Id)).ToArray(), 2, mirror: false);
		view.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
		Assert.Empty(notices.CenterEntries);
		Assert.False(clear.IsEnabled);
		view.Release();
	});

	[Fact]
	public void NotificationGroupsRespectAppIdentityPrivacyAndTheDisplayedSnapshot() => RunSta(() =>
	{
		var clock = new System.Diagnostics.Stopwatch();
		using var store = new RuntimeSettingsStore(new AppSettings { WindowsNotificationHideBody = true }, () => throw new InvalidOperationException());
		using var hud = new HudCoordinator(store, clock, _ => { });
		var removed = new List<uint>();
		var feed = new SystemNotificationFeed(_ => Task.FromResult(new SystemNotificationRead(SystemNotificationAccessStatus.Allowed, [])),
			remove: record => { removed.Add(record.Id); return Task.FromResult(true); });
		using var notices = new NotificationCoordinator(store, clock, 1, 2, [], hud, feed);
		SystemNotificationRecord[] records = [new(1, 100, "test/A", "Chat", "Private", "Private"),
			new(2, 200, "test/B", "Chat", "Private", "Private"), new(3, 300, "test/a", "Chat", "Private", "Private")];
		notices.ApplyWindowsFeed(records, 1, mirror: false);
		var view = new TrayCardView(ThemePalette.Resolve("black", "lilac"), TrayCardKind.Notifications,
			new WindowIconService(), () => throw new InvalidOperationException("Opened the row"));
		view.BuildNotifications(notices, () => throw new InvalidOperationException());
		IEnumerable<Border> Buttons(string prefix) => Visuals(view.Scroll).OfType<Border>()
			.Where(b => AutomationProperties.GetName(b).StartsWith(prefix, StringComparison.Ordinal));
		void Check(int count)
		{
			Arrange(view);
			Assert.Equal(count, Buttons("Chat  ·  ").Count());
			Assert.DoesNotContain(Visuals(view.Scroll).OfType<TextBlock>(), b => b.Text.Contains("Private"));
		}
		Check(2);
		var expand = TrayCardView.L("展开", "Expand") + " · Chat";
		Click(Assert.Single(Buttons(expand)));
		Check(3);
		Click(Assert.Single(Buttons(TrayCardView.L("收起", "Collapse") + " · Chat")));
		Check(2);
		Click(Assert.Single(Buttons(expand)));
		Check(3);
		notices.ApplyWindowsFeed([.. records, new(4, 400, "test/A", "Chat", "New", "New")], 2, mirror: false);
		Click(Assert.Single(Buttons(TrayCardView.L("清除此组", "Clear group"))));
		Assert.Equal([3u, 1u], removed);
		view.Release();
	});

	[Fact]
	public void LongNotificationsExpandWithoutActivatingAndKeepTheirStateAcrossRefresh() => RunSta(() =>
	{
		var clock = new System.Diagnostics.Stopwatch();
		using var store = new RuntimeSettingsStore(new AppSettings(), () => throw new InvalidOperationException());
		using var hud = new HudCoordinator(store, clock, _ => { });
		var feed = new SystemNotificationFeed(_ => Task.FromResult(new SystemNotificationRead(SystemNotificationAccessStatus.Allowed, [])));
		using var notices = new NotificationCoordinator(store, clock, 1, 2, [], hud, feed);
		var text = string.Concat(Enumerable.Repeat("This is a long body with emoji 📦. ", 12));
		notices.Enqueue(new NotificationItem(1, "Chat", "chat", "Chat", text, null));
		notices.Enqueue(new NotificationItem(2, "Mail", "mail", "Mail", "one\ntwo\nthree", null));
		var view = new TrayCardView(ThemePalette.Resolve("black", "lilac"), TrayCardKind.Notifications,
			new WindowIconService(), () => throw new InvalidOperationException("Activated the row"));
		view.BuildNotifications(notices, () => { });
		Arrange(view);
		Border Button(string name) => Assert.Single(Visuals(view.Scroll).OfType<Border>(), b => AutomationProperties.GetName(b) == name);
		var note = Assert.Single(Visuals(view.Scroll).OfType<TextBlock>(), label => AutomationProperties.GetName(label) == text);
		var clip = Assert.IsType<StackPanel>(note.Parent);
		Assert.Equal(58, LayoutInformation.GetLayoutSlot(clip).Height);
		Click(Button(TrayCardView.L("展开全文", "Show more")));
		notices.Queue.Refresh();
		view.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
		Arrange(view);
		Assert.True(LayoutInformation.GetLayoutSlot(clip).Height >= note.ActualHeight && note.ActualHeight > 54);
		Click(Button(TrayCardView.L("收起全文", "Show less")));
		Arrange(view);
		Assert.Equal(58, LayoutInformation.GetLayoutSlot(clip).Height);
		view.Release();
	});

	[Fact]
	public void NotificationsKeepColorEmojiTogetherAndLeaveTextPresentationAlone() => RunSta(() =>
	{
		var clock = new System.Diagnostics.Stopwatch();
		using var store = new RuntimeSettingsStore(new AppSettings(), () => throw new InvalidOperationException());
		using var hud = new HudCoordinator(store, clock, _ => { });
		var feed = new SystemNotificationFeed(_ => Task.FromResult(new SystemNotificationRead(SystemNotificationAccessStatus.Allowed, [])));
		using var notices = new NotificationCoordinator(store, clock, 1, 2, [], hud, feed);
		const string title = "🎄 OpenSynapse";
		const string body = "👍🏽 👩‍💻 ❤️ ☀\uFE0E 普通文字";
		notices.Enqueue(new NotificationItem(1, "🎄 Chat", "test", title, body, null));
		var view = new TrayCardView(ThemePalette.Resolve("black", "lilac"), TrayCardKind.Notifications, new WindowIconService(), () => { });
		view.BuildNotifications(notices, () => { });
		Arrange(view);
		Render(view);
		var labels = Visuals(view.Scroll).OfType<TextBlock>().ToArray();
		var caption = Assert.Single(labels, t => AutomationProperties.GetName(t).StartsWith("🎄 Chat", StringComparison.Ordinal));
		var detail = Assert.Single(labels, t => AutomationProperties.GetName(t) == title + "\n" + body);
		var images = Visuals(detail).OfType<Image>().ToArray();
		Assert.Equal(4, images.Length);
		Assert.Same(Assert.Single(Visuals(caption).OfType<Image>()).Source, images[0].Source);
		Assert.EndsWith("☀\uFE0E 普通文字", detail.Text);
		var tree = Assert.IsAssignableFrom<BitmapSource>(images[0].Source);
		Assert.True(tree.IsFrozen);
		var pixels = new byte[tree.PixelWidth * tree.PixelHeight * 4];
		tree.CopyPixels(pixels, tree.PixelWidth * 4, 0);
		Assert.Contains(Enumerable.Range(0, pixels.Length / 4), i => pixels[4*i + 1] > pixels[4*i + 2] + 30);
		view.Release();
	});

	[Fact]
	public void NotificationHistoryOnlyCreatesVisibleRowsAndKeepsThemOnRefresh() => RunSta(() =>
	{
		var clock = new System.Diagnostics.Stopwatch();
		using var store = new RuntimeSettingsStore(new AppSettings(), () => throw new InvalidOperationException());
		using var hud = new HudCoordinator(store, clock, _ => { });
		var feed = new SystemNotificationFeed(_ => Task.FromResult(new SystemNotificationRead(SystemNotificationAccessStatus.Allowed, [])));
		using var notices = new NotificationCoordinator(store, clock, 1, 2, [], hud, feed);
		var records = Enumerable.Range(1, 250).Select(i => new SystemNotificationRecord((uint)i, i, $"test/History{i}", $"App {i}", "Title",
			i % 3 == 0 ? "🎄 First line\nSecond line" : "Body")).ToArray();
		notices.ApplyWindowsFeed(records, 1, mirror: false);
		var view = new TrayCardView(ThemePalette.Resolve("black", "lilac"), TrayCardKind.Notifications, new WindowIconService(), () => { });
		view.BuildNotifications(notices, () => { });
		Arrange(view);
		Render(view);
		Border[] Rows() => Visuals(view.Scroll).OfType<Border>().Where(row => row.Child is StackPanel && AutomationProperties.GetName(row).StartsWith("App ", StringComparison.Ordinal)).ToArray();
		void SettleLayout()
		{
			view.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
			Arrange(view);
		}
		Assert.InRange(Rows().Length, 1, 30);
		Assert.True(view.Scroll.ScrollableHeight > 1000);
		var first = Assert.Single(Rows(), row => AutomationProperties.GetName(row).StartsWith("App 250 ", StringComparison.Ordinal));
		var seen = new HashSet<Border>();
		for (int offset = 12; offset <= 600; offset += 12)
		{
			view.Scroll.ScrollToVerticalOffset(offset);
			SettleLayout();
			seen.UnionWith(Rows());
		}
		// Moving through a handful of rows should not recreate one on every frame.
		Assert.InRange(seen.Count, 5, 20);
		Assert.InRange(view.Scroll.VerticalOffset, 599, 601);
		var before = Rows();
		Assert.DoesNotContain(before, row => AutomationProperties.GetName(row).StartsWith("App 250 ", StringComparison.Ordinal));
		view.Scroll.ScrollToTop();
		SettleLayout();
		Assert.Contains(first, Rows());
		view.Scroll.ScrollToVerticalOffset(600);
		SettleLayout();
		before = Rows();
		// Editing an offscreen toast must not rebuild visible rows or move the viewport.
		records[^1] = records[^1] with { Body = "Edited" };
		notices.ApplyWindowsFeed(records, 2, mirror: false);
		SettleLayout();
		var after = Rows();
		Assert.All(before, row => Assert.Contains(row, after));
		Assert.InRange(view.Scroll.VerticalOffset, 599, 601);
		string explorer = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
		notices.ApplyWindowsFeed([.. records, new(251, 251, "test/FileExplorer", "App 251", "Title", "New arrival", Program: explorer)], 3, mirror: false);
		SettleLayout();
		Assert.InRange(view.Scroll.VerticalOffset, 599, 690);
		Assert.Contains(Rows(), row => after.Contains(row));
		view.Scroll.ScrollToTop();
		SettleLayout();
		Assert.DoesNotContain(first, Rows());
		Assert.Contains(Visuals(view.Scroll).OfType<TextBlock>(), label => label.Text == "Title\nEdited");
		var newest = Assert.Single(Rows(), row => AutomationProperties.GetName(row).StartsWith("App 251 ", StringComparison.Ordinal));
		var icon = Assert.Single(Visuals(newest).OfType<Image>());
		Assert.True(SpinWait.SpinUntil(() =>
		{
			view.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
			return icon.Source is { IsFrozen: true };
		}, TimeSpan.FromSeconds(3)));
		view.Release();
	});

	[Fact]
	public void CardWheelAccumulatesDeltasAndStopsOnPageChangeAndRelease() => RunSta(() =>
	{
		var view = new TrayCardView(ThemePalette.Resolve("black", "blue"), TrayCardKind.Calendar, new WindowIconService(), () => { });
		bool snap = false;
		var stop = TrayCardCoordinator.AttachScrolling(view, 64, () => snap);
		view.Body.Children.Add(view.Scroll);
		view.List.Children.Add(new Border { Height = 1200 });
		using var source = new HwndSource(new HwndSourceParameters("Card scroll") { WindowStyle = 0, ParentWindow = new IntPtr(-3) });
		source.RootVisual = new Canvas { Width = 400, Height = 400, Children = { view } };
		Arrange((Canvas)source.RootVisual);
		void Wheel(int delta) => view.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, delta)
			{ RoutedEvent = UIElement.PreviewMouseWheelEvent });
		void Pump() => view.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
		if (SystemParameters.ClientAreaAnimation)
		{
			Wheel(-120);
			Wheel(-60);
			Assert.True(SpinWait.SpinUntil(() => { Pump(); return Math.Abs(view.Scroll.VerticalOffset - 96) <= .5; }, TimeSpan.FromSeconds(3)));
			Wheel(-120);
			stop();
			Pump();
			Assert.InRange(view.Scroll.VerticalOffset, 95.5, 96.5);
		}
		snap = true;
		Wheel(1200);
		Pump();
		Assert.Equal(0, view.Scroll.VerticalOffset);
		Wheel(-120);
		Pump();
		Assert.InRange(view.Scroll.VerticalOffset, 63.5, 64.5);
		snap = false;
		if (SystemParameters.ClientAreaAnimation) Wheel(-120);
		view.Release();
		Pump();
		Assert.InRange(view.Scroll.VerticalOffset, 63.5, 64.5);
	});

	[Fact]
	public void SpringMovesTheClipAndHitAreaWithoutRearrangingTheHost() => RunSta(() =>
	{
		var view = new TrayCardView(ThemePalette.Resolve("black", "blue"), TrayCardKind.Battery, new WindowIconService(), () => { });
		view.BatteryControls(_ => { })(new(true, 79, true, false), "", "Balanced");
		var host = new Canvas { Width = 400, Height = 400, Children = { view } };
		using var source = new HwndSource(new HwndSourceParameters("Card") { WindowStyle = 0, ParentWindow = new IntPtr(-3) });
		source.RootVisual = host;
		Arrange(host);
		view.SetFrame(200, 100, .75, 0, 90, 175);
		Assert.True(host.IsArrangeValid && view.IsMeasureValid && view.Body.IsArrangeValid);
		host.UpdateLayout();
		Assert.NotNull(host.InputHitTest(new Point(155, 200)));
		Assert.Null(host.InputHitTest(new Point(155, 285)));
		Assert.Null(host.InputHitTest(new Point(90, 175)));
		view.SetFrame(140, 80, .5, 0, 195, 195);
		Assert.True(host.IsArrangeValid && view.IsMeasureValid && view.Body.IsArrangeValid);
		host.UpdateLayout();
		Assert.Null(host.InputHitTest(new Point(155, 200)));
		Assert.NotNull(host.InputHitTest(new Point(275, 210)));
	});

	[Fact]
	public void IncomingPageCannotFlashAtFullSizeWhenLayoutRunsAfterTheSpring() => RunSta(() =>
	{
		var view = new TrayCardView(ThemePalette.Resolve("black", "lilac"), TrayCardKind.Network, new WindowIconService(), () => { });
		view.NetworkControls(false, () => { }, _ => { }, _ => { }, () => { });
		view.SetFrame(280, 110, 0, 22);
		Arrange(view);
		Assert.Equal(110, view.BackdropShape(0, 0, 1).Bounds.Height);
		Assert.Equal(0, Assert.IsType<Grid>(view.Body.Parent).Opacity);
	});

	[Fact]
	public void SoundCardShowsFullEndpointNamesAndSelectsTheMatchingDevice() => RunSta(() =>
	{
		var sound = new TrayCardView(ThemePalette.Resolve("black", "lilac"), TrayCardKind.Sound, new WindowIconService(), () => { });
		sound.SoundControls(() => { }, _ => { }, () => false, () => { });
		AudioOutput[] outputs =
		[
			new("steam-speakers", "扬声器", false, "扬声器 (Steam Streaming Speakers)"),
			new("steam-mic", "扬声器", true, "扬声器 (Steam Streaming Microphone)"),
			new("realtek", "扬声器 (Realtek(R) Audio)", false, "扬声器 (Realtek(R) Audio)"),
			new("custom", "USB Audio", false)
		];
		string? selected = null;
		sound.ShowOutputs(outputs, output => selected = output.Id);
		Arrange(sound);
		string[][] labels = [["扬声器", "Steam Streaming Speakers"], ["扬声器", "Steam Streaming Microphone"],
			["扬声器", "Realtek(R) Audio"], ["USB Audio"]];
		for (int i = 0; i < outputs.Length; i++)
		{
			var item = Assert.IsType<Border>(sound.List.Children[i]);
			var row = Assert.IsType<DockPanel>(item.Child);
			var captions = Visuals(row).OfType<TextBlock>().ToArray();
			Assert.Equal(labels[i], captions.Select(caption => caption.Text));
			foreach (var caption in captions)
			{
				var text = new FormattedText(caption.Text, System.Globalization.CultureInfo.CurrentCulture, caption.FlowDirection,
					new Typeface(caption.FontFamily, caption.FontStyle, caption.FontWeight, caption.FontStretch), caption.FontSize, caption.Foreground, 1);
				Assert.True(text.Width <= caption.ActualWidth, $"{caption.Text} needs {text.Width:F1} DIP, has {caption.ActualWidth:F1} DIP");
			}
			Assert.StartsWith(i == 3 ? "USB Audio" : outputs[i].Full, AutomationProperties.GetName(item));
			Assert.Equal(outputs[i].IsDefault ? 3 : 2, row.Children.Count);
			Click(item);
			Assert.Equal(outputs[i].Id, selected);
		}
	});

	[Fact]
	public void VolumeSyncKeepsSettingsIndependentOfTheMixerAndScrollableOutputs() => RunSta(() =>
	{
		bool mixer = false;
		int muted = 0, level = -1;
		var sound = new TrayCardView(ThemePalette.Resolve("black", "purple"), TrayCardKind.Sound, new WindowIconService(), () => { });
		var update = sound.SoundControls(() => muted++, value => level = value, () => mixer, () => { });
		var outputs = Enumerable.Range(0, 10).Select(i => new AudioOutput(i.ToString(), "Speaker " + i, i == 2)).ToArray();
		sound.ShowOutputs(outputs, _ => { });
		update(new VolumeSnapshot(.42f, true), false);
		Arrange(sound);
		Assert.True(sound.Scroll.ScrollableHeight > 0);
		var slider = Assert.Single(sound.Body.Children.OfType<CompactSlider>());
		Assert.Equal((-1, 42), (level, slider.Value));
		slider.Value = 34;
		Assert.Equal(34, level);
		var section = Assert.Single(sound.Body.Children.OfType<TextBlock>());
		string title = section.Text;
		var switcher = sound.Body.Children.OfType<Border>().First(b => b.Child is DockPanel);
		Click(switcher);
		Assert.Equal(title, section.Text);
		mixer = true;
		Click(switcher);
		Assert.NotEqual(title, section.Text);
		Click(switcher);
		Assert.Equal(title, section.Text);
		Click(Assert.Single(sound.Body.Children.OfType<DockPanel>()).Children[0]);
		Assert.Equal(1, muted);
	});

	[Fact]
	public void AppMixerRetainsControlsAndOnlyWritesBackUserInput() => RunSta(() =>
	{
		var card = new TrayCardView(ThemePalette.Resolve("black", "lilac"), TrayCardKind.Sound, new WindowIconService(), () => { });
		var changes = new List<(int, int)>();
		var mutes = new List<int>();
		var update = card.AppVolumeControls(mutes.Add, (id, value) => changes.Add((id, value)));
		var a = new AppVolume(1, "a", "Application A", new(.42f, false));
		var b = new AppVolume(2, "b", "Application B", new(.66f, false));
		update([a, b]);
		var row = Assert.IsType<DockPanel>(card.List.Children[1]);
		var button = Assert.IsType<Border>(row.Children[0]);
		var glyph = button.Child;
		var slider = Assert.IsType<CompactSlider>(row.Children[2]);
		update([a, b]);
		Assert.Same(glyph, button.Child);
		update([b with { Volume = new(.35f, true) }, new(3, "c", "Application C", new(.22f, false))]);
		Assert.Same(row, card.List.Children[0]);
		Assert.Same(slider, row.Children[2]);
		Assert.NotSame(glyph, button.Child);
		Assert.Equal(35, slider.Value);
		Assert.Empty(changes);
		Click(button);
		slider.Value = 37;
		Assert.Equal([2], mutes);
		Assert.Equal([(2, 37)], changes);
		update([]);
		Assert.IsType<TextBlock>(Assert.Single(card.List.Children.Cast<UIElement>()));
		update([b]);
		Assert.IsType<DockPanel>(Assert.Single(card.List.Children.Cast<UIElement>()));
	});

	[Fact]
	public void ControlCenterSyncDoesNotWriteBackAndActionsTargetTheChosenDevice() => RunSta(() =>
	{
		int brightness = -1, volume = -1;
		string? network = null, settings = null;
		var view = new TrayCardView(ThemePalette.Resolve("glass", "teal"), TrayCardKind.ControlCenter, new WindowIconService(), () => { });
		var ui = view.ControlCenterControls(new TrayCardView.CenterActions(uri => settings = uri, () => { }, () => { }, () => { }, () => { }, () => { },
			value => brightness = value, value => volume = value, target => network = target.Name, () => { }));
		var state = new TrayCardView.CenterState(true, true, null, false, new BrightnessSnapshot(true, 90), new VolumeSnapshot(.68f, true));
		ui.Update(state, false);
		ui.Networks(new WifiReading(WifiAccess.Ready, [new("Secured", 70, true, false), new("Active", 50, true, true)]));
		Arrange(view);
		var meters = view.Body.Children.OfType<Border>().Select(b => b.Child).OfType<DockPanel>()
			.Where(p => p.Children.OfType<CompactSlider>().Any()).ToArray();
		var sliders = meters.Select(p => p.Children.OfType<CompactSlider>().Single()).ToArray();
		var amounts = meters.Select(p => p.Children.OfType<TextBlock>().Single()).ToArray();
		var night = Assert.IsType<Border>(view.Body.Children.OfType<UniformGrid>().First().Children[2]);
		var nightLabels = Assert.IsType<DockPanel>(night.Child).Children.OfType<StackPanel>().Single();
		Assert.Equal(TrayCardView.L("前往设置", "Settings"), Assert.IsType<TextBlock>(nightLabels.Children[1]).Text);
		Click(night);
		Assert.Equal("ms-settings:nightlight", settings);
		Assert.Equal([90, 68], sliders.Select(slider => slider.Value));
		Assert.Equal(["90%", "68%"], amounts.Select(label => label.Text));
		ui.Update(state, false);
		Assert.True(view.IsMeasureValid);
		Assert.All(amounts, label => Assert.True(label.IsMeasureValid));
		Assert.Equal((-1, -1), (brightness, volume));
		sliders[1].Value = 70;
		Assert.Equal((-1, 70), (brightness, volume));
		Assert.Equal("70%", amounts[1].Text);
		ui.Update(state, false);
		Assert.Equal((68, "68%"), (sliders[1].Value, amounts[1].Text));
		ui.Update(state with { Brightness = new BrightnessSnapshot(false, 0) }, false);
		Assert.False(sliders[0].IsEnabled);
		Assert.Equal("—", amounts[0].Text);
		ui.Update(state, false);
		Assert.True(sliders[0].IsEnabled);
		Assert.Equal((90, "90%"), (sliders[0].Value, amounts[0].Text));
		Assert.Equal((-1, 70), (brightness, volume));
		ui.Wifi();
		Click(view.List.Children[0]);
		Assert.Equal("Active", network);
		Click(view.List.Children[1]);
		Assert.Equal("ms-availablenetworks:", settings);
		ui.Update(state with { Wifi = false }, false);
		ui.Networks(new WifiReading(WifiAccess.Ready, [new("Stale", 90, true, true)]));
		Assert.Equal(TrayCardView.L("已关闭", "Off"), ui.Status.Text);
		ui.Update(state, false);
		Assert.Empty(ui.Status.Text);
		int stops = 0;
		view.Released += () => stops++;
		view.Release();
		Assert.Equal(1, stops);
		Assert.False(view.Active || view.IsEnabled || view.IsHitTestVisible);
	});

	[Fact]
	public void MoreControlsReadOnDemandAndDistinguishTogglesFromWindowsLaunchers() => RunSta(() =>
	{
		int dismissed = 0;
		var reads = new List<ControlAction>();
		var opened = new List<ControlAction>();
		var changes = new List<(ControlAction, bool)>();
		var view = new TrayCardView(ThemePalette.Resolve("black", "lilac"), TrayCardKind.ControlCenter, new WindowIconService(), () => dismissed++);
		view.ControlCenterControls(null, new TrayCardView.CenterSystemActions(action =>
		{
			reads.Add(action);
			return Task.FromResult(action switch
			{
				ControlAction.MobileHotspot => new ControlActionState(false, true),
				ControlAction.EnergySaver => new ControlActionState(true, false),
				_ => default
			});
		}, (action, enable) =>
		{
			changes.Add((action, enable));
			return Task.FromResult(enable ? new ControlActionState(true, true) : default);
		}, action =>
		{
			opened.Add(action);
			if (action == ControlAction.AirplaneMode) return Task.FromException<bool>(new UnauthorizedAccessException());
			return Task.FromResult(action == ControlAction.Project);
		}));
		Assert.Empty(reads);
		var extra = view.Body.Children.OfType<UniformGrid>().Last();
		Assert.Empty(extra.Children.Cast<UIElement>());
		var more = view.Body.Children.OfType<Border>().Last();
		Click(more);
		Assert.Equal(Enum.GetValues<ControlAction>(), reads.Order());
		UIElement Button(ControlAction action) => extra.Children[reads.IndexOf(action)];
		var hotspot = Button(ControlAction.MobileHotspot);
		Assert.Equal(TrayCardView.L("已关闭", "Off"), AutomationProperties.GetHelpText(hotspot));
		Click(hotspot);
		Assert.Equal(TrayCardView.L("已开启", "On"), AutomationProperties.GetHelpText(hotspot));
		Click(hotspot);
		Assert.Equal(TrayCardView.L("请前往设置", "Use settings"), AutomationProperties.GetHelpText(hotspot));
		Click(hotspot);
		Assert.Equal(TrayCardView.L("无法打开", "Can't open"), AutomationProperties.GetHelpText(hotspot));
		Click(Button(ControlAction.AirplaneMode));
		Assert.Equal(TrayCardView.L("无法打开", "Can't open"), AutomationProperties.GetHelpText(Button(ControlAction.AirplaneMode)));
		Click(Button(ControlAction.NearbySharing));
		Click(Button(ControlAction.EnergySaver));
		Click(Button(ControlAction.Cast));
		Assert.Equal(0, dismissed);
		Click(Button(ControlAction.Project));
		Assert.Equal(1, dismissed);
		Assert.Equal([(ControlAction.MobileHotspot, true), (ControlAction.MobileHotspot, false)], changes);
		Assert.Equal([ControlAction.MobileHotspot, ControlAction.AirplaneMode, ControlAction.NearbySharing,
			ControlAction.EnergySaver, ControlAction.Cast, ControlAction.Project], opened);
	});

	[Fact]
	public void PendingControlsShowProgressAndRetryWithoutGuessingDeviceState() => RunSta(() =>
	{
		var reading = new TaskCompletionSource<ControlActionState>();
		var setting = new TaskCompletionSource<ControlActionState>();
		var requests = new List<bool>();
		var view = new TrayCardView(ThemePalette.Resolve("black", "lilac"), TrayCardKind.ControlCenter, new WindowIconService(), () => { });
		var ui = view.ControlCenterControls(null, new TrayCardView.CenterSystemActions(
			action => action == ControlAction.MobileHotspot ? reading.Task : Task.FromResult(default(ControlActionState)),
			(_, enable) =>
			{
				requests.Add(enable);
				return requests.Count == 1 ? setting.Task : Task.FromResult(new ControlActionState(enable, true));
			}, _ => throw new InvalidOperationException()));
		ui.More();
		var hotspot = view.Body.Children.OfType<UniformGrid>().Last().Children[0];
		Assert.False(hotspot.IsEnabled);
		Assert.Equal(TrayCardView.L("读取中…", "Checking…"), AutomationProperties.GetHelpText(hotspot));
		reading.SetResult(new(false, true));
		Assert.True(hotspot.IsEnabled);
		Click(hotspot);
		Click(hotspot);
		Assert.Equal([true], requests);
		Assert.Equal(TrayCardView.L("正在开启…", "Turning on…"), AutomationProperties.GetHelpText(hotspot));
		setting.SetResult(new(false, true));
		Assert.Equal(TrayCardView.L("失败 · 重试", "Failed · Retry"), AutomationProperties.GetHelpText(hotspot));
		Click(hotspot);
		Assert.Equal([true, true], requests);
		Assert.Equal(TrayCardView.L("已开启", "On"), AutomationProperties.GetHelpText(hotspot));
	});

	[Fact]
	public void ControlInFlightIgnoresRepeatedClicksAndCannotDismissAReplacementCard() => RunSta(() =>
	{
		int launched = 0, dismissed = 0;
		var launch = new TaskCompletionSource<bool>();
		var view = new TrayCardView(ThemePalette.Resolve("black", "lilac"), TrayCardKind.ControlCenter, new WindowIconService(), () => dismissed++);
		var ui = view.ControlCenterControls(null, new TrayCardView.CenterSystemActions(_ => Task.FromResult(default(ControlActionState)),
			(_, _) => throw new InvalidOperationException(), _ => { launched++; return launch.Task; }));
		ui.More();
		var action = view.Body.Children.OfType<UniformGrid>().Last().Children[0];
		Click(action);
		Click(action);
		Assert.Equal(1, launched);
		view.Release();
		launch.SetResult(true);
		Assert.Equal(0, dismissed);
	});

	[Fact]
	public void InputPickerKeepsTheSelectedKeyboardAndTargetsTheChosenLayout() => RunSta(() =>
	{
		int dismissed = 0, toggled = 0;
		long selected = -1;
		var input = new TrayCardView(ThemePalette.Resolve("black", "lilac"), TrayCardKind.Input, new WindowIconService(), () => dismissed++);
		input.InputControls([(0x08040804, "微软拼音"), (0x04090409, "English (US)")], 0x08040804, id => selected = id, () => toggled++);
		Arrange(input);
		Assert.Equal(320, input.ActualWidth);
		Assert.Equal(2, input.List.Children.Count);
		var current = Assert.IsType<Border>(input.List.Children[0]);
		Assert.Equal(3, Assert.IsType<DockPanel>(current.Child).Children.Count);
		Click(current);
		Assert.Equal((1, -1L), (dismissed, selected));
		Click(input.List.Children[1]);
		Assert.Equal((2, 0x04090409L), (dismissed, selected));
		Click(input.Body.Children.OfType<Border>().First(b => b.Child is DockPanel));
		Assert.Equal((3, 1, 0x04090409L), (dismissed, toggled, selected));
	});

	[Fact]
	public void BluetoothShowsTheIslandRowsWithoutIssuingPendingOrPassiveActions() => RunSta(() =>
	{
		var bluetooth = new TrayCardView(ThemePalette.Resolve("purewhite", "lilac"), TrayCardKind.Bluetooth, new WindowIconService(), () => { });
		int toggles = 0, connects = 0;
		var toggle = bluetooth.BluetoothControls(() => toggles++, () => { });
		toggle.SetChecked(true, false);
		bluetooth.ShowBluetoothRows([(new ControlListRow("Speakers", "Connected · 82%", true), () => connects++),
			(new ControlListRow("Keyboard", "Connecting…", Busy: true), null)], "");
		Arrange(bluetooth);
		Assert.Equal(0, toggles);
		Assert.False(bluetooth.List.Children[1].IsEnabled);
		Click(bluetooth.List.Children[0]);
		Assert.Equal(1, connects);
		bluetooth.ShowBluetoothRows([], "Looking for devices…");
		Assert.IsType<TextBlock>(Assert.Single(bluetooth.List.Children.Cast<UIElement>()));
	});

	[Fact]
	public void BatteryHeadingFollowsLivePowerWithoutRebuildingTheModeList() => RunSta(() =>
	{
		var card = new TrayCardView(ThemePalette.Resolve("black", "blue"), TrayCardKind.Battery, new WindowIconService(), () => { });
		var update = card.BatteryControls(_ => { });
		var glyph = Assert.Single(Visuals(card.Body).OfType<Image>());
		Color Pixel(int x)
		{
			var image = Assert.IsAssignableFrom<BitmapSource>(glyph.Source);
			var pixel = new byte[4];
			image.CopyPixels(new Int32Rect(x, image.PixelHeight / 2, 1, 1), pixel, 4, 0);
			return Color.FromArgb(pixel[3], pixel[2], pixel[1], pixel[0]);
		}
		update(new(true, 79, true, false), "", "Balanced");
		var row = card.List.Children[0];
		Assert.True(Pixel(16).G > Pixel(16).R);
		Assert.Equal(0, Pixel(43).A);
		var plugged = glyph.Source;
		update(new(true, 79, true, true), "", "Balanced");
		Assert.Same(plugged, glyph.Source);
		Assert.Contains(Visuals(card.Body).OfType<TextBlock>(), t => t.Text == TrayCardView.L("正在充电", "Charging"));
		update(new(true, 10, false, false), "", "Balanced");
		Assert.True(Pixel(13).R > Pixel(13).G);
		Assert.Equal(0, Pixel(16).A);
		update(new(true, 0, false, false, PercentKnown: false), "", "Balanced");
		Assert.Equal(0, Pixel(13).A);
		Assert.Contains(Visuals(card.Body).OfType<TextBlock>(), t => t.Text == "—");
		Assert.Same(row, card.List.Children[0]);
	});

	[Fact]
	public void NetworkAndPowerHaveTheirOwnActionsAndDoNotWriteBackDuringRefresh() => RunSta(() =>
	{
		var palette = ThemePalette.Resolve("black", "lilac");
		var battery = new TrayCardView(palette, TrayCardKind.Battery, new WindowIconService(), () => { });
		int mode = -1;
		var update = battery.BatteryControls(i => mode = i);
		update(new PowerSnapshot(true, 82, false, false), "5 h", "Better performance");
		Arrange(battery);
		Assert.Equal(320, battery.ActualWidth);
		Assert.Equal(3, battery.List.Children.Count);
		Assert.Equal(-1, mode);
		var selected = Assert.IsType<Border>(battery.List.Children[1]);
		Assert.Equal(3, Assert.IsType<DockPanel>(selected.Child).Children.Count);
		Click(battery.List.Children[2]);
		Assert.Equal(2, mode);
		update(new PowerSnapshot(true, 0, true, false, PercentKnown: false), "", "");
		Assert.IsType<TextBlock>(Assert.Single(battery.List.Children.Cast<UIElement>()));

		string? network = null, uri = null;
		int toggles = 0, scans = 0;
		var wifi = new TrayCardView(palette, TrayCardKind.Network, new WindowIconService(), () => { });
		var ui = wifi.NetworkControls(false, () => toggles++, s => uri = s, n => network = n.Name, () => scans++);
		ui.Toggle.SetChecked(true, false);
		ui.Networks(new WifiReading(WifiAccess.Ready, [new("Guest", 96, false, false), new("Active", 60, true, true)]));
		Arrange(wifi);
		Assert.Equal(0, toggles);
		Click(wifi.List.Children[0]);
		Assert.Equal("Active", network);
		ui.Networks(new WifiReading(WifiAccess.Ready, []));
		Click(wifi.List.Children[0]);
		Assert.Equal(1, scans);
		ui.Networks(new WifiReading(WifiAccess.Denied, []));
		Click(wifi.List.Children[0]);
		Assert.Equal("ms-settings:network", uri);
		wifi.Release();
		ui.Networks(new WifiReading(WifiAccess.Ready, [new("Guest", 96, false, false), new("Active", 60, true, true)]));
		Assert.Single(wifi.List.Children.Cast<UIElement>());
	});

	[Fact]
	public void UnchangedWifiReadingsKeepRowsAndResetConnectionFeedback() => RunSta(() =>
	{
		var card = new TrayCardView(ThemePalette.Resolve("black", "lilac"), TrayCardKind.Network, new WindowIconService(), () => { });
		WifiNetwork chosen = default;
		var ui = card.NetworkControls(false, () => { }, _ => { }, n => chosen = n, () => { });
		string title = ui.Status.Text;
		var network = new WifiNetwork("Studio", 85, true, false, "Original profile");
		ui.Networks(new(WifiAccess.Ready, [network]));
		var first = Assert.IsType<Border>(card.List.Children[0]);
		var info = Assert.IsType<TextBlock>(Assert.IsType<DockPanel>(first.Child).Children[1]);
		string saved = info.Text;
		Click(first);
		Assert.Equal(network, chosen);
		Assert.NotEqual(saved, info.Text);
		ui.Status.Text = "Connection failed";
		ui.Networks(new(WifiAccess.Ready, [network]));
		Assert.Same(first, card.List.Children[0]);
		Assert.Equal(saved, info.Text);
		Assert.Equal(title, ui.Status.Text);

		network = network with { Profile = "New profile" };
		ui.Networks(new(WifiAccess.Ready, [network]));
		var replacement = card.List.Children[0];
		Assert.NotSame(first, replacement);
		Click(replacement);
		Assert.Equal(network, chosen);
		ui.Networks(null);
		card.List.Children.Clear();
		ui.Networks(new(WifiAccess.Ready, [network]));
		Assert.NotSame(replacement, Assert.Single(card.List.Children.Cast<UIElement>()));
	});

	[Fact]
	public void CenterWifiReusesItsRowsOnReopenButNotAfterPowerOff() => RunSta(() =>
	{
		var card = new TrayCardView(ThemePalette.Resolve("black", "lilac"), TrayCardKind.ControlCenter, new WindowIconService(), () => { });
		var ui = card.ControlCenterControls(null);
		var state = new TrayCardView.CenterState(true, true, false, false, default, default);
		WifiReading Reading() => new(WifiAccess.Ready, [new("Studio", 95, true, true)]);
		ui.Update(state, false);
		ui.Networks(Reading());
		ui.Wifi();
		var first = Assert.Single(card.List.Children.Cast<UIElement>());
		ui.Wifi();
		ui.Networks(Reading());
		ui.Wifi();
		Assert.Same(first, Assert.Single(card.List.Children.Cast<UIElement>()));
		Assert.Equal("Studio", ui.Status.Text);
		ui.Update(state with { Wifi = false }, false);
		card.List.Children.Clear();
		ui.Update(state, false);
		ui.Networks(Reading());
		Assert.NotSame(first, Assert.Single(card.List.Children.Cast<UIElement>()));
	});

	private static void Click(UIElement target) => target.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });

	private static IEnumerable<DependencyObject> Visuals(DependencyObject root)
	{
		yield return root;
		for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
			foreach (var child in Visuals(VisualTreeHelper.GetChild(root, i)))
				yield return child;
	}

	private static void Arrange(FrameworkElement element)
	{
		element.Measure(new Size(element.Width, double.PositiveInfinity));
		element.Arrange(new Rect(element.DesiredSize));
		element.UpdateLayout();
	}

	private static RenderTargetBitmap Render(FrameworkElement element)
	{
		var image = new RenderTargetBitmap((int)element.ActualWidth, (int)element.ActualHeight, 96, 96, PixelFormats.Pbgra32);
		image.Render(element);
		return image;
	}

	private static void RunSta(Action check)
	{
		Exception? failure = null;
		Thread thread = new(() =>
		{
			try { check(); }
			catch (Exception error) { failure = error; }
		});
		thread.SetApartmentState(ApartmentState.STA);
		thread.Start();
		Assert.True(thread.Join(10000));
		if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
	}
}
