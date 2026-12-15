namespace Glimbar.Core.Security;

public static class Win32LaunchErrorFilter
{
	private const uint _launchFailureFacility = 49386u;

	public static bool IsLaunchErrorCode(int errorCode)
	{
		return errorCode >>> 16 == 49386;
	}
}
