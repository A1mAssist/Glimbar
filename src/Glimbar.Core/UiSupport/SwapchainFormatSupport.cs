namespace Glimbar.Core.UiSupport;

public static class SwapchainFormatSupport
{
	private const uint _formatRgb32Float = 6u;

	private const uint _formatRgba16Unorm = 11u;

	private const uint _formatRgba16SNorm = 13u;

	private const uint _formatExtendedFlag = 2147483648u;

	public static bool IsSupportedFormat(uint format)
	{
		switch (format)
		{
			case 2147483648u:
			case 6u:
			case 11u:
			case 13u:
				return true;
			default:
				return false;
		}
	}
}
