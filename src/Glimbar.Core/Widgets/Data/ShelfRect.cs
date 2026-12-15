using System;

namespace Glimbar.Core.Widgets.Data;

public record struct ShelfRect(float Left, float Top, float Right, float Bottom)
{
	public float Width => Right - Left;
	public float Height => Bottom - Top;
	public float MidX => (Left + Right) / 2f;
	public float MidY => (Top + Bottom) / 2f;

	public bool ContainsPoint(float x, float y) => x >= Left && x < Right && y >= Top && y < Bottom;

	public bool ContainsRect(ShelfRect rect) =>
		rect.Left >= Left && rect.Top >= Top && rect.Right <= Right && rect.Bottom <= Bottom;

	public ShelfRect Intersect(ShelfRect other) => new(
		MathF.Max(Left, other.Left), MathF.Max(Top, other.Top),
		MathF.Min(Right, other.Right), MathF.Min(Bottom, other.Bottom));
}
