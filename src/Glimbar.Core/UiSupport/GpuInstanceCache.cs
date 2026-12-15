using System;
using System.Collections.Generic;

namespace Glimbar.Core.UiSupport;

public sealed class GpuInstanceCache
{
	public const int MaximumCachedInstances = 4096;

	private readonly Dictionary<string, GpuEngineInstance?> _instances = new Dictionary<string, GpuEngineInstance?>();

	private Dictionary<string, GpuEngineInstance?>.AlternateLookup<ReadOnlySpan<char>> _spanLookup;

	public GpuInstanceCache()
	{
		_spanLookup = _instances.GetAlternateLookup<ReadOnlySpan<char>>();
	}

	public int GetCacheEntryCount()
	{
		return _instances.Count;
	}

	public GpuEngineInstance? GetOrParse(ReadOnlySpan<char> instanceName)
	{
		if (_spanLookup.TryGetValue(instanceName, out var cachedInstance))
		{
			return cachedInstance;
		}
		if (_instances.Count >= 4096)
		{
			_instances.Clear();
		}
		string cacheKey = instanceName.ToString();
		GpuEngineInstance? parsedInstance = GpuInstanceParser.TryParseInstance(cacheKey);
		_instances[cacheKey] = parsedInstance;
		return parsedInstance;
	}
}
