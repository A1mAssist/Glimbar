using System;
using System.Collections.Generic;
using System.Globalization;

namespace Glimbar.Core.UiSupport;

public static class FileTimestampPolicy
{
	public const int FileLookbackHours = 24;

	public const int ReferenceLookbackMinutes = 60;

	private const string _timestampFormat = "yyyy-MM-dd HH:mm:ss.fff";

	public static DateTime ComputeCutoff(DateTime fileTimestamp, DateTime referenceTimestamp)
	{
		DateTime fileCutoff = fileTimestamp.AddHours(-24.0);
		DateTime referenceCutoff = referenceTimestamp.AddMinutes(-60.0);
		if (!(referenceCutoff < fileCutoff))
		{
			return fileCutoff;
		}
		return referenceCutoff;
	}

	public static IEnumerable<string> FilterRecentEntries(IEnumerable<string> lines, DateTime cutoff)
	{
		bool includeEntry = false;
		foreach (string line in lines)
		{
			if (line.Length >= "yyyy-MM-dd HH:mm:ss.fff".Length && DateTime.TryParseExact(line.AsSpan(0, "yyyy-MM-dd HH:mm:ss.fff".Length), "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out var timestamp))
			{
				includeEntry = timestamp >= cutoff;
			}
			if (includeEntry)
			{
				yield return line;
			}
		}
	}
}
