using System;

namespace Glimbar.Core.Media.Lyrics;

public record struct TimelineReport(TimeSpan Position, TimeSpan Duration, DateTimeOffset? Stamp, bool IsPlaying, double Rate = 1.0)
{
	public static readonly TimeSpan MaxDurationDrift = TimeSpan.FromDays(7);

	public bool IsBlank => Position == TimeSpan.Zero && Duration <= TimeSpan.Zero;

	// A repeated position report can still carry a change of playback state or rate.
	public bool Matches(TimelineReport other) =>
		Position == other.Position && Duration == other.Duration && Stamp == other.Stamp;

	public static TimelineReport Create(TimeSpan position, TimeSpan previousPosition, TimeSpan duration,
		DateTimeOffset? lastUpdated, bool isPlaying, double rate)
	{
		// Media sessions pass StartTime and EndTime as the second and third arguments.
		TimeSpan elapsed = PositiveOffset(position, previousPosition, TimeSpan.MaxValue);
		TimeSpan length = PositiveOffset(duration, previousPosition, MaxDurationDrift);
		return new TimelineReport(elapsed, length, lastUpdated, isPlaying, rate);
	}

	private static TimeSpan PositiveOffset(TimeSpan value, TimeSpan start, TimeSpan limit)
	{
		Int128 ticks = (Int128)value.Ticks - start.Ticks;
		return ticks > 0 && ticks <= limit.Ticks ? TimeSpan.FromTicks((long)ticks) : TimeSpan.Zero;
	}
}
