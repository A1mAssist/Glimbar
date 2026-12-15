using System;

namespace Glimbar.Core.Media.Lyrics;

public record struct LyricMediaTimeline(TimeSpan Position, TimeSpan Duration, DateTimeOffset LastUpdated, bool IsPlaying, double Rate = 1.0)
{
	public static readonly LyricMediaTimeline Empty = new LyricMediaTimeline(TimeSpan.Zero, TimeSpan.Zero, DateTimeOffset.MinValue, false);

	public bool HasDuration => Duration > TimeSpan.Zero;

	public TimeSpan GetPosition(DateTimeOffset now)
	{
		TimeSpan timeSpan = Position;
		if (IsPlaying)
		{
			TimeSpan timeSpan2 = now - LastUpdated;
			if (timeSpan2 > TimeSpan.Zero)
			{
				timeSpan += timeSpan2 * GetEffectivePlaybackRate();
			}
		}
		if (HasDuration && timeSpan > Duration)
		{
			timeSpan = Duration;
		}
		if (timeSpan < TimeSpan.Zero)
		{
			timeSpan = TimeSpan.Zero;
		}
		return timeSpan;
	}

	public static LyricMediaTimeline ApplyReport(LyricMediaTimeline previous, TimelineReport? acceptedReport, TimelineReport freshReport, DateTimeOffset now)
	{
		if (acceptedReport.HasValue && freshReport.IsBlank && previous.HasDuration)
		{
			if (previous.IsPlaying != freshReport.IsPlaying || !previous.Rate.Equals(freshReport.Rate))
			{
				return new LyricMediaTimeline(previous.GetPosition(now), previous.Duration, now, freshReport.IsPlaying, freshReport.Rate);
			}
			return previous;
		}
		if (acceptedReport.HasValue)
		{
			TimelineReport valueOrDefault = acceptedReport.GetValueOrDefault();
			if (freshReport.Matches(valueOrDefault))
			{
				if (previous.IsPlaying == freshReport.IsPlaying && previous.Rate.Equals(freshReport.Rate))
				{
					return previous;
				}
				return new LyricMediaTimeline(previous.GetPosition(now), freshReport.Duration, now, freshReport.IsPlaying, freshReport.Rate);
			}
		}
		return new LyricMediaTimeline(freshReport.Position, freshReport.Duration, freshReport.Stamp ?? now, freshReport.IsPlaying, freshReport.Rate);
	}

	private double GetEffectivePlaybackRate()
	{
		if (!double.IsFinite(Rate) || !(Rate >= 0.0))
		{
			return 1.0;
		}
		return Rate;
	}

	public double GetProgress(DateTimeOffset now)
	{
		if (!HasDuration)
		{
			return 0.0;
		}
		return Math.Clamp(GetPosition(now) / Duration, 0.0, 1.0);
	}

	public static string FormatTime(TimeSpan value)
	{
		if (value < TimeSpan.Zero)
		{
			value = TimeSpan.Zero;
		}
		if (!(value.TotalHours >= 1.0))
		{
			return $"{value.Minutes}:{value.Seconds:00}";
		}
		return $"{(int)value.TotalHours}:{value.Minutes:00}:{value.Seconds:00}";
	}
}
