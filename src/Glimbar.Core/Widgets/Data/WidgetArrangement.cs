using System.Collections.Generic;

namespace Glimbar.Core.Widgets.Data;

public sealed record WidgetArrangement
{
	public IReadOnlyList<WidgetSlot> Slots { get; set; }

	public float DialX { get; set; }

	public float DialY { get; set; }

	public int Rows { get; set; }

	public WidgetArrangement(IReadOnlyList<WidgetSlot> slots, float dialX, float dialY, int rows)
	{
		Slots = slots;
		DialX = dialX;
		DialY = dialY;
		Rows = rows;
	}

	public void Deconstruct(out IReadOnlyList<WidgetSlot> slots, out float dialX, out float dialY, out int rows)
	{
		slots = Slots;
		dialX = DialX;
		dialY = DialY;
		rows = Rows;
	}
}
