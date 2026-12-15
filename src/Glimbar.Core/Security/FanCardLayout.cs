using System;
using System.Collections.Generic;

namespace Glimbar.Core.Security;

public static class FanCardLayout
{
	public const float MaxAngleStepDegrees = 9f;

	public const float TotalSpreadDegrees = 60f;

	private const float _heightFactor = 1.6f;

	private const float _verticalOffset = 0.5f;

	private const float _cardScale = 0.3f;

	private const float _cardHeightScale = 0.42f;

	private const float _lift = 0.05f;

	private const float _arcScale = 0.7f;

	public static IReadOnlyList<SwitcherCard> BuildCards(IReadOnlyList<(float W, float H)> sizes, float centerIndex, float width, float height)
	{
		int cardCount = Math.Min(sizes.Count, 16);
		List<SwitcherCard> cards = new List<SwitcherCard>(cardCount);
		if (cardCount == 0)
		{
			return cards;
		}
		float angleStepDegrees = ((cardCount < 2) ? 0f : MathF.Min(MaxAngleStepDegrees, TotalSpreadDegrees / ((float)cardCount / 2f)));
		float pivotX = width / 2f;
		float pivotY = height * 1.6f;
		float baseRadius = pivotY - height * 0.5f;
		for (int index = 0; index < cardCount; index++)
		{
			float offset = ComputeAngle(index, centerIndex, cardCount);
			float angleRadians = offset * angleStepDegrees * MathF.PI / 180f;
			float centerWeight = MathF.Max(0f, 1f - MathF.Abs(offset));
			float radius = baseRadius + height * 0.05f * centerWeight;
			float scale = SwitcherLayout.FitScale(sizes[index], 0.3f * width, 0.42f * height);
			float centerX = pivotX + radius * MathF.Sin(angleRadians);
			float centerY = pivotY - radius * MathF.Cos(angleRadians);
			(float, float)[] corners = SwitcherLayout.BuildCorners(centerX, centerY, sizes[index].W * scale / 2f, sizes[index].H * scale / 2f, angleRadians);
			float normalizedDistance = ((cardCount < 2) ? 0f : (MathF.Abs(offset) / ((float)cardCount / 2f)));
			float light = 1f - 0.3f * MathF.Min(1f, MathF.Abs(offset) / 4f);
			float alpha = ((cardCount < 3) ? 1f : Math.Clamp(((float)cardCount / 2f - MathF.Abs(offset)) / 0.6f, 0f, 1f));
			cards.Add(new SwitcherCard(index, corners, light, alpha, MathF.Abs(offset) + normalizedDistance * 0.001f));
		}
		SwitcherLayout.SortCards(cards);
		return cards;
	}

	public static float ComputeAngle(int index, float center, int count)
	{
		if (count <= 1)
		{
			return 0f;
		}
		float wrappedOffset = SwitcherLayout.Wrap((float)index - center, count);
		if (!(wrappedOffset >= (float)count / 2f))
		{
			return wrappedOffset;
		}
		return wrappedOffset - (float)count;
	}
}
