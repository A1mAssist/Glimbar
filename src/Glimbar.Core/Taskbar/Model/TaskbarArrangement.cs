using System.Collections.Generic;

namespace Glimbar.Core.Taskbar.Model;

public sealed record TaskbarArrangement
{
	public IReadOnlyList<PlacedSlot> Slots { get; set; }

	public float Width { get; set; }

	public TaskbarArrangement(IReadOnlyList<PlacedSlot> slots, float width)
	{
		this.Slots = slots;
		this.Width = width;

	}

	public void Deconstruct(out IReadOnlyList<PlacedSlot> slots, out float width)
	{
		slots = Slots;
		width = Width;
	}
}
