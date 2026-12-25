using Glimbar.Core.Common;
using Glimbar.Core.Taskbar;
using Glimbar.Core.Taskbar.Model;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class TaskbarLayoutTests
{
	[Fact]
	public void FirstPreferenceWinsAndEqualOrUnlistedTrayKeysKeepTheirOrder()
	{
		string[] items = ["z", "mail", "a", "MAIL", "music", "other"];
		var sorted = TaskbarSlotSorter.OrderByKeySequence(items, static key => key, ["Mail", "music", "MAIL"]);
		Assert.Equal(["mail", "MAIL", "music", "z", "a", "other"], sorted);
		Assert.Equal("z", items[0]);
	}

	[Fact]
	public void GroupReadsActivityAndProgressFromEveryWindow()
	{
		var app = new TaskbarApp("app", "App", null, [], true);
		Assert.False(app.IsFlashing || app.IsActive);
		Assert.Equal(TaskProgress.None, app.Progress);
		app.Windows = [new(1, "app", "A", false, true, false, TaskProgress.FromShellProgress(2, 500)),
			new(2, "app", "B", true, false, true, TaskProgress.FromShellProgress(4, 100))];
		Assert.True(app.IsFlashing && app.IsActive);
		Assert.Equal(app.Windows[1].Progress, app.Progress);
	}

	[Fact]
	public void NearActiveSlotRespectsToggleAndSmallRadius()
	{
		Assert.False(TaskbarHitTester.IsNearActiveSlot(-1, 0, 0f, 0f, true));
		Assert.False(TaskbarHitTester.IsNearActiveSlot(0, 1, 0f, 0f, false));
		Assert.True(TaskbarHitTester.IsNearActiveSlot(2, 2, 100f, 100f, true));
		Assert.True(TaskbarHitTester.IsNearActiveSlot(0, 1, 7.9f, 7.9f, true));
		Assert.False(TaskbarHitTester.IsNearActiveSlot(0, 1, 8f, 0f, true));
		Assert.False(TaskbarHitTester.IsNearActiveSlot(0, 1, 0f, 8f, true));
	}

	[Fact]
	public void MatchingSlotUsesKeyOrIndex()
	{
		var placed = new[]
		{
			new PlacedSlot(new TaskbarSlot(TaskbarSlotKind.App, 40, 0), 10),
			new PlacedSlot(new TaskbarSlot(TaskbarSlotKind.App, 40, 2, "mail"), 52)
		};

		Assert.Equal(0, TaskbarHitTester.IndexOfMatchingSlot(new TaskbarSlot(TaskbarSlotKind.App, 40, 0), placed));
		Assert.Equal(-1, TaskbarHitTester.IndexOfMatchingSlot(new TaskbarSlot(TaskbarSlotKind.App, 40, 1), placed));
		Assert.Equal(1, TaskbarHitTester.IndexOfMatchingSlot(new TaskbarSlot(TaskbarSlotKind.App, 99, 99, "mail"), placed));
		Assert.Equal(-1, TaskbarHitTester.IndexOfMatchingSlot(new TaskbarSlot(TaskbarSlotKind.Tray, 40, 99, "mail"), placed));
	}

	[Fact]
	public void DockSwellScalesOnlyDockableSlotsNearPointer()
	{
		var arrangement = TaskbarLayoutBuilder.ArrangeSlots(
		[
			new TaskbarSlot(TaskbarSlotKind.App, 60),
			new TaskbarSlot(TaskbarSlotKind.Tray, 30),
			new TaskbarSlot(TaskbarSlotKind.Divider, 2)
		]);
		float pointer = arrangement.Slots[0].X + 30f;

		DockSwell swell = TaskbarLayoutMetrics.BuildDockSwell(arrangement, pointer, 1f, 140, includeSystemTray: false);

		Assert.True(swell.Peak > 0f);
		Assert.InRange(swell.Scales[0], 1f, 1.4f);
		Assert.Equal(1f, swell.Scales[1]);
		Assert.Equal(1f, swell.Scales[2]);
		Assert.Equal(-swell.Extra / 2f, swell.Offsets[0] - arrangement.Slots[0].X, 4);
		Assert.Equal(arrangement.Slots[0].Slot.Width + (swell.Scales[0] - 1f) * 60f * TaskbarLayoutMetrics.SwellWidthFactor,
			swell.Widths[0], 4);
	}

	[Fact]
	public void DockSwellClampsThicknessAndGoesFlatWhenFarAway()
	{
		var arrangement = TaskbarLayoutBuilder.ArrangeSlots(
		[
			new TaskbarSlot(TaskbarSlotKind.App, 50),
			new TaskbarSlot(TaskbarSlotKind.App, 50)
		]);
		float pointer = arrangement.Slots[1].X + 25f;

		DockSwell hot = TaskbarLayoutMetrics.BuildDockSwell(arrangement, pointer, 1f, 999);
		Assert.Equal(0.7f, hot.Peak, 4);
		Assert.Equal(1.7f, hot.Scales[1], 4);

		DockSwell cold = TaskbarLayoutMetrics.BuildDockSwell(arrangement, pointer, 1f, -50);
		Assert.Equal(0.1f, cold.Peak, 4);

		DockSwell far = TaskbarLayoutMetrics.BuildDockSwell(arrangement, -10_000f, 1f, 140);
		Assert.Equal(0f, far.Extra);
		Assert.Equal(0f, far.Peak);
		Assert.All(far.Scales, scale => Assert.Equal(1f, scale));
		Assert.All(far.Widths.Select((width, index) => width - arrangement.Slots[index].Slot.Width), extra => Assert.Equal(0f, extra));
		Assert.All(far.Offsets.Select((offset, index) => offset - arrangement.Slots[index].X), shift => Assert.Equal(0f, shift));
	}

	[Fact]
	public void DockSwellUsesArrangementCoordinatesForSecondaryMonitors()
	{
		var arrangement = new TaskbarArrangement(
		[
			new PlacedSlot(new TaskbarSlot(TaskbarSlotKind.App, 50), 2560f),
			new PlacedSlot(new TaskbarSlot(TaskbarSlotKind.App, 50), 2612f)
		], 2722f);

		Assert.True(TaskbarLayoutMetrics.BuildDockSwell(arrangement, 2585f, 1f, 140).Peak > 0f);
		Assert.Equal(0f, TaskbarLayoutMetrics.BuildDockSwell(arrangement, 50f, 1f, 140).Peak);
		Assert.Equal(0f, TaskbarLayoutMetrics.BuildDockSwell(arrangement, -2560f, 1f, 140).Peak);
	}

	[Fact]
	public void DockLiftAndHitTestingUseSwellGeometry()
	{
		var arrangement = TaskbarLayoutBuilder.ArrangeSlots(
		[
			new TaskbarSlot(TaskbarSlotKind.Start, 40),
			new TaskbarSlot(TaskbarSlotKind.App, 50),
			new TaskbarSlot(TaskbarSlotKind.Divider, 2),
			new TaskbarSlot(TaskbarSlotKind.App, 60),
			new TaskbarSlot(TaskbarSlotKind.Desktop, 10)
		]);
		var swell = new DockSwell(
			[1f, 1f, 1f, 1f, 1f],
			[10f, 52f, 104f, 108f, 170f],
			[40f, 50f, 2f, 60f, 10f],
			0f);

		Assert.Equal(0, TaskbarLayoutMetrics.HitTestDockIndex(arrangement, swell, 20f));
		Assert.Equal(1, TaskbarLayoutMetrics.HitTestDockIndex(arrangement, swell, 57f));
		Assert.Equal(-1, TaskbarLayoutMetrics.HitTestDockIndex(arrangement, swell, 105f));
		Assert.Equal(1, TaskbarLayoutMetrics.HitTestDockIndex(arrangement, swell, 102.2f));
		Assert.Equal(-1, TaskbarLayoutMetrics.HitTestDockIndex(arrangement, swell, 103f));
		Assert.Equal(3, TaskbarLayoutMetrics.HitTestDockIndex(arrangement, swell, 120f));
		Assert.Equal(4, TaskbarLayoutMetrics.HitTestDockIndex(arrangement, swell, 185f));
		Assert.Equal(-1, TaskbarLayoutMetrics.HitTestDockIndex(arrangement, swell, 500f));

		DockSwell raised = TaskbarLayoutMetrics.BuildDockSwell(arrangement, 80f, 1f, 140);
		Assert.True(raised.Peak > 0f);
		Assert.Equal(0f, TaskbarLayoutMetrics.GetDockLift(swell, swell.Middle, 12f));
		Assert.Equal(12f * raised.Peak, TaskbarLayoutMetrics.GetDockLift(raised, raised.Middle, 12f), 4);
		Assert.True(TaskbarLayoutMetrics.GetDockLift(raised, raised.Middle + TaskbarLayoutMetrics.GetInfluenceRadius(raised) - 0.1f, 12f) > 0f);
	}
}
