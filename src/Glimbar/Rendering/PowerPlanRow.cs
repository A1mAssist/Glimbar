using System.Collections.Generic;
using Glimbar.Core.Deck.Protocol;

namespace Glimbar.Rendering;

public sealed record PowerPlanRow
{
	public IReadOnlyList<PowerPlan> Named { get; set; }

	public int Selected { get; set; }

	public bool More { get; set; }

	public PowerPlanRow(IReadOnlyList<PowerPlan> named, int selected, bool more)
	{
		this.Named = named;
		this.Selected = selected;
		this.More = more;
	}

	public void Deconstruct(out IReadOnlyList<PowerPlan> named, out int selected, out bool more)
	{
		named = Named;
		selected = Selected;
		more = More;
	}
}
