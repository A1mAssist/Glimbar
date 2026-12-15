using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace Glimbar.Core.Common;

public sealed class WallpaperImageCache
{
	private readonly Queue<(string Key, string Source)> _entries = new Queue<(string, string)>();

	private readonly HashSet<string> _keys = new HashSet<string>(StringComparer.Ordinal);

	public int GetEntryCount()
	{
		return _entries.Count;
	}

	public bool Contains(string key)
	{
		return _keys.Contains(key);
	}

	public IReadOnlyCollection<string> Keys => _keys;

	public bool TryAdd(string key, string source)
	{
		if (!_keys.Add(key))
		{
			return false;
		}
		_entries.Enqueue((key, source));
		return true;
	}

	public int EvictUntil(Action<string, string> onEvicted, Func<double> clock, double deadline)
	{
		int evicted = 0;
		while (_entries.TryDequeue(out var entry))
		{
			_keys.Remove(entry.Key);
			onEvicted(entry.Key, entry.Source);
			evicted++;
			if (clock() >= deadline)
			{
				break;
			}
		}
		return evicted;
	}

	public static string CreateCacheKey(string source, int width)
	{
		return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(source.ToUpperInvariant() + "|" + width + "|2")), 0, 16).ToLowerInvariant() + ".png";
	}
}
