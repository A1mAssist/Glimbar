using System;

namespace Glimbar.Core.Media.Lyrics;

public record struct SpringVector(float X, float Y)
{
	public static readonly SpringVector Zero = new(0f, 0f);
	public static readonly SpringVector One = new(1f, 1f);

	public float Length => MathF.Sqrt(X * X + Y * Y);

	public static SpringVector operator +(SpringVector left, SpringVector right) =>
		new(left.X + right.X, left.Y + right.Y);

	public static SpringVector operator -(SpringVector left, SpringVector right) =>
		new(left.X - right.X, left.Y - right.Y);

	public static SpringVector operator *(SpringVector left, SpringVector right) =>
		new(left.X * right.X, left.Y * right.Y);

	public static SpringVector operator *(SpringVector vector, float scale) => new(vector.X * scale, vector.Y * scale);

	public static SpringVector operator *(float scale, SpringVector vector) => vector * scale;

	public static SpringVector operator /(SpringVector vector, float scale) => new(vector.X / scale, vector.Y / scale);

	public static SpringVector Lerp(SpringVector from, SpringVector target, float amount) => from + (target - from) * amount;

	public override string ToString() => $"({X:0.##}, {Y:0.##})";
}
