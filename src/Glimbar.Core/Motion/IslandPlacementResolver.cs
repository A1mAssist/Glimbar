using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Glimbar.Core.Motion;

public sealed record IslandMonitorPlacement
{
	public IslandPosition Position { get; set; }

	public int HorizontalPosition { get; set; } = 50;

	public int SidePosition { get; set; } = 50;

	[JsonIgnore]
	public int HorizontalPositionPercent => Math.Clamp(HorizontalPosition, 0, 100);

	[JsonIgnore]
	public int SidePositionPercent => Math.Clamp(SidePosition, 0, 100);

	public IslandMonitorPlacement()
	{
	}

	public IslandMonitorPlacement(
		IslandPosition position,
		int horizontalPosition,
		int sidePosition)
	{
		Position = position;
		HorizontalPosition = horizontalPosition;
		SidePosition = sidePosition;
	}
}

public static class IslandPlacementResolver
{
	public const int MaxMonitorPlacements = 32;

	public static IslandMonitorPlacement Resolve(
		IslandPosition position,
		int horizontalPosition,
		int sidePosition,
		IslandMonitorPlacement? monitorOverride)
	{
		return Normalize(monitorOverride ?? new IslandMonitorPlacement(
			position, horizontalPosition, sidePosition));
	}

	public static IslandMonitorPlacement Normalize(IslandMonitorPlacement placement)
	{
		return new IslandMonitorPlacement(
			Enum.IsDefined(placement.Position) ? placement.Position : IslandPosition.Center,
			Math.Clamp(placement.HorizontalPosition, 0, 100),
			Math.Clamp(placement.SidePosition, 0, 100));
	}

	public static IslandMonitorPlacement? Find(
		IReadOnlyDictionary<string, IslandMonitorPlacement>? placements,
		string? monitorDevice)
	{
		if (placements is null || string.IsNullOrWhiteSpace(monitorDevice))
			return null;

		string key = monitorDevice.Trim();
		if (placements.TryGetValue(key, out IslandMonitorPlacement? direct) && direct is not null)
			return direct;
		foreach (KeyValuePair<string, IslandMonitorPlacement> pair in placements)
		{
			if (pair.Value is not null && string.Equals(pair.Key.Trim(), key, StringComparison.OrdinalIgnoreCase))
				return pair.Value;
		}
		return null;
	}

	public static IReadOnlyDictionary<string, IslandMonitorPlacement> NormalizeOverrides(
		IReadOnlyDictionary<string, IslandMonitorPlacement>? placements)
	{
		var normalized = new Dictionary<string, IslandMonitorPlacement>(StringComparer.OrdinalIgnoreCase);
		if (placements is null)
			return normalized;

		foreach (KeyValuePair<string, IslandMonitorPlacement> pair in placements)
		{
			if (string.IsNullOrWhiteSpace(pair.Key) || pair.Value is null)
				continue;
			string key = pair.Key.Trim();
			if (!normalized.ContainsKey(key) && normalized.Count >= MaxMonitorPlacements)
				continue;
			normalized[key] = Normalize(pair.Value);
		}
		return normalized;
	}

	public static IReadOnlyDictionary<string, IslandMonitorPlacement> Set(
		IReadOnlyDictionary<string, IslandMonitorPlacement>? placements,
		string? monitorDevice,
		IslandMonitorPlacement placement)
	{
		if (string.IsNullOrWhiteSpace(monitorDevice))
			return placements ?? new Dictionary<string, IslandMonitorPlacement>(StringComparer.OrdinalIgnoreCase);

		string key = monitorDevice.Trim();
		var updated = new Dictionary<string, IslandMonitorPlacement>(StringComparer.OrdinalIgnoreCase);
		if (placements is not null)
		{
			foreach (KeyValuePair<string, IslandMonitorPlacement> pair in placements)
			{
				if (pair.Value is null || string.IsNullOrWhiteSpace(pair.Key))
					continue;
				string existingKey = pair.Key.Trim();
				if (!string.Equals(existingKey, key, StringComparison.OrdinalIgnoreCase))
					updated[existingKey] = pair.Value;
			}
		}
		updated[key] = placement;
		var normalized = new Dictionary<string, IslandMonitorPlacement>(StringComparer.OrdinalIgnoreCase);
		// Keep the screen just edited even when the table is full: drop the oldest other entry instead of the new one.
		normalized[key] = Normalize(placement);
		foreach (KeyValuePair<string, IslandMonitorPlacement> pair in updated)
		{
			if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
				continue;
			if (normalized.Count >= MaxMonitorPlacements)
				continue;
			normalized[pair.Key] = Normalize(pair.Value);
		}
		return normalized;
	}

	public static IReadOnlyDictionary<string, IslandMonitorPlacement> Clear(
		IReadOnlyDictionary<string, IslandMonitorPlacement>? placements,
		string? monitorDevice)
	{
		if (placements is null || placements.Count == 0)
			return placements ?? new Dictionary<string, IslandMonitorPlacement>(StringComparer.OrdinalIgnoreCase);
		if (string.IsNullOrWhiteSpace(monitorDevice))
			return placements;

		string key = monitorDevice.Trim();
		bool removed = false;
		var updated = new Dictionary<string, IslandMonitorPlacement>(StringComparer.OrdinalIgnoreCase);
		foreach (KeyValuePair<string, IslandMonitorPlacement> pair in placements)
		{
			if (pair.Value is null || string.IsNullOrWhiteSpace(pair.Key)
				|| string.Equals(pair.Key.Trim(), key, StringComparison.OrdinalIgnoreCase))
			{
				removed = true;
				continue;
			}
			updated[pair.Key.Trim()] = pair.Value;
		}
		return removed ? updated : placements;
	}
}
