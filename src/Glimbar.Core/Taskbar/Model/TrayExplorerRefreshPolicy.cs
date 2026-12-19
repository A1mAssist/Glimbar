namespace Glimbar.Core.Taskbar.Model;

public static class TrayExplorerRefreshPolicy
{
	public const double StartupDelaySeconds = 0.75;

	public const double ImportedSteadyDelaySeconds = 2.0;

	public static double? GetNextDelaySeconds(bool ownsPrimaryTray, bool imported, int failedAttempts)
	{
		// Only a tray Glimbar owns is driven by live callbacks and can stop polling.
		if (ownsPrimaryTray)
			return null;
		if (imported)
			return ImportedSteadyDelaySeconds;
		return failedAttempts switch
		{
			<= 1 => 1.0,
			2 => 2.0,
			3 => 4.0,
			4 => 8.0,
			_ => 10.0,
		};
	}
}
