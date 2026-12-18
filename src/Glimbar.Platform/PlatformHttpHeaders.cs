namespace Glimbar;

internal static class PlatformHttpHeaders
{
	public static readonly string UserAgent = $"Glimbar/{typeof(PlatformHttpHeaders).Assembly.GetName().Version}";
}
