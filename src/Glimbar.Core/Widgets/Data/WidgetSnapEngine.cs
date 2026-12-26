using System;
using System.Collections.Generic;

namespace Glimbar.Core.Widgets.Data;

public readonly record struct WidgetRect(double Left, double Top, double Width, double Height)
{
	public double Right => Left + Width;

	public double Bottom => Top + Height;

	public double CenterX => Left + Width / 2.0;

	public double CenterY => Top + Height / 2.0;

	public WidgetRect WithPosition(double left, double top) => this with { Left = left, Top = top };

	public bool Overlaps(WidgetRect other, double tolerance = 0.0) =>
		Left < other.Right - tolerance && Right > other.Left + tolerance &&
		Top < other.Bottom - tolerance && Bottom > other.Top + tolerance;
}

public readonly record struct WidgetSnapState(double? LockedX, double? LockedY, double? GuideX, double? GuideY)
{
	public static WidgetSnapState None => default;
}

public readonly record struct WidgetSnapResult(WidgetRect Bounds, double? GuideX, double? GuideY, WidgetSnapState State);

public static class WidgetSnapEngine
{
	public const double DefaultThreshold = 9.0;
	public const double DefaultReleaseThreshold = 15.0;
	public const double DefaultGap = 12.0;

	public static WidgetSnapResult SnapMove(WidgetRect desired, WidgetRect workArea, IReadOnlyList<WidgetRect> others,
		bool enabled = true, double threshold = DefaultThreshold, double releaseThreshold = DefaultReleaseThreshold,
		double gap = DefaultGap, WidgetSnapState previous = default)
	{
		(double position, double? guide) x = enabled
			? FindAxis(desired, workArea, others, true, threshold, releaseThreshold, gap, previous.LockedX, previous.GuideX)
			: (desired.Left, null);
		(double position, double? guide) y = enabled
			? FindAxis(desired, workArea, others, false, threshold, releaseThreshold, gap, previous.LockedY, previous.GuideY)
			: (desired.Top, null);

		double left = Math.Clamp(x.position, workArea.Left, Math.Max(workArea.Left, workArea.Right - desired.Width));
		double top = Math.Clamp(y.position, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - desired.Height));
		double? guideX = x.guide;
		double? guideY = y.guide;
		if (enabled)
		{
			if (Math.Abs(left - x.position) > 0.01)
				guideX = GuideForEdge(left, desired.Width, workArea.Left, workArea.Width);
			else if (guideX == null && left <= workArea.Left + 0.01)
				guideX = workArea.Left;
			else if (guideX == null && left + desired.Width >= workArea.Right - 0.01)
				guideX = workArea.Right;

			if (Math.Abs(top - y.position) > 0.01)
				guideY = GuideForEdge(top, desired.Height, workArea.Top, workArea.Height);
			else if (guideY == null && top <= workArea.Top + 0.01)
				guideY = workArea.Top;
			else if (guideY == null && top + desired.Height >= workArea.Bottom - 0.01)
				guideY = workArea.Bottom;
		}

		WidgetSnapState state = enabled
			? new WidgetSnapState(guideX.HasValue ? left : null, guideY.HasValue ? top : null, guideX, guideY)
			: WidgetSnapState.None;
		return new WidgetSnapResult(desired.WithPosition(left, top), guideX, guideY, state);
	}

	public static WidgetRect Clamp(WidgetRect rect, WidgetRect workArea)
	{
		double left = Math.Clamp(rect.Left, workArea.Left, Math.Max(workArea.Left, workArea.Right - rect.Width));
		double top = Math.Clamp(rect.Top, workArea.Top, Math.Max(workArea.Top, workArea.Bottom - rect.Height));
		return rect.WithPosition(left, top);
	}

	private static (double Position, double? Guide) FindAxis(WidgetRect moving, WidgetRect area,
		IReadOnlyList<WidgetRect> others, bool horizontal,
		double threshold, double releaseThreshold, double gap, double? lockedPosition, double? lockedGuide)
	{
		double Start(WidgetRect rect) => horizontal ? rect.Left : rect.Top;
		double Length(WidgetRect rect) => horizontal ? rect.Width : rect.Height;
		double desired = Start(moving), size = Length(moving);
		double areaStart = Start(area), areaLength = Length(area);
		double maxPosition = Math.Max(areaStart, areaStart + areaLength - size);
		if (lockedPosition is double locked && locked >= areaStart - 0.01 && locked <= maxPosition + 0.01 &&
			Math.Abs(desired - locked) <= releaseThreshold)
		{
			return (Math.Clamp(locked, areaStart, maxPosition), lockedGuide);
		}

		double bestDistance = threshold + 0.001;
		double bestPosition = desired;
		double? bestGuide = null;
		void Consider(double position, double guide)
		{
			if (position < areaStart - 0.01 || position > maxPosition + 0.01)
				return;
			double distance = Math.Abs(desired - position);
			if (distance < bestDistance)
			{
				bestDistance = distance;
				bestPosition = position;
				bestGuide = guide;
			}
		}

		Consider(areaStart, areaStart);
		Consider(maxPosition, areaStart + areaLength);
		if (size < areaLength)
			Consider(areaStart + (areaLength - size) / 2.0, areaStart + areaLength / 2.0);

		// Only neighbours in the same row or column establish a gap. Keep the nearest
		// two on either side so unequal widths and an unsorted window list work too.
		double before = double.NegativeInfinity, beforeStart = before, previousEnd = before;
		double after = double.PositiveInfinity, afterEnd = after, nextStart = after;
		for (int i = 0; i < others.Count; i++)
		{
			WidgetRect other = others[i];
			double otherStart = Start(other);
			double otherLength = Length(other);
			double otherEnd = otherStart + otherLength;
			Consider(otherStart, otherStart);
			Consider(otherEnd - size, otherEnd);
			Consider(otherStart + (otherLength - size) / 2.0, otherStart + otherLength / 2.0);
			if (horizontal ? other.Bottom <= moving.Top || other.Top >= moving.Bottom
				: other.Right <= moving.Left || other.Left >= moving.Right)
				continue;
			if (otherEnd <= desired + threshold)
			{
				if (otherEnd > before)
					(previousEnd, before, beforeStart) = (before, otherEnd, otherStart);
				else previousEnd = Math.Max(previousEnd, otherEnd);
			}
			else if (otherStart >= desired + size - threshold)
			{
				if (otherStart < after)
					(nextStart, after, afterEnd) = (after, otherStart, otherEnd);
				else nextStart = Math.Min(nextStart, otherStart);
			}
		}

		if (double.IsFinite(before) && double.IsFinite(after) && after - before >= size)
		{
			double middle = (before + after - size) / 2;
			Consider(middle, middle + size / 2);
		}
		if (double.IsFinite(previousEnd) && previousEnd <= beforeStart)
		{
			double append = before + (beforeStart - previousEnd);
			if (append + size <= after) Consider(append, append);
		}
		if (double.IsFinite(nextStart) && nextStart >= afterEnd)
		{
			double prepend = after - (nextStart - afterEnd) - size;
			if (prepend >= before) Consider(prepend, prepend + size);
		}
		if (bestGuide == null && before + gap + size <= after)
		{
			Consider(before + gap, before + gap);
			Consider(after - gap - size, after - gap);
		}

		return (bestPosition, bestGuide);
	}

	private static double? GuideForEdge(double position, double size, double areaStart, double areaLength)
	{
		if (Math.Abs(position - areaStart) <= 0.01)
			return areaStart;
		if (Math.Abs(position + size - (areaStart + areaLength)) <= 0.01)
			return areaStart + areaLength;
		return null;
	}
}
