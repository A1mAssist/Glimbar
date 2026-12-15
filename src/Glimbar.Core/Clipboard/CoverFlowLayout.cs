using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Clipboard;

public static class CoverFlowLayout
{
	public const float VisibleRange = 3.2f;

	private const float AdjacentShift = 0.72f;
	private const float AdditionalShift = 0.24f;
	private const float AdjacentScale = 0.78f;

	private static CoverFlowPlace GetPlacement(float offset)
	{
		float distance = MathF.Abs(offset);
		float firstStep = MathF.Min(distance, 1f);
		float remainingSteps = MathF.Max(distance - 1f, 0f);
		float x = MathF.Sign(offset) * (AdjacentShift * firstStep + AdditionalShift * remainingSteps);
		float scale = 1f - (1f - AdjacentScale) * firstStep - 0.04f * remainingSteps;
		float turn = Math.Clamp(offset, -1f, 1f);
		float edgeFade = MathF.Max(distance - 2.2f, 0f);
		float alpha = Math.Clamp(1f - 0.22f * remainingSteps - edgeFade, 0f, 1f);
		return new CoverFlowPlace(x, scale, turn, alpha);
	}

	private static IReadOnlyList<int> GetVisibleIndicesInPaintOrder(int itemCount, float focus)
	{
		float Distance(int index) => MathF.Abs(index - focus);

		// Paint distant cards first. Equal distances keep their original index order.
		return Enumerable.Range(0, Math.Max(0, itemCount))
			.Where(index => Distance(index) < VisibleRange)
			.OrderByDescending(Distance)
			.ToList().AsReadOnly();
	}

	public static CoverFlowPlace CalculatePlacement(float offset) => GetPlacement(offset);

	public static IReadOnlyList<int> GetPaintOrder(int itemCount, float focus) =>
		GetVisibleIndicesInPaintOrder(itemCount, focus);
}
