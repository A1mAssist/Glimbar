using System.Reflection;
using Glimbar.App;
using Glimbar.Core.Motion;
using Glimbar.Core.Widgets;
using Glimbar.Platform.Interop;
using Glimbar.Rendering;
using Glimbar.Scene;
using Glimbar.Windowing;
using SkiaSharp;

namespace Glimbar.Tests;

public sealed class IslandWindowInteractionTests
{
	private readonly IslandHoverState _hover = new();

	private bool Point(double seconds, bool inside = true, IslandMode mode = IslandMode.Compact,
		bool overlay = false, bool moved = false, bool down = false, bool? compact = null,
		bool visible = true, bool outsideClick = false, bool allowDrag = true) =>
		_hover.Update(seconds, mode, overlay, inside, compact ?? inside, visible, down, moved, outsideClick, allowDrag);

	[Theory]
	[InlineData(IslandMode.Compact, 0.15)]
	[InlineData(IslandMode.Hidden, 0.4)]
	[InlineData(IslandMode.Slim, 0.4)]
	public void RestingPointerHonorsDelayAndLeavingStartsANewTimer(IslandMode mode, double delay)
	{
		Assert.True(Point(0, mode: mode));
		Point(delay - 0.001, mode: mode);
		Assert.False(_hover.IsOpen);
		Point(delay, mode: mode);
		Assert.True(_hover.IsOpen);
		Assert.False(Point(1, inside: false));
		Point(1.199, inside: false);
		Assert.True(_hover.IsOpen);
		Point(1.201, inside: false);
		Assert.False(_hover.IsOpen);
	}

	[Fact]
	public void MovementRestartsOverlayDelayAndLeavingClosesImmediately()
	{
		Point(0, overlay: true);
		Point(0.5, overlay: true, moved: true);
		Point(1.099, overlay: true);
		Assert.False(_hover.IsOpen);
		Point(1.101, overlay: true);
		Assert.True(_hover.IsOpen);
		Point(1.2, inside: false, overlay: true);
		Assert.False(_hover.IsOpen);
	}

	[Fact]
	public void OpenRequestsReportWhetherTheTargetChanged()
	{
		var requests = new List<(bool Open, bool Changed, string Reason)>();
		_hover.OpenRequested += (open, changed, reason) => requests.Add((open, changed, reason));
		_hover.SetOpen(true, "first");
		_hover.SetOpen(true, "repeat");
		_hover.SetOpen(false, "close");
		Assert.Equal([(true, true, "first"), (true, false, "repeat"), (false, true, "close")], requests);
	}

	[Fact]
	public void ReleaseHoldLetsTheNormalLeaveDelayRun()
	{
		_hover.SetHeldOpen(true);
		Point(0, inside: false);
		Point(300, inside: false);
		Assert.True(_hover.IsOpen);
		_hover.ReleaseOpenHold();
		Point(301, inside: false);
		Assert.True(_hover.IsOpen);
		Point(301.25, inside: false);
		Assert.False(_hover.IsOpen);
	}

