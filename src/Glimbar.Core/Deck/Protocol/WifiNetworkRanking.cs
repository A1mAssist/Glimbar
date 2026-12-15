using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Deck.Protocol;

public static class WifiNetworkRanking
{
	public static IReadOnlyList<WifiNetwork> Rank(IEnumerable<WifiNetwork> networks)
	{
		List<WifiNetwork> rankedNetworks = new List<WifiNetwork>();
		rankedNetworks.AddRange((from network in networks.Where((WifiNetwork network) => network.Name.Trim().Length > 0).GroupBy((WifiNetwork network) => network.Name, StringComparer.Ordinal).Select(RankGroup)
								 orderby network.Connected descending, network.Saved descending, network.Signal descending
								 select network).ThenBy((WifiNetwork network) => network.Name, StringComparer.CurrentCultureIgnoreCase));
		return rankedNetworks.AsReadOnly();
	}

	private static WifiNetwork RankGroup(IEnumerable<WifiNetwork> groupItems)
	{
		WifiNetwork[] rankedGroup = (from network in groupItems
									 orderby network.Connected descending, network.Saved descending, network.Signal descending
									 select network).ToArray();
		WifiNetwork representative = rankedGroup[0];
		representative.Signal = Math.Clamp(rankedGroup.Max((WifiNetwork network) => network.Signal), 0, 100);
		representative.Profile = rankedGroup.Select((WifiNetwork network) => network.Profile).FirstOrDefault((string profileName) => profileName.Length > 0) ?? "";
		return representative;
	}

	public static int GetSignalBars(int signal)
	{
		if (signal < 67)
		{
			if (signal < 34)
			{
				return 1;
			}
			return 2;
		}
		return 3;
	}
}
