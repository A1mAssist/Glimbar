using System.Collections.Generic;
using Glimbar.Core.Deck.Protocol;
using Glimbar.Services;

namespace Glimbar.Rendering;

internal sealed record WifiReading
{
	public WifiAccess Access { get; set; }

	public IReadOnlyList<WifiNetwork> Networks { get; set; }

	public WifiReading(WifiAccess access, IReadOnlyList<WifiNetwork> networks)
	{
		this.Access = access;
		this.Networks = networks;
	}

	public void Deconstruct(out WifiAccess access, out IReadOnlyList<WifiNetwork> networks)
	{
		access = Access;
		networks = Networks;
	}
}
