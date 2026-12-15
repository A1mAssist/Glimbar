namespace Glimbar.App;

internal static class RepeatedEventLog
{
	public static bool ShouldWrite(int count) => count == 1 || count > 0 && count % 60 == 0;
}
