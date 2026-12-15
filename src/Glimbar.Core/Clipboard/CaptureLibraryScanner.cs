using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Glimbar.Core.Integrations;

namespace Glimbar.Core.Clipboard;

public static class CaptureLibraryScanner
{
	public const string SnipFilePrefix = "Snip ";

	private static readonly string[] _imageExtensions = new string[6]
	{
		".png",
		".jpg",
		".jpeg",
		".bmp",
		".gif",
		".webp"
	};

	private static readonly string[] _recordingExtensions = new string[4]
	{
		".mp4",
		".mkv",
		".mov",
		".webm"
	};

	public static CaptureKind? ClassifyFileName(string fileName, bool recordingsOnly)
	{
		string extension = Path.GetExtension(fileName);
		if (recordingsOnly)
		{
			if (!_recordingExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
			{
				return null;
			}
			return CaptureKind.Recording;
		}
		if (!_imageExtensions.Contains(extension, StringComparer.OrdinalIgnoreCase))
		{
			return null;
		}
		return fileName.StartsWith("Snip ", StringComparison.OrdinalIgnoreCase) ? CaptureKind.Snip : CaptureKind.Screenshot;
	}

	public static string BuildSnipFileName(DateTime capturedAt)
	{
		return "Snip " + capturedAt.ToString("yyyy-MM-dd HH-mm-ss", CultureInfo.InvariantCulture) + ".png";
	}

	public static IReadOnlyList<CaptureItem> SelectRecentCaptures(CaptureKind kind, IEnumerable<(string Path, DateTime Written)> files, int maxItems)
	{
		List<CaptureItem> list = new List<CaptureItem>();
		list.AddRange(from f in (from f in files
								 where ClassifyFileName(Path.GetFileName(f.Path), kind == CaptureKind.Recording) == kind
								 orderby f.Written descending
								 select f).Take(maxItems)
					  select new CaptureItem(f.Path, kind, f.Written));
		return list.AsReadOnly();
	}
}
