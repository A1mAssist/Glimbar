using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Glimbar.Core.Security;

public static class FlipCardLayout
{
	[StructLayout(LayoutKind.Auto)]
	internal struct FlipCardLayoutBlob
	{
		public (float X, float Y, float Z) CardCenter;

		public float CosTilt;

		public float SinTilt;

		public float PerspectiveDistance;

		public (float X, float Y) ProjectionCenter;
	}

	public const int VisibleCardCount = 8;

	public const float TiltDegrees = 22f;

	private const float _centerX = 0.58f;

	private const float _centerY = 0.56f;

	private const float _xTiltPerStep = -0.045f;

	private const float _yTiltPerStep = 0.05f;

	private const float _depthPerStep = 0.16f;

	private const float _pivotX = 0.5f;

	private const float _scaleFalloff = 0.55f;

	private const float _perspectiveDistance = 1.15f;

	private const float _halfWidth = 0.5f;

	private const float _pivotY = 0.42f;

	private const float _value = 0.45f;

	public static IReadOnlyList<SwitcherCard> BuildCards(IReadOnlyList<(float W, float H)> sizes, float progress, float width, float height)
	{
		int cardCount = Math.Min(sizes.Count, 16);
		List<SwitcherCard> cards = new List<SwitcherCard>(Math.Min(cardCount, 9));
		for (int index = 0; index < cardCount; index++)
		{
			float cardProgress = NormalizeProgress(index, progress, cardCount);
			float visibility = ComputeVisibility(cardProgress, cardCount);
			if (!(visibility <= 0.002f))
			{
				cards.Add(CreateCard(index, cardProgress, visibility, sizes[index], width, height));
			}
		}
		SwitcherLayout.SortCards(cards);
		return cards;
	}

	public static float NormalizeProgress(int index, float progress, int count)
	{
		if (count > 1)
		{
			return SwitcherLayout.Wrap((float)index - progress + 1f, count) - 1f;
		}
		return 0f;
	}

	public static float ComputeVisibility(float progress, int count)
	{
		if (count <= 1)
		{
			return 1f;
		}
		if (progress < 0f)
		{
			return Math.Clamp(1f + progress, 0f, 1f);
		}
		return MathF.Min(Math.Clamp((float)(count - 1) - progress, 0f, 1f), Math.Clamp(8f - progress, 0f, 1f));
	}

	private static SwitcherCard CreateCard(int index, float progress, float visibility, (float W, float H) size, float width, float height)
	{
		float scale = SwitcherLayout.FitScale(size, 0.5f * width, 0.55f * height);
		float halfWidth = size.W * scale / 2f;
		float halfHeight = size.H * scale / 2f;
		FlipCardLayoutBlob projection = default;
		projection.CardCenter = (X: width * (0.58f + progress * -0.045f), Y: height * (0.56f - progress * 0.05f), Z: width * 0.16f * progress);
		projection.CosTilt = MathF.Cos(MathF.PI * 11f / 90f);
		projection.SinTilt = MathF.Sin(MathF.PI * 11f / 90f);
		projection.PerspectiveDistance = width * 1.15f;
		projection.ProjectionCenter = (X: width * 0.5f, Y: height * 0.42f);
		(float, float)[] corners = new (float, float)[4]
		{
			ProjectCorner(0f - halfWidth, 0f - halfHeight, ref projection),
			ProjectCorner(halfWidth, 0f - halfHeight, ref projection),
			ProjectCorner(halfWidth, halfHeight, ref projection),
			ProjectCorner(0f - halfWidth, halfHeight, ref projection)
		};
		float light = 1f - 0.55f * Math.Clamp(progress / 7f, 0f, 1f);
		return new SwitcherCard(index, corners, light, visibility, projection.CardCenter.Z);
	}

	internal static (float X, float Y) ProjectCorner(float localX, float localY, ref FlipCardLayoutBlob projection)
	{
		float x = projection.CardCenter.X + localX * projection.CosTilt;
		float depth = projection.CardCenter.Z - localX * projection.SinTilt;
		float y = projection.CardCenter.Y + localY;
		float scale = projection.PerspectiveDistance / MathF.Max(projection.PerspectiveDistance * 0.05f, projection.PerspectiveDistance + depth);
		return (X: projection.ProjectionCenter.X + (x - projection.ProjectionCenter.X) * scale,
			Y: projection.ProjectionCenter.Y + (y - projection.ProjectionCenter.Y) * scale);
	}
}
