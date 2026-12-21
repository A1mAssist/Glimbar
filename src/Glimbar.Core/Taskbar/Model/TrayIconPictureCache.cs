using System;
using System.Collections.Generic;

namespace Glimbar.Core.Taskbar.Model;

/// <summary>
/// Pictures of tray icons as Glimbar last saw them in a live tray update. Windows' own tray
/// history can hold a stale snapshot (for example a gray icon from before an app logged in),
/// so a picture kept here is preferred when recovering a missing icon.
/// </summary>
public sealed class TrayIconPictureCache
{
	public const int MaxEntries = 100;

	private const int MaxPictureBytes = 512 * 1024;
	private const char Separator = '\t';
	private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

	private readonly List<KeyValuePair<string, byte[]>> _entries = new();

	public int Count => _entries.Count;

	public static string? BuildExecutableKey(string? normalizedExecutablePath)
	{
		if (string.IsNullOrWhiteSpace(normalizedExecutablePath))
			return null;
		string path = normalizedExecutablePath.Trim();
		if (path.IndexOfAny(['\\', '/']) < 0)
			return null;
		return "exe:" + path.Replace('/', '\\').ToLowerInvariant();
	}

	public static TrayIconPictureCache Parse(IEnumerable<string> lines)
	{
		var cache = new TrayIconPictureCache();
		foreach (string line in lines)
		{
			int separator = line.IndexOf(Separator);
			if (separator <= 0 || separator == line.Length - 1)
				continue;
			byte[] picture;
			try
			{
				picture = Convert.FromBase64String(line.Substring(separator + 1));
			}
			catch (FormatException)
			{
				continue;
			}
			cache.Put(line.Substring(0, separator), picture);
		}
		return cache;
	}

	public IReadOnlyList<string> Serialize()
	{
		var lines = new List<string>(_entries.Count);
		foreach (KeyValuePair<string, byte[]> entry in _entries)
			lines.Add(entry.Key + Separator + Convert.ToBase64String(entry.Value));
		return lines;
	}

	public byte[]? Find(string? primaryKey, string? executableKey)
	{
		if (!string.IsNullOrEmpty(primaryKey) && TryGet(primaryKey) is { } primary)
			return primary;
		if (!string.IsNullOrEmpty(executableKey) && TryGet(executableKey) is { } executable)
			return executable;
		return null;
	}

	public bool Put(string? key, byte[]? picture)
	{
		if (string.IsNullOrEmpty(key) || picture is null
			|| picture.Length < PngSignature.Length || picture.Length > MaxPictureBytes
			|| !picture.AsSpan(0, PngSignature.Length).SequenceEqual(PngSignature))
			return false;
		key = key.Trim();
		if (key.Length == 0 || key.IndexOfAny(['\t', '\r', '\n']) >= 0)
			return false;
		int existing = IndexOf(key);
		if (existing >= 0)
		{
			if (_entries[existing].Value.AsSpan().SequenceEqual(picture))
				return false;
			_entries.RemoveAt(existing);
		}
		_entries.Add(KeyValuePair.Create(key, picture));
		if (_entries.Count > MaxEntries)
			_entries.RemoveRange(0, _entries.Count - MaxEntries);
		return true;
	}

	private byte[]? TryGet(string key)
	{
		for (int index = _entries.Count - 1; index >= 0; index--)
		{
			if (_entries[index].Key.Equals(key, StringComparison.OrdinalIgnoreCase))
				return _entries[index].Value;
		}
		return null;
	}

	private int IndexOf(string key)
	{
		for (int index = 0; index < _entries.Count; index++)
		{
			if (_entries[index].Key.Equals(key, StringComparison.OrdinalIgnoreCase))
				return index;
		}
		return -1;
	}
}
