using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Widgets.Data;

public static class WidgetArrangementBuilder
{
	public static int GetColumnCount(WidgetTiles tiles) => GetColumnCountForList(WidgetListNormalizer.FromFlags(tiles));

	public static int GetColumnCountForList(IReadOnlyList<WidgetTiles> tiles) => tiles.Count < 3 ? 1 : 2;

	public static WidgetArrangement Build(WidgetTiles tiles, float x, float y, float width, float height, float gap, float rightInset) =>
		BuildFromList(WidgetListNormalizer.FromFlags(tiles), x, y, width, height, gap, rightInset);

	public static WidgetArrangement BuildFromList(IReadOnlyList<WidgetTiles> tiles, float x, float y, float width, float height, float gap, float rightInset)
	{
		WidgetTiles[] visible = tiles.Take(WidgetListNormalizer.MaxTiles).ToArray();
		float centerX = x + width / 2f;
		float firstRowCenter = y + height / 2f;
		float secondRowTop = y + height + gap;

		if (visible.Length == 4)
		{
			// A full grid leaves the dial at the intersection of the two gaps.
			float cellWidth = (width - gap) / 2f;
			float secondColumnLeft = x + cellWidth + gap;
			var grid = Array.AsReadOnly<WidgetSlot>(
			[
				new(visible[0], new WidgetBox(x, y, cellWidth, height)),
				new(visible[1], new WidgetBox(secondColumnLeft, y, cellWidth, height)),
				new(visible[2], new WidgetBox(x, secondRowTop, cellWidth, height)),
				new(visible[3], new WidgetBox(secondColumnLeft, secondRowTop, cellWidth, height))
			]);
			return new WidgetArrangement(grid, centerX, y + height + gap / 2f, 2);
		}
		if (visible.Length <= 1)
		{
			WidgetTiles tile = visible.Length == 1 ? visible[0] : WidgetTiles.None;
			var slot = new WidgetSlot(tile, new WidgetBox(x, y, width - rightInset - gap, height));
			return new WidgetArrangement([slot], x + width - rightInset / 2f, firstRowCenter, 1);
		}

		float sideWidth = (width - rightInset - gap * 2f) / 2f;
		var slots = new List<WidgetSlot>
		{
			new(visible[0], new WidgetBox(x, y, sideWidth, height)),
			new(visible[1], new WidgetBox(x + width - sideWidth, y, sideWidth, height))
		};
		if (visible.Length == 3)
		{
			slots.Add(new WidgetSlot(visible[2], new WidgetBox(x, secondRowTop, width, height)));
		}
		return new WidgetArrangement(slots, centerX, firstRowCenter, visible.Length == 3 ? 2 : 1);
	}
}
