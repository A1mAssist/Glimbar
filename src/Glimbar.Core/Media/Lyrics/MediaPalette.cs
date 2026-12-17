using System;
using System.Collections.Generic;
using System.Linq;
using Glimbar.Core.Agents.Activity;

namespace Glimbar.Core.Media.Lyrics;

/// <summary>
/// The artwork's colour roles, distilled from a weighted perceptual clustering.
/// These are source colours; <see cref="MediaBackdropPalette"/> shapes them for a surface.
/// </summary>
public readonly record struct MediaPalette(
	OkLabColor Primary,
	OkLabColor Secondary,
	OkLabColor Highlight,
	OkLabColor Depth,
	OkLabColor Accent)
{
	private const int _clusterCount = 8;
	private const int _maxIterations = 24;
	private const float _convergence = 0.0001f;
	private const float _mergeDistance = 0.04f;
	private const float _minClusterShare = 0.012f;
	private const float _minChromaticPrimaryShare = 0.06f;
	private const float _minChromaticSecondaryShare = 0.04f;
	private const float _minNeutralSecondaryShare = 0.02f;
	private const float _minHighlightShare = 0.035f;
	private const float _chromaticThreshold = 0.022f;
	private const int _quantizationShift = 3;

	public static MediaPalette? FromColors(IReadOnlyList<RgbColor> colors)
	{
		if (colors.Count == 0)
		{
			return null;
		}
		(List<Cluster> merged, long totalWeight) = BuildClusters(colors);
		List<Cluster> candidates = merged.Where(cluster => cluster.Share(totalWeight) >= (double)_minClusterShare).ToList();
		if (candidates.Count == 0)
		{
			candidates = merged;
		}
		List<Cluster> chromatic = candidates
			.Where(cluster => cluster.Center.Chroma >= _chromaticThreshold &&
				cluster.Share(totalWeight) >= _minChromaticPrimaryShare)
			.ToList();
		Cluster primary = chromatic.Count > 0
			? chromatic.OrderByDescending(cluster => PrimaryScore(cluster, totalWeight)).First()
			: candidates.OrderByDescending(cluster => PrimaryScore(cluster, totalWeight)).First();
		List<Cluster> secondaryCandidates = candidates
			.Where(cluster => cluster != primary &&
				cluster.Center.DistanceSquared(primary.Center) >= 0.0025f &&
				(cluster.Center.Chroma < _chromaticThreshold
					? cluster.Share(totalWeight) >= _minNeutralSecondaryShare
					: cluster.Share(totalWeight) >= _minChromaticSecondaryShare))
			.ToList();
		Cluster? secondary = secondaryCandidates.Count > 0
			? secondaryCandidates.OrderByDescending(cluster => SecondaryScore(cluster, primary, totalWeight)).First()
			: null;
		List<Cluster> highlightCandidates = candidates
			.Where(cluster => cluster.Share(totalWeight) >= _minHighlightShare)
			.ToList();
		if (highlightCandidates.Count == 0)
		{
			highlightCandidates = candidates;
		}
		Cluster highlight = highlightCandidates
			.OrderByDescending(cluster => HighlightScore(cluster, totalWeight))
			.ThenByDescending(cluster => cluster.Count)
			.First();
		Cluster depth = candidates
			.OrderBy(cluster => cluster.Center.L)
			.ThenByDescending(cluster => cluster.Count)
			.First();

		OkLabColor primaryColor = primary.Center;
		OkLabColor secondaryColor = secondary is { } secondaryCluster
			? secondaryCluster.Center
			: MakeSecondaryVariant(primaryColor);
		OkLabColor highlightColor = EnsureLightEnough(highlight.Center, primaryColor, secondaryColor);
		OkLabColor depthColor = EnsureDarkEnough(depth.Center, primaryColor, secondaryColor);
		Cluster accentCluster = primary;
		if (primary.Center.Chroma < _chromaticThreshold)
		{
			List<Cluster> accentCandidates = candidates
				.Where(cluster => cluster.Center.Chroma >= _chromaticThreshold &&
					cluster.Share(totalWeight) >= _minChromaticSecondaryShare)
				.ToList();
			if (accentCandidates.Count > 0)
			{
				accentCluster = accentCandidates
					.OrderByDescending(cluster => cluster.Center.Chroma * MathF.Sqrt(cluster.Share(totalWeight)))
					.First();
			}
		}
		return new MediaPalette(primaryColor, secondaryColor, highlightColor, depthColor, accentCluster.Center);
	}

	private static (List<Cluster> Merged, long TotalWeight) BuildClusters(IReadOnlyList<RgbColor> colors)
	{
		var bins = new Dictionary<int, BinAccumulator>();
		foreach (RgbColor color in colors)
		{
			int key = ((color.R >> _quantizationShift) << 10)
				| ((color.G >> _quantizationShift) << 5)
				| (color.B >> _quantizationShift);
			if (!bins.TryGetValue(key, out BinAccumulator? bin))
			{
				bin = new BinAccumulator();
				bins.Add(key, bin);
			}
			bin.Add(color);
		}
		SamplePoint[] points = new SamplePoint[bins.Count];
		int index = 0;
		long totalWeight = 0;
		foreach (KeyValuePair<int, BinAccumulator> entry in bins.OrderBy(static pair => pair.Key))
		{
			BinAccumulator bin = entry.Value;
			RgbColor average = bin.Average();
			points[index++] = new SamplePoint(OkLabColor.FromRgb(average), bin.Count);
			totalWeight += bin.Count;
		}
		if (totalWeight <= 0)
		{
			return ([], 0);
		}
		Cluster[] raw = RunClustering(points, Math.Min(_clusterCount, points.Length), totalWeight);
		return (Merge(raw), totalWeight);
	}

	private static Cluster[] RunClustering(SamplePoint[] points, int count, long totalWeight)
	{
		OkLabColor[] centers = new OkLabColor[count];
		int first = 0;
		for (int index = 1; index < points.Length; index++)
		{
			if (points[index].Count > points[first].Count)
			{
				first = index;
			}
		}
		centers[0] = points[first].Color;
		for (int clusterIndex = 1; clusterIndex < count; clusterIndex++)
		{
			int chosen = 0;
			double bestScore = -1.0;
			for (int index = 0; index < points.Length; index++)
			{
				SamplePoint point = points[index];
				float nearest = float.PositiveInfinity;
				for (int existing = 0; existing < clusterIndex; existing++)
				{
					nearest = MathF.Min(nearest, point.Color.DistanceSquared(centers[existing]));
				}
				// Large regions claim cluster centres first; tiny confetti must not
				// consume a centre just because it is far from the current palette.
				double score = Math.Sqrt(nearest) * point.Count;
				if (score > bestScore)
				{
					bestScore = score;
					chosen = index;
				}
			}
			centers[clusterIndex] = points[chosen].Color;
		}

		int[] assignment = new int[points.Length];
		double[] sumL = new double[count];
		double[] sumA = new double[count];
		double[] sumB = new double[count];
		long[] counts = new long[count];
		for (int iteration = 0; iteration < _maxIterations; iteration++)
		{
			Array.Clear(sumL);
			Array.Clear(sumA);
			Array.Clear(sumB);
			Array.Clear(counts);
			int[]? nearestPoint = null;
			float[] nearestDistance = new float[count];
			Array.Fill(nearestDistance, -1f);
			for (int index = 0; index < points.Length; index++)
			{
				SamplePoint point = points[index];
				int nearest = 0;
				float best = float.PositiveInfinity;
				for (int clusterIndex = 0; clusterIndex < count; clusterIndex++)
				{
					float distance = MathF.Min(float.MaxValue, point.Color.DistanceSquared(centers[clusterIndex]));
					if (distance < best)
					{
						best = distance;
						nearest = clusterIndex;
					}
				}
				assignment[index] = nearest;
				sumL[nearest] += point.Color.L * point.Count;
				sumA[nearest] += point.Color.A * point.Count;
				sumB[nearest] += point.Color.B * point.Count;
				counts[nearest] += point.Count;
				if (best > nearestDistance[nearest])
				{
					nearestDistance[nearest] = best;
					nearestPoint ??= new int[count];
					nearestPoint[nearest] = index;
				}
			}
			float shift = 0f;
			for (int clusterIndex = 0; clusterIndex < count; clusterIndex++)
			{
				OkLabColor updated;
				if (counts[clusterIndex] == 0)
				{
					// Re-seed an empty cluster with the point least represented by its own centre.
					int seed = ReSeed(points, assignment, centers, nearestPoint?[clusterIndex] ?? 0);
					updated = points[seed].Color;
				}
				else
				{
					double inverse = 1.0 / counts[clusterIndex];
					updated = new OkLabColor(
						(float)(sumL[clusterIndex] * inverse),
						(float)(sumA[clusterIndex] * inverse),
						(float)(sumB[clusterIndex] * inverse));
				}
				shift = MathF.Max(shift, MathF.Sqrt(centers[clusterIndex].DistanceSquared(updated)));
				centers[clusterIndex] = updated;
			}
			if (shift < _convergence)
			{
				break;
			}
		}

		// Recompute final membership. The representative is the area-weighted
		// cluster mean; a single saturated bin inside a cluster is not allowed
		// to stand in for all of it.
		Array.Clear(sumL);
		Array.Clear(sumA);
		Array.Clear(sumB);
		Array.Clear(counts);
		for (int index = 0; index < points.Length; index++)
		{
			SamplePoint point = points[index];
			int nearest = 0;
			float best = float.PositiveInfinity;
			for (int clusterIndex = 0; clusterIndex < count; clusterIndex++)
			{
				float distance = MathF.Min(float.MaxValue, point.Color.DistanceSquared(centers[clusterIndex]));
				if (distance < best)
				{
					best = distance;
					nearest = clusterIndex;
				}
			}
			sumL[nearest] += point.Color.L * point.Count;
			sumA[nearest] += point.Color.A * point.Count;
			sumB[nearest] += point.Color.B * point.Count;
			counts[nearest] += point.Count;
		}
		List<Cluster> clusters = new List<Cluster>(count);
		for (int clusterIndex = 0; clusterIndex < count; clusterIndex++)
		{
			if (counts[clusterIndex] == 0)
			{
				continue;
			}
			double inverse = 1.0 / counts[clusterIndex];
			var mean = new OkLabColor(
				(float)(sumL[clusterIndex] * inverse),
				(float)(sumA[clusterIndex] * inverse),
				(float)(sumB[clusterIndex] * inverse));
			clusters.Add(new Cluster(mean, counts[clusterIndex]));
		}
		return clusters.ToArray();
	}

	private static int ReSeed(SamplePoint[] points, int[] assignment, OkLabColor[] centers, int fallback)
	{
		int chosen = Math.Clamp(fallback, 0, points.Length - 1);
		float farthest = -1f;
		for (int index = 0; index < points.Length; index++)
		{
			float distance = points[index].Color.DistanceSquared(centers[assignment[index]]);
			if (distance > farthest)
			{
				farthest = distance;
				chosen = index;
			}
		}
		return chosen;
	}

	private static List<Cluster> Merge(Cluster[] raw)
	{
		List<Cluster> merged = new List<Cluster>(raw.Length);
		foreach (Cluster cluster in raw.OrderByDescending(cluster => cluster.Count))
		{
			int target = -1;
			for (int index = 0; index < merged.Count; index++)
			{
				if (MathF.Sqrt(merged[index].Center.DistanceSquared(cluster.Center)) < _mergeDistance)
				{
					target = index;
					break;
				}
			}
			if (target < 0)
			{
				merged.Add(cluster);
				continue;
			}
			Cluster existing = merged[target];
			long combined = existing.Count + cluster.Count;
			double existingWeight = (double)existing.Count / combined;
			double addedWeight = (double)cluster.Count / combined;
			OkLabColor center = new(
				(float)(existing.Center.L * existingWeight + cluster.Center.L * addedWeight),
				(float)(existing.Center.A * existingWeight + cluster.Center.A * addedWeight),
				(float)(existing.Center.B * existingWeight + cluster.Center.B * addedWeight));
			merged[target] = new Cluster(center, combined);
		}
		return merged;
	}

	private static float PrimaryScore(Cluster cluster, long totalWeight)
	{
		float share = cluster.Share(totalWeight);
		float chroma = MathF.Min(cluster.Center.Chroma, 0.12f);
		float chromaNudge = 1f + 0.18f * (chroma / 0.12f);
		float lightnessNudge = 0.94f + 0.06f * MathF.Min(1f, cluster.Center.L * 1.4f);
		return share * chromaNudge * lightnessNudge;
	}

	private static float SecondaryScore(Cluster cluster, Cluster primary, long totalWeight)
	{
		float share = cluster.Share(totalWeight);
		float distance = MathF.Sqrt(cluster.Center.DistanceSquared(primary.Center));
		float chroma = MathF.Min(cluster.Center.Chroma, 0.14f);
		float chromaWeight = 0.55f + 0.9f * MathF.Min(1f, chroma / 0.08f);
		float separation = 0.92f + 0.08f * HueSeparation(cluster.Center, primary.Center);
		separation *= 0.85f + 0.15f * MathF.Min(1f, distance / 0.22f);
		return share * chromaWeight * separation;
	}

	private static float HueSeparation(OkLabColor first, OkLabColor second)
	{
		if (first.Chroma < 0.008f || second.Chroma < 0.008f)
		{
			return 0.5f;
		}
		float difference = MathF.Abs(first.Hue - second.Hue);
		if (difference > MathF.PI)
		{
			difference = MathF.PI * 2f - difference;
		}
		return difference / MathF.PI;
	}

	private static float HighlightScore(Cluster cluster, long totalWeight)
	{
		float share = cluster.Share(totalWeight);
		return cluster.Center.L + 0.28f * MathF.Sqrt(share) + 0.08f * MathF.Min(cluster.Center.Chroma, 0.16f);
	}

	private static OkLabColor MakeSecondaryVariant(OkLabColor primary)
	{
		float lightness = Math.Clamp(primary.L + 0.11f, 0.1f, 0.9f);
		if (primary.L > 0.86f)
		{
			lightness = Math.Clamp(primary.L - 0.16f, 0.1f, 0.9f);
		}
		return primary.WithLightness(lightness).WithChroma(primary.Chroma * 0.82f);
	}

	private static OkLabColor EnsureLightEnough(OkLabColor highlight, OkLabColor primary, OkLabColor secondary)
	{
		float ceiling = MathF.Max(primary.L, secondary.L);
		if (highlight.L >= ceiling + 0.08f)
		{
			return highlight;
		}
		OkLabColor baseColor = highlight.Chroma > 0.02f ? highlight : primary;
		return baseColor.WithLightness(Math.Clamp(ceiling + 0.2f, 0.58f, 0.9f)).WithChroma(MathF.Max(baseColor.Chroma * 0.72f, 0.025f));
	}

	private static OkLabColor EnsureDarkEnough(OkLabColor depth, OkLabColor primary, OkLabColor secondary)
	{
		float floor = MathF.Min(primary.L, secondary.L);
		if (depth.L <= floor - 0.07f)
		{
			return depth;
		}
		float target = MathF.Max(0.04f, floor - 0.22f);
		if (target > floor - 0.05f)
		{
			target = MathF.Max(0.02f, floor - 0.05f);
		}
		return depth.WithLightness(target).WithChroma(depth.Chroma * 0.8f);
	}

	private sealed class BinAccumulator
	{
		private long _red;
		private long _green;
		private long _blue;

		public long Count { get; private set; }

		public void Add(RgbColor color)
		{
			_red += color.R;
			_green += color.G;
			_blue += color.B;
			Count++;
		}

		public RgbColor Average()
		{
			long count = Math.Max(1, Count);
			return new RgbColor((byte)(_red / count), (byte)(_green / count), (byte)(_blue / count));
		}
	}

	private readonly record struct SamplePoint(OkLabColor Color, long Count);

	private readonly record struct Cluster(OkLabColor Center, long Count)
	{
		public float Share(long totalWeight) => (float)((double)Count / Math.Max(1, totalWeight));
	}
}

