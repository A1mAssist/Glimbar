using System;

namespace Glimbar.Core.UiSupport;

public static class WpfErrorClassifier
{
	public static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(5L);

	public const int KnownStallHResult = -2003303418;

	public static bool IsStallTimeout(bool isAnimating, TimeSpan elapsed, bool isHidden)
	{
		if (!isHidden && !isAnimating)
		{
			return elapsed >= StallTimeout;
		}
		return false;
	}

	public static bool IsKnownStallException(int hresult, string? message)
	{
		if (hresult != -2003303418)
		{
			return message?.Contains("UCEERR_", StringComparison.Ordinal) ?? false;
		}
		return true;
	}
}
