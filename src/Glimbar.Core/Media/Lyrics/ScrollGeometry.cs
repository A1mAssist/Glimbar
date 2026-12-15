using System;
using System.Collections.Generic;

namespace Glimbar.Core.Media.Lyrics;

public static class ScrollGeometry
{
	public const int WheelNotchDelta = 120;

	public static float GetScrollRange(float content, float viewport)
	{
		return MathF.Max(0f, content - viewport);
	}

	public static bool CanScroll(float content, float viewport)
	{
		return GetScrollRange(content, viewport) > 0.5f;
	}

	public static float ClampOffset(float offset, float content, float viewport)
	{
		if (!float.IsFinite(offset))
		{
			return 0f;
		}
		return Math.Clamp(offset, 0f, GetScrollRange(content, viewport));
	}

	public static float ScrollByWheel(float offset, int delta, float step, float content, float viewport)
	{
		return ClampOffset(ClampOffset(offset, content, viewport) - (float)delta / 120f * step, content, viewport);
	}

	public static float EnsureVisible(float offset, float start, float end, float content, float viewport)
	{
		offset = ClampOffset(offset, content, viewport);
		if (end - start >= viewport || start < offset)
		{
			return ClampOffset(start, content, viewport);
		}
		if (end > offset + viewport)
		{
			return ClampOffset(end - viewport, content, viewport);
		}
		return offset;
	}

	public static ScrollThumb GetThumb(float offset, float content, float viewport, float trackLength, float minThumb)
	{
		float scrollRange = GetScrollRange(content, viewport);
		if (trackLength <= 0f || scrollRange <= 0f)
		{
			return new ScrollThumb(0f, MathF.Max(0f, trackLength));
		}
		float thumbLength = Math.Clamp(trackLength * viewport / content, MathF.Min(minThumb, trackLength), trackLength);
		return new ScrollThumb((trackLength - thumbLength) * ClampOffset(offset, content, viewport) / scrollRange, thumbLength);
	}

	public static float ApplyDrag(float offset, float dragDelta, float content, float viewport, float trackLength, float minThumb)
	{
		float thumbTravel = trackLength - GetThumb(offset, content, viewport, trackLength, minThumb).Length;
		if (thumbTravel <= 0f)
		{
			return ClampOffset(offset, content, viewport);
		}
		return ClampOffset(ClampOffset(offset, content, viewport) + dragDelta * GetScrollRange(content, viewport) / thumbTravel, content, viewport);
	}

	public static float Page(float offset, bool forward, float content, float viewport)
	{
		return ClampOffset(ClampOffset(offset, content, viewport) + (forward ? 1f : (-1f)) * viewport * 0.85f, content, viewport);
	}

	public static (int First, int Last) GetVisibleRange(IReadOnlyList<float> starts, IReadOnlyList<float> lengths, float viewportStart, float viewportLength)
	{
		int firstVisible = -1;
		int lastVisible = -1;
		int count = Math.Min(starts.Count, lengths.Count);
		for (int index = 0; index < count; index++)
		{
			if (!(MathF.Min(starts[index] + lengths[index], viewportStart + viewportLength) - MathF.Max(starts[index], viewportStart) < lengths[index] / 2f))
			{
				if (firstVisible < 0)
				{
					firstVisible = index;
				}
				lastVisible = index;
			}
		}
		if (firstVisible >= 0 || count == 0)
		{
			return (First: firstVisible, Last: lastVisible);
		}
		for (int index = 0; index < count; index++)
		{
			if (starts[index] + lengths[index] > viewportStart)
			{
				return (First: index, Last: index);
			}
		}
		return (First: count - 1, Last: count - 1);
	}
}
