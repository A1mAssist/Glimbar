using System;
using System.Collections.Generic;

namespace Glimbar.Core.Security;

public static class CardGeometry
{
	public const int MaxCardWidth = 400;

	private const float _maxScale = 1.2f;

	public static bool IsCompactWidth(float width)
	{
		return width <= 480.00003f;
	}

	public static float ComputeCardWidth(IReadOnlyList<(float X, float Y)> corners)
	{
		return MathF.Max(Distance(corners[0], corners[1]), Distance(corners[3], corners[2]));
	}

	private static float Distance((float X, float Y) pointA, (float X, float Y) pointB)
	{
		return MathF.Sqrt((pointB.X - pointA.X) * (pointB.X - pointA.X) + (pointB.Y - pointA.Y) * (pointB.Y - pointA.Y));
	}
}
