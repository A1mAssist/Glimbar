using System.Diagnostics;
using Glimbar.App;
using Glimbar.App.Features.Display;
using Glimbar.App.Features.Hud;
using Glimbar.App.Features.Notifications;
using Glimbar.App.Runtime;
using Glimbar.Core.Notifications;
using Glimbar.Platform;
using Glimbar.Platform.Graphics;
using Glimbar.Platform.Interop;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Services.Integrations;
using Glimbar.Windowing;
using SkiaSharp;
using Xunit;

namespace Glimbar.Rendering.Tests;

public sealed class NotificationBannerTests : IDisposable
{
	private readonly RuntimeSettingsStore _store = new(new AppSettings { TaskbarFlashAlerts = false }, () => throw new InvalidOperationException());
	private readonly IslandWindow _window = new(IslandMetrics.Default, default, true);
	private readonly HudCoordinator _hud;
	private readonly NotificationCoordinator _notices;
	private readonly DisplayCoordinator _display;

	public NotificationBannerTests()
	{
		var clock = new Stopwatch();
		var metrics = IslandMetrics.Default;
		var redraw = new RedrawRequest();
		_hud = new HudCoordinator(_store, clock, action => action());
		_notices = new NotificationCoordinator(_store, clock, metrics.HudSeconds, metrics.NotificationSeconds, [_window], _hud);
		// Only the display's redraw signal is needed.
		_display = new DisplayCoordinator(_store, [_window], clock, metrics, null!, null!, null!, null!, null!, null!, null!, null!,
			_notices, _hud, null!, null!, null!, null!, null!, null!, null!, null!, null!);
		_display.AttachCollaborators(redraw, null!, null!, null!);
		_hud.AttachCollaborators(_display, redraw);
		_notices.AttachCollaborators(_display, null!, null!, null!);
		_window.Renderer.Theme = ThemePalette.Resolve("black", "blue");
		Point(0, 240); // The frame loop samples the pointer before delivering a banner.
	}

	public void Dispose()
	{
		_notices.Dispose();
		_hud.Dispose();
		_window.Dispose();
		_store.Dispose();
	}

	private void Draw(double now)
	{
		var notices = _notices.HudNotices;
		_window.UpdateHud(_hud.Remaining(now) > 0, _hud.Kind, notices.Current);
		var panel = _window.PanelController;
		panel.SnapToTargets();
		using var surface = SKSurface.Create(new SKImageInfo(500, 120));
		// Before placement the zero-width stage is centered on the origin.
		surface.Canvas.Translate(250, 0);
		var hud = new HudContent(_hud.Kind, default, default, default, default, notices.Current,
			stackIndex: notices.Index, stackCount: notices.Count) { Suppressed = !_notices.CanPresentOn(_window, _hud.Kind) };
		_window.Renderer.DrawFrame(surface.Canvas, 1, _window.StageWidth, panel, MediaSnapshot.Empty, null, hud,
			PanelContent.Empty, DateTimeOffset.UnixEpoch, now);
	}

