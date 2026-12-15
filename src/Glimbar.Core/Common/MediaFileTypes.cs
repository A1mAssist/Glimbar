using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Glimbar.Core.Common;

public static class MediaFileTypes
{
	public static readonly IReadOnlyList<string> SupportedExtensions = Array.AsReadOnly<string>(new string[7]
	{
		".mp4",
		".m4v",
		".mov",
		".mkv",
		".webm",
		".wmv",
		".avi"
	});

	public static bool IsSupportedFile(string path)
	{
		if (!string.IsNullOrEmpty(path))
		{
			return SupportedExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
		}
		return false;
	}

	public static string BuildDialogFilter(string description)
	{
		return description + "|" + string.Join(';', SupportedExtensions.Select((string text) => "*" + text));
	}
}
