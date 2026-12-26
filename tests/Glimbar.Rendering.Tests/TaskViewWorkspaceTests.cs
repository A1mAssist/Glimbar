using System.Text.Json;
using System.Windows;
using Glimbar.App;
using Glimbar.Windowing;
using Xunit;

namespace Glimbar.Tests;

public sealed class TaskViewWorkspaceTests
{
	private static readonly TaskViewPlacement Window = new(100, 20, 300, "Display 2", 120, 90, 65, 600, 400, true, true);

	[Fact]
	public void SettingsKeepWindowIdentityAndPlacementAndSkipMalformedOrDuplicateEntries()
	{
		var settings = new AppSettings { WindowWorkspace = [Window], TaskViewEnabled = true };
		var json = JsonSerializer.Serialize(settings, AppJsonSerializerContext.Default.AppSettings);
		var loaded = AppSettings.ParseStoredJson(json)!;
		Assert.Equal(Window, Assert.Single(loaded.WindowWorkspace));
		Assert.True(loaded.TaskViewEnabled);
		Assert.Empty(AppSettings.ParseStoredJson("{}")!.WindowWorkspace);
		Assert.Empty(AppSettings.ParseStoredJson("{\"WindowWorkspace\":null}")!.WindowWorkspace);
		var row = JsonSerializer.Serialize(Window, AppJsonSerializerContext.Default.TaskViewPlacement);
		var damaged = AppSettings.ParseStoredJson($$"""
			{ "TouchpadGestures":true, "WindowWorkspace":[null, {"Pid":"bad"}, {}, {{row}}, {{row}}] }
			""");
		Assert.True(damaged!.TouchpadGestures);
		Assert.Equal(Window, Assert.Single(damaged.WindowWorkspace));
	}

	[Fact]
	public void ClosedWindowsAndRecycledHandlesOrPidsCannotBeSubstituted()
	{
		Assert.True(Window.Matches(100, 20, 300));
		Assert.False(Window.Matches(0, 20, 300));
		Assert.False(Window.Matches(101, 20, 300));
		Assert.False(Window.Matches(100, 21, 300));
		Assert.False(Window.Matches(100, 20, 301));
		Assert.False(Window.Matches(100, 20, 0));
		Assert.Null(TaskViewWorkspace.Capture(new(0, 0, "Closed", Rect.Empty, false, false)));
	}

	[Fact]
	public void MixedDpiScalesOffsetsAndSizeWithoutDoubleCountingTopAndLeftTaskbars()
	{
		var monitor = new MonitorInfo
		{
			Bounds = new() { Left = -1920, Top = -240, Right = 0, Bottom = 840 },
			WorkArea = new() { Left = -1860, Top = -200, Right = 0, Bottom = 840 }
		};
		var ordinary = TaskViewWorkspace.Fit(Window, TaskViewWorkspace.PlacementArea(monitor, false), 144);
		var tool = TaskViewWorkspace.Fit(Window, TaskViewWorkspace.PlacementArea(monitor, true), 144);
		Assert.Equal((-1812, -162, 720, 480), (ordinary.Left, ordinary.Top, ordinary.Width, ordinary.Height));
		Assert.Equal((-1752, -122, 720, 480), (tool.Left, tool.Top, tool.Width, tool.Height));
	}

	[Fact]
	public void MissingMonitorFitsTheReplacementWorkAreaEvenForExtremeOffsets()
	{
		var work = new NativeRect { Left = 10, Top = 30, Right = 810, Bottom = 550 };
		var saved = Window with { X = int.MaxValue, Y = int.MinValue, Height = int.MaxValue };
		var fitted = TaskViewWorkspace.Fit(saved, work, 96);
		Assert.Equal((330, 30, 810, 550), (fitted.Left, fitted.Top, fitted.Right, fitted.Bottom));
		Assert.Equal(work, TaskViewWorkspace.Fit(saved, work, 192));
	}

	[Fact]
	public void EveryLayoutCoversOddWorkAreasExactlyWithoutOverlaps()
	{
		var work = new NativeRect { Left = -1919, Top = -15, Right = 0, Bottom = 1032 };
		foreach (var layout in TaskViewZone.Layouts)
		{
			var frames = layout.Select(zone => zone.Bounds(work)).ToArray();
			Assert.Equal(work.Width * work.Height, frames.Sum(frame => frame.Width * frame.Height));
			for (int i = 0; i < frames.Length; i++)
			{
				var frame = frames[i];
				Assert.True(frame.Width > 0 && frame.Height > 0);
				Assert.True(work.ContainsPoint(frame.Left, frame.Top) && work.ContainsPoint(frame.Right - 1, frame.Bottom - 1));
				for (int j = 0; j < i; j++)
					Assert.True(frame.Left >= frames[j].Right || frame.Right <= frames[j].Left ||
						frame.Top >= frames[j].Bottom || frame.Bottom <= frames[j].Top);
			}
		}
	}

	[Fact]
	public void DragUsesPhysicalPixelsAcrossNegativeOriginsDifferentScalesAndMonitorGaps()
	{
		var origin = new NativeRect { Right = 1920, Bottom = 1080 };
		var target = new NativeRect { Left = -2560, Right = 0, Top = -300, Bottom = 1140 };
		var point = TaskViewLayout.ScreenPoint(new(-200, 160), origin, 1.25);
		Assert.Equal(new Point(-250, 200), point);
		Assert.Null(TaskViewLayout.LocalPoint(point, origin, 1.25));
		Assert.Equal(new Point(1155, 250), TaskViewLayout.LocalPoint(point, target, 2));
		Assert.Null(TaskViewLayout.LocalPoint(new(0, 200), target, 2));
		Assert.Null(TaskViewLayout.LocalPoint(new(10, -1), origin, 1.25));
	}
}
