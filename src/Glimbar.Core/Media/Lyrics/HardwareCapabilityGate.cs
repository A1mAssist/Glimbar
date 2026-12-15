namespace Glimbar.Core.Media.Lyrics;

public static class HardwareCapabilityGate
{
	private const long _maxMemoryBytes = 8589934592L;

	public static bool IsAllowed(int logicalCores, long memoryBytes)
	{
		if (logicalCores > 4)
		{
			if (memoryBytes > 0)
			{
				return memoryBytes <= 9126805504L;
			}
			return false;
		}
		return true;
	}
}
