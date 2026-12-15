using System;

namespace Glimbar.Core.Taskbar.Model;

public static class TrayLookPolicy
{
	public const double LookCooldownSeconds = 31.0;

	private static readonly double[] _retryDelaysSeconds = new double[4] { 6.0, 12.0, 24.0, 90.0 };

	public static double GetRemainingCooldownSeconds(double nowSeconds, double? lastAnnouncementSeconds, bool hasLivelyWindow = true)
	{
		if (hasLivelyWindow && lastAnnouncementSeconds is double announcedAt)
		{
			return Math.Max(0.0, announcedAt + LookCooldownSeconds - nowSeconds);
		}
		return 0.0;
	}

	public static double? GetRetryDelaySeconds(int attempt)
	{
		if (attempt >= 0 && attempt < _retryDelaysSeconds.Length)
		{
			return _retryDelaysSeconds[attempt];
		}
		return null;
	}

	public static TrayLook DecideNextTrayCheck(bool notificationAreaAvailable, bool suspended, bool hasOwnTrayIcon, bool ownsPrimaryTrayWindow)
	{
		if (!notificationAreaAvailable | suspended | hasOwnTrayIcon)
		{
			return TrayLook.Done;
		}
		if (!ownsPrimaryTrayWindow)
		{
			return TrayLook.LookAgain;
		}
		return TrayLook.TellAgain;
	}

	public static bool IsLivelyWindowClass(string className) =>
		className.StartsWith("HwndWrapper[Lively;", StringComparison.Ordinal);

	public static bool IsLivelyMessageWindow(string className, string windowTitle) =>
		windowTitle == "Lively WndProc" && IsLivelyWindowClass(className);
}
