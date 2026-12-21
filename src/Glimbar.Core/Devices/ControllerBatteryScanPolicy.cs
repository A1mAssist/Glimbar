namespace Glimbar.Core.Devices;

public static class ControllerBatteryScanPolicy
{
	public const double ConnectedIntervalSeconds = 120.0;

	public const double FirstEmptyIntervalSeconds = 120.0;

	public const double EmptyIntervalSeconds = 300.0;

	public const double IdleIntervalSeconds = 600.0;

	public const double DeviceEventCoalesceSeconds = 0.35;

	public const double ViewerRefreshGapSeconds = 1.0;

	public const double ViewerRefreshMinScanAgeSeconds = 15.0;

	/// <summary>Empty scheduled sweeps keep their cadence while someone looked recently or a device event asked.</summary>
	public const double ViewerIdleSeconds = 120.0;

	public static double GetNextDelaySeconds(int deviceCount, int consecutiveEmptyScans)
	{
		if (deviceCount > 0)
			return ConnectedIntervalSeconds;
		return consecutiveEmptyScans switch
		{
			<= 1 => FirstEmptyIntervalSeconds,
			2 => EmptyIntervalSeconds,
			_ => IdleIntervalSeconds,
		};
	}

	public static bool ShouldRefreshForViewer(double nowSeconds, double lastViewerSeconds, double lastScanCompletedSeconds)
	{
		return nowSeconds - lastViewerSeconds >= ViewerRefreshGapSeconds
			&& nowSeconds - lastScanCompletedSeconds >= ViewerRefreshMinScanAgeSeconds;
	}
}
