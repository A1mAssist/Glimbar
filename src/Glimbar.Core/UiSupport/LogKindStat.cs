using System.Collections.Immutable;

namespace Glimbar.Core.UiSupport;

public sealed record LogKindStat
{
	public record struct LogKindStatValue(double WrittenAt, int HeldBack);

	public double EverySeconds { get; set; }

	public ImmutableDictionary<string, LogKindStatValue> Kinds { get; set; }

	public LogKindStat(double everySeconds, ImmutableDictionary<string, LogKindStatValue> kinds)
	{
		this.EverySeconds = everySeconds;
		this.Kinds = kinds;

	}

	public static LogKindStat Create(double minInterval)
	{
		return new LogKindStat(minInterval, ImmutableDictionary<string, LogKindStatValue>.Empty);
	}

	public (LogKindStat Next, string? Line) AppendLine(string kind, string line, double now)
	{
		bool hasPrevious = Kinds.TryGetValue(kind, out var previous);
		if (hasPrevious && now - previous.WrittenAt < EverySeconds)
		{
			var suppressed = previous with { HeldBack = previous.HeldBack + 1 };
			return (Next: this with { Kinds = Kinds.SetItem(kind, suppressed) }, Line: null);
		}
		string output = hasPrevious && previous.HeldBack > 0
			? $"{line} (and {previous.HeldBack} more like it since the last line)"
			: line;
		return (Next: this with { Kinds = Kinds.SetItem(kind, new LogKindStatValue(now, 0)) }, Line: output);
	}

	public void Deconstruct(out double everySeconds, out ImmutableDictionary<string, LogKindStatValue> kinds)
	{
		everySeconds = EverySeconds;
		kinds = Kinds;
	}
}
