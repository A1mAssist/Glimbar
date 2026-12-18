namespace Glimbar.Core.Taskbar.Model;

public static class TrayExplorerRefreshPolicy
{
	public const double StartupDelaySeconds = 0.75;

	public const double SteadyDelaySeconds = 2.0;

	public static double GetNextDelaySeconds(int failedAttempts)
	{
		return failedAttempts switch
		{
			<= 0 => SteadyDelaySeconds,
			1 => 1.0,
			2 => 2.0,
			3 => 4.0,
			4 => 8.0,
			_ => 10.0,
		};
	}
}
