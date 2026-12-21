using System;
using System.Collections.Generic;
using Glimbar.Core.Motion;
using Xunit;

namespace Glimbar.Core.Tests;

public sealed class IslandMonitorPlacementTests
{
	[Fact]
	public void ResolveFallsBackToClampedGlobalValuesWhenAScreenHasNoOverride()
	{
		IslandMonitorPlacement layout = IslandPlacementResolver.Resolve(
			(IslandPosition)99, 150, -5, null);

		Assert.Equal(IslandPosition.Center, layout.Position);
		Assert.Equal(100, layout.HorizontalPosition);
		Assert.Equal(0, layout.SidePosition);
	}

	[Fact]
	public void ResolveUsesTheScreenOverrideInsteadOfTheGlobalPlacement()
	{
		IslandMonitorPlacement monitor = new(IslandPosition.RightEdge, 10, 120);

		IslandMonitorPlacement layout = IslandPlacementResolver.Resolve(
			IslandPosition.Center, 50, 50, monitor);

		Assert.Equal(IslandPosition.RightEdge, layout.Position);
		Assert.Equal(10, layout.HorizontalPosition);
		Assert.Equal(100, layout.SidePosition);
	}

	[Fact]
	public void SettingAndClearingAScreenOverrideMatchesDeviceNamesIgnoringCase()
	{
		IslandMonitorPlacement first = new(IslandPosition.Left, 10, 20);
		IslandMonitorPlacement second = new(IslandPosition.Bottom, 50, 50);
		IReadOnlyDictionary<string, IslandMonitorPlacement> placements =
			IslandPlacementResolver.Set(null, @"\\.\DISPLAY1", first);

		placements = IslandPlacementResolver.Set(placements, @"\\.\display1", second);

		Assert.Single(placements);
		Assert.Equal(second, IslandPlacementResolver.Find(placements, @"\\.\DISPLAY1"));
		IReadOnlyDictionary<string, IslandMonitorPlacement> cleared =
			IslandPlacementResolver.Clear(placements, @"\\.\DISPLAY1");
		Assert.Empty(cleared);
		Assert.Null(IslandPlacementResolver.Find(cleared, @"\\.\DISPLAY1"));
		Assert.Same(cleared, IslandPlacementResolver.Clear(cleared, @"\\.\DISPLAY1"));
	}

	[Fact]
	public void NormalizingOverridesDropsBlankKeysClampsValuesAndLimitsTheTable()
	{
		var raw = new Dictionary<string, IslandMonitorPlacement>
		{
			[""] = new(IslandPosition.Left, 10, 10),
			["   "] = new(IslandPosition.Left, 10, 10),
			[@" \\.\DISPLAY1 "] = new((IslandPosition)42, 150, -20)
		};
		for (int index = 0; index < IslandPlacementResolver.MaxMonitorPlacements + 5; index++)
			raw[$@"\\.\DISPLAYX{index}"] = new(IslandPosition.Center, 50, 50);

		IReadOnlyDictionary<string, IslandMonitorPlacement> normalized =
			IslandPlacementResolver.NormalizeOverrides(raw);

		Assert.Equal(IslandPlacementResolver.MaxMonitorPlacements, normalized.Count);
		IslandMonitorPlacement? display = IslandPlacementResolver.Find(normalized, @"\\.\DISPLAY1");
		Assert.NotNull(display);
		Assert.Equal(IslandPosition.Center, display.Position);
		Assert.Equal(100, display.HorizontalPosition);
		Assert.Equal(0, display.SidePosition);
		Assert.DoesNotContain(normalized.Keys, string.IsNullOrWhiteSpace);
	}
}
