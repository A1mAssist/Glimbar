namespace Glimbar.App;

internal static class AppHttpHeaders
{
	public static readonly string UserAgent = $"Glimbar/{typeof(AppHttpHeaders).Assembly.GetName().Version}";
}
