using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace Glimbar.Core.Security;

public static class SwitcherLayout
{
	[StructLayout(LayoutKind.Auto)]
	internal struct SwitcherLayoutBlob
	{
		public float CenterX;

		public float CosAngle;

		public float SinAngle;

		public float CenterY;
	}

	public const string RingStyleName = "ring";

	public const string FanStyleName = "fan";

	public const string FlipStyleName = "flip";

	public static readonly IReadOnlyList<string> StyleNames = Array.AsReadOnly<string>(new string[3]
	{
		"ring",
		"fan",
		"flip"
	});

	public const int MaxCards = 16;

	public static string NormalizeStyle(string? style)
	{
		return style is not null && StyleNames.Contains(style) ? style : RingStyleName;
	}

	public static IReadOnlyList<SwitcherCard> BuildCards(string style, IReadOnlyList<(float W, float H)> sizes, float width, float height, float progress)
	{
		string normalizedStyle = NormalizeStyle(style);
		if (!(normalizedStyle == "fan"))
		{
			if (normalizedStyle == "flip")
			{
				return FlipCardLayout.BuildCards(sizes, width, height, progress);
			}
			return RingCardLayout.BuildCards(sizes, width, height, progress);
		}
		return FanCardLayout.BuildCards(sizes, width, height, progress);
	}

	internal static float Wrap(float value, int count)
	{
		float remainder = value % (float)count;
		if (!(remainder < 0f))
		{
			return remainder;
		}
		return remainder + (float)count;
	}

	internal static void SortCards(List<SwitcherCard> cards)
	{
		cards.Sort((SwitcherCard left, SwitcherCard right) => (!(MathF.Abs(left.Depth - right.Depth) < 0.01f)) ? right.Depth.CompareTo(left.Depth) : left.Index.CompareTo(right.Index));
	}

	internal static (float X, float Y)[] BuildCorners(float centerX, float centerY, float halfWidth, float halfHeight, float angle)
	{
		SwitcherLayoutBlob transform = default;
		transform.CenterX = centerX;
		transform.CenterY = centerY;
		transform.SinAngle = MathF.Sin(angle);
		transform.CosAngle = MathF.Cos(angle);
		return new (float, float)[4]
		{
			TransformCorner(0f - halfWidth, 0f - halfHeight, ref transform),
			TransformCorner(halfWidth, 0f - halfHeight, ref transform),
			TransformCorner(halfWidth, halfHeight, ref transform),
			TransformCorner(0f - halfWidth, halfHeight, ref transform)
		};
	}

	internal static float FitScale((float W, float H) size, float width, float height)
	{
		return MathF.Min(1f, MathF.Min(width / MathF.Max(1f, size.W), height / MathF.Max(1f, size.H)));
	}

	internal static (float X, float Y) TransformCorner(float localX, float localY, ref SwitcherLayoutBlob transform)
	{
		return (X: transform.CenterX + localX * transform.CosAngle - localY * transform.SinAngle,
			Y: transform.CenterY + localX * transform.SinAngle + localY * transform.CosAngle);
	}
}
