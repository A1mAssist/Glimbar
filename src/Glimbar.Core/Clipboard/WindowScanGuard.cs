namespace Glimbar.Core.Clipboard;

public static class WindowScanGuard
{
	public const int MaxMissedScans = 5;

	public const int MinimizedWindowCoordinate = -32000;

	public static bool HasExplorerProcessChanged(uint explorerProcessId, uint? lastProbedProcessId)
	{
		if (explorerProcessId != 0)
		{
			return explorerProcessId != lastProbedProcessId;
		}
		return false;
	}

	public static bool CanRetryScan(int missedScans)
	{
		return missedScans < 5;
	}

	public static bool HasUsableWindowPosition(int left, int top)
	{
		if (left > -16000)
		{
			return top > -16000;
		}
		return false;
	}
}
