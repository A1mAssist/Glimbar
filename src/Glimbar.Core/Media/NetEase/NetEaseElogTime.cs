using System;
using System.Globalization;

namespace Glimbar.Core.Media.NetEase;

public static class NetEaseElogTime
{
	public static bool TryParseHistorical(string line, DateTimeOffset localNow, out DateTimeOffset observedAtUtc)
	{
		observedAtUtc = default;
		if (!line.StartsWith('['))
		{
			return false;
		}
		int close = line.IndexOf(']');
		if (close <= 1)
		{
			return false;
		}
		string[] parts = line.Substring(1, close - 1).Split(':', 6);
		if (parts.Length < 3 || parts[2].Length != 11 || parts[2][4] != '/')
		{
			return false;
		}
		string date = parts[2];
		if (!int.TryParse(date.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int month) ||
			!int.TryParse(date.AsSpan(2, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int day) ||
			!int.TryParse(date.AsSpan(5, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int hour) ||
			!int.TryParse(date.AsSpan(7, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int minute) ||
			!int.TryParse(date.AsSpan(9, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int second))
		{
			return false;
		}
		DateTimeOffset local = localNow;
		for (int yearsBack = 0; yearsBack < 2; yearsBack++)
		{
			int year = local.Year - yearsBack;
			if (yearsBack > 0 && !(local.Month == 1 && month == 12))
			{
				break;
			}
			if (month < 1 || month > 12 || day < 1 || day > DateTime.DaysInMonth(year, month) ||
				hour < 0 || hour > 23 || minute < 0 || minute > 59 || second < 0 || second > 59)
			{
				continue;
			}
			DateTime value = new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified);
			DateTimeOffset candidate = new DateTimeOffset(value, local.Offset);
			DateTimeOffset candidateUtc = candidate.ToUniversalTime();
			if (candidateUtc <= local.ToUniversalTime().AddSeconds(1.0))
			{
				observedAtUtc = candidateUtc > local.ToUniversalTime() ? local.ToUniversalTime() : candidateUtc;
				return true;
			}
		}
		return false;
	}
}
