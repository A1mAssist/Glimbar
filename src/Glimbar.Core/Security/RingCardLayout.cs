using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Glimbar.Core.Security;

public static class RingCardLayout
{
	[StructLayout(LayoutKind.Auto)]
	internal struct RingCardLayoutBlob
	{
		public (float X, float Y, float Z) CardCenter;

		public float CosTilt;

		public float SinTilt;

		public float PerspectiveDistance;

		public (float X, float Y) ProjectionCenter;
	}

	public const int MaxCards = 16;

	public const float TiltDegrees = 26f;

	private const float _centerX = 0.5f;

	private const float _centerY = 0.52f;

	private const float _radiusX = 0.37f;

	private const float _depthBase = 0.5f;

	private const float _depthTilt = 0.2f;

	private const float _cardWidthScale = 0.34f;

	private const float _cardHeightScale = 0.44f;

	private const float _perspectiveDistance = 1.2f;

	private const float _pivotX = 0.4f;

	private const float _pivotY = 0.4f;

	public static IReadOnlyList<SwitcherCard> BuildCards(IReadOnlyList<(float W, float H)> sizes, float centerIndex, float width, float height)
	{
		int cardCount = Math.Min(sizes.Count, 16);
		List<SwitcherCard> cards = new List<SwitcherCard>(cardCount);
		for (int index = 0; index < cardCount; index++)
		{
			cards.Add(CreateCard(index, ComputeAngle(index, centerIndex, cardCount), sizes[index], width, height));
		}
		SwitcherLayout.SortCards(cards);
		return cards;
	}

	public static float ComputeAngle(int index, float center, int count)
	{
		if (count > 1)
		{
			return MathF.PI * 2f * ((float)index - center) / (float)count;
		}
		return 0f;
	}

	private static SwitcherCard CreateCard(int index, float angle, (float W, float H) size, float width, float height)
	{
		float sinAngle = MathF.Sin(angle);
		float cosAngle = MathF.Cos(angle);
		float scale = MathF.Min(1f, MathF.Min(0.34f * width / MathF.Max(1f, size.W), 0.44f * height / MathF.Max(1f, size.H)));
		float halfWidth = size.W * scale / 2f;
		float halfHeight = size.H * scale / 2f;
		float depth = width * 0.5f * (1f - cosAngle);
		RingCardLayoutBlob projection = default;
		projection.CardCenter = (X: width * (0.5f + 0.37f * sinAngle), Y: height * 0.52f - depth * 0.2f, Z: depth);
		float tilt = (0f - sinAngle) * 26f * MathF.PI / 180f;
		projection.CosTilt = MathF.Cos(tilt);
		projection.SinTilt = MathF.Sin(tilt);
		projection.PerspectiveDistance = width * 1.2f;
		projection.ProjectionCenter = (X: width * 0.5f, Y: height * 0.4f);
		(float, float)[] corners = new (float, float)[4]
		{
			ProjectCorner(0f - halfWidth, 0f - halfHeight, ref projection),
			ProjectCorner(halfWidth, 0f - halfHeight, ref projection),
			ProjectCorner(halfWidth, halfHeight, ref projection),
			ProjectCorner(0f - halfWidth, halfHeight, ref projection)
		};
		float light = 0.4f + 0.6f * (1f + cosAngle) / 2f;
		return new SwitcherCard(index, corners, light, 1f, depth);
	}

	internal static (float X, float Y) ProjectCorner(float localX, float localY, ref RingCardLayoutBlob projection)
	{
		float x = projection.CardCenter.X + localX * projection.CosTilt;
		float depth = projection.CardCenter.Z - localX * projection.SinTilt;
		float y = projection.CardCenter.Y + localY;
		float scale = projection.PerspectiveDistance / MathF.Max(projection.PerspectiveDistance * 0.05f, projection.PerspectiveDistance + depth);
		return (X: projection.ProjectionCenter.X + (x - projection.ProjectionCenter.X) * scale,
			Y: projection.ProjectionCenter.Y + (y - projection.ProjectionCenter.Y) * scale);
	}
}
