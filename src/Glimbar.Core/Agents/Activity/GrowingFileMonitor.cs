using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Glimbar.Core.Agents.Activity;

public sealed class GrowingFileMonitor
{
	public sealed record GrowingFileMonitorValue
	{
		public long FirstBytes { get; set; }

		public long Bytes { get; set; }

		public double FirstAt { get; set; }

		public double At { get; set; }

		public double Rate { get; set; }

		public double GrewAt { get; set; }

		public bool Grew { get; set; }

		public GrowingFileMonitorValue(long firstBytes, long bytes, double firstAt, double at, double rate, double grewAt, bool grew)
		{
			this.FirstBytes = firstBytes;
			this.Bytes = bytes;
			this.FirstAt = firstAt;
			this.At = at;
			this.Rate = rate;
			this.GrewAt = grewAt;
			this.Grew = grew;

		}

		public void Deconstruct(
			out long firstBytes,
			out long bytes,
			out double firstAt,
			out double at,
			out double rate,
			out double grewAt,
			out bool grew)
		{
			firstBytes = FirstBytes;
			bytes = Bytes;
			firstAt = FirstAt;
			at = At;
			rate = Rate;
			grewAt = GrewAt;
			grew = Grew;
		}
	}

	public static readonly IReadOnlyList<string> SupportedExtensions = Array.AsReadOnly<string>(new string[30]
	{
		".mp4",
		".mov",
		".mkv",
		".avi",
		".webm",
		".m4v",
		".mxf",
		".prores",
		".mpg",
		".mpeg",
		".wmv",
		".png",
		".jpg",
		".jpeg",
		".tif",
		".tiff",
		".psd",
		".psb",
		".dng",
		".exr",
		".webp",
		".heic",
		".gif",
		".wav",
		".mp3",
		".flac",
		".aac",
		".m4a",
		".aiff",
		".ogg"
	});
	private static readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> MediaExtensions =
		new HashSet<string>(SupportedExtensions, StringComparer.OrdinalIgnoreCase).GetAlternateLookup<ReadOnlySpan<char>>();

	public const double CompletionDelaySeconds = 6.0;

	private const double _staleSeconds = 3.0;

	private readonly Dictionary<string, GrowingFileMonitorValue> _trackedFiles = new Dictionary<string, GrowingFileMonitorValue>(StringComparer.OrdinalIgnoreCase);

	private readonly List<ExportProgress> _progress = new List<ExportProgress>();

	private readonly List<ExportDone> _completed = new List<ExportDone>();

	private readonly HashSet<string> _seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

	private readonly List<string> _removedPaths = new List<string>();

	public IReadOnlyList<ExportProgress> Progress => _progress;

	public bool HasActiveExports()
	{
		return _progress.Count > 0;
	}

	public static bool IsSupportedFile(string path) => MediaExtensions.Contains(Path.GetExtension(path.AsSpan()));

	public IReadOnlyList<ExportDone> Track(IReadOnlyList<GrowingFile> files, double nowSeconds)
	{
		_completed.Clear();
		_progress.Clear();
		_seenPaths.Clear();
		foreach (GrowingFile file in files)
		{
			_seenPaths.Add(file.Path);
			if (!_trackedFiles.TryGetValue(file.Path, out GrowingFileMonitorValue? previous))
			{
				_trackedFiles[file.Path] = new GrowingFileMonitorValue(file.Bytes, file.Bytes, nowSeconds, nowSeconds, 0.0, nowSeconds, false);
				continue;
			}
			double elapsedSeconds = nowSeconds - previous.At;
			bool grew = file.Bytes > previous.Bytes;
			double bytesPerSecond;
			if (grew && elapsedSeconds > 0.0)
			{
				bytesPerSecond = (double)(file.Bytes - previous.Bytes) / elapsedSeconds;
			}
			else
			{
				bytesPerSecond = ((nowSeconds - previous.GrewAt < 6.0) ? previous.Rate : 0.0);
			}
			GrowingFileMonitorValue updated = previous with
			{
				Bytes = file.Bytes,
				At = nowSeconds,
				Rate = bytesPerSecond,
				GrewAt = grew ? nowSeconds : previous.GrewAt,
				Grew = previous.Grew | grew
			};
			_trackedFiles[file.Path] = updated;
			if (!updated.Grew)
			{
				if (nowSeconds - updated.FirstAt > 3.0)
				{
					_trackedFiles.Remove(file.Path);
				}
			}
			else if (nowSeconds - updated.GrewAt >= 6.0)
			{
				_trackedFiles.Remove(file.Path);
				_completed.Add(new ExportDone(Path.GetFileName(file.Path), file.Bytes, updated.GrewAt - updated.FirstAt));
			}
			else
			{
				_progress.Add(new ExportProgress(Path.GetFileName(file.Path), file.Bytes, bytesPerSecond, nowSeconds - updated.FirstAt));
			}
		}
		_removedPaths.Clear();
		foreach (string trackedPath in _trackedFiles.Keys)
		{
			if (!_seenPaths.Contains(trackedPath))
			{
				_removedPaths.Add(trackedPath);
			}
		}
		foreach (string removedPath in _removedPaths)
		{
			_trackedFiles.Remove(removedPath);
		}
		_progress.Sort((ExportProgress left, ExportProgress right) => right.Bytes.CompareTo(left.Bytes));
		return _completed;
	}

	public IReadOnlyList<string> GetTrackedFilePaths()
	{
		return _trackedFiles.Keys.ToList();
	}

	public bool IsTracking(string path)
	{
		return _trackedFiles.ContainsKey(path);
	}

	public static string FormatDuration(double seconds)
	{
		TimeSpan timeSpan = TimeSpan.FromSeconds(Math.Max(0.0, seconds));
		if (!(timeSpan.TotalHours >= 1.0))
		{
			return $"{timeSpan.Minutes}:{timeSpan.Seconds:00}";
		}
		return $"{(int)timeSpan.TotalHours}:{timeSpan.Minutes:00}:{timeSpan.Seconds:00}";
	}
}
