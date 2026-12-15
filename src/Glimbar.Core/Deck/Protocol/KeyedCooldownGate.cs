using System.Collections.Generic;

namespace Glimbar.Core.Deck.Protocol;

public sealed class KeyedCooldownGate(double cooldownMs)
{
	public sealed record KeyedCooldownGateValue
	{
		public double AskedAt { get; set; }

		public int? Level { get; set; }

		public double LevelAt { get; set; }

		public KeyedCooldownGateValue(double askedAt, int? level, double levelAt)
		{
			this.AskedAt = askedAt;
			this.Level = level;
			this.LevelAt = levelAt;

		}

		public void Deconstruct(out double askedAt, out int? level, out double levelAt)
		{
			askedAt = AskedAt;
			level = Level;
			levelAt = LevelAt;
		}
	}

	private double _cooldownMs = cooldownMs;

	private readonly Dictionary<string, KeyedCooldownGateValue> _entries = new Dictionary<string, KeyedCooldownGateValue>();

	public bool IsReady(string key, double now)
	{
		if (_entries.TryGetValue(NotificationRateLimiter.NormalizeKey(key), out var entry) && !(now < entry.AskedAt))
		{
			return now - entry.AskedAt >= _cooldownMs;
		}
		return true;
	}

	public void Record(string key, double now)
	{
		string normalizedKey = NotificationRateLimiter.NormalizeKey(key);
		_entries[normalizedKey] = _entries.TryGetValue(normalizedKey, out var previous)
			? previous with { AskedAt = now }
			: new KeyedCooldownGateValue(now, null, 0.0);
	}

	public void RecordLevel(string key, int level, double now)
	{
		string normalizedKey = NotificationRateLimiter.NormalizeKey(key);
		_entries[normalizedKey] = _entries.TryGetValue(normalizedKey, out var previous)
			? previous with { Level = level, LevelAt = now }
			: new KeyedCooldownGateValue(now, level, now);
	}

	public int? GetPendingLevel(string key, double now)
	{
		if (_entries.TryGetValue(NotificationRateLimiter.NormalizeKey(key), out var entry)
			&& entry.Level is int level && now >= entry.LevelAt && now - entry.LevelAt < _cooldownMs)
		{
			return level;
		}
		return null;
	}
}
