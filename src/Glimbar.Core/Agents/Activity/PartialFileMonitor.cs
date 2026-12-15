using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Glimbar.Core.Agents.Activity;

public sealed class PartialFileMonitor
{
	public sealed record PartialFileMonitorValue
	{
		public long Bytes { get; set; }

		public double At { get; set; }

		public double Rate { get; set; }

		public double GrewAt { get; set; }

		public double FirstAt { get; set; }

		public bool HasGrown { get; set; }

		public string Name { get; set; }

		public PartialFileMonitorValue(long bytes, double at, double rate, double grewAt, double firstAt, bool hasGrown, string name)
		{
			this.Bytes = bytes;
			this.At = at;
			this.Rate = rate;
			this.GrewAt = grewAt;
			this.FirstAt = firstAt;
			this.HasGrown = hasGrown;
			this.Name = name;

		}

		public void Deconstruct(
			out long bytes,
			out double at,
			out double rate,
			out double grewAt,
			out double firstAt,
			out bool hasGrown,
			out string name)
		{
			bytes = Bytes;
			at = At;
			rate = Rate;
			grewAt = GrewAt;
			firstAt = FirstAt;
			hasGrown = HasGrown;
			name = Name;
		}
	}

	public static readonly IReadOnlyList<string> TempSuffixes = Array.AsReadOnly<string>(new string[5]
	{
		".crdownload",
		".part",
		".download",
		".partial",
		".opdownload"
	});
	private static readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> TemporaryExtensions =
		new HashSet<string>(TempSuffixes, StringComparer.OrdinalIgnoreCase).GetAlternateLookup<ReadOnlySpan<char>>();

	private readonly Dictionary<string, PartialFileMonitorValue> _tracked = new Dictionary<string, PartialFileMonitorValue>(StringComparer.OrdinalIgnoreCase);

	private readonly List<DownloadProgress> _downloads = new List<DownloadProgress>();

	private readonly List<string> _completed = new List<string>();

	private readonly HashSet<string> _seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private readonly List<string> _scratchPaths = new List<string>();

	private readonly List<string> _pendingCompleted = new List<string>();

	private readonly Dictionary<string, double> _vanishedAt = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

	private readonly HashSet<string> _renamedAway = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private readonly HashSet<string> _renamedIn = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private int _stalledCount;

	public const double StallTimeoutSeconds = 30.0;

	public const double StaleSeconds = 5.0;

	private const int _maxNumericSuffix = 6;

	private const int _hashLength = 8;

	private const string _partSuffix = ".part";

	private const double _staleSeconds = 5.0;

	public IReadOnlyList<DownloadProgress> Downloads => _downloads;

	public bool HasActiveDownloads()
	{
		return _downloads.Count > 0;
	}

	public bool HasStalledDownloads()
	{
		return _stalledCount > 0;
	}

	public IReadOnlyList<string> Track(IReadOnlyList<PartialFile> files, double nowSeconds)
	{
		_completed.Clear();
		_completed.AddRange(_pendingCompleted);
		_pendingCompleted.Clear();
		_downloads.Clear();
		_seenPaths.Clear();
		_stalledCount = 0;
		foreach (PartialFile file in files)
		{
			if (_renamedAway.Contains(file.Path))
			{
				continue;
			}
			_seenPaths.Add(file.Path);
			double bytesPerSecond = 0.0;
			double lastGrowthAt = nowSeconds;
			double firstSeenAt = nowSeconds;
			bool hasGrown = false;
			if (_tracked.TryGetValue(file.Path, out PartialFileMonitorValue? previous))
			{
				double elapsedSeconds = nowSeconds - previous.At;
				firstSeenAt = previous.FirstAt;
				hasGrown = previous.HasGrown || file.Bytes > previous.Bytes;
				if (file.Bytes > previous.Bytes && elapsedSeconds > 0.0)
				{
					bytesPerSecond = (double)(file.Bytes - previous.Bytes) / elapsedSeconds;
				}
				else
				{
					lastGrowthAt = previous.GrewAt;
					bytesPerSecond = ((nowSeconds - lastGrowthAt < 5.0) ? previous.Rate : 0.0);
				}
			}
			string displayName = file.Name ?? (LooksLikeDownloadTemp(file.Path) ? "" : StripTempSuffix(file.Path));
			_tracked[file.Path] = new PartialFileMonitorValue(file.Bytes, nowSeconds, bytesPerSecond, lastGrowthAt, firstSeenAt, hasGrown, displayName);
			if (nowSeconds - lastGrowthAt >= 30.0)
			{
				_stalledCount++;
			}
			else
			{
				_downloads.Add(new DownloadProgress(displayName, file.Bytes, bytesPerSecond, !hasGrown && nowSeconds - firstSeenAt < 5.0));
			}
		}
		_scratchPaths.Clear();
		foreach (string trackedPath in _tracked.Keys)
		{
			if (!_seenPaths.Contains(trackedPath) && !_renamedIn.Contains(trackedPath))
			{
				_scratchPaths.Add(trackedPath);
			}
		}
		_renamedAway.Clear();
		_renamedIn.Clear();
		foreach (string removedPath in _scratchPaths)
		{
			if (!_tracked.Remove(removedPath, out var removedFile)) continue;
			if (removedFile.Name.Length == 0)
			{
				_vanishedAt[removedPath] = nowSeconds;
			}
			else
			{
				_completed.Add(removedFile.Name);
			}
		}
		_scratchPaths.Clear();
		foreach (var (vanishedPath, vanishedAt) in _vanishedAt)
		{
			if (nowSeconds - vanishedAt > 5.0)
			{
				_scratchPaths.Add(vanishedPath);
			}
		}
		foreach (string expiredPath in _scratchPaths)
		{
			_vanishedAt.Remove(expiredPath);
		}
		_downloads.Sort((DownloadProgress left, DownloadProgress right) => right.Bytes.CompareTo(left.Bytes));
		return _completed;
	}

