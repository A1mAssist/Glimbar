using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Widgets;

namespace Glimbar.Core.Formatting;

public static class ControlTileLayout
{
	public const int MaxTileCount = 6;

	private static readonly ControlTile[] s_fallbackTiles = new ControlTile[3]
	{
		ControlTile.Output,
		ControlTile.Microphone,
		ControlTile.Input
	};

	public static IReadOnlyList<ControlTile> BuildTiles(
		bool wifiAvailable, bool bluetoothAvailable, bool nightLightAvailable, bool focusAvailable, bool hasBattery)
	{
		List<ControlTile> tiles = new List<ControlTile>(MaxTileCount);
		if (wifiAvailable)
		{
			tiles.Add(ControlTile.WiFi);
		}
		if (bluetoothAvailable)
		{
			tiles.Add(ControlTile.Bluetooth);
		}
		if (nightLightAvailable)
		{
			tiles.Add(ControlTile.NightLight);
		}
		if (focusAvailable)
		{
			tiles.Add(ControlTile.Focus);
		}
		tiles.Add(ControlTile.Mute);
		if (hasBattery)
		{
			tiles.Add(ControlTile.Battery);
		}
		foreach (ControlTile fallback in s_fallbackTiles)
		{
			if (tiles.Count < MaxTileCount)
			{
				tiles.Add(fallback);
			}
		}
		return tiles;
	}

	public static bool HasAudioDeviceSelector(IReadOnlyList<ControlTile> tiles)
	{
		if (!tiles.Contains(ControlTile.Output))
		{
			return tiles.Contains(ControlTile.Input);
		}
		return true;
	}
}
