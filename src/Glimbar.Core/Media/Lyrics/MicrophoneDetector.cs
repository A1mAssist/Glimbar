using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Glimbar.Core.Formatting;

namespace Glimbar.Core.Media.Lyrics;

public static partial class MicrophoneDetector
{
	public const double DeviceRecencySeconds = 3.0;

	private static readonly HashSet<string> _microphoneWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"microphone",
		"mic",
		"mikrofon",
		"micrófono",
		"microfono",
		"microfone",
		"microfoon",
		"micrô",
		"микрофон",
		"мікрофон"
	};

	private static readonly string[] _localizedMicrophoneWords = new string[6]
	{
		"マイク",
		"麦克风",
		"麥克風",
		"마이크",
		"ไมโครโฟน",
		"माइक्रोफ़ोन"
	};

	private const string WordSeparatorPattern = "[^\\p{L}\\p{N}]+";
	private const RegexOptions WordSeparatorOptions = RegexOptions.CultureInvariant;

	[GeneratedRegex(WordSeparatorPattern, WordSeparatorOptions, matchTimeoutMilliseconds: -1)]
	private static partial Regex WordSeparatorSourceGenerated();

	private static readonly Regex _wordSeparator = RegexDefaultMatchTimeout.Preserve(
		WordSeparatorPattern, WordSeparatorOptions, WordSeparatorSourceGenerated(), RegexDefaultMatchTimeout.Value);

	public static string? ChooseDevice(string deviceId, IReadOnlyDictionary<string, double> lastSeen, IReadOnlyDictionary<string, float> levels, string? current, double now, IReadOnlySet<string>? microphones = null)
	{
		bool IsRecent(string id) => lastSeen.TryGetValue(id, out double seen) && now - seen < DeviceRecencySeconds;
		bool IsEligible(string id) => id != deviceId && microphones?.Contains(id) != true && IsRecent(id);

		if (IsRecent(deviceId))
			return null;
		if (current is not null && IsEligible(current))
			return current;

		string? loudest = null;
		float peak = float.MinValue;
		foreach (var (id, level) in levels)
		{
			if (!IsEligible(id) || level <= peak)
				continue;
			peak = level;
			loudest = id;
		}
		return loudest;
	}

	public static bool IsMicrophone(string? friendlyName, string? deviceName)
	{
		string name = StripDeviceSuffix(friendlyName ?? "", deviceName);
		return _localizedMicrophoneWords.Any(word => name.Contains(word, StringComparison.Ordinal)) ||
			_wordSeparator.Split(name).Any(_microphoneWords.Contains);
	}

	private static string StripDeviceSuffix(string rawName, string? deviceName)
	{
		if (!string.IsNullOrEmpty(deviceName) && rawName.EndsWith($" ({deviceName})", StringComparison.Ordinal))
			return rawName[..^(deviceName.Length + 3)];
		int suffix = rawName.IndexOf(" (", StringComparison.Ordinal);
		return suffix > 0 && rawName.EndsWith(')') ? rawName[..suffix] : rawName;
	}
}