public enum MediaBackdropTone
{
	Dark,
	Light,
	Chroma
}

/// <summary>
/// Final gradient roles for the island. Dark and light surfaces use different
/// lightness ranges so the album hue remains recognisable without overpowering text.
/// </summary>
public readonly record struct MediaBackdropPalette(
	OkLabColor Depth,
	OkLabColor Primary,
	OkLabColor Secondary,
	OkLabColor Highlight)
{
	public static MediaBackdropPalette From(MediaPalette source, MediaBackdropTone tone)
	{
		float darkPrimaryLightness = source.Primary.Chroma < 0.012f
			? 0.22f + 0.17f * Math.Clamp(source.Primary.L, 0f, 1f)
			: 0.34f;
		float darkSecondaryLightness = source.Secondary.Chroma < 0.012f
			? 0.20f + 0.14f * Math.Clamp(source.Secondary.L, 0f, 1f)
			: 0.29f;
		MediaBackdropPalette shaped = tone switch
		{
			MediaBackdropTone.Light => new MediaBackdropPalette(
				Shape(source.Depth, 0.755f, 0.55f, 0.05f),
				Shape(source.Primary, 0.815f, 0.72f, 0.065f),
				Shape(source.Secondary, 0.85f, 0.62f, 0.06f),
				Shape(source.Highlight, 0.95f, 0.45f, 0.035f)),
			MediaBackdropTone.Chroma => new MediaBackdropPalette(
				Shape(source.Depth, 0.81f, 0.65f, 0.075f),
				Shape(source.Primary, 0.88f, 0.9f, 0.105f),
				Shape(source.Secondary, 0.9f, 0.8f, 0.095f),
				Shape(source.Highlight, 0.97f, 0.5f, 0.055f)),
			_ => new MediaBackdropPalette(
				Shape(source.Depth, 0.15f, 0.40f, 0.045f),
				Shape(source.Primary, darkPrimaryLightness, 0.92f, 0.115f),
				Shape(source.Secondary, darkSecondaryLightness, 0.86f, 0.105f),
				Shape(source.Highlight, 0.61f, 0.60f, 0.085f))
		};
		// Pure whites, silvers and creams carry no hue of their own. Tint the light with
		// the primary so the bloom stays part of the artwork's colour story.
		float tint = tone == MediaBackdropTone.Light ? 0.22f : 0.34f;
		return shaped with { Highlight = shaped.Highlight.Mix(shaped.Primary, tint).InGamut() };
	}

	public static MediaBackdropPalette Lerp(MediaBackdropPalette from, MediaBackdropPalette to, float amount)
	{
		amount = Math.Clamp(amount, 0f, 1f);
		return new MediaBackdropPalette(
			OkLabColor.Lerp(from.Depth, to.Depth, amount),
			OkLabColor.Lerp(from.Primary, to.Primary, amount),
			OkLabColor.Lerp(from.Secondary, to.Secondary, amount),
			OkLabColor.Lerp(from.Highlight, to.Highlight, amount));
	}

	public float MaxDifference(MediaBackdropPalette other)
	{
		float difference = MathF.Abs(Depth.L - other.Depth.L);
		difference = MathF.Max(difference, MathF.Abs(Depth.A - other.Depth.A));
		difference = MathF.Max(difference, MathF.Abs(Depth.B - other.Depth.B));
		difference = MathF.Max(difference, MathF.Abs(Primary.L - other.Primary.L));
		difference = MathF.Max(difference, MathF.Abs(Primary.A - other.Primary.A));
		difference = MathF.Max(difference, MathF.Abs(Primary.B - other.Primary.B));
		difference = MathF.Max(difference, MathF.Abs(Secondary.L - other.Secondary.L));
		difference = MathF.Max(difference, MathF.Abs(Secondary.A - other.Secondary.A));
		difference = MathF.Max(difference, MathF.Abs(Secondary.B - other.Secondary.B));
		difference = MathF.Max(difference, MathF.Abs(Highlight.L - other.Highlight.L));
		difference = MathF.Max(difference, MathF.Abs(Highlight.A - other.Highlight.A));
		difference = MathF.Max(difference, MathF.Abs(Highlight.B - other.Highlight.B));
		return difference;
	}

	private static OkLabColor Shape(OkLabColor source, float targetLightness, float chromaGain, float maxChroma)
	{
		float chroma = source.Chroma;
		float shapedChroma;
		if (chroma < 0.012f)
		{
			// Monochrome artwork stays monochrome; tiny interference colours remain as a faint cast.
			shapedChroma = chroma * 0.55f;
		}
		else
		{
			shapedChroma = MathF.Min(maxChroma, 0.008f + chroma * chromaGain);
		}
		return source.WithLightness(targetLightness).WithChroma(shapedChroma).InGamut();
	}
}
