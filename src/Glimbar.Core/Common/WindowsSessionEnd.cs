namespace Glimbar.Core.Common;

public static class WindowsSessionEnd
{
	public const uint CloseApp = 0x00000001;

	public static bool IsServicingClose(uint flags) => (flags & CloseApp) != 0;
}
