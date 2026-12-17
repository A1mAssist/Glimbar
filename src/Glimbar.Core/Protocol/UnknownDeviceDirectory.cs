using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Protocol;

public sealed class UnknownDeviceDirectory
{
	public sealed record UnknownDeviceEntry
	{
		public string? Name { get; set; }

		public IReadOnlyDictionary<string, object> Properties { get; set; }

		public UnknownDeviceEntry(string? name, IReadOnlyDictionary<string, object> properties)
		{
			this.Name = name;
			this.Properties = properties;

		}

		public void Deconstruct(out string? name, out IReadOnlyDictionary<string, object> properties)
		{
			name = Name;
			properties = Properties;
		}
	}

	private readonly Dictionary<string, UnknownDeviceEntry> _entries = new Dictionary<string, UnknownDeviceEntry>();

	public bool IsUnknown(string entryId)
	{
		return !_entries.ContainsKey(entryId);
	}

	public (string? Name, IReadOnlyDictionary<string, object> Properties)? Merge(string entryId, string? name, IReadOnlyDictionary<string, object> properties, bool? replace, bool dryRun)
	{
		if (dryRun)
		{
			return (name, properties);
		}
		_entries.TryGetValue(entryId, out var existing);
		if (replace == true || (replace is null && existing is null))
		{
			_entries.Remove(entryId);
			return existing is null ? (name, properties) : (name ?? existing.Name, MergeProperties(existing.Properties, properties));
		}
		var merged = existing is null ? properties : MergeProperties(existing.Properties, properties);
		_entries[entryId] = new UnknownDeviceEntry(name ?? existing?.Name, merged);
		return null;
	}

	public bool Remove(string entryId)
	{
		return _entries.Remove(entryId);
	}

	private static Dictionary<string, object> MergeProperties(IReadOnlyDictionary<string, object> baseProperties, IReadOnlyDictionary<string, object> overlayProperties)
	{
		Dictionary<string, object> dictionary = baseProperties.ToDictionary((KeyValuePair<string, object> keyValuePair2) => keyValuePair2.Key, (KeyValuePair<string, object> keyValuePair2) => keyValuePair2.Value);
		foreach (var (key, value) in overlayProperties)
		{
			dictionary[key] = value;
		}
		return dictionary;
	}
}
