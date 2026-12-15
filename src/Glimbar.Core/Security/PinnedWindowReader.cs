using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Glimbar.Core.Formatting;

namespace Glimbar.Core.Security;

public static class PinnedWindowReader
{
	public static IReadOnlyList<WindowsPin> ReadPins(byte[]? favorites, IReadOnlyCollection<string> appIds)
	{
		List<(long, WindowsPin)> positionedPins = new List<(long, WindowsPin)>();
		List<string> missingAppIds = new List<string>();
		string[] decodedStreams = ((favorites == null || favorites.Length <= 1) ? Array.Empty<string>() : new string[2]
		{
			DecodeUtf16Stream(favorites, 0),
			DecodeUtf16Stream(favorites, 1)
		});
		foreach (string appId in appIds)
		{
			long pinPosition = FindPinPosition(decodedStreams, appId);
			if (pinPosition >= 0)
			{
				positionedPins.Add((pinPosition, new WindowsPin(appId, false)));
			}
			else
			{
				missingAppIds.Add(appId);
			}
		}
		Dictionary<string, long> firstPositions = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
		for (int index = 0; index < decodedStreams.Length; index++)
		{
			foreach (Match match in AppUserModelIdRegex.GetRegex().Matches(decodedStreams[index]))
			{
				long byteOffset = 2L * (long)match.Index + index;
				if (!firstPositions.TryGetValue(match.Value, out var previousOffset) || byteOffset < previousOffset)
				{
					firstPositions[match.Value] = byteOffset;
				}
			}
		}
		positionedPins.AddRange(firstPositions.Select((KeyValuePair<string, long> entry) => (Value: entry.Value, new WindowsPin(entry.Key, true))));
		List<WindowsPin> pins = new List<WindowsPin>();
		pins.AddRange(positionedPins.OrderBy(((long At, WindowsPin Pin) pinEntry) => pinEntry.At).Select(((long At, WindowsPin Pin) pinEntry) => pinEntry.Pin));
		pins.AddRange(from missingAppId in missingAppIds.Order(StringComparer.OrdinalIgnoreCase)
					  select new WindowsPin(missingAppId, false));
		return pins.AsReadOnly();
	}

	private static string DecodeUtf16Stream(byte[] bytes, int offset)
	{
		return Encoding.Unicode.GetString(bytes, offset, (bytes.Length - offset) & -2);
	}

	private static long FindPinPosition(string[] sources, string appId)
	{
		long earliestPosition = -1L;
		for (int index = 0; index < sources.Length; index++)
		{
			int characterIndex = sources[index].IndexOf(appId, StringComparison.OrdinalIgnoreCase);
			if (characterIndex >= 0)
			{
				long byteOffset = 2L * (long)characterIndex + index;
				if (earliestPosition < 0 || byteOffset < earliestPosition)
				{
					earliestPosition = byteOffset;
				}
			}
		}
		return earliestPosition;
	}
}
