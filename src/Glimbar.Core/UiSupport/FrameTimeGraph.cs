using System;
using System.Collections.Generic;

namespace Glimbar.Core.UiSupport;

public sealed record FrameTimeGraph
{
	public IReadOnlyList<float> Columns { get; set; }

	public float LatestMs { get; set; }

	public float ScaleMs { get; set; }

	public const double DefaultWindowSeconds = 2.0;

	public const int DefaultBucketCount = 56;

	public const int RecentSampleCount = 8;

	public const float ScaleMultiplier = 3f;

	public const float MinimumScaleMs = 4f;

	public const float MaximumScaleMs = 250f;

	public FrameTimeGraph(IReadOnlyList<float> columns, float latestMs, float scaleMs)
	{
		this.Columns = columns;
		this.LatestMs = latestMs;
		this.ScaleMs = scaleMs;

	}

	public static FrameTimeGraph? Build(IReadOnlyList<long> frameTimes, long frameIntervalMs, int bucketCount = 56, double windowSeconds = 2.0)
	{
		ArgumentNullException.ThrowIfNull(frameTimes, "timestamps");
		if (frameIntervalMs <= 0)
		{
			throw new ArgumentOutOfRangeException("ticksPerSecond");
		}
		if (bucketCount <= 0)
		{
			throw new ArgumentOutOfRangeException("columns");
		}
		if (frameTimes.Count < 2)
		{
			return null;
		}
		long windowEnd = frameTimes[frameTimes.Count - 1];
		long windowTicks = (long)(windowSeconds * (double)frameIntervalMs);
		long windowStart = windowEnd - windowTicks;
		double millisecondsPerTick = 1000.0 / (double)frameIntervalMs;
		float[] columns = new float[bucketCount];
		List<float> durationsMs = new List<float>(frameTimes.Count);
		for (int index = 1; index < frameTimes.Count; index++)
		{
			long previousTick = frameTimes[index - 1];
			long currentTick = frameTimes[index];
			if (currentTick > windowStart && currentTick > previousTick)
			{
				float durationMs = (float)((double)(currentTick - previousTick) * millisecondsPerTick);
				durationsMs.Add(durationMs);
				int firstBucket = BucketIndex(Math.Max(previousTick, windowStart), windowStart, windowTicks, bucketCount);
				int lastBucket = BucketIndex(currentTick, windowStart, windowTicks, bucketCount);
				for (int bucket = firstBucket; bucket <= lastBucket; bucket++)
				{
					columns[bucket] = Math.Max(columns[bucket], durationMs);
				}
			}
		}
		if (durationsMs.Count == 0)
		{
			return null;
		}
		float recentAverageMs = 0f;
		int recentCount = Math.Min(RecentSampleCount, durationsMs.Count);
		for (int index = durationsMs.Count - recentCount; index < durationsMs.Count; index++)
		{
			recentAverageMs += durationsMs[index];
		}
		recentAverageMs /= (float)recentCount;
		return new FrameTimeGraph(columns, recentAverageMs, ComputeCeiling(durationsMs));
	}

	private static int BucketIndex(long timestamp, long windowStart, long windowLength, int bucketCount)
	{
		return (int)Math.Clamp((timestamp - windowStart) * bucketCount / Math.Max(1L, windowLength), 0L, bucketCount - 1);
	}

	private static float ComputeCeiling(List<float> values)
	{
		float[] sortedDurations = values.ToArray();
		Array.Sort(sortedDurations);
		return Math.Clamp(sortedDurations[sortedDurations.Length / 2] * 3f, 4f, 250f);
	}

	public float ValueAt(int index)
	{
		if (!(ScaleMs <= 0f))
		{
			return Math.Clamp(Columns[index] / ScaleMs, 0f, 1f);
		}
		return 0f;
	}

	public void Deconstruct(out IReadOnlyList<float> columns, out float latestMs, out float scaleMs)
	{
		columns = Columns;
		latestMs = LatestMs;
		scaleMs = ScaleMs;
	}
}
