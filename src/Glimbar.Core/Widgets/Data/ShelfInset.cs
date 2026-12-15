using System;

namespace Glimbar.Core.Widgets.Data;

public static class ShelfInset
{
	public const float SeatSize = 19f;
	public const float ExpandedSeatSize = 28f;
	public const float LiftDistance = 3f;

	private const float InsetX = 12f;
	private const float InsetY = 7f;
	private const float Expansion = (ExpandedSeatSize - SeatSize) / 2f;

	public static ShelfRect GetSeatRect(float width, float height, float progress)
	{
		float left = width - InsetX;
		float top = height - InsetY - LiftDistance * Math.Clamp(progress, 0f, 1f);
		return new ShelfRect(left, top, left + SeatSize, top + SeatSize);
	}

	public static ShelfRect OffsetSeatRect(float width, float height, ShelfRect container)
	{
		ShelfRect resting = GetSeatRect(width, height, 0f);
		ShelfRect lifted = GetSeatRect(width, height, 1f);
		return new ShelfRect(resting.Left - Expansion, lifted.Top - Expansion,
			resting.Right + Expansion, resting.Bottom + Expansion).Intersect(container);
	}
}
