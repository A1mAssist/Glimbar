using Glimbar.Core.Motion;

namespace Glimbar.App;

public sealed partial record AppSettings
{
	internal IslandMonitorPlacement LayoutFor(string? monitorDevice) =>
		IslandPlacementResolver.Resolve(
			Position, HorizontalPosition, SidePosition,
			IslandPlacementResolver.Find(MonitorPlacements, monitorDevice));

	internal AppSettings ForMonitor(string? monitorDevice)
	{
		if (IslandPlacementResolver.Find(MonitorPlacements, monitorDevice) is not { } monitorPlacement)
			return this;

		IslandMonitorPlacement layout = IslandPlacementResolver.Resolve(
			Position, HorizontalPosition, SidePosition, monitorPlacement);
		if (layout.Position == Position
			&& layout.HorizontalPosition == HorizontalPosition
			&& layout.SidePosition == SidePosition)
			return this;

		return this with
		{
			Position = layout.Position,
			HorizontalPosition = layout.HorizontalPosition,
			SidePosition = layout.SidePosition
		};
	}
}