	private void Point(double now, int x = 0, bool visible = true, bool leftDown = false, bool windowDragged = false)
	{
		_window.UpdatePointer(now, out _, true, new PixelPoint { X = x, Y = 20 }, leftDown, visible, windowDragged);
		_notices.ProcessHudQueue(now);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void BannerUnderAStationaryPointerPassesThroughUntilThePointerMoves(bool alreadyOpen)
	{
		var overlay = _window.Overlay;
		overlay.QuitOnDestroy = false;
		overlay.Create(-30000, -30000, 500, 120);
		bool PassesThrough() => (Win32NativeApi.GetWindowLongPtr(overlay.Handle, -20) & 0x20) != 0;
		_window.SetOpen(alreadyOpen);
		Point(0);
		int clicks = 0;
		_notices.Show("Chat", "Message", () => clicks++);
		_notices.ProcessHudQueue(0);
		if (alreadyOpen)
		{
			Assert.False(_hud.IsNotificationVisible(0));
			_window.SetOpen(false);
			_notices.ProcessHudQueue(0);
		}
		Draw(0);
		Assert.NotEqual(overlay.Handle, Win32NativeApi.GetForegroundWindow());
		Assert.True(PassesThrough());
		Point(0.2);
		Assert.True(PassesThrough());
		Assert.False(_window.HitTestClient(0, 20));
		Assert.False(_hud.NotificationPaused);

		Point(0.3, 10);
		Assert.False(PassesThrough());
		Assert.True(_hud.NotificationPaused);
		Point(0.4, 240);
		Assert.True(PassesThrough());
		Point(0.5);
		_window.UpdatePointer(0.51, out _, false, default, false, false, false);
		Assert.True(PassesThrough());
		Point(0.52);
		Assert.True(PassesThrough());
		Point(0.53, 1);
		_window.HitClicked += (window, hit, _, _) =>
		{
			if (hit.Kind == IslandHit.Notification) _notices.ActivateHudNotice(window);
		};
		// WM_MOUSEACTIVATE must deliver the click without activating the overlay (MA_NOACTIVATE).
		Assert.Equal((nint)3, Win32NativeApi.SendMessage(overlay.Handle, 0x21, overlay.Handle, (0x201 << 16) | 1));
		Win32NativeApi.SendMessage(overlay.Handle, 0x201, 1, 20 << 16);
		Point(0.6, leftDown: true);
		Assert.False(PassesThrough());
		Assert.Equal(0, clicks);
		Win32NativeApi.SendMessage(overlay.Handle, 0x202, 0, 20 << 16);
		Assert.Equal(1, clicks);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void DragStartedElsewhereDoesNotEngageTheBanner(bool windowDragged)
	{
		_notices.Show("Chat", "Message");
		_notices.ProcessHudQueue(0);
		Draw(0);
		Point(0.1, leftDown: true, windowDragged: windowDragged);
		Assert.False(_hud.NotificationPaused);
		Point(0.2);
		Assert.False(_window.HitTestClient(0, 20));
		Point(0.3, 5);
		Assert.True(_window.HitTestClient(5, 20));
	}

	[Theory]
	[InlineData(Occlusion.Clear)]
	[InlineData(Occlusion.Fullscreen)]
	public void GamesHaveTheirOwnAlertPolicyForHiddenIslandsAndVisibleStrips(Occlusion cover)
	{
		_window.IsGame = _window.IsFullscreenOrGame = true;
		_window.CurrentOcclusion = cover;
		foreach (bool enabled in new[] { false, true })
		{
			_store.Current.NotificationsInGames = enabled;
			_store.Current.NotificationsInFullscreen = !enabled;
			Assert.Equal((true, enabled), _display.FullscreenHudTargets());
			Assert.Equal(enabled, _display.CanRevealFullscreenHud(HudKind.Notification, NotificationSourceKind.AppAlert));
			Assert.Equal(enabled, _display.CanRevealFullscreenHud(HudKind.Notification, NotificationSourceKind.System));
			Assert.Equal(enabled, _notices.CanPresentOn(_window));
			Assert.Equal(enabled, _notices.CanPresentOn(_window, HudKind.Reminder));
			Assert.Equal(enabled, _notices.CanPresentOn(_window, HudKind.TimerDone));
			Assert.True(_notices.CanPresentOn(_window, HudKind.Volume));
			Assert.True(_notices.CanPresentOn(_window, HudKind.Brightness));
		}
		_window.IsGame = false;
		Assert.Equal(cover != Occlusion.Fullscreen, _notices.CanPresentOn(_window, HudKind.TimerDone));
	}

	[Fact]
	public void BlockedGameNoticesStayInHistoryWithoutInterruptingVolume()
	{
		_window.IsGame = true;
		_store.Current.NotificationsInFullscreen = true;
		_hud.Show(HudKind.Volume, 1.4f);
		_notices.Show("Chat", "Message");
		_notices.ProcessHudQueue(0);
		Assert.Equal(HudKind.Volume, _hud.Kind);
		Assert.Single(_notices.Queue.Snapshot);
	}

	[Fact]
	public void SwitchingToAGameDropsTheBannerHitRegionEvenWhileTheHudIsStillOpen()
	{
		_notices.Show("Chat", "Message");
		_notices.ProcessHudQueue(0);
		Draw(0);
		Point(0.05);
		Assert.True(_window.HitTestClient(0, 20));
		_window.IsGame = true;
		Draw(0.1);
		Assert.False(_window.HitTestClient(0, 20));
		Assert.Single(_notices.Queue.Snapshot);
	}

	[Theory]
	[InlineData(false, 2.5, 0.5, 2)]
	[InlineData(true, 4, 3.9, 0.8)]
	public void OnlyTheRenderedBannerPausesAndLeavingResumesTheRemainingTime(bool longer, double duration, double enter, double remaining)
	{
		_store.Current.LongerNotices = longer;
		_notices.Show("Mail", "Read this");
		_notices.ProcessHudQueue(0);
		Assert.Equal(duration, _hud.VisibleUntil);
		Draw(0);
		Point(enter);
		Assert.True(_window.HitTestClient(0, 20));
		Assert.False(_window.HitTestClient(240, 20));
		Point(120);
		Assert.True(_hud.NotificationPaused);
		Assert.False(_window.IsOpen);
		Assert.Null(_window.GetHoverRemainingSeconds(120));
		Point(121, 240);
		Assert.Equal(remaining, _hud.Remaining(121), 5);
		Assert.False(_hud.IsNotificationVisible(121 + remaining));
	}

	[Fact]
	public void AFullStackCannotStealTheClickAndTheNextNoticeReusesTheOpenBanner()
	{
		var clicks = new List<int>();
		_notices.Show("Chat", "First", () => { clicks.Add(0); _notices.ActivateHudNotice(_window); });
		_notices.ProcessHudQueue(0);
		Draw(0);
		var first = _window.HudNotification;
		foreach (int id in Enumerable.Range(1, 12)) _notices.Show("Chat", id.ToString(), () => clicks.Add(id));
		Point(0.2);
		Assert.Same(first, _notices.CurrentHudNotification);
		Assert.Equal(9, _notices.HudNotices.Count);
		Assert.Equal(8, _notices.HudNotices.Index);
		Draw(0.2);
		_notices.ActivateHudNotice(_window);
		Assert.Equal([0], clicks);
		Point(0.3);
		Assert.Equal("12", _notices.CurrentHudNotification!.Body);
		_window.UpdateHud(true, _hud.Kind, _notices.CurrentHudNotification);
		Assert.Equal(1f, _window.PanelController.HudProgress);
		Draw(0.3);
		Assert.False(_window.IsOpen);
	}

	[Fact]
	public void ADeliveryOnTheLeaveFrameCannotShortenTheGracePeriod()
	{
		_notices.Show("Chat", "First");
		_notices.ProcessHudQueue(0);
		Draw(0);
		Point(2.4);
		_notices.Show("Chat", "Second");
		Point(3, 240);
		Assert.Equal("First", _notices.CurrentHudNotification!.Body);
		Assert.Equal(0.8, _hud.Remaining(3), 5);
		Point(3.81, 240);
		Assert.Equal("Second", _notices.CurrentHudNotification!.Body);
	}

	[Fact]
	public void ClickReturnsToTheTwoActivitiesAndRequiresExitBeforeHoverCanOpenAgain()
	{
		var panel = _window.PanelController;
		panel.SetMediaSessionAvailable(true);
		panel.SetMediaPlaying(true);
		panel.SetFocusTimerActive(true);
		panel.SnapToTargets();
		var slots = (panel.PrimaryActivity, panel.CompanionActivity);
		Assert.NotEqual(Glimbar.Core.Activities.IslandActivity.None, panel.CompanionActivity);
		int clicks = 0;
		_notices.Show("Chat", "Message", () => clicks++);
		_notices.ProcessHudQueue(0);
		Draw(0);
		Point(0.1);
		_notices.ActivateHudNotice(_window);
		Draw(0.2);
		Point(0.2);
		Point(2);
		Assert.Equal(1, clicks);
		Assert.Equal(IslandMode.Compact, panel.Mode);
		Assert.Equal(slots, (panel.PrimaryActivity, panel.CompanionActivity));
		Point(2.1, 240);
		Point(2.2);
		Point(4);
		Assert.True(_window.IsOpen);
	}

	[Fact]
	public void WaitingNoticeStartsAfterGracePeriodAndWheelAndSwipeKeepTheirTargets()
	{
		int clicked = 0;
		_notices.Show("Chat", "One", () => clicked = 1);
		_notices.ProcessHudQueue(0);
		Draw(0);
		Point(2.4);
		_notices.Show("Chat", "Two", () => clicked = 2);
		Point(10);
		Point(11, 240);
		Point(11.7, 240);
		Assert.Equal("One", _notices.CurrentHudNotification!.Body);
		Point(11.9, 240);
		Assert.Equal("Two", _notices.CurrentHudNotification!.Body);
		Assert.Equal(2.5, _hud.Remaining(11.9));
		Draw(11.9);
		Point(12);
		_notices.HandleHudWheel(-120);
		Assert.Equal("One", _notices.CurrentHudNotification!.Body);
		_notices.ActivateHudNotice(_window); // The old hit must not activate the newly selected item.
		Assert.Equal(0, clicked);
		_window.UpdateHud(true, _hud.Kind, _notices.CurrentHudNotification);
		Assert.True(_window.IsPointerOverNotification);
		_notices.Swipe(-1);
		Assert.Equal("Two", _notices.CurrentHudNotification!.Body);
		_window.UpdateHud(true, _hud.Kind, _notices.CurrentHudNotification);
		_notices.ActivateHudNotice(_window);
		Assert.Equal(2, clicked);
	}

	[Fact]
	public void AHiddenGameCursorCannotHoldTheBannerAndSilencingDropsWaitingNotices()
	{
		_notices.Show("Chat", "Message");
		_notices.ProcessHudQueue(0);
		_window.SetFullscreenHudOnly(true);
		Draw(0);
		Point(0.5, visible: false);
		Assert.False(_hud.NotificationPaused);
		Point(1);
		Assert.False(_hud.NotificationPaused);
		Point(1.1, 5);
		Assert.True(_hud.NotificationPaused);
		Assert.False(_window.IsOpen);
		_window.SetFullscreenHudOnly(false);
		_notices.Show("Chat", "Waiting");
		Point(1.2);
		Assert.Equal(2, _notices.HudNotices.Count);
		_store.Set(_store.Current with { SceneMode = "presentation", ActiveScene = "presentation" });
		Point(1.3);
		Assert.False(_hud.NotificationPaused);
		Assert.False(_hud.IsNotificationVisible(1.3));
		Assert.Equal(0, _notices.HudNotices.Count);
	}

	[Theory]
	[InlineData(HudKind.Volume)]
	[InlineData(HudKind.TimerDone)]
	[InlineData(HudKind.InputSwitch)]
	[InlineData(HudKind.LockKey)]
	public void ReadingProtectsTheBannerEvenOnThePointerEntryFrame(HudKind kind)
	{
		_notices.Show("Chat", "Message");
		_notices.ProcessHudQueue(0);
		Draw(0);
		_hud.Show(kind, 1.4f);
		Point(0.1);
		Assert.True(_hud.NotificationPaused);
		Assert.Equal(HudKind.Notification, _hud.Kind);
		Point(5, 240);
		Assert.Equal(kind == HudKind.TimerDone ? HudKind.TimerDone : HudKind.Notification, _hud.Kind);
		Point(8, 240);
		Assert.Equal(kind == HudKind.TimerDone, _hud.IsNotificationVisible(8));
		Point(11, 240);
		Assert.True(_hud.IsIdle(11));
	}

	[Theory]
	[InlineData(HudKind.Volume, HudKind.LockKey, 1.4)]
	[InlineData(HudKind.Brightness, HudKind.InputSwitch, 1.4)]
	[InlineData(HudKind.InputSwitch, HudKind.Copied, 2.8)]
	[InlineData(HudKind.LockKey, HudKind.DeviceConnected, 2.8)]
	public void LowerPriorityFeedbackCannotReplacePendingOrVisibleFeedback(HudKind higher, HudKind lower, double duration)
	{
		_store.Current.LongerNotices = true;
		_hud.Show(higher, 1.4f);
		_hud.Show(lower, 1);
		_notices.ProcessHudQueue(0);
		_hud.Show(lower, 1);
		_notices.ProcessHudQueue(0.5);
		Assert.Equal(higher, _hud.Kind);
		Assert.Equal(duration, _hud.VisibleUntil, 5);
		_notices.ProcessHudQueue(3);
		Assert.True(_hud.IsIdle(3));
	}

	[Fact]
	public void RapidSwitchesKeepOnlyTheLatestModeAndSilencingDoesNotBlockControls()
	{
		_hud.Show(HudKind.InputSwitch, 1, "Pinyin", "En");
		_hud.Show(HudKind.LockKey, 1);
		_hud.Show(HudKind.InputSwitch, 1, "Pinyin", "中");
		_notices.ProcessHudQueue(0);
		Assert.Equal(HudKind.InputSwitch, _hud.Kind);
		Assert.Equal("中", _hud.InputBadge);
		_store.Set(_store.Current with { SceneMode = "presentation", ActiveScene = "presentation" });
		_hud.Show(HudKind.Volume, 1);
		_notices.ProcessHudQueue(0.2);
		Assert.Equal(HudKind.Volume, _hud.Kind);
	}

	[Fact]
	public void NoticeArrivingDuringVolumeWaitsAndCancelledLowBatteryDoesNotReappear()
	{
		_hud.Show(HudKind.Volume, 1);
		_notices.ProcessHudQueue(0);
		_notices.Show("Chat", "Message");
		_hud.Show(HudKind.LowBattery, 3);
		_notices.ProcessHudQueue(0.2);
		Assert.Equal(HudKind.Volume, _hud.Kind);
		_hud.ClearAlert(HudKind.LowBattery);
		_hud.Show(HudKind.Charging, 2);
		_notices.ProcessHudQueue(1);
		Assert.True(_hud.IsNotificationVisible(1));
		Assert.Equal(2.5, _hud.Remaining(1));
	}

	[Fact]
	public void OpeningAndClosingTheCardDoesNotBringBackACopyHint()
	{
		_hud.Show(HudKind.Copied, 1);
		_notices.ProcessHudQueue(0);
		Draw(0);
		_window.SetOpen(true);
		_notices.ProcessHudQueue(0.1);
		Assert.Equal(IslandMode.Expanded, _window.PanelController.Mode);
		_window.SetOpen(false);
		_notices.ProcessHudQueue(0.2);
		Assert.True(_hud.IsIdle(0.2));
	}

	[Fact]
	public void ExpandedCardDefersNoticesAndAlarmsButNeverReplaysKeyboardFeedback()
	{
		_window.SetOpen(true);
		_notices.Show("Chat", "Message");
		_hud.Show(HudKind.TimerDone, 2);
		_hud.Show(HudKind.LockKey, 1);
		_notices.ProcessHudQueue(0);
		Draw(0);
		Assert.Equal(IslandMode.Expanded, _window.PanelController.Mode);
		Assert.False(_hud.HasPending(HudKind.LockKey));
		_window.SetOpen(false);
		_notices.ProcessHudQueue(3);
		Assert.Equal(HudKind.TimerDone, _hud.Kind);
		_notices.ProcessHudQueue(5);
		Assert.True(_hud.IsNotificationVisible(5));
		Assert.Equal("Message", _notices.CurrentHudNotification!.Body);
	}

	[Fact]
	public void InterruptedBannerResumesWithItsClickAndBeatsPendingKeyboardFeedback()
	{
		int clicks = 0;
		_notices.Show("Chat", "Message", () => clicks++);
		_hud.Show(HudKind.InputSwitch, 1);
		_notices.ProcessHudQueue(0);
		Assert.True(_hud.IsNotificationVisible(0));
		_hud.Show(HudKind.LockKey, 1);
		_notices.ProcessHudQueue(0.1);
		Assert.Equal(2.5, _hud.VisibleUntil);
		_hud.Show(HudKind.Volume, 1);
		_notices.ProcessHudQueue(0.5);
		Assert.Equal(HudKind.Volume, _hud.Kind);
		Draw(0.5);
		_hud.Show(HudKind.InputSwitch, 1);
		_notices.ProcessHudQueue(1.5);
		Assert.True(_hud.IsNotificationVisible(1.5));
		Assert.Equal(2, _hud.Remaining(1.5));
		Draw(1.5);
		_notices.ActivateHudNotice(_window);
		Assert.Equal(1, clicks);
		Assert.Single(_notices.Queue.Snapshot);
	}

	[Fact]
	public void AlarmResumesAfterControlsAndDismissedReminderDoesNotResurface()
	{
		_hud.Show(HudKind.Reminder, 120, "Appointment");
		_notices.ProcessHudQueue(0);
		_hud.Show(HudKind.LowBattery, 3);
		_notices.ProcessHudQueue(1);
		Assert.Equal(HudKind.LowBattery, _hud.Kind);
		_hud.Show(HudKind.TimerDone, 2);
		_hud.Show(HudKind.MicMuted, 1);
		_notices.ProcessHudQueue(2);
		Assert.Equal(HudKind.MicMuted, _hud.Kind);
		_hud.ClearAlert(HudKind.Reminder);
		_notices.ProcessHudQueue(3);
		Assert.Equal(HudKind.LowBattery, _hud.Kind);
		Assert.Equal(5, _hud.VisibleUntil);
		_notices.ProcessHudQueue(5);
		Assert.Equal(HudKind.TimerDone, _hud.Kind);
		_notices.ProcessHudQueue(7);
		Assert.True(_hud.IsIdle(7));
	}
}
