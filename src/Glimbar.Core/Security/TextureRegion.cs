using System;
using System.Collections.Generic;

namespace Glimbar.Core.Security;

public static class TextureRegion
{
	public const float SlantMultiplier = 3f;

	public static readonly IReadOnlyList<ushort> QuadIndices = CreateQuadIndices();

	public static (float X, float Y, float U, float V)[] BuildVertices(IReadOnlyList<(float X, float Y)> corners, float slant)
	{
		float edgeSlant = slant * SlantMultiplier;
		var columns = BuildEdgeIntersections((Distance(corners[0], corners[1]) + Distance(corners[3], corners[2])) / 2f, edgeSlant);
		var rows = BuildEdgeIntersections((Distance(corners[0], corners[3]) + Distance(corners[1], corners[2])) / 2f, edgeSlant);
		var vertices = new (float X, float Y, float U, float V)[16];
		for (int row = 0; row < 4; row++)
		{
			for (int column = 0; column < 4; column++)
			{
				var (x, u) = columns[column];
				var (y, v) = rows[row];
				float topLeft = (1f - x) * (1f - y);
				float topRight = x * (1f - y);
				float bottomRight = x * y;
				float bottomLeft = (1f - x) * y;
				vertices[row * 4 + column] = (
					topLeft * corners[0].X + topRight * corners[1].X + bottomRight * corners[2].X + bottomLeft * corners[3].X,
					topLeft * corners[0].Y + topRight * corners[1].Y + bottomRight * corners[2].Y + bottomLeft * corners[3].Y,
					u, v);
			}
		}
		return vertices;
	}

	private static (float At, float InPicture)[] BuildEdgeIntersections(float length, float slant)
	{
		length = MathF.Max(1f, length);
		float inset = MathF.Min(slant, length / 2f);
		float textureInset = (slant + inset) / (4f * slant);
		return new (float, float)[4]
		{
			((0f - slant) / length, 0f),
			(inset / length, textureInset),
			(1f - inset / length, 1f - textureInset),
			(1f + slant / length, 1f)
		};
	}

	private static float Distance((float X, float Y) pointA, (float X, float Y) pointB)
	{
		return MathF.Sqrt((pointB.X - pointA.X) * (pointB.X - pointA.X) + (pointB.Y - pointA.Y) * (pointB.Y - pointA.Y));
	}

	private static ushort[] CreateQuadIndices()
	{
		List<ushort> indices = new List<ushort>(54);
		for (int row = 0; row < 3; row++)
		{
			for (int column = 0; column < 3; column++)
			{
				int topLeft = row * 4 + column;
				indices.Add((ushort)topLeft);
				indices.Add((ushort)(topLeft + 1));
				indices.Add((ushort)(topLeft + 4));
				indices.Add((ushort)(topLeft + 1));
				indices.Add((ushort)(topLeft + 5));
				indices.Add((ushort)(topLeft + 4));
			}
		}
		return indices.ToArray();
	}
}
