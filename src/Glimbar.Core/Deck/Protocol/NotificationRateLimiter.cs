using System;
using System.Collections.Generic;
using System.Linq;

namespace Glimbar.Core.Deck.Protocol;

public sealed class NotificationRateLimiter
{
	private sealed class RequestWindow
	{
		public readonly Queue<double> Timestamps = new();
		public double LastRequest = double.NegativeInfinity;
		public bool Suppressed;
	}

	public const int ShortWindowLimit = 6;

	public const int LongWindowLimit = 12;

	public const double ShortWindowSeconds = 300.0;

	public const double LongWindowSeconds = 3600.0;

	public const double SuppressionSeconds = 900.0;

	private readonly Dictionary<string, RequestWindow> _windowsByKey = new();

	public bool RateLimited { get; private set; }

	public bool TryAcquire(string key, double timestamp)
	{
		RateLimited = false;
		string normalizedKey = NormalizeKey(key);
		if (!_windowsByKey.TryGetValue(normalizedKey, out var window) || timestamp < window.LastRequest)
		{
			window = new RequestWindow();
			_windowsByKey[normalizedKey] = window;
		}
		// Suppression expires after a quiet period, including rejected requests.
		double secondsSinceLastRequest = timestamp - window.LastRequest;
		window.LastRequest = timestamp;
		if (window.Suppressed)
		{
			if (secondsSinceLastRequest < SuppressionSeconds)
			{
				return false;
			}
			window.Suppressed = false;
			window.Timestamps.Clear();
		}
		while (window.Timestamps.TryPeek(out double oldest) && timestamp - oldest >= LongWindowSeconds)
		{
			window.Timestamps.Dequeue();
		}
		if (window.Timestamps.Count >= LongWindowLimit ||
			window.Timestamps.Count(time => timestamp - time < ShortWindowSeconds) >= ShortWindowLimit)
		{
			RateLimited = true;
			window.Suppressed = true;
			return false;
		}
		window.Timestamps.Enqueue(timestamp);
		return true;
	}

	public static string NormalizeKey(string key)
	{
		int separator = key.LastIndexOf('-');
		string suffix = ((separator >= 0) ? key.Substring(separator + 1) : "");
		if (suffix.Count((char character) => character == ':') != 5)
		{
			return key;
		}
		return suffix.ToLowerInvariant();
	}
}