	[Theory]
	[InlineData(true, 1)]
	[InlineData(false, 10)]
	public void ProgrammaticOpenGrantsTenSecondsOrUntilFirstEntry(bool enters, double leaveAt)
	{
		_hover.SetOpenWithGracePeriod(true, 0, "shortcut");
		Point(0.5, inside: enters);
		Point(leaveAt - 0.001, inside: enters);
		Point(leaveAt, inside: false);
		Assert.True(_hover.IsOpen);
		Point(leaveAt + 0.25, inside: false);
		Assert.False(_hover.IsOpen);
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void ExplicitDismissalRequiresPointerExitBeforeReopening(bool clickOutside)
	{
		_hover.SetOpen(true, "test");
		if (clickOutside)
			Point(0, mode: IslandMode.Expanded, down: true, outsideClick: true);
		else
			_hover.CloseUntilPointerLeaves();
		Point(1);
		Point(2);
		Assert.False(_hover.IsOpen);
		Point(3, inside: false);
		Point(4);
		Assert.False(_hover.IsOpen);
		Point(4.2);
		Assert.True(_hover.IsOpen);
	}

	[Theory]
	[InlineData(true, false, false, true)]
	[InlineData(true, false, true, false)]
	[InlineData(false, false, false, false)]
	[InlineData(true, true, false, false)]
	public void OnlyExternalDragsOverAnEligibleIslandOpenAfter250ms(bool allowDrag, bool overlay,
		bool pressedInside, bool shouldOpen)
	{
		Point(0, inside: false, down: true, compact: pressedInside);
		foreach (double time in new[] { 1.0, 1.249, 1.25 })
		{
			Point(time, inside: false, down: true, compact: true, overlay: overlay, allowDrag: allowDrag);
			Assert.Equal(shouldOpen && time == 1.25, _hover.IsOpen);
		}
	}

	[Fact]
	public void CardLogReportsSuppressedLinesOnlyOncePerWindow()
	{
		var log = new CardLogWindow();
		for (int i = 0; i < 24; i++)
			Assert.True(log.TryRecord(i, out _));
		Assert.False(log.TryRecord(24, out _));
		Assert.False(log.TryRecord(599999, out _));
		Assert.True(log.TryRecord(600000, out int skipped));
		Assert.Equal(2, skipped);
		Assert.True(log.TryRecord(600001, out skipped));
		Assert.Equal(0, skipped);
	}

	[Fact]
	public void BothDimensionsMustReachNinetyPercentToCountAsReleased()
	{
		var history = new CursorConfinementHistory();
		var monitor = new NativeRect { Left = -1000, Right = 0, Bottom = 500 };
		var threshold = new NativeRect { Right = 900, Bottom = 450 };
		Assert.False(history.IsReleased(7, threshold, monitor));
		Assert.False(history.IsReleased(7, new NativeRect { Right = 899, Bottom = 450 }, monitor));
		Assert.False(history.IsReleased(7, new NativeRect { Right = 900, Bottom = 449 }, monitor));
		Assert.True(history.IsReleased(7, threshold, monitor));
		Assert.False(history.IsReleased(8, threshold, monitor));
	}

	[Fact]
	public void OnlyTheLast32DistinctNonzeroProcessesAreRemembered()
	{
		var history = new CursorConfinementHistory();
		var monitor = new NativeRect { Right = 100, Bottom = 100 };
		for (int pid = 1; pid <= 32; pid++)
			Assert.False(history.IsReleased(pid, default, monitor));
		Assert.False(history.IsReleased(0, default, monitor));
		Assert.False(history.IsReleased(1, default, monitor));
		Assert.True(history.IsReleased(1, monitor, monitor));
		Assert.False(history.IsReleased(33, default, monitor));
		Assert.False(history.IsReleased(1, monitor, monitor));
		Assert.True(history.IsReleased(2, monitor, monitor));
		Assert.True(history.IsReleased(33, monitor, monitor));
	}

	[Fact]
	public void OnlyContinuousControlsCaptureThePointer()
	{
		IslandHit[] expected = [IslandHit.Progress, IslandHit.BrightnessSlider, IslandHit.VolumeSlider,
			IslandHit.NightLightStrength, IslandHit.MusicVolume, IslandHit.NoticeScrollbar];
		Assert.Equal(expected.Order(), Enum.GetValues<IslandHit>().Where(IslandWindow.RequiresPointerCapture).Order());
	}

	private static Action<uint, nint, nint> BindInput(IslandWindow window, int width)
	{
		const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
		typeof(IslandWindow).GetProperty(nameof(IslandWindow.StageWidth))!.SetValue(window, (float)width);
		typeof(IslandWindow).GetMethod("BindPointerEvents", flags)!.Invoke(window, null);
		window.Overlay.UseMouseWheelHook = false;
		var message = typeof(OverlayWindow).GetMethod("ProcessWindowMessage", flags)!
			.CreateDelegate<Func<nint, uint, nint, nint, nint>>(window.Overlay);
		return (id, buttons, point) => message(0, id, buttons, point);
	}

	[Fact]
	public void ClickMustEndOnThePressedControlEvenWithoutAnInterveningMouseMove()
	{
		var metrics = new IslandMetrics();
		using var window = new IslandWindow(metrics, default, false);
		int width = (int)(metrics.ExpandedWidth + 2 * metrics.StagePadding);
		var message = BindInput(window, width);
		window.PanelController.SelectPanel(CardPanel.Widgets);
		window.PanelController.SetOpenRequested(true);
		window.PanelController.SnapToTargets();
		window.Renderer.ReduceMotion = true;
		using var bitmap = new SKBitmap(width, 300);
		using var canvas = new SKCanvas(bitmap);
		window.Renderer.DrawFrame(canvas, 1, width, window.PanelController, IslandFrameSample.Playing, null,
			default, IslandFrameSample.CreateWidgetContent(), IslandFrameSample.Now, 2);
		var clicks = new List<Hit>();
		window.HitClicked += (_, hit, _, _) => clicks.Add(hit);
		int Point(int x, int y) => (width / 2 + x) | (((int)metrics.TopOffset + y) << 16);
		int weather = Point(-94, 170), stats = Point(94, 170), timer = Point(87, 82);
		message(0x201, 1, weather);
		Assert.Equal(new Hit(IslandHit.WidgetSettings, (int)WidgetTiles.Weather), window.GetPointerHit());
		message(0x202, 0, stats);
		Assert.Equal(new Hit(IslandHit.WidgetSettings, (int)WidgetTiles.Stats), window.GetPointerHit());
		message(0x201, 1, weather);
		message(0x202, 0, timer);
		message(0x201, 1, timer);
		message(0x2A3, 0, 0); // WM_MOUSELEAVE
		message(0x202, 0, timer);
		Assert.Empty(clicks);
		message(0x201, 1, timer);
		message(0x202, 0, timer + 1);
		Assert.Equal(IslandHit.TimerToggle, Assert.Single(clicks).Kind);
		var bounds = window.Renderer.GetIslandBounds(window.PanelController, width);
		Assert.False(window.HitTestClient((int)bounds.Left + 1, (int)bounds.Top + 1));
		Assert.True(window.HitTestClient((int)bounds.MidX, (int)bounds.MidY));
	}

	[Theory]
	[InlineData(0.8f, 16)]
	[InlineData(1.3f, 26)]
	public void ControlListTracksThePointerAtNonDefaultPanelScale(float zoom, int distance)
	{
		using var window = new IslandWindow(new IslandMetrics(), default, false);
		const int width = 600;
		var message = BindInput(window, width);
		window.PanelController.SelectPanel(CardPanel.Controls);
		window.PanelController.SetOpenRequested(true);
		window.PanelController.SnapToTargets();
		window.Renderer.ReduceMotion = true;
		window.Renderer.OpenScale = zoom;
		using var bitmap = new SKBitmap(width, 340);
		using var canvas = new SKCanvas(bitmap);
		var rows = Enumerable.Range(1, 8).Select(i => new ControlListRow($"Device {i}")).ToArray();
		var list = new ControlListState(ControlListKind.Bluetooth, "Devices", rows, "", "", 0);
		window.Renderer.DrawFrame(canvas, 1, width, window.PanelController, IslandFrameSample.Playing, null,
			default, new PanelContent { ControlList = list }, IslandFrameSample.Now, 2);
		var bounds = window.Renderer.GetIslandBounds(window.PanelController, width);
		int x = width / 2, y = (int)(bounds.Top + 93 * zoom);
		float scrolled = 0;
		window.ControlListDragged += (_, delta) => scrolled += delta;
		message(0x201, 1, x | y << 16);
		Assert.Equal(IslandHit.ControlListRow, window.GetPointerHit().Kind);
		message(0x200, 1, x | (y - distance) << 16);
		message(0x202, 0, x | (y - distance) << 16);
		Assert.Equal(-20f, scrolled, 0.1f);
	}

	[Theory]
	[InlineData(true, "left", IslandEdge.Left, 0)]
	[InlineData(true, "right", IslandEdge.Right, 0)]
	[InlineData(true, "right", IslandEdge.Left, 73)]
	[InlineData(false, "left", IslandEdge.Left, 73)]
	public void OnlyADockedTaskbarSharingTheSameEdgeOverridesPosition(bool enabled, string taskbar, IslandEdge edge, int expected)
	{
		var settings = new AppSettings { CustomTaskbar = enabled, TaskbarPosition = taskbar, SidePosition = 73 };
		Assert.Equal(expected, IslandWindow.GetSidePositionPercent(settings, edge));
	}

	[Theory]
	[InlineData(IslandPosition.Left)]
	[InlineData(IslandPosition.Right)]
	public void DisabledGameStripReservesNoWidthAtCorners(IslandPosition position)
	{
		var settings = new AppSettings { Position = position, GamerOverlay = false, OverlayFps = true };
		Assert.Equal(0f, IslandWindow.MeasureOverlayWidth(settings));
		Assert.True(IslandWindow.MeasureOverlayWidth(settings with { GamerOverlay = true }) > 0);
	}
}