	public void HandleRenamed(string oldPath, string newPath)
	{
		if (HasTempSuffix(oldPath) && (_tracked.Remove(oldPath, out PartialFileMonitorValue? trackedFile) || _vanishedAt.Remove(oldPath)))
		{
			_renamedAway.Add(oldPath);
			if (!HasTempSuffix(newPath))
			{
				_pendingCompleted.Add(StripTempSuffix(newPath));
			}
			else if (trackedFile != null)
			{
				_tracked[newPath] = trackedFile with { Name = LooksLikeDownloadTemp(newPath) ? "" : StripTempSuffix(newPath) };
				_renamedIn.Add(newPath);
			}
		}
	}

	public static bool LooksLikeDownloadTemp(string path)
	{
		if (!HasTempSuffix(path))
		{
			return false;
		}
		string baseName = StripTempSuffix(path);
		if (path.EndsWith(".part", StringComparison.OrdinalIgnoreCase) && HasBrowserHashSuffix(baseName))
		{
			return true;
		}
		int lastSpace = baseName.LastIndexOf(' ');
		int suffixLength = baseName.Length - lastSpace - 1;
		if (lastSpace > 0 && suffixLength >= 1 && suffixLength <= 6 && baseName.AsSpan(lastSpace + 1).IndexOfAnyExceptInRange('0', '9') < 0)
		{
			return !baseName.Contains('.');
		}
		return false;
	}

	private static bool HasBrowserHashSuffix(string fileName)
	{
		string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(fileName);
		if (fileNameWithoutExtension.Length == _hashLength && fileNameWithoutExtension.All(character =>
			char.IsAsciiLetterOrDigit(character) || character is '-' or '_'))
		{
			return fileNameWithoutExtension.Skip(1).Any((char character) => char.IsAsciiLetterUpper(character) || char.IsAsciiDigit(character));
		}
		return false;
	}

	public static string? GetDownloadedPath(string path)
	{
		if (!path.EndsWith(".part", StringComparison.OrdinalIgnoreCase))
		{
			return null;
		}
		string fileName = Path.GetFileName(path);
		int suffixLength = ".part".Length;
		string[] parts = fileName.Substring(0, fileName.Length - suffixLength).Split('.');
		if (parts.Length < 2)
		{
			return null;
		}
		int hashIndex = ((parts.Length == 2) ? 1 : (parts.Length - 2));
		if (parts[hashIndex].Length != 8)
		{
			return null;
		}
		string downloadName = string.Join('.', parts.Where((string part, int partIndex) => partIndex != hashIndex));
		if (downloadName.Length != 0)
		{
			return Path.Combine(Path.GetDirectoryName(path) ?? "", downloadName);
		}
		return null;
	}

	public static string StripTempSuffix(string path)
	{
		string fileName = Path.GetFileName(path);
		foreach (string suffix in TempSuffixes)
		{
			if (fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
			{
				return fileName.Substring(0, fileName.Length - suffix.Length);
			}
		}
		return fileName;
	}

	public static bool HasTempSuffix(string path) => HasTempSuffix(path.AsSpan());

	internal static bool HasTempSuffix(ReadOnlySpan<char> path) => TemporaryExtensions.Contains(Path.GetExtension(path));

	public static string FormatBytes(long bytes)
	{
		if (bytes >= 1048576)
		{
			if (bytes >= 1073741824)
			{
				return $"{(double)bytes / 1073741824.0:0.0} GB";
			}
			return $"{(double)bytes / 1048576.0:0.0} MB";
		}
		if (bytes >= 1024)
		{
			return $"{(double)bytes / 1024.0:0} KB";
		}
		return $"{bytes} B";
	}
}
