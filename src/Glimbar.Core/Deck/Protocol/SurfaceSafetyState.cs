using System;
using System.Collections.Generic;

namespace Glimbar.Core.Deck.Protocol;

public sealed record SurfaceSafetyState
{
	public string TrialSurface { get; set; }

	public DateTimeOffset? TrialStartedAt { get; set; }

	public DateTimeOffset? RunningSince { get; set; }

	public DateTimeOffset? LastAliveAt { get; set; }

	public IReadOnlyList<DateTimeOffset> Crashes { get; set; }

	public string RevertedFrom { get; set; }

	public SurfaceSafetyState()
	{
		this.TrialSurface = "";
		this.Crashes = Array.Empty<DateTimeOffset>();
		this.RevertedFrom = "";

	}
}
