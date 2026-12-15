using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Widgets.Data;

public sealed record PingStats
{
	public const int MaxSamples = 30;
	public static readonly PingStats Empty = new(Array.Empty<double?>());

	public PingStats(IReadOnlyList<double?> samples) => Samples = samples;

	// Oldest first. A missing round-trip time represents a lost packet.
	public IReadOnlyList<double?> Samples { get; set; }

	public PingStats WithSample(double? value) =>
		new(Samples.TakeLast(MaxSamples - 1).Append(value).ToList().AsReadOnly());

	public bool HasData => Samples.Count > 0;
	public double? Last => HasData ? Samples[^1] : null;
	public double? Average => Samples.Average();
	public double Loss => HasData ? 100.0 * Samples.Count(sample => sample is null) / Samples.Count : 0;

	public double? Jitter
	{
		get
		{
			double? previous = null;
			double totalDifference = 0;
			int pairs = 0;
			foreach (double? sample in Samples)
			{
				if (sample is not double current)
					continue;
				if (previous is double last)
				{
					totalDifference += Math.Abs(current - last);
					pairs++;
				}
				previous = current;
			}
			return pairs == 0 ? null : totalDifference / pairs;
		}
	}

	public PingQuality Quality
	{
		get
		{
			if (Last is not double milliseconds)
				return PingQuality.Lost;
			if (Loss >= 5 || milliseconds >= 100)
				return PingQuality.Bad;
			return milliseconds >= 50 ? PingQuality.Fair : PingQuality.Good;
		}
	}

	public void Deconstruct(out IReadOnlyList<double?> samples) => samples = Samples;
}
